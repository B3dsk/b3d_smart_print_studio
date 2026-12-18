using System.Numerics;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Nonplanar;

static class NonplanarRegression
{
    public static StlModel Overhang()
    {
        float[] xs={0,4,8,12,16},ys={0,4,8};var tris=new List<Triangle>();
        Vector3 P(float x,float y,bool top)=>new(x,y,Math.Max(0,(x-4)*0.7f)+(top?4:0));
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {tris.Add(new(a,b,c));tris.Add(new(a,c,d));}
        for(int x=0;x<xs.Length-1;x++)for(int y=0;y<ys.Length-1;y++)
        {
            Quad(P(xs[x],ys[y],true),P(xs[x+1],ys[y],true),P(xs[x+1],ys[y+1],true),P(xs[x],ys[y+1],true));
            Quad(P(xs[x],ys[y+1],false),P(xs[x+1],ys[y+1],false),P(xs[x+1],ys[y],false),P(xs[x],ys[y],false));
        }
        for(int x=0;x<xs.Length-1;x++)
        {
            Quad(P(xs[x],0,false),P(xs[x+1],0,false),P(xs[x+1],0,true),P(xs[x],0,true));
            Quad(P(xs[x+1],8,false),P(xs[x],8,false),P(xs[x],8,true),P(xs[x+1],8,true));
        }
        for(int y=0;y<ys.Length-1;y++)
        {
            Quad(P(0,ys[y+1],false),P(0,ys[y],false),P(0,ys[y],true),P(0,ys[y+1],true));
            Quad(P(16,ys[y],false),P(16,ys[y+1],false),P(16,ys[y+1],true),P(16,ys[y],true));
        }
        return new StlModel{Name="Nonplanar_Overhang.stl",Triangles=tris};
    }
    public static void Run(Action<bool,string> check,StlModel cube)
    {
        var field=new B3DDeformationField(0,0,10,10,8,new double[,]{{0,0},{1,1}});
        check(Math.Abs(field.Offset(5,5)-0.5)<1e-10,"Nonplanar: bilinear interpolation");
        check(field.PhysicalZ(5,5,0)==0,"Nonplanar: bed fixed at Z zero");
        check(Math.Abs(field.GradientBound-0.1)<1e-9,"Nonplanar: exact linear-field gradient bound");
        for(int i=0;i<30;i++)
        {
            double t=i*0.53,x=i%11,z=field.PhysicalZ(x,3,t);
            check(Math.Abs(field.FlattenZ(x,3,z)-t)<1e-8,"Nonplanar: physical/flat inverse "+i);
        }
        check(Enumerable.Range(0,100).Select(i=>field.PhysicalZ(9,5,i*0.1)).Zip(
            Enumerable.Range(1,100).Select(i=>field.PhysicalZ(9,5,i*0.1))).All(p=>p.Second>p.First),
            "Nonplanar: monotonic layers cannot fold");
        try{new B3DDeformationField(0,0,1,1,1,new double[,]{{1,1},{1,1}});throw new Exception("Fold accepted");}
        catch(ArgumentException){check(true,"Nonplanar: inverted-layer field rejected");}
        try{new B3DDeformationField(0,0,1,1,8,new double[,]{{0,double.NaN},{0,0}});throw new Exception("NaN accepted");}
        catch(ArgumentException){check(true,"Nonplanar: NaN field rejected");}
        var zero=new B3DDeformationField(0,0,10,10,8,new double[2,2]);
        var zeroWarp=zero.FlattenMesh(cube);
        check(zeroWarp.Triangles.SequenceEqual(cube.Triangles),"Nonplanar: zero field preserves mesh exactly");
        var shape=Overhang();var topology=B3DMeshAnalysis.Analyze(shape);
        check(topology.IsWatertight&&topology.InconsistentWindingEdges==0,"Nonplanar fixture: closed oriented overhang");
        var settings=new B3DNonplanarSettings(LayerHeightMm:0.2,GridSize:9,TransitionHeightMm:4,MaximumOffsetMm:1.5);
        var automatic=B3DNonplanarPlanner.BuildField(shape,settings);
        check(automatic.MaximumOffsetMm>0,"Nonplanar: automatic field detects elevated underside");
        check(automatic.GradientBound<=Math.Tan(settings.MaximumSlopeDegrees*Math.PI/180)+1e-8,
            "Nonplanar: automatic field respects global slope bound");
        check(automatic.Offset(0,4)==0,"Nonplanar: field respects bed anchor");
        var warped=automatic.FlattenMesh(shape);
        check(B3DMeshAnalysis.Analyze(warped).IsWatertight,"Nonplanar: conforming subdivision preserves closed topology");
        check(warped.Count>shape.Count,"Nonplanar: nonlinear warp refines triangles");
        var result=B3DNonplanarPlanner.Plan(shape,settings);
        check(result.Paths.Count>0,"Nonplanar: full mesh-to-curved-path pipeline");
        check(result.Paths.GroupBy(p=>p.LayerIndex).Any(g=>g.SelectMany(p=>p.Points).Max(p=>p.Z)-
            g.SelectMany(p=>p.Points).Min(p=>p.Z)>0.05),"Nonplanar: layer paths vary Z within a layer");
        bool HasCurvature(IEnumerable<B3D.SmartPrint.Modules.NativeSlicer.B3DPosition> source)
        {
            var points=source.ToArray();if(points.Length<3)return false;
            var p0=points[0];
            foreach(var p1 in points.Skip(1))
            foreach(var p2 in points.Skip(2))
            {
                double dx1=p1.X-p0.X,dy1=p1.Y-p0.Y,dx2=p2.X-p0.X,dy2=p2.Y-p0.Y;
                double det=dx1*dy2-dx2*dy1;
                if(Math.Abs(det)<0.01)continue;
                double a=((p1.Z-p0.Z)*dy2-(p2.Z-p0.Z)*dy1)/det;
                double b=(dx1*(p2.Z-p0.Z)-dx2*(p1.Z-p0.Z))/det;
                return points.Any(p=>Math.Abs(p.Z-(p0.Z+a*(p.X-p0.X)+b*(p.Y-p0.Y)))>0.001);
            }
            return false;
        }
        check(result.Paths.GroupBy(p=>p.LayerIndex).Any(g=>HasCurvature(g.SelectMany(p=>p.Points))),
            "Nonplanar: layers are genuinely non-coplanar, not merely tilted planes");
        check(result.Paths.All(p=>double.IsFinite(p.LengthMm)&&p.LengthMm>0&&double.IsFinite(p.FilamentMm)&&p.FilamentMm>=0),
            "Nonplanar: finite 3D length and extrusion estimates");
        check(result.Paths.All(p=>p.MinimumSpeedMmPerSecond>0&&p.MinimumSpeedMmPerSecond<=settings.PrintSpeedMmPerSecond),
            "Nonplanar: segment speed limits propagated");
        check(result.PlanarRisk.UnsupportedAreaSumMm2>0,"Nonplanar: baseline detects unsupported underside");
        check(result.DeformedRisk.UnsupportedAreaSumMm2>=0,"Nonplanar: deformed support proxy calculated");
        check(result.Issues.Any(i=>i.Code=="UNVERIFIED_NOZZLE"&&i.Blocking),"Nonplanar: unmeasured nozzle prevents production claim");
        check(result.Issues.Any(i=>i.Code=="TRAVELS_NOT_VALIDATED"&&i.Blocking),"Nonplanar: unvalidated travel is explicitly blocked");
        check(!result.ManufacturingReady&&!result.SupportEliminationVerified,"Nonplanar: no unsupported support-free/export claim");
        var thinBlocked=B3DNonplanarPlanner.Plan(shape,settings with {MinimumNormalLayerMm=0.1999});
        check(thinBlocked.Issues.Any(i=>i.Code=="LAYER_THICKNESS"&&i.Blocking),
            "Nonplanar: normal layer thickness outside configured limits blocks production");
        check(result.InputMeshSha256==B3DNonplanarReport.Fingerprint(shape)&&result.InputMeshSha256.Length==64,
            "Nonplanar: report fingerprints actual input mesh");
        using(var json=System.Text.Json.JsonDocument.Parse(B3DNonplanarReport.ToJson(result)))
        {
            check(json.RootElement.GetProperty("Schema").GetString()=="b3d.nonplanar.report.v1",
                "Nonplanar: versioned reproducible report schema");
            check(!json.RootElement.GetProperty("ManufacturingReady").GetBoolean() &&
                !json.RootElement.GetProperty("SupportEliminationVerified").GetBoolean(),
                "Nonplanar: exported report preserves production limitations");
        }
        var flatResult=B3DNonplanarPlanner.Plan(cube,settings with {MaximumOffsetMm=0});
        check(flatResult.Issues.Any(i=>i.Code=="NO_DEFORMATION"),"Nonplanar: flat result is labelled honestly");
        var incomplete=new StlModel{Name="open",Triangles=shape.Triangles.Take(shape.Count-1).ToList()};
        try{B3DNonplanarPlanner.Plan(incomplete,settings);throw new Exception("Open mesh accepted");}
        catch(InvalidDataException){check(true,"Nonplanar: open mesh rejected");}
        using var cts=new CancellationTokenSource();cts.Cancel();
        try{B3DNonplanarPlanner.Plan(shape,settings,cts.Token);throw new Exception("Cancel ignored");}
        catch(OperationCanceledException){check(true,"Nonplanar: cancellation supported");}
        try{automatic.FlattenMesh(shape,triangleLimit:4);throw new Exception("Budget ignored");}
        catch(InvalidDataException){check(true,"Nonplanar: refinement budget enforced");}
        var blocked=B3DNonplanarPlanner.Plan(shape,settings with {NozzleBodyStartHeightMm=0});
        check(blocked.Issues.Any(i=>i.Code=="NOZZLE_ENVELOPE"),"Nonplanar: insufficient nozzle-envelope clearance flagged");
        Console.WriteLine($"NONPLANAR METRIC: planar={result.PlanarRisk.UnsupportedAreaSumMm2:0.###} mm2, deformed={result.DeformedRisk.UnsupportedAreaSumMm2:0.###} mm2; proxy only, no support-volume claim.");
    }
}
