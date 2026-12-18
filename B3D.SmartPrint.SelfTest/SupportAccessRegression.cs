using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Supports;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.Printing;
using B3D.SmartPrint.Modules.NativeSlicer;

static class SupportAccessRegression
{
    static IReadOnlyList<SlicePoint> Rect(double l,double b,double r,double t)=>
        new SlicePoint[]{new(l,b),new(r,b),new(r,t),new(l,t),new(l,b)};
    static SliceStack Fixture(bool vent,bool open=false)
    {
        var layers=new List<SliceLayer>();
        for(int i=0;i<8;i++)
        {
            var rings=new List<IReadOnlyList<SlicePoint>>{Rect(0,0,10,10)};
            if(i>=2&&i<=5)
            {
                if(vent)rings[0]=new SlicePoint[]{new(0,0),new(10,0),new(10,10),new(0,10),new(0,8),new(8,8),new(8,2),new(0,2),new(0,0)};
                else rings.Add(Rect(2,2,8,8));
            }
            layers.Add(new(i+.5,Array.Empty<SliceSegment>(),rings,open&&i==4?1:0,1,i+1));
        }
        return new(1,layers,Array.Empty<string>());
    }
    public static void Run(Action<bool,string> check,StlModel cube)
    {
        var sealedResult=B3DSupportAccess.Analyze(Fixture(false));
        check(sealedResult.Available&&Math.Abs(sealedResult.EnclosedVoidVolumeMm3-144)<1e-8,"SupportAccess: sealed 6x6x4 void");
        check(sealedResult.EnclosedRiskMm2>0&&sealedResult.AccessibleRiskMm2==0,"SupportAccess: roof over closed void classified as trapped risk");
        var vent=B3DSupportAccess.Analyze(Fixture(true));
        check(vent.Available&&vent.EnclosedVoidVolumeMm3==0&&vent.EnclosedRiskMm2==0&&vent.AccessibleRiskMm2>0,"SupportAccess: open side connects air to exterior");
        check(!B3DSupportAccess.Analyze(Fixture(false,true)).Available,"SupportAccess: open contours not silently classified");
        check(!B3DSupportAccess.Analyze(new SliceStack(1,Array.Empty<SliceLayer>(),Array.Empty<string>())).Available,"SupportAccess: empty stack not classified");
        try{B3DSupportAccess.Analyze(Fixture(false),token:new CancellationToken(true));throw new Exception("Cancellation ignored");}
        catch(OperationCanceledException){check(true,"SupportAccess: cancellation");}
        var choices=B3DOrientationAnalysis.Compare(cube,null,includeSupportAccess:true);
        check(choices.Count==6&&choices.All(c=>c.SupportAccess is {Available:true,EnclosedVoidVolumeMm3:0}),"SupportAccess: six rotated model checks");
        var inner=cube.Transform(new System.Numerics.Vector3(2,2,2),System.Numerics.Vector3.Zero,.6f);
        var shell=new StlModel{Name="sealed-cavity.stl",Triangles=cube.Triangles.Concat(inner.Triangles.Select(t=>new Triangle(t.A,t.C,t.B))).ToList()};
        var shellAccess=B3DSupportAccess.Analyze(B3DSliceEngine.Slice(shell,.5));
        check(shellAccess.Available&&Math.Abs(shellAccess.EnclosedVoidVolumeMm3-216)<1e-8&&shellAccess.EnclosedRiskMm2>0,"SupportAccess: actual closed STL with internal cavity");
        var open=new StlModel{Name="open.stl",Triangles=cube.Triangles.Take(cube.Count-1).ToList()};
        check(B3DOrientationAnalysis.Compare(open,null,includeSupportAccess:true).All(c=>c.SupportAccess is {Available:false}),"SupportAccess: non-watertight meshes not classified in orientation tool");
        var config=new B3DNonplanarSettings(LayerHeightMm:.2,MaximumOffsetMm:0,NozzleDimensionsVerified:true,SolidInfill:true);
        var planar=B3DNonplanarPlanner.Plan(cube,config);
        check(planar.WarpedTriangleCount==cube.Count&&planar.Field.MaximumOffsetMm==0,"Native: planar mode preserves input mesh");
        check(planar.LayerCount==50&&planar.Paths.All(p=>p.Points.All(v=>Math.Abs(v.Z-p.Points[0].Z)<1e-10)),"Native: flat extrusion path at each of fifty layers");
        check(planar.SupportAccess is {Available:true,EnclosedVoidVolumeMm3:0,EnclosedRiskMm2:0},"Native: solid cube has no enclosed cavity");
        var patterned=B3DNonplanarPlanner.Plan(cube,config with {SolidInfill=false,WallCount=3,InfillPercent=25});
        check(patterned.Paths.Count(p=>p.Role==B3DPathRole.InnerWall)>planar.Paths.Count(p=>p.Role==B3DPathRole.InnerWall),"Native: adjustable wall count drives real paths");
        check(patterned.Paths.Any(p=>p.Role==B3DPathRole.SparseInfill),"Native: adjustable sparse infill preview");
        var job=B3DPrintJobBuilder.Build(planar,new B3DPrintProfile(ParametersConfirmed:true));
        Console.WriteLine("NATIVE FLAT JOB: "+string.Join("; ",job.Issues.Select(i=>i.Code)));
        check(job.ExportAllowed,"Native: flat cube passes configured geometric export");
        var replay=B3DGcodeCodec.Decode(job.Gcode);
        check(replay.Count==job.Moves.Count&&replay.Zip(job.Moves).All(p=>p.First.To==p.Second.To&&p.First.FilamentDelta==p.Second.FilamentDelta),"Native: exact flat preview/export roundtrip");
        var path=Path.Combine(Path.GetTempPath(),"b3d_native_"+Guid.NewGuid()+".gcode");
        try{job.Export(path);check(File.ReadAllText(path)==job.Gcode,"Native: standalone G-code saved without external slicer");}
        finally{File.Delete(path);}
    }
}
