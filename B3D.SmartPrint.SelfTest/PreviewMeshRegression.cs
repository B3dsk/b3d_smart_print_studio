using System.Numerics;
using B3D.SmartPrint.Core;

static class PreviewMeshRegression
{
    public static void Run(Action<bool,string> check)
    {
        TestStlImport(check);
        var a=new Vector3(0,0,0);var b=new Vector3(10,0,0);var c=new Vector3(10,10,0);var d=new Vector3(0,10,0);
        var top = Vector3.UnitZ * 10;
        var tetrahedron = new StlModel { Name = "Tetrahedron", Triangles = new()
        {
            new(a,d,b), new(a,b,top), new(a,top,d), new(b,d,top)
        }};
        var shifted = tetrahedron.Transform(new Vector3(123456,123456,123456), Vector3.Zero, 1);
        var report = B3DMeshAnalysis.Analyze(shifted);
        check(report.IsWatertight && Math.Abs(report.SignedVolumeMm3 - 1000d/6) < 1e-6,
            "Mesh: small translated body retains correct volume");
        var faces=new[]{new Triangle(a,b,c),new Triangle(a,c,d),new Triangle(c,b,a)};
        var mesh=B3DPreviewMesh.Build(faces);
        check(mesh.Indices.Length==faces.Length*3&&mesh.Positions.Length==4,"Preview: shared vertices preserve every face, including reversed winding");
        check(mesh.Indices.Select(i=>mesh.Positions[i]).SequenceEqual(faces.SelectMany(t=>new[]{t.A,t.B,t.C})),"Preview: coordinates and winding roundtrip exactly");
        // Above the old 100k threshold, with a face count matching the reported STL.
        const int total=1_389_078;var large=new List<Triangle>(total);
        for(int i=0;i<total/2;i++)
        {
            int x=i%1000,y=i/1000;var p=new Vector3(x,y,0);var q=p+Vector3.UnitX;var r=p+Vector3.One-Vector3.UnitZ;var s=p+Vector3.UnitY;
            large.Add(new(p,q,r));large.Add(new(p,r,s));
        }
        var detailed=B3DPreviewMesh.Build(large);
        check(detailed.Indices.Length/3==total,"Preview: all 1,389,078 faces retained; no stride holes");
        bool exact=true;
        for(int i=0;i<large.Count;i++)
        {var t=large[i];if(detailed.Positions[detailed.Indices[i*3]]!=t.A||detailed.Positions[detailed.Indices[i*3+1]]!=t.B||detailed.Positions[detailed.Indices[i*3+2]]!=t.C){exact=false;break;}}
        check(exact,"Preview: every large-mesh face keeps original geometry and orientation");
        check(detailed.Positions.Length<total,"Preview: indexing reduces vertex storage without dropping geometry");
        using var canceled=new CancellationTokenSource();canceled.Cancel();
        try{B3DPreviewMesh.Build(faces,canceled.Token);throw new Exception("Canceled preview completed");}catch(OperationCanceledException){check(true,"Preview: obsolete model build can be canceled");}
        try{B3DPreviewMesh.Build(new[]{new Triangle(new(float.NaN,0,0),b,c)});throw new Exception("Non-finite preview accepted");}catch(ArgumentException){check(true,"Preview: invalid coordinates rejected");}
    }

    static void TestStlImport(Action<bool,string> check)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".stl");
        void Reject(string reason)
        {
            try { StlEngine.Load(path); throw new Exception("STL accepted " + reason); }
            catch (InvalidDataException) { check(true, "STL rejects " + reason); }
        }
        try
        {
            const string stl = "solid A\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1e1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid A\n";
            File.WriteAllText(path, "\n\t" + stl + stl.Replace("1e1","20").ToUpperInvariant());
            var imported = StlEngine.Load(path);
            check(imported.Count == 2 && imported.Bounds().Max.X == 20,
                "STL imports multiple ASCII solids, leading whitespace and scientific notation");
            File.WriteAllText(path, stl.Replace("vertex 0 0 0\n","") +
                stl.Replace("vertex 1e1 0 0\nvertex 0 1 0\n",""));
            Reject("two incomplete facets whose combined vertex count is three");
            File.WriteAllText(path, stl.Replace("endsolid A",""));
            Reject("truncated final solid");
            File.WriteAllText(path, stl.Replace("1e1","NaN"));
            Reject("non-finite ASCII vertex");
            File.Delete(path);
            StlEngine.SaveBinary(imported, path);
            var bytes = File.ReadAllBytes(path);
            "solid"u8.CopyTo(bytes);
            File.WriteAllBytes(path, bytes);
            check(StlEngine.Load(path).Triangles.SequenceEqual(imported.Triangles),
                "STL binary header beginning with solid preserves facets");
            File.WriteAllBytes(path, bytes[..^1]);
            Reject("truncated binary facet");
        }
        finally { File.Delete(path); }
    }
}
