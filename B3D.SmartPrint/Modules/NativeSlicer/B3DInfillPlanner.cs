using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.NativeSlicer;

// Independently authored 2D scanline infill for preview and algorithm research.
// NOT a manufacturing toolpath: no nozzle offset, flow calibration, wall avoidance or travel plan.
public sealed record B3DProcessSettings(double LayerHeightMm, double NozzleDiameterMm,
    double LineSpacingMm, int WallCount, double InfillAngleDegrees, bool AlternateAngle)
{
    public void Validate()
    {
        if (!double.IsFinite(LayerHeightMm) || LayerHeightMm < 0.02 || LayerHeightMm > 1.0)
            throw new ArgumentOutOfRangeException(nameof(LayerHeightMm));
        if (!double.IsFinite(NozzleDiameterMm) || NozzleDiameterMm < 0.1 || NozzleDiameterMm > 2.0)
            throw new ArgumentOutOfRangeException(nameof(NozzleDiameterMm));
        if (LayerHeightMm > NozzleDiameterMm * 0.8)
            throw new ArgumentException("Layer height exceeds preliminary nozzle limit.");
        if (!double.IsFinite(LineSpacingMm) || LineSpacingMm < 0.1 || LineSpacingMm > 100)
            throw new ArgumentOutOfRangeException(nameof(LineSpacingMm));
        if (WallCount < 1 || WallCount > 20) throw new ArgumentOutOfRangeException(nameof(WallCount));
        if (!double.IsFinite(InfillAngleDegrees)) throw new ArgumentOutOfRangeException(nameof(InfillAngleDegrees));
    }
}

public sealed record InfillLine(int LayerIndex, double Z, PathPoint Start, PathPoint End, double LengthMm);
public sealed record B3DInfillPreview(IReadOnlyList<InfillLine> Lines, double TotalLengthMm,
    IReadOnlyList<string> Warnings, bool ManufacturingReady);

public static class B3DInfillPlanner
{
    public static B3DInfillPreview Plan(SliceStack slices, B3DProcessSettings settings,
        System.Threading.CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(slices);
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var lines = new List<InfillLine>();
        var warnings = new List<string>(slices.Warnings);
        for (var layerIndex = 0; layerIndex < slices.Layers.Count; layerIndex++)
        {
            cancellation.ThrowIfCancellationRequested();
            var layer = slices.Layers[layerIndex];
            if (layer.OpenChains > 0)
            {
                warnings.Add($"Layer {layerIndex + 1}: open contours; infill skipped.");
                continue;
            }
            // Rotate coordinate space, intersect an infinite family of scanlines with all polygon
            // edges, and pair sorted crossings using the even-odd fill rule (also handles holes).
            var angle = (settings.InfillAngleDegrees + (settings.AlternateAngle && layerIndex % 2 != 0 ? 90.0 : 0.0)) * Math.PI / 180.0;
            var cs = Math.Cos(angle); var sn = Math.Sin(angle);
            var edges = new List<(double Ax, double Ay, double Bx, double By)>();
            foreach (var polygon in layer.ClosedContours)
            {
                for (var i = 1; i < polygon.Count; i++)
                {
                    var a = polygon[i - 1]; var b = polygon[i];
                    edges.Add((a.X * cs + a.Y * sn, -a.X * sn + a.Y * cs,
                               b.X * cs + b.Y * sn, -b.X * sn + b.Y * cs));
                }
            }
            if (edges.Count == 0) continue;
            var minY = edges.Min(e => Math.Min(e.Ay, e.By));
            var maxY = edges.Max(e => Math.Max(e.Ay, e.By));
            if (!double.IsFinite(minY) || !double.IsFinite(maxY))
                throw new InvalidDataException("Non-finite slice coordinates.");
            var totalRows = Math.Ceiling((maxY - minY) / settings.LineSpacingMm);
            if (totalRows > 200000) throw new InvalidDataException("Too many infill scanlines.");
            for (var row = 0; row < totalRows; row++)
            {
                cancellation.ThrowIfCancellationRequested();
                var y = minY + (row + 0.5) * settings.LineSpacingMm;
                var crossings = new List<double>();
                foreach (var e in edges)
                {
                    // Half-open convention avoids double-counting polygon vertices.
                    if ((e.Ay <= y && e.By > y) || (e.By <= y && e.Ay > y))
                        crossings.Add(e.Ax + (y - e.Ay) * (e.Bx - e.Ax) / (e.By - e.Ay));
                }
                crossings.Sort();
                if (crossings.Count % 2 != 0)
                {
                    warnings.Add($"Layer {layerIndex + 1}: odd polygon intersection count; row skipped.");
                    continue;
                }
                for (var i = 0; i < crossings.Count; i += 2)
                {
                    var x1 = crossings[i]; var x2 = crossings[i + 1];
                    if (x2 - x1 < 1e-6) continue;
                    // Rotate back to model XY. These lines are deliberately not nozzle-offset.
                    var p1 = new PathPoint(x1 * cs - y * sn, x1 * sn + y * cs);
                    var p2 = new PathPoint(x2 * cs - y * sn, x2 * sn + y * cs);
                    lines.Add(new InfillLine(layerIndex, layer.Z, p1, p2, x2 - x1));
                }
            }
        }
        warnings.Add("Preview only. Infill crosses perimeter region; no wall compensation, flow control or manufacturing export.");
        return new B3DInfillPreview(lines, lines.Sum(line => line.LengthMm), warnings, false);
    }
}
