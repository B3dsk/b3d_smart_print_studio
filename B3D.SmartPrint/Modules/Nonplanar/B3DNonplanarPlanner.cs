using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.NativeSlicer;
using Clipper2Lib;
using B3D.SmartPrint.Modules.Supports;

namespace B3D.SmartPrint.Modules.Nonplanar;

public sealed record B3DNonplanarSettings(double LayerHeightMm=0.15,double LineWidthMm=0.42,
    double MaximumOffsetMm=2,double TransitionHeightMm=8,double MaximumSlopeDegrees=12,
    double MinimumNormalLayerMm=0.06,double MaximumNormalLayerMm=0.3,
    double SegmentLengthMm=0.5,int GridSize=17,double OverhangDegrees=45,
    double MaximumZSpeedMmPerSecond=5,double PrintSpeedMmPerSecond=30,
    double MaxFlowMm3PerSecond=8,double FilamentDiameterMm=1.75,
    double NozzleTipRadiusMm=0.25,double NozzleBodyRadiusMm=5,
    double NozzleBodyStartHeightMm=0.1,double NozzleBodyTopHeightMm=8,
    bool NozzleDimensionsVerified=false,bool ConformalTop=false,bool SolidInfill=false,
    int WallCount=2,int BottomLayers=3,int TopLayers=3,double InfillPercent=100.0/6, bool BedSupports=false, double SupportPitch=2.5, bool DenseSupports=false, bool ContactCalibrated=false,
    double NozzleDiameterMm=.4, double ExtrusionMultiplier=1)
{
    public void Validate()
    {
        void Range(double value,double min,double max,string name)
        {if(!double.IsFinite(value)||value<min||value>max)throw new ArgumentOutOfRangeException(name);}
        Range(NozzleDiameterMm,.2,1.2,nameof(NozzleDiameterMm));
        if (!double.IsFinite(ExtrusionMultiplier) || ExtrusionMultiplier < .7 || ExtrusionMultiplier > 1.3)
            throw new ArgumentException("Prietok musí byť od 70 do 130 %.");
        if (LayerHeightMm > NozzleDiameterMm * .8 + 1e-8)
            throw new ArgumentException($"Pre trysku {NozzleDiameterMm:0.##} mm zvoľ vrstvu do {NozzleDiameterMm*.8:0.###} mm.");
        Range(LayerHeightMm,0.02,0.8,nameof(LayerHeightMm));Range(LineWidthMm,0.1,2.5,nameof(LineWidthMm));
        Range(MaximumOffsetMm,0,30,nameof(MaximumOffsetMm));Range(TransitionHeightMm,0.5,100,nameof(TransitionHeightMm));
        Range(MaximumSlopeDegrees,0,45,nameof(MaximumSlopeDegrees));
        Range(MinimumNormalLayerMm,0.01,0.5,nameof(MinimumNormalLayerMm));
        Range(MaximumNormalLayerMm,MinimumNormalLayerMm,LineWidthMm*0.8,nameof(MaximumNormalLayerMm));
        Range(SegmentLengthMm,0.1,2,nameof(SegmentLengthMm));
        if(GridSize<5||GridSize>65)throw new ArgumentOutOfRangeException(nameof(GridSize));
        Range(OverhangDegrees,10,80,nameof(OverhangDegrees));Range(MaximumZSpeedMmPerSecond,0.1,50,nameof(MaximumZSpeedMmPerSecond));
        Range(PrintSpeedMmPerSecond,1,200,nameof(PrintSpeedMmPerSecond));Range(MaxFlowMm3PerSecond,0.1,100,nameof(MaxFlowMm3PerSecond));
        Range(FilamentDiameterMm,0.5,4,nameof(FilamentDiameterMm));Range(NozzleTipRadiusMm,0.05,2,nameof(NozzleTipRadiusMm));
        Range(NozzleBodyRadiusMm,NozzleTipRadiusMm,30,nameof(NozzleBodyRadiusMm));
        Range(NozzleBodyStartHeightMm,0,5,nameof(NozzleBodyStartHeightMm));
        Range(NozzleBodyTopHeightMm,NozzleBodyStartHeightMm+0.1,50,nameof(NozzleBodyTopHeightMm));
        if(WallCount<1||WallCount>20||BottomLayers<0||BottomLayers>100||TopLayers<0||TopLayers>100)throw new ArgumentOutOfRangeException(nameof(WallCount));
        Range(InfillPercent,1,100,nameof(InfillPercent));
        if(LayerHeightMm>MaximumNormalLayerMm)throw new ArgumentException("Výška vrstvy prekračuje povolenú hrúbku pre materiál.");
    }
}
public sealed record B3DNonplanarIssue(string Code,string Message,bool Blocking);
public sealed record B3DNonplanarPath(int LayerIndex,B3DPathRole Role,IReadOnlyList<B3DPosition> Points,
    double LengthMm,double FilamentMm,double MinimumSpeedMmPerSecond,
    double FlatTopZ=double.NaN,double FlatBottomZ=double.NaN);
public sealed record B3DOverhangMetric(double UnsupportedAreaSumMm2,int FlaggedLayers,int IncompleteLayers);
public sealed record B3DNonplanarResult(IReadOnlyList<B3DNonplanarPath> Paths,B3DDeformationField Field,
    B3DOverhangMetric PlanarRisk,B3DOverhangMetric DeformedRisk,IReadOnlyList<B3DNonplanarIssue> Issues,
    int WarpedTriangleCount,int LayerCount,double MinimumLayerMm,double MaximumLayerMm,
    bool ManufacturingReady=false,bool SupportEliminationVerified=false,
    B3DNonplanarSettings? Settings=null,string? InputMeshSha256=null,string? InputName=null,B3DSupportAccessResult? SupportAccess=null);

public static class B3DNonplanarPlanner
{
    // XY acceleration bins for vertical ray queries. A closed STL supplies both top and bottom hits.
    sealed class BottomIndex
    {
        readonly StlModel model;
        readonly List<int>[] bins=Enumerable.Range(0,32*32).Select(_=>new List<int>()).ToArray();
        readonly Vector3 min,max;
        int X(double x)=>Math.Clamp((int)((x-min.X)/Math.Max(1e-9,max.X-min.X)*32),0,31);
        int Y(double y)=>Math.Clamp((int)((y-min.Y)/Math.Max(1e-9,max.Y-min.Y)*32),0,31);
        public BottomIndex(StlModel source,CancellationToken token)
        {
            model=source;(min,max)=source.Bounds();int entries=0;
            for(int i=0;i<source.Count;i++)
            {
                token.ThrowIfCancellationRequested();var t=source.Triangles[i];
                for(int x=X(Math.Min(t.A.X,Math.Min(t.B.X,t.C.X)));x<=X(Math.Max(t.A.X,Math.Max(t.B.X,t.C.X)));x++)
                for(int y=Y(Math.Min(t.A.Y,Math.Min(t.B.Y,t.C.Y)));y<=Y(Math.Max(t.A.Y,Math.Max(t.B.Y,t.C.Y)));y++)
                {if(++entries>3_000_000)throw new InvalidDataException("Height-field index budget exceeded.");bins[y*32+x].Add(i);}
            }
        }
        public double? Bottom(double x,double y,bool highest=false)
        {
            double found=highest?double.NegativeInfinity:double.PositiveInfinity;
            foreach(int i in bins[Y(y)*32+X(x)])
            {
                var t=model.Triangles[i];
                double ax=t.A.X,ay=t.A.Y,bx=t.B.X,by=t.B.Y,cx=t.C.X,cy=t.C.Y;
                double d=(by-cy)*(ax-cx)+(cx-bx)*(ay-cy);
                if(Math.Abs(d)<1e-12)continue;
                double a=((by-cy)*(x-cx)+(cx-bx)*(y-cy))/d;
                double b=((cy-ay)*(x-cx)+(ax-cx)*(y-cy))/d;
                double c=1-a-b;
                if(a>=-1e-7&&b>=-1e-7&&c>=-1e-7)
                {var z=a*t.A.Z+b*t.B.Z+c*t.C.Z;found=highest?Math.Max(found,z):Math.Min(found,z);}
            }
            return double.IsFinite(found)?found:null;
        }
    }
    public static B3DDeformationField BuildField(StlModel model,B3DNonplanarSettings settings,CancellationToken token=default)
    {
        settings.Validate();var (min,max)=model.Bounds();
        if(!float.IsFinite(min.X)||!float.IsFinite(max.Z)||min.Z< -1e-6||min.Z>0.001||max.X-min.X<0.001||max.Y-min.Y<0.001)
            throw new InvalidDataException("Polož model na podložku do výšky Z = 0 mm a skontroluj jeho rozmery.");
        int n=settings.GridSize;
        double sx=(max.X-min.X)/(n-1),sy=(max.Y-min.Y)/(n-1);
        var values=new double[n,n];
        if(settings.MaximumOffsetMm==0)return new(min.X,min.Y,sx,sy,settings.TransitionHeightMm,values);
        var index=new BottomIndex(model,token);
        for(int x=0;x<n;x++)for(int y=0;y<n;y++)
        {
            token.ThrowIfCancellationRequested();var bottom=index.Bottom(min.X+x*sx,min.Y+y*sy,settings.ConformalTop);
            values[x,y]=bottom is null?0:Math.Clamp(settings.ConformalTop?max.Z-bottom.Value:
                bottom.Value-settings.TransitionHeightMm,0,settings.MaximumOffsetMm);
        }
        // Lower envelope relaxation: only reduce offsets, never invent height across a void or bed anchor.
        double slope=Math.Tan(settings.MaximumSlopeDegrees*Math.PI/180)/Math.Sqrt(2);
        for(int pass=0;pass<4;pass++)
        {
            for(int x=0;x<n;x++)for(int y=0;y<n;y++)Relax(x,y);
            for(int x=n-1;x>=0;x--)for(int y=n-1;y>=0;y--)Relax(x,y);
        }
        void Relax(int x,int y)
        {
            token.ThrowIfCancellationRequested();
            if(x>0)values[x,y]=Math.Min(values[x,y],values[x-1,y]+sx*slope);
            if(x+1<n)values[x,y]=Math.Min(values[x,y],values[x+1,y]+sx*slope);
            if(y>0)values[x,y]=Math.Min(values[x,y],values[x,y-1]+sy*slope);
            if(y+1<n)values[x,y]=Math.Min(values[x,y],values[x,y+1]+sy*slope);
        }
        return new(min.X,min.Y,sx,sy,settings.TransitionHeightMm,values);
    }
    static PathsD Region(SliceLayer layer)=>Clipper.BooleanOp(ClipType.Union,
        new PathsD(layer.ClosedContours.Select(c=>new PathD(c.Select(p=>new PointD(p.X,p.Y))))),null,FillRule.EvenOdd,5);
    public static B3DOverhangMetric MeasureOverhang(SliceStack slices,double angleDegrees,CancellationToken token=default)
    {
        if(!double.IsFinite(angleDegrees)||angleDegrees<=0||angleDegrees>=90)throw new ArgumentOutOfRangeException(nameof(angleDegrees));
        var previous=new PathsD();double area=0;int flagged=0,incomplete=0;
        for(int i=0;i<slices.Layers.Count;i++)
        {
            token.ThrowIfCancellationRequested();var layer=slices.Layers[i];
            if(layer.OpenChains>0){incomplete++;previous=new PathsD();continue;}
            var current=Region(layer);
            if(i>0)
            {
                var growth=slices.Height/Math.Tan(angleDegrees*Math.PI/180);
                var supported=Clipper.InflatePaths(previous,growth,JoinType.Round,EndType.Polygon,2,5);
                var missing=Clipper.BooleanOp(ClipType.Difference,current,supported,FillRule.NonZero,5);
                var amount=Math.Abs(missing.Sum(p=>Clipper.Area(p)));
                if(amount>1e-4){flagged++;area+=amount;}
            }
            previous=current;
        }
        return new(area,flagged,incomplete);
    }
    public static B3DNonplanarResult Plan(StlModel model,B3DNonplanarSettings settings,
        CancellationToken token=default,IProgress<string>? progress=null)
    {
        ArgumentNullException.ThrowIfNull(model);settings.Validate();token.ThrowIfCancellationRequested();
        if(model.Count>100_000)throw new InvalidDataException("Na výpočet použi Redukciu siete a zníž počet trojuholníkov na najviac 100 000.");
        foreach(var tri in model.Triangles)
        {
            token.ThrowIfCancellationRequested();
            foreach(var p in new[]{tri.A,tri.B,tri.C})
                if(!float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)||
                    Math.Abs(p.X)>1e6||Math.Abs(p.Y)>1e6||Math.Abs(p.Z)>1e6)
                    throw new InvalidDataException("Non-finite or excessive model coordinates.");
        }
        progress?.Report("Kontrola siete");
        var mesh=B3DMeshAnalysis.Analyze(model);
        if(!mesh.IsWatertight||mesh.InconsistentWindingEdges>0||mesh.DegenerateTriangles>0)
            throw new InvalidDataException("Pred výpočtom oprav sieť modelu. " + string.Join(" ",mesh.Warnings));
        if(settings.MaximumOffsetMm>0)progress?.Report("Výpočet deformačného poľa");
        var field=BuildField(model,settings,token);
        if(field.MaximumOffsetMm>0)progress?.Report("Zjemnenie a premapovanie siete");
        var flattened=field.MaximumOffsetMm==0?model:field.FlattenMesh(model,cancellation:token);
        progress?.Report("Rovinné rezy");
        var original=B3DSliceEngine.Slice(model,settings.LayerHeightMm,5000,token);
        var before=MeasureOverhang(original,settings.OverhangDegrees,token);
        progress?.Report("Mapovanie uzavretých dutín a dostupnosti podpier");
        var access=B3DSupportAccess.Analyze(original,settings.OverhangDegrees,token:token);
        progress?.Report("Výpočet stien a výplne");
        var (warpedMin,warpedMax)=flattened.Bounds();
        double warpedHeight=(double)warpedMax.Z-warpedMin.Z;
        int layerCount=Math.Max(1,(int)Math.Ceiling(warpedHeight/settings.LayerHeightMm-1e-6));
        // Distribute the residual through the stack instead of emitting an arbitrarily thin final layer.
        double effectiveHeight=warpedHeight/layerCount;
        var layers=field.MaximumOffsetMm==0&&Math.Abs(original.Height-effectiveHeight)<1e-8?original:B3DSliceEngine.Slice(flattened,effectiveHeight,5000,token);
        var after=ReferenceEquals(layers,original)?before:MeasureOverhang(layers,settings.OverhangDegrees,token);
        var planar=B3DLayerPathPlanner.Plan(layers,new(settings.LineWidthMm,settings.WallCount,settings.BottomLayers,settings.TopLayers,
            settings.SolidInfill?settings.LineWidthMm:Math.Min(100,settings.LineWidthMm*100/settings.InfillPercent),settings.LineWidthMm,45,true,settings.SolidInfill?settings.LineWidthMm*0.5:0),token);
        var issues=new List<B3DNonplanarIssue>();var codes=new HashSet<string>();
        void Issue(string code,string message,bool blocking=true)
        {if(codes.Add(code))issues.Add(new(code,message,blocking));}
        if(field.MaximumOffsetMm<1e-5)Issue("NO_DEFORMATION",settings.MaximumOffsetMm==0?"Zvolený rovinný režim B3D.":"Model nevytvoril nenulové pole. Výsledok ostáva rovinný; redukcia podpier sa nepreukázala.",false);
        if(before.IncompleteLayers>0||after.IncompleteLayers>0)Issue("OPEN_SLICES","Nejednoznačné rezy; skóre previsov je neúplné.");
        if(planar.Warnings.Any(w=>w.Contains("skipped")||w.Contains("collapse")||w.Contains("no internal")))
            Issue("INCOMPLETE_PATHS","Niektoré vrstvy alebo tenké oblasti nemajú kompletné dráhy.");
        if(!settings.NozzleDimensionsVerified)Issue("UNVERIFIED_NOZZLE","Rozmery trysky a hotendu nie sú potvrdené meraním.");
        // Lipschitz upper bound against the ideal current layer; not a complete swept hotend collision test.
        var maxGradient=field.GradientBound;
        double nearClearance=settings.NozzleBodyStartHeightMm-maxGradient*settings.NozzleTipRadiusMm;
        double farClearance=settings.NozzleBodyTopHeightMm-maxGradient*settings.NozzleBodyRadiusMm;
        if(Math.Min(nearClearance,farClearance)<0.02)
            Issue("NOZZLE_ENVELOPE","Analytická obálka trysky nemá rezervu voči maximálnemu sklonu vrstvy.");
        progress?.Report("Výpočet extrúzie a rýchlosti");
        var output=new List<B3DNonplanarPath>();int pointCount=0;double minLayer=double.PositiveInfinity,maxLayer=0;
        double filamentArea=Math.PI*settings.FilamentDiameterMm*settings.FilamentDiameterMm/4;
        IEnumerable<B3DLayerPath> ordered = planar.Paths;
        if (settings.BedSupports)
        {
            progress?.Report("Podpery z podložky a kontaktné vrstvy");
            var supports = B3DBedSupports.Plan(layers, settings.LineWidthMm, settings.OverhangDegrees, settings.SupportPitch, token, settings.DenseSupports);
            if (supports.Count > 0)
            {
                if (settings.DenseSupports)
                {
                    if (!settings.ContactCalibrated)
                        Issue("CONTACT_CALIBRATION","Over medzeru na skúšobnej tlači s rovnakým materiálom a výškou vrstvy.");
                    if (settings.MaximumOffsetMm != 0 || layers.Height > .200001)
                        Issue("CONTACT_MODE","Export hustých podpier vyžaduje rovinné vrstvy do 0,20 mm.");
                }
                else Issue("SUPPORT_PREVIEW","Podpery s jednou voľnou vrstvou sú skúšobné. Export vyžaduje overenie mostov a oddeliteľnosti.");
                ordered = supports.Concat(planar.Paths).OrderBy(p => p.LayerIndex);
            }
            else Issue("NO_SUPPORT_COLUMNS","Nevznikli podpery dostupné priamo z podložky.",false);
        }
        foreach(var path in ordered)
        {
            token.ThrowIfCancellationRequested();var layer=layers.Layers[path.LayerIndex];
            double flatZ=layer.PrintZ,flatBottom=flatZ-layer.ThicknessMm;
            var points=new List<B3DPosition>();double length=0,filament=0,minSpeed=settings.PrintSpeedMmPerSecond;
            for(int edge=1;edge<path.Points.Count;edge++)
            {
                var a=path.Points[edge-1];var b=path.Points[edge];
                double xyLength=Math.Sqrt(Math.Pow(b.X-a.X,2)+Math.Pow(b.Y-a.Y,2));
                double step=field.MaximumOffsetMm==0?xyLength:Math.Min(settings.SegmentLengthMm,Math.Min(field.StepX,field.StepY)*0.25);
                step=Math.Max(step,1e-9);
                int steps=checked(Math.Max(1,(int)Math.Ceiling(xyLength/step)));
                for(int i=edge==1?0:1;i<=steps;i++)
                {
                    token.ThrowIfCancellationRequested();if(++pointCount>2_000_000)throw new InvalidDataException("Dráhy presiahli 2 milióny bodov. Použi hrubšie vrstvy alebo zjednoduš model.");
                    double t=i/(double)steps,x=a.X+t*(b.X-a.X),y=a.Y+t*(b.Y-a.Y);
                    var p=new B3DPosition(x,y,field.PhysicalZ(x,y,flatZ));
                    // Conservative normal-thickness range using the GLOBAL surface gradient bound.
                    double vertical=field.PhysicalZ(x,y,flatZ)-field.PhysicalZ(x,y,Math.Max(0,flatBottom));
                    double normalMin=vertical/Math.Sqrt(1+maxGradient*maxGradient);
                    minLayer=Math.Min(minLayer,normalMin);maxLayer=Math.Max(maxLayer,vertical);
                    if(normalMin<settings.MinimumNormalLayerMm-1e-6||vertical>settings.MaximumNormalLayerMm+1e-6)
                        Issue("LAYER_THICKNESS","Lokálna hrúbka vrstvy prekračuje zadané limity; pole alebo vrstva sa musí upraviť.");
                    if(points.Count>0)
                    {
                        var last=points[^1];double dx=p.X-last.X,dy=p.Y-last.Y,dz=p.Z-last.Z;
                        double xy=Math.Sqrt(dx*dx+dy*dy),distance=Math.Sqrt(xy*xy+dz*dz);
                        if(distance>1e-9)
                        {
                            double angle=Math.Atan2(Math.Abs(dz),xy)*180/Math.PI;
                            if(angle>settings.MaximumSlopeDegrees+1e-5)Issue("PATH_SLOPE","Dráha prekračuje maximálny sklon.");
                            double bead=(normalMin*(settings.LineWidthMm-normalMin)+Math.PI*normalMin*normalMin/4)*settings.ExtrusionMultiplier;
                            if(bead<=0)Issue("BEAD_GEOMETRY","Neplatná geometria extrúznej stopy.");
                            else
                            {
                                filament+=distance*bead/filamentArea;
                                double speed=Math.Min(settings.PrintSpeedMmPerSecond,settings.MaxFlowMm3PerSecond/bead);
                                if(Math.Abs(dz)>1e-9)speed=Math.Min(speed,settings.MaximumZSpeedMmPerSecond*distance/Math.Abs(dz));
                                minSpeed=Math.Min(minSpeed,speed);
                            }
                            length+=distance;
                        }
                    }
                    points.Add(p);
                }
            }
            if(points.Count>=2)output.Add(new(path.LayerIndex,path.Role,points,length,filament,minSpeed,flatZ,flatBottom));
        }
        if(output.Count==0)Issue("EMPTY_PATHS","Nevznikli žiadne dráhy.");
        Issue("TRAVELS_NOT_VALIDATED","Prejazdy, Z-hop a úplná spojitá kolízia hotendu ešte nie sú súčasťou nonplanárneho validátora.");
        Issue("SUPPORTS_NOT_PROVEN","Zmena geometrického skóre previsov nie je dôkaz tlače bez podpier ani úspora materiálu.",false);
        progress?.Report("Výpočet dráh dokončený");
        return new(output,field,before,after,issues,flattened.Count,layers.Layers.Count,
            double.IsFinite(minLayer)?minLayer:0,maxLayer,false,false,settings,
            B3DNonplanarReport.Fingerprint(model),model.Name,access);
    }
}
