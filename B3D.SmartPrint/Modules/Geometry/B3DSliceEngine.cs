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
    IReadOnlyList<IReadOnlyList<SlicePoint>> ClosedContours, int OpenChains,
    double ThicknessMm = 0, double PrintZ = double.NaN);
public sealed record SliceStack(double Height, IReadOnlyList<SliceLayer> Layers, IReadOnlyList<string> Warnings);

public static class B3DSliceEngine
{
    public static SliceStack Slice(StlModel model, double layerHeight, int maxLayers = 20000,
        System.Threading.CancellationToken cancellation = default,
        IProgress<int>? progress = null)
    {
        if (model.Count == 0) throw new InvalidDataException("Prázdny model.");
        if (!double.IsFinite(layerHeight) || layerHeight < 0.02 || layerHeight > 5)
            throw new ArgumentOutOfRangeException(nameof(layerHeight), "Výška vrstvy musí byť 0,02 až 5 mm.");
        var (min, max) = model.Bounds();
        var height = (double)max.Z - min.Z;
        double ratio=height/layerHeight;
        double rounded=Math.Round(ratio);
        int count=checked((int)(rounded>=1 && Math.Abs(height-rounded*layerHeight)<=1e-5
            ? rounded : Math.Ceiling(ratio)));
        if (count < 1 || count > maxLayers) throw new InvalidDataException("Neplatný počet vrstiev alebo prekročený limit.");
        // Sweep triangle Z ranges so each plane only tests faces that can intersect it.
        var starts=new (double MinZ,double MaxZ,int Index)[model.Count];
        for(int t=0;t<model.Count;t++)
        {
            if((t & 1023)==0) cancellation.ThrowIfCancellationRequested();
            var triangle=model.Triangles[t];
            foreach(var p in new[]{triangle.A,triangle.B,triangle.C})
                if(!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                    throw new InvalidDataException("Non-finite mesh coordinates.");
            starts[t]=(Math.Min(triangle.A.Z,Math.Min(triangle.B.Z,triangle.C.Z)),
                Math.Max(triangle.A.Z,Math.Max(triangle.B.Z,triangle.C.Z)),t);
        }
        Array.Sort(starts,(a,b)=>a.MinZ.CompareTo(b.MinZ));
        var active=new HashSet<int>();
        var ends=new PriorityQueue<int,double>();
        int nextStart=0, totalSegments=0;
        var layers = new List<SliceLayer>(count);
        var warnings = new List<string>();
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            // Mid-plane eliminates most face-aligned ambiguities in typical meshes.
            double bottom = i * layerHeight;
            double z = min.Z + (bottom + Math.Min(height, bottom + layerHeight)) * 0.5;
            var segments = new List<SliceSegment>();
            while(nextStart<starts.Length && starts[nextStart].MinZ<=z)
            {
                if((nextStart & 1023)==0) cancellation.ThrowIfCancellationRequested();
                var candidate=starts[nextStart++];
                active.Add(candidate.Index);ends.Enqueue(candidate.Index,candidate.MaxZ);
            }
            while(ends.TryPeek(out var ended,out var maxZ) && maxZ<=z)
            {cancellation.ThrowIfCancellationRequested();ends.Dequeue();active.Remove(ended);}
            int checkedFaces=0;
            foreach (var triangleIndex in active)
            {
                if ((checkedFaces++ & 1023)==0) cancellation.ThrowIfCancellationRequested();
                if (!TryIntersect(model.Triangles[triangleIndex], z, out var s)) continue;
                if (++totalSegments > 5_000_000)
                    throw new InvalidDataException("Priveľa úsekov rezov. Zväčši výšku vrstvy alebo zjednoduš model.");
                segments.Add(s);
            }
            var (loops, open) = Trace(segments, cancellation);
            if (open > 0) warnings.Add($"Vrstva {i+1}: {open} otvorených reťazcov; mesh môže byť neuzavretý.");
            layers.Add(new SliceLayer(z, segments, loops, open,
                Math.Min(layerHeight,height-bottom),min.Z+Math.Min(height,bottom+layerHeight)));
            progress?.Report((i+1)*100/count);
        }
        return new SliceStack(layerHeight, layers, warnings);
    }

    static bool TryIntersect(Triangle t, double z, out SliceSegment segment)
    {
        SlicePoint first = default, second = default;
        int hits = 0;
        void Edge(Vector3 a, Vector3 b)
        {
            // Half-open intersection; coplanar triangles are ignored, not treated as printable contours.
            // Adjacent faces traverse their shared edge in opposite directions.
            // Use identical operands and double differences to avoid false gaps.
            if (a.Z > b.Z) (a,b) = (b,a);
            if (z < a.Z || z >= b.Z) return;
            double f = (z-a.Z)/((double)b.Z-a.Z);
            var point = new SlicePoint(a.X+((double)b.X-a.X)*f, a.Y+((double)b.Y-a.Y)*f);
            if (hits++ == 0) first = point;
            else second = point;
        }
        Edge(t.A,t.B); Edge(t.B,t.C); Edge(t.C,t.A);
        if (hits == 2 && DistanceSquared(first,second) > 1e-14)
        { segment = new(first,second); return true; }
        segment=default; return false;
    }
    static double DistanceSquared(SlicePoint a, SlicePoint b) =>
        (a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y);

    static (IReadOnlyList<IReadOnlyList<SlicePoint>>,int) Trace(IReadOnlyList<SliceSegment> segments, System.Threading.CancellationToken cancellation)
    {
        // Coordinates are rounded to 0.01 microns for robust joining after imported STL rounding.
        static (long,long) Key(SlicePoint p) => ((long)Math.Round(p.X*100000), (long)Math.Round(p.Y*100000));
        var edges = new List<((long,long) A,(long,long) B)>();
        var points = new Dictionary<(long,long),SlicePoint>();
        var adjacency = new Dictionary<(long,long),List<int>>();
        void Add((long,long) k, int edge)
        { if(!adjacency.TryGetValue(k,out var list)) adjacency[k]=list=new(); list.Add(edge); }
        foreach(var s in segments)
        {
            cancellation.ThrowIfCancellationRequested();
            var a=Key(s.A); var b=Key(s.B);
            if(a==b)continue;
            int id=edges.Count;edges.Add((a,b)); points.TryAdd(a,s.A);points.TryAdd(b,s.B);Add(a,id);Add(b,id);
        }
        // A branching or open graph is not an unambiguous polygon region.
        int invalidNodes=adjacency.Values.Count(list=>list.Count!=2);
        if(invalidNodes>0) return (Array.Empty<IReadOnlyList<SlicePoint>>(),invalidNodes);
        var used = new bool[edges.Count];
        var closed=new List<IReadOnlyList<SlicePoint>>();int open=0;
        for(int i=0;i<edges.Count;i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if(used[i])continue;
            var first=edges[i].A;var at=first;
            var path = new List<SlicePoint>{points[first]};
            bool completed=false;
            for(int step=0;step<=edges.Count;step++)
            {
                cancellation.ThrowIfCancellationRequested();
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
