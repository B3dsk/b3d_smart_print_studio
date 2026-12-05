using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;

namespace B3D.SmartPrint.Core;

/// <summary>
/// Minimal, defensive 3MF Core mesh importer for the B3D model workspace.
/// Imports mesh geometry and build items without vendor-specific slicer settings.
/// External resources/textures/material appearances are intentionally ignored.
/// </summary>
public static class ThreeMfEngine
{
    const long MaxArchiveBytes = 250_000_000;
    const long MaxModelXmlBytes = 80_000_000;
    const int MaxVertices = 5_000_000;
    const int MaxTriangles = 5_000_000;
    const int MaxComponentDepth = 32;

    sealed record ObjectDef(int Id, List<Vector3>? Vertices, List<(int A,int B,int C)>? Triangles,
        List<(int ObjectId, Matrix4x4 Transform)>? Components);

    public static StlModel Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("3MF súbor neexistuje.", path);
        var info = new FileInfo(path);
        if (info.Length <= 0 || info.Length > MaxArchiveBytes)
            throw new InvalidDataException("3MF má neplatnú alebo príliš veľkú veľkosť.");

        using var archive = ZipFile.OpenRead(path);
        var modelEntry = archive.Entries
            .Where(e => e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName.Equals("3D/3dmodel.model", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault() ?? throw new InvalidDataException("3MF neobsahuje Core .model dokument.");

        if (modelEntry.Length <= 0 || modelEntry.Length > MaxModelXmlBytes)
            throw new InvalidDataException("3MF model XML je prázdny alebo príliš veľký.");

        XDocument doc;
        using (var stream = modelEntry.Open())
            doc = XDocument.Load(stream, LoadOptions.None);

        var root = doc.Root ?? throw new InvalidDataException("3MF XML nemá koreňový element.");
        XNamespace ns = root.Name.Namespace;
        if (!root.Name.LocalName.Equals("model", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Neplatný 3MF Core model.");

        var scale = UnitScale((string?)root.Attribute("unit"));
        var objects = new Dictionary<int,ObjectDef>();

        var resources = root.Element(ns + "resources");
        if (resources is null) throw new InvalidDataException("3MF nemá resources.");

        int vertexBudget = 0, triangleBudget = 0;
        foreach (var obj in resources.Elements(ns + "object"))
        {
            var id = RequiredInt(obj, "id");
            if (objects.ContainsKey(id)) throw new InvalidDataException($"Duplicitné 3MF object id {id}.");

            var mesh = obj.Element(ns + "mesh");
            var componentsNode = obj.Element(ns + "components");
            if (mesh is not null)
            {
                var verticesNode = mesh.Element(ns + "vertices") ??
                    throw new InvalidDataException($"3MF object {id}: chýbajú vertices.");
                var vertices = new List<Vector3>();
                foreach (var v in verticesNode.Elements(ns + "vertex"))
                {
                    if (++vertexBudget > MaxVertices) throw new InvalidDataException("3MF prekročil limit vrcholov.");
                    var p = new Vector3(
                        (float)(RequiredDouble(v,"x") * scale),
                        (float)(RequiredDouble(v,"y") * scale),
                        (float)(RequiredDouble(v,"z") * scale));
                    if (!Finite(p)) throw new InvalidDataException("3MF obsahuje neplatné súradnice.");
                    vertices.Add(p);
                }

                var trisNode = mesh.Element(ns + "triangles") ??
                    throw new InvalidDataException($"3MF object {id}: chýbajú triangles.");
                var triangles = new List<(int,int,int)>();
                foreach (var t in trisNode.Elements(ns + "triangle"))
                {
                    if (++triangleBudget > MaxTriangles) throw new InvalidDataException("3MF prekročil limit trojuholníkov.");
                    var a=RequiredInt(t,"v1"); var b=RequiredInt(t,"v2"); var c=RequiredInt(t,"v3");
                    if ((uint)a >= (uint)vertices.Count || (uint)b >= (uint)vertices.Count || (uint)c >= (uint)vertices.Count)
                        throw new InvalidDataException($"3MF object {id}: triangle odkazuje mimo vertices.");
                    if (a==b || b==c || c==a) continue;
                    triangles.Add((a,b,c));
                }
                objects[id] = new(id,vertices,triangles,null);
            }
            else if (componentsNode is not null)
            {
                var components = new List<(int,Matrix4x4)>();
                foreach (var component in componentsNode.Elements(ns + "component"))
                {
                    var objectId = RequiredInt(component,"objectid");
                    components.Add((objectId, ParseTransform((string?)component.Attribute("transform"), scale)));
                }
                objects[id] = new(id,null,null,components);
            }
        }

        if (objects.Count == 0) throw new InvalidDataException("3MF neobsahuje importovateľné objekty.");

        var build = root.Element(ns + "build");
        var output = new List<Triangle>();
        if (build is not null && build.Elements(ns + "item").Any())
        {
            foreach (var item in build.Elements(ns + "item"))
            {
                var objectId = RequiredInt(item,"objectid");
                var transform = ParseTransform((string?)item.Attribute("transform"), scale);
                Expand(objectId, transform, 0, new HashSet<int>(), objects, output);
            }
        }
        else
        {
            // Some CAD exporters omit build; import top-level mesh objects as a conservative fallback.
            var referenced = new HashSet<int>(objects.Values
                .Where(o=>o.Components is not null)
                .SelectMany(o=>o.Components!)
                .Select(c=>c.ObjectId));
            foreach (var obj in objects.Values.Where(o=>o.Vertices is not null && !referenced.Contains(o.Id)))
                Expand(obj.Id, Matrix4x4.Identity, 0, new HashSet<int>(), objects, output);
        }

        if (output.Count == 0) throw new InvalidDataException("3MF nevytvoril žiadnu trojuholníkovú geometriu.");
        if (output.Count > MaxTriangles) throw new InvalidDataException("3MF výsledná geometria prekročila limit.");
        return new StlModel { Name=Path.GetFileName(path), Triangles=output };
    }

    static void Expand(int objectId, Matrix4x4 transform, int depth, HashSet<int> stack,
        IReadOnlyDictionary<int,ObjectDef> objects, List<Triangle> output)
    {
        if (depth > MaxComponentDepth) throw new InvalidDataException("3MF komponenty sú príliš hlboko vnorené.");
        if (!objects.TryGetValue(objectId,out var obj))
            throw new InvalidDataException($"3MF odkazuje na neznámy object id {objectId}.");
        if (!stack.Add(objectId)) throw new InvalidDataException("3MF obsahuje cyklické komponenty.");
        try
        {
            if (obj.Vertices is not null && obj.Triangles is not null)
            {
                foreach (var (a,b,c) in obj.Triangles)
                {
                    var pa=Vector3.Transform(obj.Vertices[a],transform);
                    var pb=Vector3.Transform(obj.Vertices[b],transform);
                    var pc=Vector3.Transform(obj.Vertices[c],transform);
                    if (!Finite(pa)||!Finite(pb)||!Finite(pc)) throw new InvalidDataException("3MF transformácia vytvorila neplatné súradnice.");
                    output.Add(new(pa,pb,pc));
                    if (output.Count > MaxTriangles) throw new InvalidDataException("3MF výsledná geometria prekročila limit.");
                }
            }
            else if (obj.Components is not null)
            {
                foreach (var child in obj.Components)
                {
                    // System.Numerics uses row-vector semantics: local first, then parent.
                    var composed = child.Transform * transform;
                    Expand(child.ObjectId, composed, depth+1, stack, objects, output);
                }
            }
        }
        finally { stack.Remove(objectId); }
    }

    static Matrix4x4 ParseTransform(string? raw, double unitScale)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Matrix4x4.Identity;
        var parts=raw.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length!=12) throw new InvalidDataException("3MF transform musí obsahovať 12 čísel.");
        var v=parts.Select(ParseFinite).ToArray();
        // 3MF stores a 3x4 affine transform. Translation follows model units.
        return new Matrix4x4(
            (float)v[0],(float)v[1],(float)v[2],0,
            (float)v[3],(float)v[4],(float)v[5],0,
            (float)v[6],(float)v[7],(float)v[8],0,
            (float)(v[9]*unitScale),(float)(v[10]*unitScale),(float)(v[11]*unitScale),1);
    }

    static double UnitScale(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        null or "" or "millimeter" => 1.0,
        "micron" => 0.001,
        "centimeter" => 10.0,
        "meter" => 1000.0,
        "inch" => 25.4,
        "foot" => 304.8,
        _ => throw new InvalidDataException("Nepodporovaná 3MF jednotka: "+unit)
    };

    static int RequiredInt(XElement e,string name)
    {
        var value=(string?)e.Attribute(name) ?? throw new InvalidDataException($"3MF chýba atribút {name}.");
        if (!int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out var result) || result<0)
            throw new InvalidDataException($"3MF má neplatný integer {name}.");
        return result;
    }
    static double RequiredDouble(XElement e,string name)
    {
        var value=(string?)e.Attribute(name) ?? throw new InvalidDataException($"3MF chýba atribút {name}.");
        return ParseFinite(value);
    }
    static double ParseFinite(string value)
    {
        if (!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var result) || !double.IsFinite(result))
            throw new InvalidDataException("3MF obsahuje neplatné číslo.");
        return result;
    }
    static bool Finite(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z);
}
