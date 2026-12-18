using System;
using System.Buffers.Binary;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.Nonplanar;

public static class B3DNonplanarReport
{
    // Canonical ordered float vertex stream, independent of STL headers and filenames.
    public static string Fingerprint(StlModel model)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> bytes=stackalloc byte[12];
        foreach(var t in model.Triangles)foreach(var p in new[]{t.A,t.B,t.C})
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes,p.X);
            BinaryPrimitives.WriteSingleLittleEndian(bytes[4..],p.Y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes[8..],p.Z);
            hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public static string ToJson(B3DNonplanarResult result)=>JsonSerializer.Serialize(new {
        Schema="b3d.nonplanar.report.v1",EngineVersion=typeof(B3DNonplanarPlanner).Assembly.GetName().Version?.ToString(),
        CreatedUtc=DateTimeOffset.UtcNow,SourceName=result.InputName,SourceMeshSha256=result.InputMeshSha256,
        result.Settings,result.LayerCount,result.WarpedTriangleCount,PathCount=result.Paths.Count,
        PointCount=result.Paths.Sum(p=>p.Points.Count),result.MinimumLayerMm,result.MaximumLayerMm,
        Deformation=new{result.Field.MaximumOffsetMm,result.Field.GradientBound,result.Field.MinimumJacobian,
            result.Field.CountX,result.Field.CountY,result.Field.TransitionMm},
        SupportAccess=result.SupportAccess,PlanarGeometricProxy=result.PlanarRisk,DeformedGeometricProxy=result.DeformedRisk,
        MetricCaveat="Area sum in different slicing spaces; not support volume, savings, or proof of printability.",
        result.Issues,result.ManufacturingReady,result.SupportEliminationVerified
    },new JsonSerializerOptions {WriteIndented=true});
}
