using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Nonplanar;

namespace B3D.SmartPrint.Modules.Printing;

// Conservative continuous bounds for the configured axial hotend envelope.
// Coverage checks use a discretized bead contact model, not a material/process certificate.
public static class B3DPrintValidation
{
    sealed record Deposit(B3DPrintMove Move,double MinZ,double MaxZ);
    sealed class Bucket {public double MaxZ=double.NegativeInfinity;public List<int> Items=new();}
    sealed class Index
    {
        const double Cell=2;
        readonly Dictionary<(int,int),Bucket> bins=new();
        public List<Deposit> Items {get;}=new();
        public void Add(B3DPrintMove move,double radius,double thickness)
        {
            int id=Items.Count;var item=new Deposit(move,Math.Min(move.From.Z,move.To.Z)-thickness,Math.Max(move.From.Z,move.To.Z));Items.Add(item);
            int x0=(int)Math.Floor((Math.Min(move.From.X,move.To.X)-radius)/Cell),x1=(int)Math.Floor((Math.Max(move.From.X,move.To.X)+radius)/Cell);
            int y0=(int)Math.Floor((Math.Min(move.From.Y,move.To.Y)-radius)/Cell),y1=(int)Math.Floor((Math.Max(move.From.Y,move.To.Y)+radius)/Cell);
            for(int x=x0;x<=x1;x++)for(int y=y0;y<=y1;y++)
            {if(!bins.TryGetValue((x,y),out var b))bins[(x,y)]=b=new();b.Items.Add(id);b.MaxZ=Math.Max(b.MaxZ,item.MaxZ);}
        }
        public IEnumerable<Deposit> Query(B3DPosition a,B3DPosition b,double radius,double minimumZ)
        {
            var seen=new HashSet<int>();
            int x0=(int)Math.Floor((Math.Min(a.X,b.X)-radius)/Cell),x1=(int)Math.Floor((Math.Max(a.X,b.X)+radius)/Cell);
            int y0=(int)Math.Floor((Math.Min(a.Y,b.Y)-radius)/Cell),y1=(int)Math.Floor((Math.Max(a.Y,b.Y)+radius)/Cell);
            for(int x=x0;x<=x1;x++)for(int y=y0;y<=y1;y++)
                if(bins.TryGetValue((x,y),out var bucket)&&bucket.MaxZ>=minimumZ)
                    foreach(var id in bucket.Items)if(seen.Add(id))yield return Items[id];
        }
    }
    static double PointDistance(B3DPosition p,B3DPosition a,B3DPosition b,out double t)
    {
        double dx=b.X-a.X,dy=b.Y-a.Y,d=dx*dx+dy*dy;
        t=d<1e-15?0:Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/d,0,1);
        return Math.Sqrt(Math.Pow(p.X-a.X-t*dx,2)+Math.Pow(p.Y-a.Y-t*dy,2));
    }
    static double Cross(B3DPosition a,B3DPosition b,B3DPosition c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
    static double SegmentDistance(B3DPosition a,B3DPosition b,B3DPosition c,B3DPosition d)
    {
        double v1=Cross(a,b,c),v2=Cross(a,b,d),v3=Cross(c,d,a),v4=Cross(c,d,b);
        // Strict crossing; collinear and point cases use endpoint distances below.
        if(v1*v2<0&&v3*v4<0)return 0;
        return Math.Min(Math.Min(PointDistance(a,c,d,out _),PointDistance(b,c,d,out _)),
            Math.Min(PointDistance(c,a,b,out _),PointDistance(d,a,b,out _)));
    }
    static bool SweptMayHit(B3DPosition a,B3DPosition b,B3DPosition c,B3DPosition d,
        double lowBand,double highBand,double combinedRadius,double thickness,int depth=0)
    {
        double low=Math.Min(a.Z,b.Z)+lowBand,high=Math.Max(a.Z,b.Z)+highBand;
        if(Math.Max(c.Z,d.Z)<=low+1e-6||Math.Min(c.Z,d.Z)-thickness>=high-1e-6)return false;
        if(SegmentDistance(a,b,c,d)>combinedRadius)return false;
        double moving=B3DPrintJobBuilder.Distance(a,b),material=B3DPrintJobBuilder.Distance(c,d);
        if(depth>=12||Math.Max(moving,material)<0.003)return true;
        B3DPosition Mid(B3DPosition p,B3DPosition q)=>new((p.X+q.X)*0.5,(p.Y+q.Y)*0.5,(p.Z+q.Z)*0.5);
        if(moving>=material)
        {var mid=Mid(a,b);return SweptMayHit(a,mid,c,d,lowBand,highBand,combinedRadius,thickness,depth+1)||
            SweptMayHit(mid,b,c,d,lowBand,highBand,combinedRadius,thickness,depth+1);}
        else
        {var mid=Mid(c,d);return SweptMayHit(a,b,c,mid,lowBand,highBand,combinedRadius,thickness,depth+1)||
            SweptMayHit(a,b,mid,d,lowBand,highBand,combinedRadius,thickness,depth+1);}
    }
    public static IReadOnlyList<B3DPrintIssue> Validate(IReadOnlyList<B3DPrintMove> moves,
        B3DNonplanarResult result,B3DPrintProfile profile,CancellationToken token=default)
    {
        var s=result.Settings??throw new ArgumentException("Missing slicing settings.");
        var issues=new List<B3DPrintIssue>();var codes=new HashSet<string>();
        void Issue(string code,string text,int index){if(codes.Add(code))issues.Add(new(code,text,index));}
        double radius=s.LineWidthMm*0.5;var deposited=new Index();
        var byLayer=new Dictionary<int,Index>();bool collided=false,unsupported=false;
        var flatBottoms=result.Paths.GroupBy(p=>p.LayerIndex).ToDictionary(g=>g.Key,g=>g.First().FlatBottomZ);
        var bands=new List<(double Low,double High,double Radius)>();
        bands.Add((profile.TipContactTolerance,s.NozzleBodyStartHeightMm,s.NozzleTipRadiusMm));
        for(int i=0;i<8;i++)bands.Add((s.NozzleBodyStartHeightMm+(s.NozzleBodyTopHeightMm-s.NozzleBodyStartHeightMm)*i/8,
            s.NozzleBodyStartHeightMm+(s.NozzleBodyTopHeightMm-s.NozzleBodyStartHeightMm)*(i+1)/8,
            s.NozzleTipRadiusMm+(s.NozzleBodyRadiusMm-s.NozzleTipRadiusMm)*(i+1)/8));
        // The full-radius upper body continues above the cone; do not ignore tall adjacent features.
        bands.Add((s.NozzleBodyTopHeightMm,profile.MaxZ+s.NozzleBodyTopHeightMm,s.NozzleBodyRadiusMm));
        B3DPosition previous=profile.InitialPosition??new(0,0,0);double retractBalance=0;
        foreach(var move in moves)
        {
            token.ThrowIfCancellationRequested();var a=move.From;var b=move.To;
            if(B3DPrintJobBuilder.Distance(previous,a)>1e-5)Issue("DISCONTINUOUS","Pohyby na seba nenadväzujú.",move.Index);
            previous=b;
            if(!double.IsFinite(b.X)||!double.IsFinite(b.Y)||!double.IsFinite(b.Z)||
                b.X<0||b.Y<0||b.Z<0||b.X>profile.BedX||b.Y>profile.BedY||b.Z>profile.MaxZ)
            {Issue("WORKSPACE","Pohyb prekračuje pracovný priestor stroja.",move.Index);continue;}
            if(profile.BambuBody&&profile.Name.Contains("P1S")&&Math.Min(a.X,b.X)<18+s.NozzleBodyRadiusMm&&Math.Min(a.Y,b.Y)<28+s.NozzleBodyRadiusMm)
                Issue("BAMBU_EXCLUSION","Pohyb hotendu zasahuje zakázanú oblasť P1S vrátane obálky tela.",move.Index);
            if(!double.IsFinite(move.FilamentDelta)||!double.IsFinite(move.Speed)||move.Speed<=0)
            {Issue("INVALID_MOTION","Neplatná rýchlosť alebo extrúzia.",move.Index);continue;}
            if(move.Kind==B3DMotionKind.Retract)retractBalance+=move.FilamentDelta;
            if(move.Kind==B3DMotionKind.Unretract)retractBalance+=move.FilamentDelta;
            if(retractBalance>1e-5)Issue("UNBALANCED_RETRACTION","Odretrakcia presahuje predchádzajúcu retrakciu.",move.Index);
            if(move.Kind==B3DMotionKind.Extrude&&retractBalance< -1e-5)Issue("RETRACTED_EXTRUSION","Depozícia začína pred obnovením retrakcie.",move.Index);
            double length=B3DPrintJobBuilder.Distance(a,b);
            if(length>1e-9)
            {
                if(Math.Abs(b.Z-a.Z)/length*move.Speed>Math.Min(profile.ZSpeed,s.MaximumZSpeedMmPerSecond)+1e-4)
                    Issue("Z_RATE","Pohyb prekračuje limit rýchlosti osi Z.",move.Index);
                if(move.Kind==B3DMotionKind.Extrude)
                {
                    double flow=move.FilamentDelta*Math.PI*s.FilamentDiameterMm*s.FilamentDiameterMm/4/length*move.Speed;
                    if(flow>s.MaxFlowMm3PerSecond+0.001)Issue("FLOW_RATE","Depozícia prekračuje maximálny objemový prietok.",move.Index);
                }
            }
            if(!collided&&length>1e-9)
            foreach(var band in bands)
            {
                double low=Math.Min(a.Z,b.Z)+Math.Max(profile.TipContactTolerance,band.Low);
                double high=Math.Max(a.Z,b.Z)+band.High;
                if(high<low)continue;
                foreach(var past in deposited.Query(a,b,band.Radius,low))
                {
                    token.ThrowIfCancellationRequested();
                    if(past.MaxZ<=low+1e-6||past.MinZ>=high-1e-6)continue;
                    if(!SweptMayHit(a,b,past.Move.From,past.Move.To,Math.Max(profile.TipContactTolerance,band.Low),
                        band.High,band.Radius+radius,Math.Max(s.MaximumNormalLayerMm,result.MaximumLayerMm)))continue;
                    Issue("HOTEND_COLLISION","Obálka môže zasiahnuť stopu "+past.Move.Index+" počas pohybu "+move.Index+" (pásmo Z +"+band.Low.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+", polomer "+band.Radius.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+").",move.Index);
                    collided=true;break;
                }
                if(collided)break;
            }
            if(move.Kind!=B3DMotionKind.Extrude)continue;
            if(move.LayerIndex>=0&&!unsupported)
            {
                if(move.LayerIndex==0)
                {if(Math.Abs(move.BottomZ)>0.001){unsupported=true;Issue("FIRST_LAYER_GAP","Prvá vrstva neleží na podložke.",move.Index);}}
                else
                {
                    byLayer.TryGetValue(move.LayerIndex-1,out var supporting);
                    // Sampling margin covers XY intervals between samples conservatively.
                    double step=s.LineWidthMm/8;
                    int samples=Math.Max(1,(int)Math.Ceiling(length/step));
                    if(samples>10000)throw new InvalidDataException("Support sampling budget exceeded.");
                    double xyMargin=length/samples*0.5;
                    double contact=s.LineWidthMm*(1-profile.MinimumOverlap)-xyMargin;
                    for(int i=0;i<=samples;i++)
                    {
                        token.ThrowIfCancellationRequested();double f=i/(double)samples;
                        var p=new B3DPosition(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f,a.Z+(b.Z-a.Z)*f);
                        // Interpolate bottom using layer field rather than a flat-Z approximation.
                        if(!flatBottoms.TryGetValue(move.LayerIndex,out var flatBottom))
                        {unsupported=true;Issue("MISSING_LAYER","Chýba povrch vrstvy.",move.Index);break;}
                        double bottom=result.Field.PhysicalZ(p.X-profile.OffsetX,p.Y-profile.OffsetY,flatBottom);
                        bool found=false;
                        if(supporting is not null)
                        foreach(var past in supporting.Query(p,p,contact,bottom-profile.SupportGapTolerance))
                        {
                            double distance=PointDistance(p,past.Move.From,past.Move.To,out var u);
                            double top=past.Move.From.Z+(past.Move.To.Z-past.Move.From.Z)*u;
                            if(distance<=contact&&top>=bottom-profile.SupportGapTolerance+result.Field.GradientBound*xyMargin&&
                                top<=p.Z+profile.TipContactTolerance-result.Field.GradientBound*xyMargin)
                            {found=true;break;}
                        }
                        if(!found){unsupported=true;Issue("UNSUPPORTED_DEPOSITION","Stopa nemá požadované pokrytie predchádzajúcou vrstvou pri pohybe "+move.Index+". Treba inú deformáciu, orientáciu alebo lokálnu podporu.",move.Index);break;}
                    }
                }
            }
            var thickness=Math.Max(s.MaximumNormalLayerMm,result.MaximumLayerMm);
            deposited.Add(move,radius,thickness);
            if(!byLayer.TryGetValue(move.LayerIndex,out var layerIndex))byLayer[move.LayerIndex]=layerIndex=new();
            layerIndex.Add(move,radius,thickness);
        }
        if(moves.Count==0)Issue("EMPTY_JOB","Prázdny zoznam pohybov.",-1);
        return issues;
    }
}
