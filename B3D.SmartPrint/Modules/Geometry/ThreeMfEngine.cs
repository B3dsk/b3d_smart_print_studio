using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using System.Xml;

namespace B3D.SmartPrint.Core;

/// <summary>
/// Defensive 3MF Core and Production component mesh importer for the B3D model workspace.
/// Imports mesh geometry and build items without vendor-specific slicer settings.
/// Internal package model parts supported. External references and unknown required extensions are rejected.
/// </summary>
public static class ThreeMfEngine
{
    const long MaxArchiveBytes = 250_000_000;
    const long MaxModelXmlBytes = 80_000_000;
    const int MaxVertices = 5_000_000;
    const int MaxTriangles = 5_000_000;
    const int MaxComponentDepth = 32;
    const string Production = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";

    sealed record ObjectDef(int Id, List<Vector3>? Vertices, List<(int A,int B,int C)>? Triangles,
        List<(string Part,int ObjectId, Matrix4x4 Transform)>? Components);

    public static StlModel Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("3MF súbor neexistuje.", path);
        var info = new FileInfo(path);
        if (info.Length <= 0 || info.Length > MaxArchiveBytes)
            throw new InvalidDataException("3MF má neplatnú alebo príliš veľkú veľkosť.");

        using var archive = ZipFile.OpenRead(path);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
            if (!entry.FullName.EndsWith("/") && !entries.TryAdd(entry.FullName, entry))
                throw new InvalidDataException("Duplicitná položka archívu 3MF: " + entry.FullName);
        XDocument ReadXml(ZipArchiveEntry entry,long limit)
        {
            if(entry.Length<=0||entry.Length>limit)throw new InvalidDataException("Neplatná veľkosť 3MF XML: "+entry.FullName);
            using var stream=entry.Open();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=limit});
            return XDocument.Load(reader);
        }
        string Resolve(string source,string target)
        {
            if(string.IsNullOrWhiteSpace(target)||target.Contains('\\')||target.Contains(':')||target.Contains('#')||target.Contains('?'))
                throw new InvalidDataException("Neplatná interná cesta 3MF.");
            target=Uri.UnescapeDataString(target);
            if(target.Contains('\\')||target.Contains(':')||target.Contains('#')||target.Contains('?'))
                throw new InvalidDataException("Neplatná interná cesta 3MF.");
            var segments=new List<string>();
            var combined=target.StartsWith("/")?target.TrimStart('/'):(source.Contains('/')?source[..(source.LastIndexOf('/')+1)]+target:target);
            foreach(var segment in combined.Split('/'))
            {
                if(segment=="."||segment=="")continue;
                if(segment==".."){if(segments.Count==0)throw new InvalidDataException("3MF cesta mimo archívu.");segments.RemoveAt(segments.Count-1);}
                else segments.Add(segment);
            }
            return string.Join("/",segments);
        }
        string rootPart="3D/3dmodel.model";
        if(entries.TryGetValue("_rels/.rels",out var relEntry))
        {
            var relationships=ReadXml(relEntry,1_000_000);
            var relation=relationships.Root?.Elements().Where(e=>e.Name.LocalName=="Relationship"&&
                ((string?)e.Attribute("Type"))?.EndsWith("/3dmodel",StringComparison.Ordinal)==true).ToArray();
            if(relation is {Length:>0})
            {
                if(relation.Length!=1||(string?)relation[0].Attribute("TargetMode")=="External")
                    throw new InvalidDataException("Nejednoznačný alebo externý 3MF model.");
                rootPart=Resolve("",(string?)relation[0].Attribute("Target")??"");
            }
        }
        else if(!entries.ContainsKey(rootPart))
        {
            var candidates=entries.Keys.Where(k=>k.EndsWith(".model",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(candidates.Length!=1)throw new InvalidDataException("3MF nemá jednoznačný hlavný model.");
            rootPart=candidates[0];
        }
        var documents=new Dictionary<string,(XElement Root,double Scale,Dictionary<int,ObjectDef> Objects)>(StringComparer.OrdinalIgnoreCase);
        long totalXml=0;
        int vertexBudget=0,triangleBudget=0;
        string Reference(XElement node,string current)
        {
            var path=node.Attribute(XName.Get("path", Production));
            return path is null?current:Resolve(current,path.Value);
        }
        (XElement Root,double Scale,Dictionary<int,ObjectDef> Objects) ReadPart(string part)
        {
            if(documents.TryGetValue(part,out var cached))return cached;
            if(documents.Count>=256||!part.EndsWith(".model",StringComparison.OrdinalIgnoreCase)||!entries.TryGetValue(part,out var entry))
                throw new InvalidDataException("3MF odkazuje na neznámy model: "+part);
            totalXml+=entry.Length;
            if(totalXml>MaxModelXmlBytes)throw new InvalidDataException("3MF prekročil celkový limit XML.");
            var root=ReadXml(entry,MaxModelXmlBytes).Root??throw new InvalidDataException("3MF XML nemá koreň.");
            XNamespace ns=root.Name.Namespace;
            if(root.Name.LocalName!="model")throw new InvalidDataException("Neplatný 3MF model.");
            var required = (string?)root.Attribute("requiredextensions") ?? "";
            foreach (var prefix in required.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                if (root.GetNamespaceOfPrefix(prefix)?.NamespaceName != Production)
                    throw new InvalidDataException($"3MF potrebuje nepodporované rozšírenie '{prefix}'. Exportuj model ako STL alebo základné 3MF.");
            var scale=UnitScale((string?)root.Attribute("unit"));
            var objects=new Dictionary<int,ObjectDef>();
            var resources=root.Element(ns+"resources")??throw new InvalidDataException("3MF nemá resources.");
        foreach (var obj in resources.Elements(ns + "object"))
        {
            var id = RequiredInt(obj, "id");
            if (objects.ContainsKey(id)) throw new InvalidDataException($"Duplicitné 3MF object id {id}.");

            var mesh = obj.Element(ns + "mesh");
            var componentsNode = obj.Element(ns + "components");
            if (mesh is not null && componentsNode is not null)
                throw new InvalidDataException($"3MF objekt {id} obsahuje súčasne sieť a komponenty.");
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
                    if (a==b || b==c || c==a)
                        throw new InvalidDataException($"3MF objekt {id} obsahuje trojuholník s opakovaným indexom vrcholu.");
                    triangles.Add((a,b,c));
                }
                objects[id] = new(id,vertices,triangles,null);
            }
            else if (componentsNode is not null)
            {
                var components = new List<(string,int,Matrix4x4)>();
                foreach (var component in componentsNode.Elements(ns + "component"))
                {
                    var objectId = RequiredInt(component,"objectid");
                    components.Add((Reference(component,part),objectId, ParseTransform((string?)component.Attribute("transform"), scale)));
                }
                objects[id] = new(id,null,null,components);
            }
        }

            var result=(root,scale,objects);
            documents.Add(part,result);
            return result;
        }
        var main=ReadPart(rootPart);
        var build=main.Root.Element(main.Root.Name.Namespace+"build")
            ?? throw new InvalidDataException("V hlavnom modeli 3MF chýba zoznam dielov na podložke (build).");
        var output=new List<Triangle>();
        var stack=new HashSet<(string,int)>();
        int expansions=0;
        void Expand(string part,int id,Matrix4x4 transform,int depth)
        {
            if(depth>MaxComponentDepth||++expansions>MaxTriangles)throw new InvalidDataException("3MF prekročil limit komponentov.");
            var key=(part.ToUpperInvariant(),id);
            if(!stack.Add(key))throw new InvalidDataException("3MF obsahuje cyklické komponenty.");
            try
            {
                var document=ReadPart(part);
                if(!document.Objects.TryGetValue(id,out var obj))
                    throw new InvalidDataException($"3MF: neznámy object id {id} v {part}.");
                if(obj.Vertices is not null&&obj.Triangles is not null)
                {
                    if (obj.Triangles.Count == 0) throw new InvalidDataException($"3MF objekt {id} má prázdnu sieť.");
                    var determinant = transform.GetDeterminant();
                    if (!float.IsFinite(determinant) || determinant == 0)
                        throw new InvalidDataException($"3MF objekt {id} má neplatnú alebo sploštenú transformáciu.");
                    bool flip = determinant < 0;
                    foreach(var (a,b,c) in obj.Triangles)
                    {
                        var pa=Vector3.Transform(obj.Vertices[a],transform);
                        var pb=Vector3.Transform(obj.Vertices[b],transform);
                        var pc=Vector3.Transform(obj.Vertices[c],transform);
                        if(!Finite(pa)||!Finite(pb)||!Finite(pc))throw new InvalidDataException("Neplatné súradnice 3MF.");
                        output.Add(flip?new(pa,pc,pb):new(pa,pb,pc));
                        if(output.Count>MaxTriangles)throw new InvalidDataException("3MF prekročil limit výsledných trojuholníkov.");
                    }
                }
                else if(obj.Components is not null)
                {
                    if (obj.Components.Count == 0) throw new InvalidDataException($"3MF objekt {id} nemá žiadne komponenty.");
                    foreach(var child in obj.Components)Expand(child.Part,child.ObjectId,child.Transform*transform,depth+1);
                }
            }
            finally{stack.Remove(key);}
        }
        // Only use explicit build items. Unreferenced resources may be templates,
        // non-printable parts or meshes placed on other plates.
        foreach(var item in build.Elements(main.Root.Name.Namespace+"item"))
        {
            var printable = ((string?)item.Attribute("printable"))?.Trim();
            if(printable is "0" or "false")continue;
            if(printable is not (null or "1" or "true"))throw new InvalidDataException("Neplatná hodnota printable v 3MF.");
            Expand(Reference(item,rootPart),RequiredInt(item,"objectid"),ParseTransform((string?)item.Attribute("transform"),main.Scale),0);
        }
        if(output.Count==0)throw new InvalidDataException("3MF nevytvoril tlačiteľnú geometriu.");
        return new StlModel{Name=Path.GetFileName(path),Triangles=output};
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
