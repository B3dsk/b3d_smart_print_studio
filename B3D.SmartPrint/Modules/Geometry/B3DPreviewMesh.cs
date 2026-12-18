using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace B3D.SmartPrint.Core;

// Exact vertex indexing, not triangle sampling. Every input face is retained.
public sealed record B3DPreviewMeshData(Vector3[] Positions,int[] Indices);
public static class B3DPreviewMesh
{
    public static B3DPreviewMeshData Build(IReadOnlyList<Triangle> triangles,CancellationToken token=default)
    {
        var vertices=new List<Vector3>();var indices=new int[checked(triangles.Count*3)];
        var lookup=new Dictionary<Vector3,int>();
        int Vertex(Vector3 point)
        {
            if(!float.IsFinite(point.X)||!float.IsFinite(point.Y)||!float.IsFinite(point.Z))throw new ArgumentException("Non-finite preview vertex.");
            if(lookup.TryGetValue(point,out int index))return index;
            index=vertices.Count;lookup.Add(point,index);vertices.Add(point);return index;
        }
        for(int i=0;i<triangles.Count;i++)
        {
            if((i&4095)==0)token.ThrowIfCancellationRequested();
            var t=triangles[i];indices[i*3]=Vertex(t.A);indices[i*3+1]=Vertex(t.B);indices[i*3+2]=Vertex(t.C);
        }
        token.ThrowIfCancellationRequested();return new(vertices.ToArray(),indices);
    }
}
