using System.Diagnostics;
using System.Numerics;
using B3D.SmartPrint.Core;

static class MeshReductionRegression
{
    public static StlModel Sphere(int lat,int lon,Vector3 offset=default)
    {
        const float radius=40;var points=new Vector3[(lat-1)*lon];
        for(int i=1;i<lat;i++)for(int j=0;j<lon;j++)
        {double theta=Math.PI*i/lat,phi=2*Math.PI*j/lon;points[(i-1)*lon+j]=offset+new Vector3((float)(radius*Math.Sin(theta)*Math.Cos(phi)),(float)(radius*Math.Sin(theta)*Math.Sin(phi)),(float)(radius*Math.Cos(theta)));}
        Vector3 P(int i,int j)=>points[i*lon+(j%lon)];var tris=new List<Triangle>();
        var north=offset+new Vector3(0,0,radius);var south=offset+new Vector3(0,0,-radius);
        for(int j=0;j<lon;j++)
        {
            tris.Add(new(north,P(0,j),P(0,j+1)));tris.Add(new(south,P(lat-2,j+1),P(lat-2,j)));
            for(int i=0;i<lat-2;i++){tris.Add(new(P(i,j),P(i+1,j),P(i+1,j+1)));tris.Add(new(P(i,j),P(i+1,j+1),P(i,j+1)));}
        }
        return new StlModel{Name="Synthetic_Sphere.stl",Triangles=tris};
    }
    public static void Run(Action<bool,string> check)
    {
        var source=Sphere(36,72);var original=source.Triangles.ToArray();
        check(B3DMeshAnalysis.Analyze(source).IsWatertight,"Reduction: closed oriented source sphere");
        check(B3DMeshReducer.Target(1_389_078,10)==138908,"Reduction: target count calculated from percentage");
        var result=B3DMeshReducer.Reduce(source,500);var report=B3DMeshAnalysis.Analyze(result.Model);
        check(result.Model.Count==500&&result.TargetReached,"Reduction: exact achievable target count");
        check(report.IsWatertight&&report.DegenerateTriangles==0&&report.InconsistentWindingEdges==0,"Reduction: output stays closed without invalid faces or winding");
        check(source.Triangles.SequenceEqual(original),"Reduction: original geometry remains untouched");
        check(result.AreaChangePercent<0&&result.VolumeChangePercent.HasValue&&Math.Abs(result.VolumeChangePercent.Value)<8,"Reduction: actual geometric change reported");
        var unchanged=B3DMeshReducer.Reduce(source,source.Count);
        check(unchanged.Model.Triangles.SequenceEqual(original)&&!ReferenceEquals(unchanged.Model.Triangles,source.Triangles),"Reduction: 100 percent retained gives an independent exact copy");
        var odd=B3DMeshReducer.Reduce(Sphere(12,24),101);
        check(odd.Model.Count>=101&&!odd.TargetReached,"Reduction: unreachable odd target reports real count honestly");
        var one=Sphere(16,32);var two=Sphere(16,32,new Vector3(150,0,0));
        var shells=new StlModel{Name="Separate shells",Triangles=one.Triangles.Concat(two.Triangles).ToList()};
        var separate=B3DMeshReducer.Reduce(shells,300).Model;
        check(separate.SplitConnectedShells().Count==2&&B3DMeshAnalysis.Analyze(separate).IsWatertight,"Reduction: separate shells stay separate and closed");
        var torusFaces=new List<Triangle>();
        Vector3 T(int i,int j){double u=2*Math.PI*(i%48)/48,v=2*Math.PI*(j%24)/24;return new((float)((30+8*Math.Cos(v))*Math.Cos(u)),(float)((30+8*Math.Cos(v))*Math.Sin(u)),(float)(8*Math.Sin(v)));}
        for(int i=0;i<48;i++)for(int j=0;j<24;j++){torusFaces.Add(new(T(i,j),T(i+1,j),T(i+1,j+1)));torusFaces.Add(new(T(i,j),T(i+1,j+1),T(i,j+1)));}
        var torus=B3DMeshReducer.Reduce(new StlModel{Name="Torus",Triangles=torusFaces},300).Model;
        var ti=B3DPreviewMesh.Build(torus.Triangles);var te=new HashSet<(int,int)>();
        for(int i=0;i<ti.Indices.Length;i+=3)for(int k=0;k<3;k++){int a=ti.Indices[i+k],b=ti.Indices[i+(k+1)%3];te.Add((Math.Min(a,b),Math.Max(a,b)));}
        check(B3DMeshAnalysis.Analyze(torus).IsWatertight&&ti.Positions.Length-te.Count+torus.Count==0,"Reduction: torus hole retained (closed genus-one mesh)");
        using(var stop=new CancellationTokenSource())
        {
            try{B3DMeshReducer.Reduce(source,100,stop.Token,new SyncProgress(p=>{if(p.Percent>20&&p.Percent<90)stop.Cancel();}));throw new Exception("Mid-reduction cancellation ignored");}
            catch(OperationCanceledException){check(source.Triangles.SequenceEqual(original),"Reduction: cancellation after partial work leaves original untouched");}
        }
        var bad=new StlModel{Name="Duplicate",Triangles=one.Triangles.Concat(new[]{one.Triangles[0]}).ToList()};
        try{B3DMeshReducer.Reduce(bad,100);throw new Exception("Invalid mesh accepted");}catch(InvalidOperationException){check(true,"Reduction: duplicate/nonmanifold input rejected");}
        using var canceled=new CancellationTokenSource();canceled.Cancel();
        try{B3DMeshReducer.Reduce(source,500,canceled.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){check(source.Triangles.SequenceEqual(original),"Reduction: cancellation preserves source");}
        var grid=new List<Triangle>();
        for(int x=0;x<10;x++)for(int y=0;y<10;y++){var p=new Vector3(x,y,0);grid.Add(new(p,p+Vector3.UnitX,p+new Vector3(1,1,0)));grid.Add(new(p,p+new Vector3(1,1,0),p+Vector3.UnitY));}
        var open=new StlModel{Name="Open patch",Triangles=grid};var patch=B3DMeshReducer.Reduce(open,100);
        check(patch.Model.Count<open.Count&&B3DMeshAnalysis.Analyze(patch.Model).BoundaryEdges==40&&patch.VolumeChangePercent is null,"Reduction: open boundary retained; no false solid volume");
    }
    public static void Stress(Action<bool,string> check)
    {
        var source=Sphere(512,1359);Console.WriteLine("STRESS source: "+source.Count);var watch=Stopwatch.StartNew();int last=-1;
        var result=B3DMeshReducer.Reduce(source,100000,progress:new SyncProgress(p=>
        {int step=(int)p.Percent/10;if(step!=last){last=step;Console.WriteLine($"STRESS {p.Percent:0}% • {p.Triangles} triangles • {watch.Elapsed.TotalSeconds:0.0}s");}}));
        check(source.Count==1_388_898,"Stress: realistic 1.39-million-face closed input");
        check(result.Model.Count==100000&&result.TargetReached,"Stress: full reduction reaches nonplanar 100000-face limit");
        check(B3DMeshAnalysis.Analyze(result.Model).IsWatertight,"Stress: reduced large mesh remains watertight");
        Console.WriteLine($"STRESS DONE: {source.Count} -> {result.Model.Count}, {watch.Elapsed.TotalSeconds:0.0}s, volume change {result.VolumeChangePercent:0.###}%");
    }
    sealed class SyncProgress(Action<B3DReductionProgress> action):IProgress<B3DReductionProgress>{public void Report(B3DReductionProgress p)=>action(p);}
}
