using B3D.SmartPrint.Core;
using System.IO;

namespace B3D.SmartPrint.Modules.NativeSlicer;

public enum B3DMotionKind { Travel, Extrude, Retract, Unretract }
public readonly record struct B3DPosition(double X,double Y,double Z);
public sealed record B3DMotion(B3DMotionKind Kind,int LayerIndex,B3DPosition From,B3DPosition To,
    double FilamentDeltaMm,double SpeedMmPerSecond,double DurationSeconds);
public sealed record B3DMotionSettings(double LineWidthMm=0.42,double FilamentDiameterMm=1.75,
    double ExtrusionMultiplier=1,double PrintSpeedMmPerSecond=50,double TravelSpeedMmPerSecond=150,
    double MaxVolumetricFlowMm3PerSecond=8,double RetractionMm=0.8,
    double RetractionSpeedMmPerSecond=30,double MinimumRetractTravelMm=2)
{
    public void Validate()
    {
        static void Range(double value,double min,double max,string name)
        {if(!double.IsFinite(value) || value<min || value>max)throw new ArgumentOutOfRangeException(name);}
        Range(LineWidthMm,0.1,2.5,nameof(LineWidthMm));
        Range(FilamentDiameterMm,0.5,4,nameof(FilamentDiameterMm));
        Range(ExtrusionMultiplier,0.1,2,nameof(ExtrusionMultiplier));
        Range(PrintSpeedMmPerSecond,1,1000,nameof(PrintSpeedMmPerSecond));
        Range(TravelSpeedMmPerSecond,1,1000,nameof(TravelSpeedMmPerSecond));
        Range(MaxVolumetricFlowMm3PerSecond,0.1,200,nameof(MaxVolumetricFlowMm3PerSecond));
        Range(RetractionMm,0,20,nameof(RetractionMm));
        Range(RetractionSpeedMmPerSecond,1,150,nameof(RetractionSpeedMmPerSecond));
        Range(MinimumRetractTravelMm,0,1000,nameof(MinimumRetractTravelMm));
    }
}
public sealed record B3DMotionPreview(IReadOnlyList<B3DMotion> Moves,double DepositedVolumeMm3,
    double DepositedFilamentMm,double ConstantSpeedSeconds,IReadOnlyList<string> Warnings,
    bool ManufacturingReady=false);

// Internal simulation only. No homing, collision avoidance, machine dialect or G-code exporter.
public static class B3DMotionPlanner
{
    static double Distance(B3DPosition a,B3DPosition b)=>Math.Sqrt(
        Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)+Math.Pow(a.Z-b.Z,2));
    public static B3DMotionPreview Plan(SliceStack slices,B3DLayerPreview paths,
        B3DMotionSettings settings,CancellationToken cancellation=default,IProgress<int>? progress=null)
    {
        ArgumentNullException.ThrowIfNull(slices);ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(settings);settings.Validate();
        if(paths.LayerCount!=slices.Layers.Count)throw new ArgumentException("Layer counts differ.");
        if(!double.IsFinite(slices.Height) || slices.Height<=0)throw new ArgumentException("Invalid layer height.");
        var moves=new List<B3DMotion>();
        var cursor=new B3DPosition(0,0,0);
        double volume=0,filament=0;
        bool hasExtruded=false;
        int previousLayer=-1;
        void Add(B3DMotionKind kind,int layer,B3DPosition target,double e,double speed)
        {
            cancellation.ThrowIfCancellationRequested();
            if(moves.Count>=1_000_000)throw new InvalidDataException("Motion preview limit exceeded.");
            double distance=kind is B3DMotionKind.Retract or B3DMotionKind.Unretract ? Math.Abs(e) : Distance(cursor,target);
            if(distance<=1e-9)return;
            moves.Add(new(kind,layer,cursor,target,e,speed,distance/speed));cursor=target;
        }
        int completedPaths=0;
        progress?.Report(0);
        foreach(var path in paths.Paths)
        {
            cancellation.ThrowIfCancellationRequested();
            if((completedPaths++ & 63)==0)progress?.Report((completedPaths-1)*100/Math.Max(1,paths.Paths.Count));
            if(path.LayerIndex<previousLayer || path.LayerIndex<0 || path.LayerIndex>=slices.Layers.Count)
                throw new InvalidDataException("Motion paths must follow layer order.");
            previousLayer=path.LayerIndex;
            var layer=slices.Layers[path.LayerIndex];
            if(!double.IsFinite(layer.ThicknessMm) || layer.ThicknessMm<0 || double.IsInfinity(layer.PrintZ))
                throw new InvalidDataException("Invalid layer metadata.");
            double height=layer.ThicknessMm>0?layer.ThicknessMm:slices.Height;
            double z=double.IsFinite(layer.PrintZ)?layer.PrintZ:(path.LayerIndex+1)*slices.Height;
            if(!double.IsFinite(height) || height<=0 || height>settings.LineWidthMm || !double.IsFinite(z) || z<cursor.Z || z>1_000_000)
                throw new InvalidDataException("Invalid motion layer height or decreasing Z.");
            if(path.Points.Count<2)continue;
            foreach(var p in path.Points)
                if(!double.IsFinite(p.X)||!double.IsFinite(p.Y)||Math.Abs(p.X)>1_000_000||Math.Abs(p.Y)>1_000_000)throw new InvalidDataException("Invalid motion coordinates.");
            // Rounded rectangular bead cross-section; estimate only, not calibrated extrusion.
            double beadArea=height*(settings.LineWidthMm-height)+Math.PI*height*height/4;
            double adjustedArea=beadArea*settings.ExtrusionMultiplier;
            double filamentArea=Math.PI*settings.FilamentDiameterMm*settings.FilamentDiameterMm/4;
            double speed=Math.Min(settings.PrintSpeedMmPerSecond,settings.MaxVolumetricFlowMm3PerSecond/adjustedArea);
            var first=new B3DPosition(path.Points[0].X,path.Points[0].Y,z);
            var travel=Math.Sqrt(Math.Pow(first.X-cursor.X,2)+Math.Pow(first.Y-cursor.Y,2));
            bool retract=hasExtruded && settings.RetractionMm>0 && travel>1e-9 && travel>=settings.MinimumRetractTravelMm;
            if(retract)Add(B3DMotionKind.Retract,path.LayerIndex,cursor,-settings.RetractionMm,settings.RetractionSpeedMmPerSecond);
            // Raise vertically before lateral motion; no claim of collision clearance.
            Add(B3DMotionKind.Travel,path.LayerIndex,new(cursor.X,cursor.Y,z),0,settings.TravelSpeedMmPerSecond);
            Add(B3DMotionKind.Travel,path.LayerIndex,first,0,settings.TravelSpeedMmPerSecond);
            if(retract)Add(B3DMotionKind.Unretract,path.LayerIndex,cursor,settings.RetractionMm,settings.RetractionSpeedMmPerSecond);
            for(int i=1;i<path.Points.Count;i++)
            {
                var point=path.Points[i];var target=new B3DPosition(point.X,point.Y,z);
                double deposited=Distance(cursor,target)*adjustedArea;
                double e=deposited/filamentArea;
                Add(B3DMotionKind.Extrude,path.LayerIndex,target,e,speed);
                volume+=deposited;filament+=e;
                if(e>1e-9)hasExtruded=true;
            }
        }
        cancellation.ThrowIfCancellationRequested();
        progress?.Report(100);
        cancellation.ThrowIfCancellationRequested();
        return new(moves,volume,filament,moves.Sum(m=>m.DurationSeconds),new[]{
            "SIMULATION ONLY: start assumed at X0 Y0 Z0; no homing, collisions, Z-hop, acceleration, pressure advance, temperature, cooling or firmware validation.",
            "Time assumes constant speed and is not a printer ETA. Extrusion uses a rounded bead model and requires material/printer calibration. Manufacturing export is disabled."});
    }
}
