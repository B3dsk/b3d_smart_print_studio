using System.Numerics;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Printing;

static class PrintRegression
{
    public static StlModel Roof()
    {
        float[] xs={0,4,8,12,16},ys={0,4,8};var tris=new List<Triangle>();
        Vector3 P(float x,float y,bool top)=>new(x,y,top?(float)(6-0.35*(1-Math.Cos(Math.PI*x/16))):0);
        void Q(Vector3 a,Vector3 b,Vector3 c,Vector3 d){tris.Add(new(a,b,c));tris.Add(new(a,c,d));}
        for(int x=0;x<4;x++)for(int y=0;y<2;y++)
        {Q(P(xs[x],ys[y],true),P(xs[x+1],ys[y],true),P(xs[x+1],ys[y+1],true),P(xs[x],ys[y+1],true));
         Q(P(xs[x],ys[y+1],false),P(xs[x+1],ys[y+1],false),P(xs[x+1],ys[y],false),P(xs[x],ys[y],false));}
        for(int x=0;x<4;x++)
        {Q(P(xs[x],0,false),P(xs[x+1],0,false),P(xs[x+1],0,true),P(xs[x],0,true));
         Q(P(xs[x+1],8,false),P(xs[x],8,false),P(xs[x],8,true),P(xs[x+1],8,true));}
        for(int y=0;y<2;y++)
        {Q(P(0,ys[y+1],false),P(0,ys[y],false),P(0,ys[y],true),P(0,ys[y+1],true));
         Q(P(16,ys[y],false),P(16,ys[y+1],false),P(16,ys[y+1],true),P(16,ys[y],true));}
        return new StlModel{Name="Conformal_Roof.stl",Triangles=tris};
    }
    public static void Run(Action<bool,string> check,StlModel cube)
    {
        var settings=new B3DNonplanarSettings(LayerHeightMm:0.2,GridSize:9,MaximumOffsetMm:1,
            TransitionHeightMm:4,NozzleDimensionsVerified:true,ConformalTop:true,SolidInfill:true);
        var profile=new B3DPrintProfile(Name:"Synthetic generic Marlin fixture",ParametersConfirmed:true);
        var flat=B3DNonplanarPlanner.Plan(cube.Transform(new Vector3(90,90,0),Vector3.Zero,2),
            settings with {MaximumOffsetMm=0,ConformalTop=false,InfillPercent=20});
        var centered=profile with {OffsetX=0,OffsetY=0};
        var planar=B3DPrintJobBuilder.Build(flat,centered);
        var reduced = B3DPrintJobBuilder.Build(B3DNonplanarPlanner.Plan(cube.Transform(new Vector3(90,90,0),Vector3.Zero,2),
            flat.Settings! with { ExtrusionMultiplier=.95, MaxFlowMm3PerSecond=1 }), centered);
        static double Extrusion(B3DPrintJob job) => job.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).Sum(m=>m.FilamentDelta);
        check(Math.Abs(Extrusion(reduced)/Extrusion(planar)-.95)<.00001,"Flow ratio changes actual G-code extrusion");
        check(reduced.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).All(m=>m.FilamentDelta*Math.PI*1.75*1.75/4/m.DurationSeconds<1.001),
            "Flow cap applied after extrusion multiplier");
        var deposited=planar.Moves.Where(m=>m.LayerIndex>=0&&m.Kind==B3DMotionKind.Extrude).ToArray();
        check(planar.ExportAllowed && deposited.Select(m=>m.LayerIndex).Distinct().Count()==100 &&
            deposited[0].To.Z==0.2 && deposited[^1].To.Z==20,
            "Planar: 20 mm cube has all 100 printable layers from the bed to Z20");
        check(deposited.All(m=>m.To.X>=90&&m.To.X<=110&&m.To.Y>=90&&m.To.Y<=110) &&
            Math.Abs(deposited.Sum(m=>m.FilamentDelta)-flat.Paths.Sum(p=>p.FilamentMm))<0.01,
            "Planar: centered model remains in place and extruded filament matches preview");
        check(deposited.All(m=>m.Role!=B3DPathRole.SparseInfill),
            "Planar: 100 percent infill uses solid raster throughout");
        var purgeOverlap=B3DPrintJobBuilder.Build(flat,profile with {OffsetX=-89,OffsetY=-80});
        check(!purgeOverlap.ExportAllowed&&purgeOverlap.Issues.Any(i=>i.Code=="PURGE_OVERLAP"),
            "Planar: avoid extruding the model over the priming line");
        var edgeJob=B3DPrintJobBuilder.Build(flat,profile with {OffsetX=90.1});
        check(!edgeJob.ExportAllowed&&edgeJob.Issues.Any(i=>i.Code=="WORKSPACE"),
            "Planar: even a partially off-bed bead is rejected");
        var missingTop=B3DPrintJobBuilder.Build(flat with {Paths=flat.Paths.Where(p=>p.LayerIndex<99).ToArray()},centered);
        check(!missingTop.ExportAllowed&&missingTop.Issues.Any(i=>i.Code=="MISSING_LAYER"),
            "Planar: lost top layer blocks export");
        var roof=Roof();check(B3DMeshAnalysis.Analyze(roof).IsWatertight,"Print: closed conformal roof fixture");
        var result=B3DNonplanarPlanner.Plan(roof,settings);
        check(result.Field.MaximumOffsetMm>0.1,"Print: conformal field is nonzero on bed-supported roof");
        var job=B3DPrintJobBuilder.Build(result,profile);
        Console.WriteLine("PRINT JOB ISSUES: "+string.Join("; ",job.Issues.Select(i=>i.Code+"@"+i.MoveIndex+":"+i.Message)));
        Console.WriteLine($"PRINT GEOMETRY: layers {result.LayerCount}, thickness {result.MinimumLayerMm}/{result.MaximumLayerMm}");
        foreach(var issue in job.Issues.Where(i=>i.MoveIndex>=0))Console.WriteLine("MOVE WITNESS: "+job.Moves[issue.MoveIndex]);
        check(job.ExportAllowed,"Print: supported curved roof passes configured-profile export validation");
        check(job.Moves.Any(m=>m.Kind==B3DMotionKind.Extrude&&Math.Abs(m.To.Z-m.From.Z)>0.0001),"Print: extrusion moves are genuinely XYZ");
        check(job.Moves.Any(m=>m.Kind==B3DMotionKind.Retract)&&job.Moves.Any(m=>m.Kind==B3DMotionKind.Unretract),"Print: retract and unretract included");
        check(job.Moves.Any(m=>m.Kind==B3DMotionKind.Travel&&m.To.Z>result.Paths.SelectMany(p=>p.Points).Max(p=>p.Z)),"Print: clearance moves above printed geometry");
        check(job.Gcode.Contains("M109 S220")&&job.Gcode.Contains("M190 S60")&&job.Gcode.Contains("M83"),"Print: initialization and heating included");
        check(job.Gcode.Contains("M104 S0")&&job.Gcode.Contains("M140 S0")&&job.Gcode.Contains("M400"),"Print: completion and heater shutdown included");
        var replay=B3DGcodeCodec.Decode(job.Gcode);
        check(replay.Count==job.Moves.Count,"Print: emitted G-code replays same move count");
        check(replay.Zip(job.Moves).All(p=>p.First.To==p.Second.To&&p.First.Kind==p.Second.Kind&&Math.Abs(p.First.Speed-p.Second.Speed)<1e-9&&Math.Abs(p.First.FilamentDelta-p.Second.FilamentDelta)<1e-9),"Print: preview positions and E equal exported G-code");
        check(job.Moves.All(m=>m.GcodeLine>0),"Print: preview move maps to exact G-code line");
        var temporary=Path.Combine(Path.GetTempPath(),"b3d_print_"+Guid.NewGuid().ToString("N")+".gcode");
        try
        {
            job.Export(temporary);check(File.ReadAllText(temporary)==job.Gcode,"Print: actual file export matches replayed bytes");
            try{job.Export(temporary);throw new Exception("Overwrite accepted");}catch(IOException){check(true,"Print: existing file is not overwritten");}
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
        var blocked=B3DPrintJobBuilder.Build(result,profile with {ParametersConfirmed=false});
        check(!blocked.ExportAllowed&&blocked.Issues.Any(i=>i.Code=="UNCONFIRMED_MACHINE"),"Print: unknown machine profile blocks executable export");
        var denied=Path.Combine(Path.GetTempPath(),"b3d_denied_"+Guid.NewGuid().ToString("N")+".gcode");
        try{blocked.Export(denied);throw new Exception("Rejected job exported");}
        catch(InvalidOperationException){check(!File.Exists(denied),"Print: rejected export creates no misleading file");}
        var synthetic=new[]{
            new B3DPrintMove(0,0,B3DMotionKind.Travel,new(0,0,0),new(20,30,1),0,5,B3DPathRole.OuterWall,0,1),
            new B3DPrintMove(1,0,B3DMotionKind.Extrude,new(20,30,1),new(40,30,1),0.5,5,B3DPathRole.OuterWall,0,4),
            new B3DPrintMove(2,0,B3DMotionKind.Travel,new(40,30,1),new(40,20,0.8),0,5,B3DPathRole.OuterWall,0,2),
            new B3DPrintMove(3,0,B3DMotionKind.Travel,new(40,20,0.8),new(20,40,0.8),0,5,B3DPathRole.OuterWall,0,4)};
        var collision=B3DPrintValidation.Validate(synthetic,result,profile);
        check(collision.Any(i=>i.Code=="HOTEND_COLLISION"&&i.MoveIndex==3),
            "Print: swept collision at middle of travel detected although endpoints are clear");
        var outside=B3DPrintJobBuilder.Build(result,profile with {OffsetX=195});
        check(!outside.ExportAllowed&&outside.Issues.Any(i=>i.Code=="WORKSPACE"),"Print: build volume overflow rejected");
        var tooTall=B3DPrintJobBuilder.Build(result,profile with {MaxZ=10,TravelClearance=15});
        check(tooTall.Issues.Any(i=>i.Code=="WORKSPACE"),"Print: Z-hop clearance respects maximum Z");
        try{B3DGcodeCodec.Decode(job.Gcode.Replace("M83","M82"));throw new Exception("Absolute E silently accepted");}
        catch(InvalidDataException){check(true,"Print: incompatible extrusion mode rejected");}
        try{B3DGcodeCodec.Decode(job.Gcode+"G2 X1 Y2\n");throw new Exception("Arc silently accepted");}
        catch(InvalidDataException){check(true,"Print: unsupported motion commands rejected");}
        foreach(var command in new[]{"G92 X25","G28 Z","M104 S351","M109 SNaN","M140 S151","M106 S256","M190 S60 X1"})
        {
            try{B3DGcodeCodec.Decode("G21\nG90\nM83\n"+command+"\n");throw new Exception("Invalid command accepted: "+command);}
            catch(InvalidDataException){check(true,"Print: rejects invalid or unsupported command "+command);}
        }
        var unsupported=B3DNonplanarPlanner.Plan(NonplanarRegression.Overhang(),settings with {ConformalTop=false});
        var bad=B3DPrintJobBuilder.Build(unsupported,profile with {MinimumOverlap=0.8});
        check(!bad.ExportAllowed&&bad.Issues.Any(i=>i.Code=="UNSUPPORTED_DEPOSITION"||i.Code=="HOTEND_COLLISION"),"Print: unsupported path cannot be exported as validated");
        var unmeasured=B3DPrintJobBuilder.Build(result with {Issues=result.Issues.Concat(new[]{new B3DNonplanarIssue("UNVERIFIED_NOZZLE","fixture",true)}).ToArray()},profile);
        check(!unmeasured.ExportAllowed,"Print: nozzle dimensions remain an export requirement");
        check(job.Seconds>0&&job.Moves.All(m=>double.IsFinite(m.DurationSeconds)),"Print: timeline durations finite");
    }
}
