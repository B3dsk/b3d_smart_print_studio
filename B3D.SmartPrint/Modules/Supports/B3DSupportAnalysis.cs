using System;
using System.Collections.Generic;
using System.Numerics;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.Supports;

public sealed record OverhangReport(int CandidateTriangles, double CandidateAreaMm2, double ThresholdDegrees,
    IReadOnlyList<int> TriangleIndices);

/// <summary>Identifies candidate down-facing surfaces; NOT support generation or collision validation.</summary>
public static class B3DSupportAnalysis
{
    public static OverhangReport FindCandidates(StlModel model, double angleFromHorizontalDegrees = 45)
    {
        if (angleFromHorizontalDegrees < 0 || angleFromHorizontalDegrees > 89 || !double.IsFinite(angleFromHorizontalDegrees))
            throw new ArgumentOutOfRangeException(nameof(angleFromHorizontalDegrees));
        var ids = new List<int>(); double area = 0;
        for (int i = 0; i < model.Triangles.Count; i++)
        {
            var t = model.Triangles[i]; var normal = Vector3.Cross(t.B-t.A,t.C-t.A);
            double length = normal.Length(); if (length < 1e-10) continue;
            // A downward normal with angle from horizontal below threshold may require support.
            double down = -normal.Z / length;
            if (down > 0 && down >= Math.Cos(angleFromHorizontalDegrees * Math.PI / 180))
            { ids.Add(i); area += length / 2; }
        }
        return new(ids.Count, area, angleFromHorizontalDegrees, ids);
    }
}
