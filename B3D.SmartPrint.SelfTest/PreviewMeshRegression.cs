using System.Numerics;
using B3D.SmartPrint.Core;

static class PreviewMeshRegression
{
    public static void Run(Action<bool,string> check)
    {
        var a=new Vector3(0,0,0);var b=new Vector3(10,0,0);var c=new Vector3(10,10,0);var d=new Vector3(0,10,0);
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
}
