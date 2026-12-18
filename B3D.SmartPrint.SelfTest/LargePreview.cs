using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.Printing;
using System.Numerics;

static class LargePreview
{
    public static void Run()
    {
        const int sides = 500;
        var model = new StlModel { Name = "Large preview", Triangles = new() };
        var z = new Vector3(0,0,60);
        var center = new Vector3(128,128,0);
        Vector3 Edge(int index)
        {
            double a = 2*Math.PI*(index%sides)/sides;
            return center + new Vector3((float)(12*Math.Cos(a)),(float)(12*Math.Sin(a)),0);
        }
        for (int i=0;i<sides;i++)
        {
            var a=Edge(i);
            var b=Edge(i+1);
            model.Triangles.Add(new(center,b,a));
            model.Triangles.Add(new(center+z,a+z,b+z));
            model.Triangles.Add(new(a,b,b+z));
            model.Triangles.Add(new(a,b+z,a+z));
        }
        var plan=B3DNonplanarPlanner.Plan(model,new(LayerHeightMm:.2,MaximumOffsetMm:0,WallCount:4,SolidInfill:true));
        var points=plan.Paths.Sum(p=>p.Points.Count);
        Console.WriteLine($"{points} points, {plan.LayerCount} layers");
        var job=B3DPrintJobBuilder.Build(plan,new(BedX:256,BedY:256,OffsetX:0,OffsetY:0));
        if(points<=500000 || plan.LayerCount!=300 || job.Moves.Count<500000 || job.ExportAllowed || job.Gcode.Length!=0)
            throw new Exception("Large preview failed");
        Console.WriteLine($"PASS {job.Moves.Count} moves, peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64/1048576} MiB");
    }
}
