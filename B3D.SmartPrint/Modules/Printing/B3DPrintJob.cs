using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Nonplanar;

namespace B3D.SmartPrint.Modules.Printing;

public sealed record B3DPrintProfile(string Name="Generic Marlin Cartesian 3-axis",double BedX=200,double BedY=200,
    double MaxZ=200,double OffsetX=15,double OffsetY=15,double NozzleTemperature=220,double BedTemperature=60,
    double TravelSpeed=100,double ZSpeed=5,double Retraction=0.6,double RetractionSpeed=25,
    double TravelClearance=2,double MinimumOverlap=0.25,double SupportGapTolerance=0.04,
    double TipContactTolerance=0.04,bool ParametersConfirmed=false,int FanPercent=100,bool OptimizeShortTravels=true, bool BambuBody=false, B3DPosition? InitialPosition=null,string? BambuLayerHook=null,double? BambuNormalNozzle=null,double? BambuNormalBed=null)
{
    public void Validate()
    {
        void R(double v,double lo,double hi,string n){if(!double.IsFinite(v)||v<lo||v>hi)throw new ArgumentOutOfRangeException(n);}
        R(BedX,20,2000,nameof(BedX));R(BedY,20,2000,nameof(BedY));R(MaxZ,10,2000,nameof(MaxZ));
        R(OffsetX,-2000,2000,nameof(OffsetX));R(OffsetY,-2000,2000,nameof(OffsetY));
        R(NozzleTemperature,150,350,nameof(NozzleTemperature));R(BedTemperature,0,150,nameof(BedTemperature));
        R(TravelSpeed,1,500,nameof(TravelSpeed));R(ZSpeed,0.1,50,nameof(ZSpeed));
        R(Retraction,0,10,nameof(Retraction));R(RetractionSpeed,1,100,nameof(RetractionSpeed));
        R(TravelClearance,0.2,30,nameof(TravelClearance));R(MinimumOverlap,0.1,0.8,nameof(MinimumOverlap));
        R(SupportGapTolerance,0,0.15,nameof(SupportGapTolerance));R(TipContactTolerance,0,0.15,nameof(TipContactTolerance));
        if(BambuNormalNozzle.HasValue)R(BambuNormalNozzle.Value,150,350,nameof(BambuNormalNozzle));
        if(BambuNormalBed.HasValue)R(BambuNormalBed.Value,0,150,nameof(BambuNormalBed));
        if(!string.IsNullOrEmpty(BambuLayerHook))B3DBambuCarrier.ValidateMotionlessHook(BambuLayerHook);
        if(FanPercent<0||FanPercent>100)throw new ArgumentOutOfRangeException(nameof(FanPercent));
        if(string.IsNullOrWhiteSpace(Name)||Name.Any(c=>c=='\n'||c=='\r'))throw new ArgumentException("Invalid profile name.");
    }
}
public sealed record B3DPrintMove(int Index,int LayerIndex,B3DMotionKind Kind,B3DPosition From,B3DPosition To,
    double FilamentDelta,double Speed,B3DPathRole Role,double BottomZ,double DurationSeconds,int GcodeLine=0);
public sealed record B3DPrintIssue(string Code,string Message,int MoveIndex=-1,bool Blocking=true);
public sealed record B3DPrintJob(IReadOnlyList<B3DPrintMove> Moves,B3DPrintProfile Profile,
    IReadOnlyList<B3DPrintIssue> Issues,string Gcode,string SourceHash,string? BambuEnvelopeHash=null)
{
    public bool ExportAllowed=>Moves.Count>0&&!Issues.Any(i=>i.Blocking);
    public double Seconds=>Moves.Sum(m=>m.DurationSeconds);
    public void Export(string path,bool overwrite=false)
    {
        if(!ExportAllowed)throw new InvalidOperationException("Export rejected: "+string.Join("; ",Issues.Where(i=>i.Blocking).Select(i=>i.Code)));
        var full=Path.GetFullPath(path);var temporary=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temporary,Gcode,new UTF8Encoding(false));File.Move(temporary,full,overwrite);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
public static class B3DPrintJobBuilder
{
    public static double Distance(B3DPosition a,B3DPosition b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)+Math.Pow(a.Z-b.Z,2));
    static B3DPosition Round(B3DPosition p)=>new(Math.Round(p.X,5),Math.Round(p.Y,5),Math.Round(p.Z,5));
    public static B3DPrintJob Build(B3DNonplanarResult result,B3DPrintProfile profile,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(result);profile.Validate();var settings=result.Settings??throw new ArgumentException("Missing slicing settings.");
        var moves=new List<B3DPrintMove>();var issues=new List<B3DPrintIssue>();
        foreach(var issue in result.Issues.Where(i=>i.Code!="TRAVELS_NOT_VALIDATED"))
            issues.Add(new(issue.Code,issue.Message,Blocking:issue.Blocking));
        if (profile.BambuBody && settings.BedSupports && settings.DenseSupports)
            issues.Add(new("SUPPORT_CARRIER","Referencia Bambu nepodporuje export pridaných podpier."));
        if(!profile.ParametersConfirmed)issues.Add(new("UNCONFIRMED_MACHINE","Zadaj a potvrď profil stroja; predvyplnené hodnoty nie sú profil Bambu/Prusa."));
        if(!settings.SolidInfill)issues.Add(new("SPARSE_NOT_SUPPORTED","Prvý exportný režim vyžaduje plnú výplň. Mosty v riedkej výplni zatiaľ nie sú kalibrované."));
        var cursor=profile.InitialPosition??new B3DPosition(0,0,0);double highest=0;bool printed=false;
        void Add(int layer,B3DMotionKind kind,B3DPosition target,double e,double speed,B3DPathRole role,double bottom=0)
        {
            token.ThrowIfCancellationRequested();if(moves.Count>=2_500_000)throw new InvalidDataException("Viac než 2,5 milióna pohybov. Zvoľ hrubšiu vrstvu alebo redšiu výplň.");
            target=Round(target);e=Math.Round(e,8);if(kind==B3DMotionKind.Extrude&&e==0)kind=B3DMotionKind.Travel;speed=Math.Floor(speed*600)/600;
            double distance=kind is B3DMotionKind.Retract or B3DMotionKind.Unretract?Math.Abs(e):Distance(cursor,target);
            if(distance<1e-8)return;
            if(speed<=0||!double.IsFinite(speed)||!double.IsFinite(e))throw new InvalidDataException("Invalid speed or extrusion.");
            moves.Add(new(moves.Count,layer,kind,cursor,target,e,speed,role,bottom,distance/speed));cursor=target;
        }
        B3DPosition Place(B3DPosition p)=>new(p.X+profile.OffsetX,p.Y+profile.OffsetY,p.Z);
        // A short, bounded purge line is part of the same motion list and preview.
        double firstHeight=settings.LayerHeightMm,width=settings.LineWidthMm;
        double fa=Math.PI*settings.FilamentDiameterMm*settings.FilamentDiameterMm/4;
        if(!profile.BambuBody)
        {
        Add(-1,B3DMotionKind.Travel,new(0,0,2),0,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond),B3DPathRole.SparseInfill);
        Add(-1,B3DMotionKind.Travel,new(2,5,2),0,profile.TravelSpeed,B3DPathRole.SparseInfill);
        Add(-1,B3DMotionKind.Travel,new(2,5,firstHeight),0,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond),B3DPathRole.SparseInfill);
        double bead=(firstHeight*(width-firstHeight)+Math.PI*firstHeight*firstHeight/4)*settings.ExtrusionMultiplier;
        Add(-1,B3DMotionKind.Extrude,new(2,Math.Min(40,profile.BedY-2),firstHeight),
            (Math.Min(40,profile.BedY-2)-5)*bead/fa,Math.Min(15,settings.MaxFlowMm3PerSecond/bead),B3DPathRole.SparseInfill);
        highest=firstHeight;printed=true;
        }
        foreach(var path in result.Paths)
        {
            token.ThrowIfCancellationRequested();if(path.Points.Count<2)continue;
            var first=Place(path.Points[0]);
            double connection=Distance(cursor,first);
            bool shortTravel=profile.OptimizeShortTravels&&moves.Count>0&&moves[^1].LayerIndex==path.LayerIndex&&
                connection<=settings.LineWidthMm*1.5&&Math.Abs(first.Z-cursor.Z)<=profile.TipContactTolerance*0.5;
            if(shortTravel&&connection>1e-6)
            {
                double speed=profile.TravelSpeed,dz=Math.Abs(first.Z-cursor.Z);
                if(dz>1e-9)speed=Math.Min(speed,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond)*connection/dz);
                Add(path.LayerIndex,B3DMotionKind.Travel,first,0,speed,path.Role);
            }
            else if(connection>1e-6)
            {
                if(printed&&profile.Retraction>0)Add(path.LayerIndex,B3DMotionKind.Retract,cursor,-profile.Retraction,profile.RetractionSpeed,path.Role);
                double safe=Math.Max(highest,Math.Max(cursor.Z,first.Z))+profile.TravelClearance;
                Add(path.LayerIndex,B3DMotionKind.Travel,new(cursor.X,cursor.Y,safe),0,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond),path.Role);
                Add(path.LayerIndex,B3DMotionKind.Travel,new(first.X,first.Y,safe),0,profile.TravelSpeed,path.Role);
                Add(path.LayerIndex,B3DMotionKind.Travel,first,0,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond),path.Role);
                if(printed&&profile.Retraction>0)Add(path.LayerIndex,B3DMotionKind.Unretract,cursor,profile.Retraction,profile.RetractionSpeed,path.Role);
            }
            for(int i=1;i<path.Points.Count;i++)
            {
                var raw=path.Points[i];var target=Place(raw);double len=Distance(cursor,Round(target));
                if(len<1e-8)continue;
                if(!double.IsFinite(path.FlatBottomZ)||!double.IsFinite(path.FlatTopZ))throw new InvalidDataException("Missing layer surface metadata.");
                double h=result.Field.PhysicalZ(raw.X,raw.Y,path.FlatTopZ)-result.Field.PhysicalZ(raw.X,raw.Y,path.FlatBottomZ);
                // Local surface slope by symmetric field queries (only affects bead estimate).
                double eps=Math.Min(result.Field.StepX,result.Field.StepY)*0.001;
                double gx=(result.Field.PhysicalZ(raw.X+eps,raw.Y,path.FlatTopZ)-result.Field.PhysicalZ(raw.X-eps,raw.Y,path.FlatTopZ))/(2*eps);
                double gy=(result.Field.PhysicalZ(raw.X,raw.Y+eps,path.FlatTopZ)-result.Field.PhysicalZ(raw.X,raw.Y-eps,path.FlatTopZ))/(2*eps);
                double normal=h/Math.Sqrt(1+gx*gx+gy*gy);
                double area=(normal*(width-normal)+Math.PI*normal*normal/4)*settings.ExtrusionMultiplier;
                if(area<=0||normal>width)throw new InvalidDataException("Invalid local bead cross-section.");
                double speed=Math.Min(path.MinimumSpeedMmPerSecond,Math.Min(settings.PrintSpeedMmPerSecond,settings.MaxFlowMm3PerSecond/area));
                double dz=Math.Abs(target.Z-cursor.Z);
                if(dz>1e-9)speed=Math.Min(speed,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond)*len/dz);
                Add(path.LayerIndex,B3DMotionKind.Extrude,target,len*area/fa,speed,path.Role,
                    result.Field.PhysicalZ(raw.X,raw.Y,path.FlatBottomZ));
                highest=Math.Max(highest,target.Z);printed=true;
            }
        }
        if(!profile.BambuBody)
        {
        if(printed&&profile.Retraction>0)Add(result.LayerCount,B3DMotionKind.Retract,cursor,-profile.Retraction,profile.RetractionSpeed,B3DPathRole.SparseInfill);
        Add(result.LayerCount,B3DMotionKind.Travel,new(cursor.X,cursor.Y,highest+profile.TravelClearance),0,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond),B3DPathRole.SparseInfill);
        Add(result.LayerCount,B3DMotionKind.Travel,new(5,profile.BedY-5,cursor.Z),0,profile.TravelSpeed,B3DPathRole.SparseInfill);
        }
        else if(printed)Add(result.LayerCount,B3DMotionKind.Travel,new(cursor.X,cursor.Y,highest+0.2),0,Math.Min(profile.ZSpeed,settings.MaximumZSpeedMmPerSecond),B3DPathRole.SparseInfill);
        var validation=B3DPrintValidation.Validate(moves,result,profile,token);
        if(profile.OptimizeShortTravels&&validation.Any(i=>i.Code=="HOTEND_COLLISION"&&i.MoveIndex>=0&&moves[i.MoveIndex].Kind==B3DMotionKind.Travel))
            return Build(result,profile with {OptimizeShortTravels=false},token);
        issues.AddRange(validation);
        // Avoid allocating two extra move lists and a large text buffer for blocked previews.
        if (moves.Count > 250_000 && !profile.BambuBody && issues.Any(i=>i.Blocking))
            return new(moves,profile,issues,string.Empty,result.InputMeshSha256??"");
        var (code,numbered)=B3DGcodeCodec.Encode(moves,profile,result.InputMeshSha256??"");
        var decoded=B3DGcodeCodec.Decode(code,profile.InitialPosition);
        if(decoded.Count!=moves.Count||decoded.Where((m,i)=>
            m.Kind!=moves[i].Kind||m.LayerIndex!=moves[i].LayerIndex||m.Role!=moves[i].Role||
            Math.Abs(m.Speed-moves[i].Speed)>1e-8||Distance(m.To,moves[i].To)>0.000011||
            Math.Abs(m.FilamentDelta-moves[i].FilamentDelta)>0.000000011).Any())
            throw new InvalidDataException("G-code roundtrip validation failed.");
        return new(numbered,profile,issues,code,result.InputMeshSha256??"");
    }
}

// Strict parser for the complete, restricted dialect generated below. Unknown commands fail.
public static class B3DGcodeCodec
{
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static string F(double n,string format="0.#####")=>n.ToString(format,Inv);
    public static (string Code,IReadOnlyList<B3DPrintMove> Moves) Encode(IReadOnlyList<B3DPrintMove> moves,B3DPrintProfile profile,string hash)
    {
        var lines=new List<string>{"; B3D Native 3-axis DEV / "+profile.Name,"; INPUT_SHA256="+hash,
            "; Profile validation is geometric, not physical printer certification.","G21","G90","M83","G28",
            "M140 S"+F(profile.BedTemperature),"M104 S"+F(profile.NozzleTemperature),
            "M190 S"+F(profile.BedTemperature),"M109 S"+F(profile.NozzleTemperature),"M107","G92 E0"};
        if(profile.BambuBody)lines=new List<string>{";B3D_BODY_START",";B3D_INITIAL="+F((profile.InitialPosition??new()).X)+","+F((profile.InitialPosition??new()).Y)+","+F((profile.InitialPosition??new()).Z),"; INPUT_SHA256="+hash,"G21","G90","M83","G92 E0"};
        var numbered=new List<B3DPrintMove>();int lastLayer=int.MinValue;int finalLayer=moves.Select(v=>v.LayerIndex).DefaultIfEmpty(0).Max();
        var layerSamples=moves.Where(v=>v.Kind==B3DMotionKind.Extrude).GroupBy(v=>v.LayerIndex).ToDictionary(g=>g.Key,g=>g.First());
        foreach(var m in moves)
        {
            if(lastLayer!=m.LayerIndex){
                if(profile.BambuBody&&m.LayerIndex>=0&&m.LayerIndex<finalLayer)
                {
                    if(lastLayer!=int.MinValue)lines.Add("; CHANGE_LAYER");
                    var sample=layerSamples[m.LayerIndex];
                    lines.Add("; Z_HEIGHT: "+F(sample.To.Z));
                    lines.Add("; LAYER_HEIGHT: "+F(sample.To.Z-sample.BottomZ));
                    lines.Add("M73 L"+(m.LayerIndex+1));lines.Add("M991 S0 P"+m.LayerIndex);
                    if(m.LayerIndex==1){if(profile.BambuNormalNozzle.HasValue)lines.Add("M104 S"+F(profile.BambuNormalNozzle.Value));if(profile.BambuNormalBed.HasValue)lines.Add("M140 S"+F(profile.BambuNormalBed.Value));}
                    if(m.LayerIndex>0&&!string.IsNullOrEmpty(profile.BambuLayerHook))lines.AddRange(profile.BambuLayerHook.TrimEnd().Split('\n'));
                }
                lines.Add(";LAYER:"+m.LayerIndex);if(m.LayerIndex==1)lines.Add("M106 S"+(profile.FanPercent*255/100));lastLayer=m.LayerIndex;}
            lines.Add(";TYPE:"+m.Kind+";ROLE:"+m.Role);
            var command="G1";
            if(m.Kind is B3DMotionKind.Travel or B3DMotionKind.Extrude)
                command+=" X"+F(m.To.X)+" Y"+F(m.To.Y)+" Z"+F(m.To.Z);
            if(m.Kind!=B3DMotionKind.Travel)command+=" E"+F(m.FilamentDelta,"0.########");
            command+=" F"+F(m.Speed*60,"0.##");lines.Add(command);
            numbered.Add(m with {GcodeLine=lines.Count});
        }
        if(profile.BambuBody)lines.AddRange(new[]{"M400",";B3D_BODY_END"});
        else lines.AddRange(new[]{"M400","M107","M104 S0","M140 S0","M84",";END_B3D"});
        return (string.Join("\n",lines)+"\n",numbered);
    }
    public static IReadOnlyList<B3DPrintMove> Decode(string code,B3DPosition? initialPosition=null)
    {
        var output=new List<B3DPrintMove>();var p=initialPosition??new B3DPosition(0,0,0);int layer=-1,lineNo=0;
        var kind=B3DMotionKind.Travel;var role=B3DPathRole.SparseInfill;
        bool mm=false,xyz=false,relativeE=false;
        using var reader=new StringReader(code);
        while(reader.ReadLine() is { } raw)
        {
            lineNo++;var line=raw.Trim();
            if(line.StartsWith(";LAYER:")){layer=int.Parse(line[7..],Inv);continue;}
            if(line.StartsWith(";TYPE:"))
            {var bits=line.Split(';');kind=Enum.Parse<B3DMotionKind>(bits[1][5..]);role=Enum.Parse<B3DPathRole>(bits[2][5..]);continue;}
            line=line.Split(';')[0].Trim();if(line.Length==0)continue;
            var words=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);var command=words[0];
            if(line=="G21"){mm=true;continue;}if(line=="G90"){xyz=true;relativeE=false;continue;}
            if(line=="M83"){relativeE=true;continue;}
            if(line=="G28"){p=new(0,0,0);continue;}
            if(line is "G92 E0" or "M400" or "M107" or "M84")continue;
            if(command is "M140" or "M104" or "M190" or "M109" or "M106")
            {
                var limit=command switch {"M140" or "M190"=>150, "M106"=>255, _=>350};
                if(words.Length!=2||!words[1].StartsWith('S')||
                    !double.TryParse(words[1].AsSpan(1),NumberStyles.AllowDecimalPoint,Inv,out var setpoint)||
                    !double.IsFinite(setpoint)||setpoint<0||setpoint>limit)
                    throw new InvalidDataException("Invalid temperature or fan setting: "+line);
                continue;
            }
            if(initialPosition!=null && command is ("M73" or "M991" or "M622.1" or "M1002" or "M622" or "M623" or "M971" or "M1004"))continue;
            if(command!="G1")throw new InvalidDataException("Unsupported G-code: "+command);
            if(!mm||!xyz||!relativeE)throw new InvalidDataException("G-code units/position modes are not initialized.");
            var values=new Dictionary<char,double>();
            foreach(var word in words.Skip(1))
            {if(word.Length<2||!"XYZEF".Contains(word[0])||!double.TryParse(word[1..],NumberStyles.Float,Inv,out var n)||!double.IsFinite(n)||!values.TryAdd(word[0],n))throw new InvalidDataException("Invalid G-code word: "+word);}
            double V(char c,double fallback)=>values.TryGetValue(c,out var n)?n:fallback;
            var target=new B3DPosition(V('X',p.X),V('Y',p.Y),V('Z',p.Z));double e=V('E',0),speed=V('F',0)/60;
            if(speed<=0)throw new InvalidDataException("Invalid feedrate.");
            double spatial=B3DPrintJobBuilder.Distance(p,target);
            kind=e<0?B3DMotionKind.Retract:e>0?(spatial>1e-8?B3DMotionKind.Extrude:B3DMotionKind.Unretract):B3DMotionKind.Travel;
            if(e<0&&spatial>1e-8)throw new InvalidDataException("Combined motion and retraction is outside the supported dialect.");
            double distance=kind is B3DMotionKind.Retract or B3DMotionKind.Unretract?Math.Abs(e):spatial;
            output.Add(new(output.Count,layer,kind,p,target,e,speed,role,0,distance/speed,lineNo));p=target;
        }
        return output;
    }
}
