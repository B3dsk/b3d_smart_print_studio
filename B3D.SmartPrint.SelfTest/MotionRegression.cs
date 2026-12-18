using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.NativeSlicer;

static class MotionRegression
{
    static B3DLayerPath Line(int layer,double from,double to)=>new(B3DPathRole.SparseInfill,
        layer,0.1+layer*0.2,new[]{new PathPoint(from,1),new PathPoint(to,1)},Math.Abs(to-from));
    public static void Run(Action<bool,string> check)
    {
        var slices=new SliceStack(0.2,new[]{new SliceLayer(0.1,Array.Empty<SliceSegment>(),
            Array.Empty<IReadOnlyList<SlicePoint>>(),0,0.2,0.2)},Array.Empty<string>());
        var paths=new B3DLayerPreview(new[]{Line(0,1,11),Line(0,21,31)},Array.Empty<string>(),1,false);
        var settings=new B3DMotionSettings(LineWidthMm:0.4,MaxVolumetricFlowMm3PerSecond:0.5);
        var plan=B3DMotionPlanner.Plan(slices,paths,settings);
        double area=0.2*(0.4-0.2)+Math.PI*0.2*0.2/4;
        double expectedVolume=20*area;
        double expectedE=expectedVolume/(Math.PI*1.75*1.75/4);
        check(Math.Abs(plan.DepositedVolumeMm3-expectedVolume)<1e-9,"Motion: bead volume matches length and area");
        check(Math.Abs(plan.DepositedFilamentMm-expectedE)<1e-9,"Motion: filament volume conversion");
        check(plan.Moves.Count(m=>m.Kind==B3DMotionKind.Retract)==1 && plan.Moves.Count(m=>m.Kind==B3DMotionKind.Unretract)==1,
            "Motion: paired retraction across long travel");
        check(Math.Abs(plan.Moves.Sum(m=>m.FilamentDeltaMm)-expectedE)<1e-9,"Motion: retractions do not increase material estimate");
        check(plan.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).All(m=>m.SpeedMmPerSecond*area<=0.500000001),
            "Motion: extrusion speed respects volumetric flow cap");
        check(plan.Moves.Where(m=>m.Kind==B3DMotionKind.Travel).All(m=>m.FilamentDeltaMm==0),"Motion: travel deposits no filament");
        check(plan.Moves.Zip(plan.Moves.Skip(1)).All(pair=>pair.First.To==pair.Second.From),"Motion: moves form continuous sequence");
        check(plan.Moves.All(m=>double.IsFinite(m.DurationSeconds) && m.DurationSeconds>0),"Motion: finite positive durations");
        check(Math.Abs(plan.ConstantSpeedSeconds-plan.Moves.Sum(m=>m.DurationSeconds))<1e-9,"Motion: durations sum correctly");
        var noRetract=B3DMotionPlanner.Plan(slices,paths,settings with {RetractionMm=0});
        check(noRetract.Moves.All(m=>m.Kind!=B3DMotionKind.Retract && m.Kind!=B3DMotionKind.Unretract),
            "Motion: zero retraction disables retract moves");
        check(noRetract.ConstantSpeedSeconds<plan.ConstantSpeedSeconds && noRetract.DepositedVolumeMm3==plan.DepositedVolumeMm3,
            "Motion: retraction affects time, not deposited volume");
        var largeFilament=B3DMotionPlanner.Plan(slices,paths,settings with {FilamentDiameterMm=3.5});
        check(Math.Abs(largeFilament.DepositedFilamentMm*4-plan.DepositedFilamentMm)<1e-9,"Motion: filament diameter squared scaling");
        var flow=B3DMotionPlanner.Plan(slices,paths,settings with {ExtrusionMultiplier=1.2});
        check(Math.Abs(flow.DepositedFilamentMm-plan.DepositedFilamentMm*1.2)<1e-9,"Motion: extrusion multiplier adjusts material");
        check(flow.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).All(m=>m.SpeedMmPerSecond*area*1.2<=0.500000001),
            "Motion: flow multiplier included in flow speed limit");
        check(!plan.ManufacturingReady,"Motion: manufacturing export unavailable");
        try {B3DMotionPlanner.Plan(slices,paths,settings with {PrintSpeedMmPerSecond=double.NaN});throw new Exception("NaN speed accepted");}
        catch(ArgumentOutOfRangeException) {check(true,"Motion: rejects invalid speed");}
        using var cts=new CancellationTokenSource();cts.Cancel();
        try {B3DMotionPlanner.Plan(slices,paths,settings,cts.Token);throw new Exception("Cancel ignored");}
        catch(OperationCanceledException) {check(true,"Motion: cancellation supported");}
        var twoSlices=slices with {Layers=new[]{slices.Layers[0],slices.Layers[0] with {Z=0.205,ThicknessMm=0.01,PrintZ=0.21}}};
        var twoPaths=new B3DLayerPreview(new[]{Line(0,1,11),Line(1,1,11)},Array.Empty<string>(),2,false);
        var partial=B3DMotionPlanner.Plan(twoSlices,twoPaths,settings);
        check(Math.Abs(partial.Moves.Max(m=>m.To.Z)-0.21)<1e-9,"Motion: actual final layer Z used");
        var firstE=partial.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude && m.LayerIndex==0).Sum(m=>m.FilamentDeltaMm);
        var lastE=partial.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude && m.LayerIndex==1).Sum(m=>m.FilamentDeltaMm);
        check(lastE<firstE/10,"Motion: thin final layer reduces deposited material");
        try
        {
            B3DMotionPlanner.Plan(twoSlices with {Layers=new[]{twoSlices.Layers[0],twoSlices.Layers[1] with {PrintZ=0.1}}},twoPaths,settings);
            throw new Exception("Decreasing Z accepted");
        }
        catch(InvalidDataException) {check(true,"Motion: decreasing Z blocked");}
    }
}
