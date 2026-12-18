using B3D.SmartPrint.Core;
using System.Numerics;
using B3D.SmartPrint.Modules.NativeSlicer;

static class PolygonRegression
{
    static SlicePoint[] Ring(params double[] xy) => Enumerable.Range(0,xy.Length/2)
        .Select(i=>new SlicePoint(xy[2*i],xy[2*i+1])).ToArray();
    static SlicePoint[] Box(double x,double y,double size) => Ring(x,y,x+size,y,x+size,y+size,x,y+size,x,y);
    static SliceStack Stack(params SlicePoint[][] rings) => new(0.2,
        new[]{new SliceLayer(0.1,Array.Empty<SliceSegment>(),rings,0)},Array.Empty<string>());
    static readonly B3DLayerPathSettings Settings=new(0.4,2,0,0,1.3,0.4,0,false);
    static bool Fill(B3DLayerPath p)=>p.Role==B3DPathRole.SparseInfill || p.Role==B3DPathRole.SolidInfill;
    static IEnumerable<PathPoint> Samples(B3DLayerPath path)
    {
        for(int edge=1;edge<path.Points.Count;edge++)
        for(int i=0;i<=20;i++)
        {
            var a=path.Points[edge-1];var b=path.Points[edge];var t=i/20.0;
            yield return new(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
        }
    }
    public static void Run(Action<bool,string> check)
    {
        var lshape=Ring(0,0,12,0,12,4,4,4,4,12,0,12,0,0);
        var concave=B3DLayerPathPlanner.Plan(Stack(lshape),Settings);
        check(concave.Paths.Any(Fill),"Polygon: L shape has infill");
        check(concave.Paths.SelectMany(Samples).All(p=>p.X<=4.00001 || p.Y<=4.00001),
            "Polygon: no segment crosses L shape recess");
        check(concave.Paths.Any(p=>p.Role==B3DPathRole.InnerWall),"Polygon: concave inner offsets");

        var outer=Box(0,0,20);var hole=Box(6,6,8);
        var donut=B3DLayerPathPlanner.Plan(Stack(outer,hole),Settings);
        check(donut.Paths.Count(p=>p.Role==B3DPathRole.OuterWall)==2,"Polygon: donut has external and hole wall");
        check(donut.Paths.Where(Fill).SelectMany(Samples).All(p=>p.X<=5.00001 || p.X>=14.99999 || p.Y<=5.00001 || p.Y>=14.99999),
            "Polygon: hole expanded for infill clearance");
        check(donut.Paths.Where(Fill).Any(p=>p.Points[0].Y>6 && p.Points[0].Y<14),
            "Polygon: infill beside hole is retained");
        var reversed=B3DLayerPathPlanner.Plan(Stack(outer.Reverse().ToArray(),hole.Reverse().ToArray()),Settings);
        check(Math.Abs(donut.Paths.Sum(p=>p.LengthMm)-reversed.Paths.Sum(p=>p.LengthMm))<0.0001,
            "Polygon: ring winding does not change region");
        var shuffled=B3DLayerPathPlanner.Plan(Stack(hole,outer),Settings);
        check(Math.Abs(donut.Paths.Sum(p=>p.LengthMm)-shuffled.Paths.Sum(p=>p.LengthMm))<0.0001,
            "Polygon: ring order does not change region");

        var islands=B3DLayerPathPlanner.Plan(Stack(Box(0,0,10),Box(20,0,10)),Settings);
        check(islands.Paths.Count(p=>p.Role==B3DPathRole.OuterWall)==2,"Polygon: two islands have two outer walls");
        check(islands.Paths.SelectMany(Samples).All(p=>p.X<=10.00001 || p.X>=19.99999),
            "Polygon: paths do not bridge island gap");
        var nested=B3DLayerPathPlanner.Plan(Stack(Box(0,0,30),Box(5,5,20),Box(10,10,10)),Settings);
        check(nested.Paths.Count(p=>p.Role==B3DPathRole.OuterWall)==3,"Polygon: island inside hole has own wall");
        check(nested.Paths.Where(Fill).SelectMany(Samples).Any(p=>p.X>11 && p.X<19 && p.Y>11 && p.Y<19),
            "Polygon: island nested inside hole receives infill");

        // Narrow bridge collapses during erosion, leaving two printable regions.
        var dumbbell=Ring(0,0,8,0,8,3.8,12,3.8,12,0,20,0,20,8,12,8,12,4.2,8,4.2,8,8,0,8,0,0);
        var split=B3DLayerPathPlanner.Plan(Stack(dumbbell),Settings);
        check(split.Paths.Count(p=>p.Role==B3DPathRole.InnerWall)==2,"Polygon: inset can split a concave region");
        check(split.Paths.Where(Fill).SelectMany(Samples).All(p=>p.X<=8.00001 || p.X>=11.99999),
            "Polygon: collapsed bridge is not filled");

        foreach(var angle in new[]{0.0,45.0,90.0,135.0})
        {
            var rotated=B3DLayerPathPlanner.Plan(Stack(outer,hole),Settings with {SparseAngleDegrees=angle});
            check(rotated.Paths.Where(Fill).SelectMany(Samples).All(p=>p.X<=5.00002 || p.X>=14.99998 || p.Y<=5.00002 || p.Y>=14.99998),
                $"Polygon: angled raster avoids hole ({angle})");
        }
        var open=Stack(outer);
        open=open with {Layers=new[]{open.Layers[0] with {OpenChains=1}}};
        check(B3DLayerPathPlanner.Plan(open,Settings).Paths.Count==0,"Polygon: open chains block layer");
        try {B3DLayerPathPlanner.Plan(Stack(Ring(0,0,1,0,1,1,0,1)),Settings);throw new Exception("Unclosed ring accepted");}
        catch(InvalidDataException) {check(true,"Polygon: unclosed input rejected");}
        try {B3DLayerPathPlanner.Plan(Stack(Ring(0,0,10,0,double.NaN,10,0,0)),Settings);throw new Exception("NaN accepted");}
        catch(InvalidDataException) {check(true,"Polygon: nonfinite coordinates rejected");}
        check(!donut.ManufacturingReady,"Polygon: export remains blocked");
        // End-to-end mesh -> horizontal intersections -> normalized offsets -> infill.
        StlModel Prism(SlicePoint[] ring, float height)
        {
            var triangles=new List<Triangle>();
            Vector3 V(SlicePoint p,float z)=>new((float)p.X,(float)p.Y,z);
            for(int i=0;i<ring.Length-1;i++)
            {
                var a=V(ring[i],0);var b=V(ring[i+1],0);var c=V(ring[i+1],height);var d=V(ring[i],height);
                triangles.Add(new(a,b,c));triangles.Add(new(a,c,d));
            }
            // Convex and this L shape are star-shaped with respect to ring[0].
            for(int i=1;i<ring.Length-2;i++)
            {
                triangles.Add(new(V(ring[0],0),V(ring[i+1],0),V(ring[i],0)));
                triangles.Add(new(V(ring[0],height),V(ring[i],height),V(ring[i+1],height)));
            }
            return new StlModel{Name="regression-prism.stl",Triangles=triangles};
        }
        var meshL=Prism(lshape,2);
        var fractional=Prism(Ring(0.1,0,180.8,0,180.8,15,0.1,15,0.1,0),10);
        check(B3DSliceEngine.Slice(fractional,1).Layers.All(layer =>
            layer.ClosedContours.Count==1 && layer.OpenChains==0),
            "Mesh pipeline: fractional coordinates on long shared edges stay closed");
        var vanished=B3DLayerPathPlanner.Plan(Stack(outer,Box(30,0,0.15)),Settings);
        check(vanished.Paths.Count>0 && vanished.Warnings.Any(w=>w.Contains("collapse")),
            "Polygon: an island narrower than the line width cannot silently disappear");
        check(B3DMeshAnalysis.Analyze(meshL).IsWatertight,"Mesh pipeline: L prism is closed");
        var meshSlices=B3DSliceEngine.Slice(meshL,0.2);
        var meshPreview=B3DLayerPathPlanner.Plan(meshSlices,Settings);
        check(meshSlices.Layers.Count==10 && meshPreview.Paths.Count(p=>p.Role==B3DPathRole.OuterWall)==10,
            "Mesh pipeline: L prism sliced and inset on every layer");
        check(meshPreview.Paths.SelectMany(Samples).All(p=>p.X<=4.00001 || p.Y<=4.00001),
            "Mesh pipeline: L recess survives mesh slicing");
        var second=Prism(Box(20,0,10),2);
        var combined=new StlModel{Name="islands.stl",Triangles=Prism(Box(0,0,10),2).Triangles.Concat(second.Triangles).ToList()};
        var combinedSlices=B3DSliceEngine.Slice(combined,0.2);
        check(combinedSlices.Layers.All(l=>l.ClosedContours.Count==2 && l.OpenChains==0),
            "Mesh pipeline: two bodies traced separately");
        check(B3DLayerPathPlanner.Plan(combinedSlices,Settings).Paths.Count(p=>p.Role==B3DPathRole.OuterWall)==20,
            "Mesh pipeline: both bodies receive walls on all layers");
        // Closed square tube: outer shell, hole shell, and annular top/bottom faces.
        var tubeTriangles=new List<Triangle>();
        var tubeOuter=Box(0,0,20);var tubeHole=Box(6,6,8);
        Vector3 TV(SlicePoint p,float z)=>new((float)p.X,(float)p.Y,z);
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {tubeTriangles.Add(new(a,b,c));tubeTriangles.Add(new(a,c,d));}
        for(int i=0;i<4;i++)
        {
            int j=(i+1)%4;
            Quad(TV(tubeOuter[i],0),TV(tubeOuter[j],0),TV(tubeOuter[j],2),TV(tubeOuter[i],2));
            Quad(TV(tubeHole[j],0),TV(tubeHole[i],0),TV(tubeHole[i],2),TV(tubeHole[j],2));
            Quad(TV(tubeOuter[i],2),TV(tubeOuter[j],2),TV(tubeHole[j],2),TV(tubeHole[i],2));
            Quad(TV(tubeOuter[j],0),TV(tubeOuter[i],0),TV(tubeHole[i],0),TV(tubeHole[j],0));
        }
        var tube=new StlModel{Name="tube.stl",Triangles=tubeTriangles};
        check(B3DMeshAnalysis.Analyze(tube).IsWatertight,"Mesh pipeline: tube with hole is closed");
        var tubeSlices=B3DSliceEngine.Slice(tube,0.2);
        check(tubeSlices.Layers.All(l=>l.ClosedContours.Count==2 && l.OpenChains==0),
            "Mesh pipeline: hole survives triangle tracing");
        var tubePreview=B3DLayerPathPlanner.Plan(tubeSlices,Settings);
        check(tubePreview.Paths.Count(p=>p.Role==B3DPathRole.OuterWall)==20,
            "Mesh pipeline: tube gets two boundary walls per layer");
        check(tubePreview.Paths.Where(Fill).SelectMany(Samples).All(p=>p.X<=5.00002 || p.X>=14.99998 || p.Y<=5.00002 || p.Y>=14.99998),
            "Mesh pipeline: tube infill avoids the hole on every layer");
        var partial=B3DSliceEngine.Slice(Prism(Box(0,0,10),0.21f),0.2);
        check(partial.Layers.Count==2 && partial.Layers.All(l=>l.ClosedContours.Count==1),
            "Mesh pipeline: short final layer cuts inside mesh, not on top plane");
        var duplicate=new StlModel{Name="nonmanifold.stl",Triangles=meshL.Triangles.Concat(new[]{meshL.Triangles[0]}).ToList()};
        var badSlices=B3DSliceEngine.Slice(duplicate,0.2);
        check(badSlices.Layers.All(l=>l.OpenChains>0),"Mesh pipeline: branching cross-sections are flagged");
        check(B3DLayerPathPlanner.Plan(badSlices,Settings).Paths.Count==0,
            "Mesh pipeline: ambiguous cross-sections do not produce paths");
        using(var sliceCancel=new CancellationTokenSource())
        {
            try
            {
                B3DSliceEngine.Slice(meshL,0.2,cancellation:sliceCancel.Token,
                    progress:new Capture<int>(_=>sliceCancel.Cancel()));
                throw new Exception("Slice cancellation ignored");
            }
            catch(OperationCanceledException) {check(true,"Mesh pipeline: slicing can be cancelled");}
        }
        // Local shoulder surface is solid even though the layer is not the stack top.
        var shoulderStack=new SliceStack(0.2,new[]{
            new SliceLayer(0.1,Array.Empty<SliceSegment>(),new[]{(IReadOnlyList<SlicePoint>)Box(0,0,20)},0),
            new SliceLayer(0.3,Array.Empty<SliceSegment>(),new[]{(IReadOnlyList<SlicePoint>)Box(5,5,10)},0)},Array.Empty<string>());
        var shoulder=B3DLayerPathPlanner.Plan(shoulderStack,Settings with {TopSolidLayers=1});
        var shoulderSolid=shoulder.Paths.Where(p=>p.LayerIndex==0 && p.Role==B3DPathRole.SolidInfill).ToArray();
        check(shoulderSolid.Length>0,"Surfaces: internal shoulder gets solid skin");
        check(shoulderSolid.SelectMany(Samples).All(p=>p.X<=5.00002 || p.X>=14.99998 || p.Y<=5.00002 || p.Y>=14.99998),
            "Surfaces: covered core excluded from shoulder skin");
        check(shoulder.Paths.Any(p=>p.LayerIndex==0 && p.Role==B3DPathRole.SparseInfill),
            "Surfaces: covered core retains sparse infill");
        var expansion=shoulderStack with {Layers=shoulderStack.Layers.Reverse().ToArray()};
        var underside=B3DLayerPathPlanner.Plan(expansion,Settings with {BottomSolidLayers=1});
        check(underside.Paths.Any(p=>p.LayerIndex==1 && p.Role==B3DPathRole.SolidInfill),
            "Surfaces: new unsupported footprint receives bottom skin");
        check(underside.Paths.Any(p=>p.LayerIndex==1 && p.Role==B3DPathRole.SparseInfill),
            "Surfaces: supported footprint retains sparse infill");
        var updates=new List<B3DPlanningProgress>();
        B3DLayerPathPlanner.Plan(Stack(outer),Settings,progress:new Capture<B3DPlanningProgress>(updates.Add));
        check(updates.Count==2 && updates[0].CompletedLayers==0 && updates[^1].CompletedLayers==1,
            "Polygon: progress reports start and completion");
        using var cancel=new CancellationTokenSource();
        try
        {
            B3DLayerPathPlanner.Plan(Stack(outer),Settings,cancel.Token,
                new Capture<B3DPlanningProgress>(_=>cancel.Cancel()));
            throw new Exception("Cancellation ignored");
        }
        catch(OperationCanceledException) {check(true,"Polygon: cancel from progress is observed");}
    }
    sealed class Capture<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value)=>report(value);
    }
}
