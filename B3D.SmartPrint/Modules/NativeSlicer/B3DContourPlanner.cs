using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.NativeSlicer;

// Independently authored B3D algorithm; no imported slicer source code.
// Planning-only: follows mesh cross-section centerlines. NOT a nozzle-compensated printable path.
public readonly record struct PathPoint(double X, double Y);
public sealed record PlannedPath(int LayerIndex, double Z, IReadOnlyList<PathPoint> Points, double LengthMm);
public sealed record NativePlan(double LayerHeight, IReadOnlyList<PlannedPath> Paths,
    double TotalContourLengthMm, IReadOnlyList<string> Warnings, bool ManufacturingReady);

public static class B3DContourPlanner
{
    public static NativePlan Plan(SliceStack slices)
    {
        ArgumentNullException.ThrowIfNull(slices);
        var paths = new List<PlannedPath>();
        var warnings = new List<string>(slices.Warnings);
        for (int i = 0; i < slices.Layers.Count; i++)
        {
            var layer = slices.Layers[i];
            if (layer.OpenChains != 0)
                warnings.Add($"Layer {i + 1} has {layer.OpenChains} open chains.");
            foreach (var contour in layer.ClosedContours)
            {
                if (contour.Count < 4) { warnings.Add($"Layer {i + 1}: short contour."); continue; }
                var pts = contour.Select(p => new PathPoint(p.X,p.Y)).ToArray();
                if (!pts[0].Equals(pts[^1]))
                {
                    warnings.Add($"Layer {i + 1}: contour is not closed.");
                    continue;
                }
                double length=0;
                for(int p=1;p<pts.Length;p++)
                {
                    var dx=pts[p].X-pts[p-1].X;
                    var dy=pts[p].Y-pts[p-1].Y;
                    length+=Math.Sqrt(dx*dx+dy*dy);
                }
                if(!double.IsFinite(length) || length<=0)
                    throw new InvalidDataException("Invalid or degenerate contour length.");
                paths.Add(new PlannedPath(i,layer.Z,pts,length));
            }
        }
        warnings.Add("Preview-only geometry: no nozzle offset, extrusion, infill, supports or firmware-specific commands. Manufacturing export is disabled.");
        return new NativePlan(slices.Height,paths,paths.Sum(p=>p.LengthMm),warnings,false);
    }
}
