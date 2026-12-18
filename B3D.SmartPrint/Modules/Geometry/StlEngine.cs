using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace B3D.SmartPrint.Core;

public readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);
public sealed class StlModel
{
    public required string Name { get; init; }
    public required List<Triangle> Triangles { get; init; }
    public int Count => Triangles.Count;
    public (Vector3 Min, Vector3 Max) Bounds()
    {
        if (Count == 0) throw new InvalidDataException("Prázdny STL model.");
        var min = new Vector3(float.PositiveInfinity); var max = new Vector3(float.NegativeInfinity);
        foreach (var t in Triangles)
        {
            min = Vector3.Min(min, Vector3.Min(t.A, Vector3.Min(t.B, t.C)));
            max = Vector3.Max(max, Vector3.Max(t.A, Vector3.Max(t.B, t.C)));
        }
        return (min, max);
    }
    public StlModel Transform(Vector3 translation, Vector3 degrees, float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0 || scale > 1000 ||
            !Finite(translation) || !Finite(degrees)) throw new ArgumentException("Neplatná transformácia.");
        const float radians = MathF.PI / 180;
        var rotation = Matrix4x4.CreateRotationX(degrees.X * radians) * Matrix4x4.CreateRotationY(degrees.Y * radians) * Matrix4x4.CreateRotationZ(degrees.Z * radians);
        Vector3 Map(Vector3 p)
        {
            var value = Vector3.Transform(p * scale, rotation) + translation;
            if (!Finite(value)) throw new InvalidDataException("Výsledné súradnice sú mimo rozsahu.");
            return value;
        }
        return new StlModel { Name = Name, Triangles = Triangles.Select(t => new Triangle(Map(t.A), Map(t.B), Map(t.C))).ToList() };
    }

    // Connected-shell split. Vertices are welded by coordinate; disconnected bodies remain separate.
    // This is a mesh-shell split, NOT a CAD solid Boolean cutting operation.
    public IReadOnlyList<StlModel> SplitConnectedShells()
    {
        if (Triangles.Count == 0) throw new InvalidDataException("Prázdny model.");
        var first = new Dictionary<(int,int,int), int>();
        var parent = Enumerable.Range(0, Triangles.Count).ToArray();
        int Root(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
        void Join(int a, int b) { int ra = Root(a), rb = Root(b); if (ra != rb) parent[rb] = ra; }
        static (int,int,int) Key(Vector3 v) => (BitConverter.SingleToInt32Bits(v.X == 0 ? 0 : v.X), BitConverter.SingleToInt32Bits(v.Y == 0 ? 0 : v.Y), BitConverter.SingleToInt32Bits(v.Z == 0 ? 0 : v.Z));
        for (int i = 0; i < Triangles.Count; i++)
            foreach (var v in new [] { Triangles[i].A, Triangles[i].B, Triangles[i].C })
            {
                var k = Key(v);
                if (first.TryGetValue(k, out var other)) Join(i, other);
                else first[k] = i;
            }
        var groups = new Dictionary<int,List<Triangle>>();
        for (int i = 0; i < Triangles.Count; i++) { int key = Root(i); if (!groups.TryGetValue(key, out var tris)) groups[key] = tris = new(); tris.Add(Triangles[i]); }
        return groups.Values.OrderByDescending(v=>v.Count).Select((v,i)=> new StlModel {Name= $"{Path.GetFileNameWithoutExtension(Name)}_body_{i+1}.stl",Triangles=v}).ToList();
    }
    public StlModel MirrorAxis(char axis)
    {
        if (axis != 'X' && axis != 'Y' && axis != 'Z') throw new ArgumentException("Os musí byť X, Y alebo Z.");
        Vector3 Mirror(Vector3 v) => axis switch {'X'=>new(-v.X,v.Y,v.Z),'Y'=>new(v.X,-v.Y,v.Z),_=>new(v.X,v.Y,-v.Z)};
        return new StlModel { Name=Name, Triangles=Triangles.Select(t=>new Triangle(Mirror(t.A),Mirror(t.C),Mirror(t.B))).ToList() };
    }

    public StlModel OnBed()
    {
        var (min, _) = Bounds(); return Transform(new Vector3(0, 0, -min.Z), Vector3.Zero, 1);
    }
    static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
}
public static class StlEngine
{
    const int MaxTriangles = 2_000_000;
    public static StlModel Load(string path)
    {
        using var f = File.OpenRead(path);
        return Read(f, path);
    }
    internal static StlModel Read(Stream f, string path)
    {
        if (f.Length > 120_000_000) throw new InvalidDataException("STL presahuje limit 120 MB.");
        if (f.Length < 15) throw new InvalidDataException("Neplatný STL súbor.");
        var head = new byte[Math.Min(84, (int)f.Length)]; f.ReadExactly(head);
        f.Position = 0;
        // Binary STL may begin with 'solid'. Recognize it by the exact structural length.
        if (f.Length >= 84)
        {
            uint count = BitConverter.ToUInt32(head, 80);
            if (count <= MaxTriangles && 84L + count * 50L == f.Length) return ReadBinary(f, path, count);
            // A truncated binary model can also have a 'solid' header. Don't attempt
            // to read a potentially huge binary payload as a single text line.
            if (head.Contains((byte)0) && !head.AsSpan().StartsWith(Encoding.Unicode.Preamble)
                && !head.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble))
                throw new InvalidDataException("Veľkosť binárneho STL nezodpovedá počtu trojuholníkov alebo prekračuje limit.");
        }
        return ReadAscii(f, path);
    }
    static StlModel ReadBinary(Stream f, string path, uint count)
    {
        var result = new List<Triangle>((int)count);
        using var r = new BinaryReader(f, Encoding.ASCII, leaveOpen: true);
        r.ReadBytes(84);
        Vector3 Vector() { var p = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) throw new InvalidDataException("STL má neplatné súradnice."); return p; }
        for (int i = 0; i < count; ++i) { _ = Vector(); var a = Vector(); var b = Vector(); var c = Vector(); r.ReadUInt16(); result.Add(new(a, b, c)); }
        if (result.Count == 0) throw new InvalidDataException("Prázdny STL súbor.");
        return new() { Name = Path.GetFileName(path), Triangles = result };
    }
    static StlModel ReadAscii(Stream f, string path)
    {
        var result = new List<Triangle>();
        using var reader = new StreamReader(f, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        int lineNumber = 0;
        InvalidDataException Malformed() => new($"Neplatný alebo neúplný ASCII STL na riadku {lineNumber}.");
        string[] Next()
        {
            while (reader.ReadLine() is string line)
            {
                lineNumber++;
                if (line.Length > 16384) throw Malformed();
                if (!string.IsNullOrWhiteSpace(line))
                    return line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            }
            return Array.Empty<string>();
        }
        static bool Is(string word, string token) => word.Equals(token, StringComparison.OrdinalIgnoreCase);
        float Number(string text)
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                || !float.IsFinite(value)) throw Malformed();
            return value;
        }
        Vector3 Vertex()
        {
            var line = Next();
            if (line.Length != 4 || !Is(line[0],"vertex")) throw Malformed();
            return new(Number(line[1]), Number(line[2]), Number(line[3]));
        }
        void End(string token)
        {
            var line = Next();
            if (line.Length != 1 || !Is(line[0], token)) throw Malformed();
        }
        // Keep facet boundaries intact. A missing vertex in one face must never
        // be substituted by a vertex from another face or another solid.
        var tokens = Next();
        while (tokens.Length > 0)
        {
            if (!Is(tokens[0], "solid")) throw Malformed();
            tokens = Next();
            while (tokens.Length > 0 && Is(tokens[0], "facet"))
            {
                if (tokens.Length != 5 || !Is(tokens[1], "normal")) throw Malformed();
                for (int i = 2; i < 5; i++) Number(tokens[i]);
                var loop = Next();
                if (loop.Length != 2 || !Is(loop[0], "outer") || !Is(loop[1], "loop")) throw Malformed();
                var triangle = new Triangle(Vertex(), Vertex(), Vertex());
                End("endloop");
                End("endfacet");
                if (result.Count == MaxTriangles) throw new InvalidDataException("Príliš veľa trojuholníkov.");
                result.Add(triangle);
                tokens = Next();
            }
            if (tokens.Length == 0 || !Is(tokens[0], "endsolid")) throw Malformed();
            tokens = Next();
        }
        if (result.Count == 0) throw new InvalidDataException("Prázdny ASCII STL.");
        return new() { Name = Path.GetFileName(path), Triangles = result };
    }
    public static void SaveBinary(StlModel model, string path)
    {
        if (model.Count == 0) throw new InvalidDataException("Prázdny model.");
        if (File.Exists(path)) throw new IOException("Cieľový súbor už existuje – pôvodné dáta neprepisujeme.");
        using var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var w = new BinaryWriter(f, Encoding.ASCII);
        var header = new byte[80]; Encoding.ASCII.GetBytes("B3D SmartPrint Studio STL export").CopyTo(header, 0); w.Write(header); w.Write((uint)model.Count);
        void Write(Vector3 p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        foreach (var t in model.Triangles)
        {
            var cross = Vector3.Cross(t.B-t.A, t.C-t.A); var normal = cross.LengthSquared() > 1e-18f ? Vector3.Normalize(cross) : Vector3.Zero;
            Write(normal); Write(t.A); Write(t.B); Write(t.C); w.Write((ushort)0);
        }
    }
}
