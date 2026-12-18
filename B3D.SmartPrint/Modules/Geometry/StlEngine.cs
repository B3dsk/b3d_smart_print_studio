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
            foreach (var p in new[] { t.A, t.B, t.C }) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        return (min, max);
    }
    public StlModel Transform(Vector3 translation, Vector3 degrees, float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0 || scale > 1000 ||
            !Finite(translation) || !Finite(degrees)) throw new ArgumentException("Neplatná transformácia.");
        const float radians = MathF.PI / 180;
        var rotation = Matrix4x4.CreateRotationX(degrees.X * radians) * Matrix4x4.CreateRotationY(degrees.Y * radians) * Matrix4x4.CreateRotationZ(degrees.Z * radians);
        Vector3 Map(Vector3 p) => Vector3.Transform(p * scale, rotation) + translation;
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
        if (f.Length > 120_000_000) throw new InvalidDataException("STL presahuje limit 120 MB.");
        if (f.Length < 15) throw new InvalidDataException("Neplatný STL súbor.");
        var head = new byte[Math.Min(84, (int)f.Length)]; f.ReadExactly(head);
        f.Position = 0;
        // Binary STL may begin with 'solid'. Recognize it by the exact structural length.
        if (f.Length >= 84)
        {
            uint count = BitConverter.ToUInt32(head, 80);
            if (count <= MaxTriangles && 84L + count * 50L == f.Length) return ReadBinary(f, path, count);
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
        var result = new List<Triangle>(); var vertices = new List<Vector3>(3);
        using var reader = new StreamReader(f, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        if (!(reader.ReadLine()?.TrimStart().StartsWith("solid", StringComparison.OrdinalIgnoreCase) ?? false)) throw new InvalidDataException("Nerozpoznaný STL súbor.");
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var tokens = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || !tokens[0].Equals("vertex", StringComparison.OrdinalIgnoreCase)) continue;
            if (tokens.Length != 4 || !float.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) || !float.TryParse(tokens[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) || !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) throw new InvalidDataException("Neplatný vertex STL.");
            vertices.Add(new(x, y, z));
            if (vertices.Count == 3) { result.Add(new(vertices[0], vertices[1], vertices[2])); vertices.Clear(); }
            if (result.Count > MaxTriangles) throw new InvalidDataException("Príliš veľa trojuholníkov.");
        }
        if (vertices.Count != 0 || result.Count == 0) throw new InvalidDataException("Neúplný alebo prázdny ASCII STL.");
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
