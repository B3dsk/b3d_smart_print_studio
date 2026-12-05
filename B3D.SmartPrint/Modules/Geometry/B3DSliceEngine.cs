using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace B3D.SmartPrint.Core;

// B3D's own cross-section engine. Geometry preview only: not yet a manufacturing slicer.
public readonly record struct SlicePoint(double X, double Y);
public readonly record struct SliceSegment(SlicePoint A, SlicePoint B);
public sealed record SliceLayer(double Z, IReadOnlyList<SliceSegment> Segments,
    IReadOnlyList<IReadOnlyList<SlicePoint>> ClosedContours, int OpenChains);
public sealed record SliceStack(double Height, IReadOnlyList<SliceLayer> Layers, IReadOnlyList<string> Warnings);

public static class B3DSliceEngine
{
    public static SliceStack Slice(StlModel model, double layerHeight, int maxLayers = 20000,
        System.Threading.CancellationToken cancellation = default)
    {
        if (model.Count == 0) throw new InvalidDataException("Prázdny model.");
        if (!double.IsFinite(layerHeight) || layerHeight < 0.02 || layerHeight > 5)
            throw new ArgumentOutOfRangeException(nameof(layerHeight), "Výška vrstvy musí byť 0,02 až 5 mm.");
        var (min, max) = model.Bounds();
        var height = (double)max.Z - min.Z;
        int count = checked((int)Math.Ceiling(height / layerHeight));
        if (count < 1 || count > maxLayers) throw new InvalidDataException("Neplatný počet vrstiev alebo prekročený limit.");
        var layers = new List<SliceLayer>(count);
        var warnings = new List<string>();
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            double z = min.Z + Math.Min(height, (i + 0.5) * layerHeight);
            var segments = new List<SliceSegment>();
            foreach (var t in model.Triangles)
            {
                if (TryIntersect(t, z, out var s)) segments.Add(s);
            }
            var (loops, open) = Trace(segments);
            if (open > 0) warnings.Add($"Vrstva {i+1}: {open} otvorených reťazcov; mesh môže byť neuzavretý.");
            layers.Add(new SliceLayer(z, segments, loops, open));
        }
        return new SliceStack(layerHeight, layers, warnings);
    }

    static bool TryIntersect(Triangle t, double z, out SliceSegment segment)
    {
        var hits = new List<SlicePoint>(3);
        void Edge(Vector3 a, Vector3 b)
        {
            var da = (double)a.Z-z; var db=(double)b.Z-z;
            if ((da <= 0 && db > 0) || (db <= 0 && da > 0))
            {
                double f = (z-a.Z)/(b.Z-a.Z);
                hits.Add(new SlicePoint(a.X+(b.X-a.X)*f,a.Y+(b.Y-a.Y)*f));
            }
        }
        Edge(t.A,t.B); Edge(t.B,t.C); Edge(t.C,t.A);
        if (hits.Count == 2 && DistanceSquared(hits[0],hits[1]) > 1e-14)
        { segment = new(hits[0], hits[1]); return true; }
        segment=default; return false;
    }
    static double DistanceSquared(SlicePoint a, SlicePoint b) =>
        (a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y);

    static (IReadOnlyList<IReadOnlyList<SlicePoint>>,int) Trace(IReadOnlyList<SliceSegment> segments)
    {
        static (long,long) Key(SlicePoint p) => ((long)Math.Round(p.X*100000), (long)Math.Round(p.Y*100000));
        var edges = new List<((long,long) A,(long,long) B)>();
        var points = new Dictionary<(long,long),SlicePoint>();
        var adjacency = new Dictionary<(long,long),List<int>>();
        void Add((long,long) k, int edge)
        { if(!adjacency.TryGetValue(k,out var list)) adjacency[k]=list=new(); list.Add(edge); }
        foreach(var s in segments)
        {
            var a=Key(s.A); var b=Key(s.B);
            if(a==b)continue;
            int id=edges.Count;edges.Add((a,b)); points.TryAdd(a,s.A);points.TryAdd(b,s.B);Add(a,id);Add(b,id);
        }
        var used = new bool[edges.Count];
        var closed=new List<IReadOnlyList<SlicePoint>>();int open=0;
        for(int i=0;i<edges.Count;i++)
        {
            if(used[i])continue;
            var first=edges[i].A;var at=first;
            var path = new List<SlicePoint>{points[first]};
            bool completed=false;
            for(int step=0;step<=edges.Count;step++)
            {
                int next=-1;
                if(adjacency.TryGetValue(at,out var candidates))
                    foreach(int e in candidates)if(!used[e]){next=e;break;}
                if(next<0)break;
                used[next]=true;
                var edge=edges[next];at=edge.A==at?edge.B:edge.A;
                path.Add(points[at]);
                if(at==first){completed=true;break;}
            }
            if(completed && path.Count>=4) closed.Add(path);
            else open++;
        }
        return (closed,open);
    }
}
