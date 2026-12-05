using System;
using System.Collections.Generic;
using System.Linq;

namespace B3D.SmartPrint.Modules.Nesting;

public sealed record NestPart(string Id, double WidthMm, double DepthMm);
public sealed record Placement(string Id, double Xmm, double Ymm, double WidthMm, double DepthMm);
public sealed record NestResult(IReadOnlyList<Placement> Placed, IReadOnlyList<string> Unplaced);

/// <summary>Deterministic conservative shelf packing of axis-aligned footprints, no rotation, no 3D collision modeling.</summary>
public static class B3DNestingEngine
{
    public static NestResult Pack(IReadOnlyList<NestPart> parts, double bedWidth, double bedDepth, double clearance)
    {
        if (!double.IsFinite(bedWidth) || !double.IsFinite(bedDepth) || !double.IsFinite(clearance) ||
            bedWidth <= 0 || bedDepth <= 0 || clearance < 0)
            throw new ArgumentOutOfRangeException(nameof(bedWidth),"Neplatné rozmery podložky alebo odstup.");
        var placed = new List<Placement>(); var rejected = new List<string>();
        double x = clearance, y = clearance, rowHeight = 0;
        foreach(var p in parts.OrderByDescending(p => p.DepthMm).ThenBy(p => p.Id,StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(p.Id) || !double.IsFinite(p.WidthMm) || !double.IsFinite(p.DepthMm) || p.WidthMm <= 0 || p.DepthMm <= 0)
                throw new ArgumentException("Neplatný diel pre nesting.");
            if (p.WidthMm + 2*clearance > bedWidth || p.DepthMm + 2*clearance > bedDepth) { rejected.Add(p.Id); continue; }
            if (x + p.WidthMm + clearance > bedWidth) { x = clearance; y += rowHeight + clearance; rowHeight = 0; }
            if (y + p.DepthMm + clearance > bedDepth) { rejected.Add(p.Id); continue; }
            placed.Add(new(p.Id,x,y,p.WidthMm,p.DepthMm)); x += p.WidthMm + clearance;
            rowHeight = Math.Max(rowHeight,p.DepthMm);
        }
        return new(placed,rejected);
    }
}
