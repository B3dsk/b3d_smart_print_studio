using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace B3D.SmartPrint.Core;

public sealed record B3DReductionProgress(double Percent,int Triangles,string Stage);
public sealed record B3DReductionResult(StlModel Model,int OriginalCount,int TargetCount,bool TargetReached,
    double AreaChangePercent,double? VolumeChangePercent,int BoundaryEdges);

// Restricted QEM edge contraction: manifold link test, face orientation checks,
// duplicate-face rejection, fixed boundary vertices. Does not merge separate shells.
public static class B3DMeshReducer
{
    struct Face
    {
        public int A,B,C;public bool Alive;
        public Face(int a,int b,int c){A=a;B=b;C=c;Alive=true;}
        public bool Has(int v)=>A==v||B==v||C==v;
        public int Map(int v,int from,int to)=>v==from?to:v;
    }
    readonly record struct Edge(int A,int B,int VersionA,int VersionB);
    readonly record struct FaceKey(int A,int B,int C)
    {
        public static FaceKey Of(int a,int b,int c)
        {if(a>b)(a,b)=(b,a);if(b>c)(b,c)=(c,b);if(a>b)(a,b)=(b,a);return new(a,b,c);}
    }
    struct Quadric
    {
        public double XX,XY,XZ,XW,YY,YZ,YW,ZZ,ZW,WW;
        public void Plane(Vector3 n,double d)
        {XX+=n.X*(double)n.X;XY+=n.X*(double)n.Y;XZ+=n.X*(double)n.Z;XW+=n.X*d;YY+=n.Y*(double)n.Y;YZ+=n.Y*(double)n.Z;YW+=n.Y*d;ZZ+=n.Z*(double)n.Z;ZW+=n.Z*d;WW+=d*d;}
        public static Quadric operator +(Quadric a,Quadric b)=>new(){XX=a.XX+b.XX,XY=a.XY+b.XY,XZ=a.XZ+b.XZ,XW=a.XW+b.XW,YY=a.YY+b.YY,YZ=a.YZ+b.YZ,YW=a.YW+b.YW,ZZ=a.ZZ+b.ZZ,ZW=a.ZW+b.ZW,WW=a.WW+b.WW};
        public double Cost(Vector3 p)=>Math.Max(0,XX*p.X*p.X+2*XY*p.X*p.Y+2*XZ*p.X*p.Z+2*XW*p.X+YY*p.Y*p.Y+2*YZ*p.Y*p.Z+2*YW*p.Y+ZZ*p.Z*p.Z+2*ZW*p.Z+WW);
    }
    public static int Target(int original,double keepPercent)
    {
        if(original<1||!double.IsFinite(keepPercent)||keepPercent<=0||keepPercent>100)throw new ArgumentOutOfRangeException(nameof(keepPercent));
        return Math.Min(original,Math.Max(4,(int)Math.Ceiling(original*keepPercent/100)));
    }
    public static B3DReductionResult Reduce(StlModel source,int target,CancellationToken token=default,IProgress<B3DReductionProgress>? progress=null)
    {
        ArgumentNullException.ThrowIfNull(source);token.ThrowIfCancellationRequested();
        if(source.Count==0||target<1||target>source.Count)throw new ArgumentOutOfRangeException(nameof(target));
        if(target==source.Count)return new(new StlModel{Name=source.Name,Triangles=source.Triangles.ToList()},source.Count,target,true,0,null,-1);
        progress?.Report(new(0,source.Count,"Indexovanie celej siete"));
        var indexed=B3DPreviewMesh.Build(source.Triangles,token);var positions=indexed.Positions;
        var faces=new Face[source.Count];var incident=new HashSet<int>?[positions.Length];var quadrics=new Quadric[positions.Length];
        var alive=new bool[positions.Length];Array.Fill(alive,true);var versions=new int[positions.Length];
        for(int i=0;i<faces.Length;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();
            if((i&65535)==0)progress?.Report(new(3+4.0*i/faces.Length,source.Count,"Príprava plôch a vrcholov"));
            int a=indexed.Indices[i*3],b=indexed.Indices[i*3+1],c=indexed.Indices[i*3+2];faces[i]=new(a,b,c);
            var cross=Vector3.Cross(positions[b]-positions[a],positions[c]-positions[a]);
            if(!float.IsFinite(cross.LengthSquared()))throw new ArgumentException("Excessive mesh coordinates.");
            if(a==b||b==c||a==c||cross.LengthSquared()<1e-20)throw new InvalidOperationException("Sieť obsahuje degenerované plochy. Najprv ju oprav; redukcia nemení chybný vstup naslepo.");
            var n=Vector3.Normalize(cross);double d=-(double)n.X*positions[a].X-(double)n.Y*positions[a].Y-(double)n.Z*positions[a].Z;
            foreach(int v in new[]{a,b,c}){(incident[v]??=new()).Add(i);quadrics[v].Plane(n,d);}
        }
        var locked=new bool[positions.Length];
        progress?.Report(new(8,source.Count,"Kontrola spojenia a orientácie plôch"));
        int boundary=CheckTopology(faces,positions,locked,token);
        var before=Measure(source.Triangles);
        var occupied=new HashSet<Vector3>(positions);
        var queue=new PriorityQueue<Edge,double>();int current=source.Count,collapses=0;
        var neighbors=new HashSet<int>();var otherNeighbors=new HashSet<int>();var shared=new List<int>(2);var affected=new HashSet<int>();var keys=new HashSet<FaceKey>();
        Vector3 Candidate(int a,int b,out double cost)
        {
            var q=quadrics[a]+quadrics[b];var best=positions[a];cost=q.Cost(best);
            var p=positions[b];double next=q.Cost(p);if(next<cost){best=p;cost=next;}
            p=(positions[a]+positions[b])*.5f;next=q.Cost(p);if(next<=cost){best=p;cost=next;}
            return best;
        }
        void Push(int a,int b)
        {
            if(a==b||!alive[a]||!alive[b]||locked[a]||locked[b])return;
            if(a>b)(a,b)=(b,a);
            Candidate(a,b,out double cost);
            // Stable short-edge preference when several coplanar edges have zero QEM cost.
            cost+=Vector3.DistanceSquared(positions[a],positions[b])*1e-12;
            if(double.IsFinite(cost))queue.Enqueue(new(a,b,versions[a],versions[b]),cost);
        }
        void Neighbors(int v,HashSet<int> set)
        {
            set.Clear();if(incident[v] is null)return;
            foreach(int f in incident[v]!)
            {var t=faces[f];if(!t.Alive)continue;if(t.A!=v)set.Add(t.A);if(t.B!=v)set.Add(t.B);if(t.C!=v)set.Add(t.C);}
        }
        void RebuildQueue()
        {
            queue.Clear();
            for(int a=0;a<positions.Length;a++)
            {
                if((a&2047)==0)token.ThrowIfCancellationRequested();
                if(!alive[a]||locked[a])continue;Neighbors(a,neighbors);
                foreach(int b in neighbors)if(a<b)Push(a,b);
            }
        }
        progress?.Report(new(10,current,"Príprava hrán na redukciu"));RebuildQueue();
        int atLastRebuild=current;long popped=0;
        while(current>target)
        {
            if((++popped&2047)==0)token.ThrowIfCancellationRequested();
            if(!queue.TryDequeue(out var edge,out _))
            {
                if(current==atLastRebuild)break;
                atLastRebuild=current;RebuildQueue();continue;
            }
            int a=edge.A,b=edge.B;
            if(!alive[a]||!alive[b]||versions[a]!=edge.VersionA||versions[b]!=edge.VersionB)continue;
            shared.Clear();foreach(int f in incident[a]!)if(faces[f].Alive&&faces[f].Has(b))shared.Add(f);
            if(shared.Count!=2||current-2<target)continue; // Closed interior edge only; never punch a boundary hole.
            Neighbors(a,neighbors);Neighbors(b,otherNeighbors);
            var common=neighbors.Where(v=>v!=a&&v!=b&&otherNeighbors.Contains(v)).ToArray();
            if(common.Length!=2)continue;
            var opposite=new HashSet<int>();foreach(int f in shared){var t=faces[f];foreach(int v in new[]{t.A,t.B,t.C})if(v!=a&&v!=b)opposite.Add(v);}
            if(!opposite.SetEquals(common))continue;
            Vector3 destination=Candidate(a,b,out _);
            if(occupied.Contains(destination)&&destination!=positions[a]&&destination!=positions[b])continue;
            affected.Clear();affected.UnionWith(incident[a]!);affected.UnionWith(incident[b]!);keys.Clear();bool valid=true;
            foreach(int f in affected)
            {
                var t=faces[f];if(!t.Alive||t.Has(a)&&t.Has(b))continue;
                int x=t.A==b?a:t.A,y=t.B==b?a:t.B,z=t.C==b?a:t.C;
                if(x==y||y==z||x==z||!keys.Add(FaceKey.Of(x,y,z))){valid=false;break;}
                var oldNormal=Vector3.Cross(positions[t.B]-positions[t.A],positions[t.C]-positions[t.A]);
                Vector3 P(int v)=>v==a?destination:positions[v];
                var normal=Vector3.Cross(P(y)-P(x),P(z)-P(x));
                double oldSize=oldNormal.Length(),size=normal.Length();
                if(size<1e-10||size<oldSize*1e-6||Vector3.Dot(oldNormal,normal)<.2*oldSize*size){valid=false;break;}
            }
            if(!valid)continue;
            // Removal/reinsertion updates every incident face, not a sampled subset.
            foreach(int f in affected)
            {
                var t=faces[f];if(!t.Alive)continue;
                incident[t.A]!.Remove(f);incident[t.B]!.Remove(f);incident[t.C]!.Remove(f);
                if(t.Has(a)&&t.Has(b)){t.Alive=false;faces[f]=t;current--;continue;}
                if(t.A==b)t.A=a;if(t.B==b)t.B=a;if(t.C==b)t.C=a;faces[f]=t;
                incident[t.A]!.Add(f);incident[t.B]!.Add(f);incident[t.C]!.Add(f);
            }
            occupied.Remove(positions[a]);occupied.Remove(positions[b]);occupied.Add(destination);
            positions[a]=destination;quadrics[a]+=quadrics[b];alive[b]=false;incident[b]=null;versions[a]++;versions[b]++;collapses++;
            Neighbors(a,neighbors);foreach(int v in neighbors)Push(a,v);
            if((collapses&1023)==0)
            {
                progress?.Report(new(15+75.0*(source.Count-current)/Math.Max(1,source.Count-target),current,"Zlučovanie hrán • kontrola povrchu"));
                if(queue.Count>Math.Max(10000,current*8)){atLastRebuild=current;RebuildQueue();}
            }
        }
        token.ThrowIfCancellationRequested();progress?.Report(new(92,current,"Záverečná kontrola siete"));
        int finalBoundary=CheckTopology(faces,positions,null,token);
        if(finalBoundary!=boundary)throw new InvalidOperationException("Redukcia zmenila počet otvorených hrán; výsledok bol odmietnutý.");
        var result=new List<Triangle>(current);
        foreach(var t in faces)if(t.Alive)result.Add(new(positions[t.A],positions[t.B],positions[t.C]));
        var after=Measure(result);
        var model=new StlModel{Name=System.IO.Path.GetFileNameWithoutExtension(source.Name)+"_reduced.stl",Triangles=result};
        token.ThrowIfCancellationRequested();progress?.Report(new(100,current,"Redukcia dokončená"));
        return new(model,source.Count,target,current<=target,before.Area>0?(after.Area/before.Area-1)*100:0,
            boundary==0&&Math.Abs(before.Volume)>1e-9?(after.Volume/before.Volume-1)*100:null,boundary);
    }
    static int CheckTopology(Face[] faces,Vector3[] positions,bool[]? boundaryVertices,CancellationToken token)
    {
        var edges=new Dictionary<(int A,int B),(int Count,int Sum)>();var unique=new HashSet<FaceKey>();
        void Add(int a,int b)
        {int lo=Math.Min(a,b),hi=Math.Max(a,b);var key=(lo,hi);edges.TryGetValue(key,out var e);edges[key]=(e.Count+1,e.Sum+(a<b?1:-1));}
        for(int i=0;i<faces.Length;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();var t=faces[i];if(!t.Alive)continue;
            if(t.A==t.B||t.B==t.C||t.A==t.C||Vector3.Cross(positions[t.B]-positions[t.A],positions[t.C]-positions[t.A]).LengthSquared()<1e-20||!unique.Add(FaceKey.Of(t.A,t.B,t.C)))
                throw new InvalidOperationException("Sieť obsahuje degenerované alebo duplicitné plochy.");
            Add(t.A,t.B);Add(t.B,t.C);Add(t.C,t.A);
        }
        int count=0,edgeIndex=0;
        foreach(var pair in edges)
        {
            if((++edgeIndex&4095)==0)token.ThrowIfCancellationRequested();
            if(pair.Value.Count>2||pair.Value.Count==2&&pair.Value.Sum!=0)throw new InvalidOperationException("Sieť má non-manifold hrany alebo nesúhlasnú orientáciu. Najprv ju oprav.");
            if(pair.Value.Count==1){count++;if(boundaryVertices is not null){boundaryVertices[pair.Key.A]=true;boundaryVertices[pair.Key.B]=true;}}
        }
        return count;
    }
    static (double Area,double Volume) Measure(IReadOnlyList<Triangle> triangles)
    {
        var origin=triangles[0].A;double area=0,volume=0;
        foreach(var t in triangles)
        {
            area+=Vector3.Cross(t.B-t.A,t.C-t.A).Length()*.5;
            var a=t.A-origin;var b=t.B-origin;var c=t.C-origin;
            volume+=((double)a.X*((double)b.Y*c.Z-(double)b.Z*c.Y)+(double)a.Y*((double)b.Z*c.X-(double)b.X*c.Z)+(double)a.Z*((double)b.X*c.Y-(double)b.Y*c.X))/6;
        }
        return (area,volume);
    }
}
