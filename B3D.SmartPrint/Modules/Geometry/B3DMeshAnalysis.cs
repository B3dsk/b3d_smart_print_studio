using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace B3D.SmartPrint.Core;

/// <summary>Read-only topology check. Does not silently repair input meshes.</summary>
public sealed record MeshReport(int Triangles, int DegenerateTriangles, int BoundaryEdges,
    int NonManifoldEdges, int InconsistentWindingEdges, double SurfaceAreaMm2,
    double SignedVolumeMm3, bool IsWatertight, IReadOnlyList<string> Warnings);

public static class B3DMeshAnalysis
{
    public static MeshReport Analyze(StlModel model, double toleranceMm = 0.0001)
    {
        if (model.Count == 0) throw new ArgumentException("Prázdny model.", nameof(model));
        if (!double.IsFinite(toleranceMm) || toleranceMm <= 0 || toleranceMm > 0.1)
            throw new ArgumentOutOfRangeException(nameof(toleranceMm));
        var edges = new Dictionary<(VertexKey, VertexKey), (int Count, int DirectionSum)>();
        int degenerate = 0; double area = 0, volume = 0;
        foreach (var t in model.Triangles)
        {
            if (!Finite(t.A) || !Finite(t.B) || !Finite(t.C))
                throw new ArgumentException("Model obsahuje neplatné súradnice.");
            // A · ((B - A) × (C - A)) equals A · (B × C). Subtract first
            // to avoid losing small faces on parts positioned far from zero.
            double bx = (double)t.B.X - t.A.X, by = (double)t.B.Y - t.A.Y, bz = (double)t.B.Z - t.A.Z;
            double cx = (double)t.C.X - t.A.X, cy = (double)t.C.Y - t.A.Y, cz = (double)t.C.Z - t.A.Z;
            double nx = by * cz - bz * cy, ny = bz * cx - bx * cz, nz = bx * cy - by * cx;
            double a = Math.Sqrt(nx * nx + ny * ny + nz * nz) * 0.5;
            var ka = Key(t.A, toleranceMm); var kb = Key(t.B, toleranceMm); var kc = Key(t.C, toleranceMm);
            if (a < toleranceMm * toleranceMm || ka == kb || kb == kc || kc == ka) { degenerate++; continue; }
            area += a;
            volume += (t.A.X * nx + t.A.Y * ny + t.A.Z * nz) / 6.0;
            Add(ka, kb); Add(kb, kc); Add(kc, ka);
        }
        int boundary = edges.Values.Count(e => e.Count == 1);
        int nonManifold = edges.Values.Count(e => e.Count > 2);
        int winding = edges.Values.Count(e => e.Count == 2 && e.DirectionSum != 0);
        var warnings = new List<string>();
        if (degenerate > 0) warnings.Add($"Degenerované trojuholníky: {degenerate}.");
        if (boundary > 0) warnings.Add($"Otvorené hrany: {boundary}.");
        if (nonManifold > 0) warnings.Add($"Non-manifold hrany: {nonManifold}.");
        if (winding > 0) warnings.Add($"Nesúhlasná orientácia susedných stien: {winding}.");
        bool watertight = boundary == 0 && nonManifold == 0 && winding == 0 && degenerate == 0;
        if (!watertight) warnings.Add("Objem nie je spoľahlivý; model vyžaduje manuálnu kontrolu.");
        return new(model.Count, degenerate, boundary, nonManifold, winding, area, volume, watertight, warnings);

        void Add(VertexKey from, VertexKey to)
        {
            bool forward = from.CompareTo(to) < 0;
            var pair = forward ? (from, to) : (to, from);
            edges.TryGetValue(pair, out var state);
            edges[pair] = (state.Count + 1, state.DirectionSum + (forward ? 1 : -1));
        }
    }
    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    static VertexKey Key(Vector3 v, double tol) => new(
        checked((long)Math.Round(v.X / tol)),checked((long)Math.Round(v.Y / tol)),checked((long)Math.Round(v.Z / tol)));
    readonly record struct VertexKey(long X, long Y, long Z) : IComparable<VertexKey>
    {
        public int CompareTo(VertexKey other)
        {
            int x = X.CompareTo(other.X); if (x != 0) return x;
            int y = Y.CompareTo(other.Y); return y != 0 ? y : Z.CompareTo(other.Z);
        }
    }
}
