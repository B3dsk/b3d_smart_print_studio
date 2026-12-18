using System.Numerics;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.Supports;

public sealed record OrientationChoice(Vector3 Rotation, string Label, double BedArea, double OverhangArea, double ProtectedArea, B3DSupportAccessResult? SupportAccess=null)
{
    public string Summary => $"{Label}   •   previs {OverhangArea:F1}   •   podložka {BedArea:F1}   •   označená plocha v previse {ProtectedArea:F1} mm²"+(SupportAccess is {Available:true} a?$"\nUzavreté dutiny {a.EnclosedVoidVolumeMm3:F1} mm³ • riziko v dutinách {a.EnclosedRiskMm2:F1} mm²":SupportAccess is null?"":"\n"+SupportAccess.Note);
}

public static class B3DOrientationAnalysis
{
    // Six cardinal build directions. Facet areas are geometric estimates, independent of tessellation density.
    // The protected region includes coplanar faces with the same outward normal.
    public static IReadOnlyList<OrientationChoice> Compare(StlModel mesh, Triangle? selected, CancellationToken token = default, bool includeSupportAccess=false)
    {
        var (min, max) = mesh.Bounds();
        var directions = new (Vector3 Up, Vector3 Rotation, string Label, float Floor)[] {
            (Vector3.UnitZ, Vector3.Zero, "Pôvodná poloha", min.Z),
            (-Vector3.UnitZ, new(180,0,0), "Obrátiť", -max.Z),
            (Vector3.UnitY, new(90,0,0), "X +90°", min.Y),
            (-Vector3.UnitY, new(-90,0,0), "X −90°", -max.Y),
            (-Vector3.UnitX, new(0,90,0), "Y +90°", -max.X),
            (Vector3.UnitX, new(0,-90,0), "Y −90°", min.X)
        };
        Vector3 Normal(Triangle t) => Vector3.Cross(t.B-t.A, t.C-t.A);
        Vector3 planeNormal = selected is Triangle pick ? Vector3.Normalize(Normal(pick)) : Vector3.Zero;
        var results = new List<OrientationChoice>();
        B3DSupportAccessResult? unavailable=null;
        if(includeSupportAccess)
        {
            token.ThrowIfCancellationRequested();
            if(mesh.Count>100_000)
                unavailable=new(false,0,0,Array.Empty<B3DSupportAccessLayer>(),"Zredukuj sieť pod 100 000 trojuholníkov.");
            else
            {
                var topology=B3DMeshAnalysis.Analyze(mesh);
                if(!topology.IsWatertight||topology.InconsistentWindingEdges>0||topology.DegenerateTriangles>0)
                    unavailable=new(false,0,0,Array.Empty<B3DSupportAccessLayer>(),"Analýza dutín vyžaduje uzavretú a orientovanú sieť.");
            }
        }
        foreach (var direction in directions)
        {
            double bed = 0, overhang = 0, protectedArea = 0;
            for (int i = 0; i < mesh.Count; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                var t = mesh.Triangles[i];
                var cross = Normal(t);
                var magnitude = cross.Length();
                if (magnitude < 1e-8) continue;
                var normal = cross / magnitude;
                double down = -Vector3.Dot(normal, direction.Up);
                if (down < Math.Cos(Math.PI / 4)) continue;
                double area = magnitude * 0.5;
                bool OnBed(Vector3 point) => Vector3.Dot(point, direction.Up) <= direction.Floor + 0.001;
                if (OnBed(t.A) && OnBed(t.B) && OnBed(t.C)) { bed += area; continue; }
                overhang += area;
                if (selected is Triangle plane && Vector3.Dot(normal, planeNormal) > 0.99999 &&
                    new[] { t.A, t.B, t.C }.All(p => Math.Abs(Vector3.Dot(p - plane.A, planeNormal)) <= 0.01))
                    protectedArea += area;
            }
            B3DSupportAccessResult? access=unavailable;
            if(includeSupportAccess&&unavailable is null)
            {
                var oriented=mesh.Transform(Vector3.Zero,direction.Rotation,1).OnBed();
                var stack=B3DSliceEngine.Slice(oriented,0.5,5000,token);
                access=B3DSupportAccess.Analyze(stack,requestedCellMm:1,token:token);
            }
            results.Add(new(direction.Rotation, direction.Label, bed, overhang, protectedArea,access));
        }
        return results.OrderByDescending(c => c.BedArea > 0).ThenBy(c => c.ProtectedArea)
            .ThenBy(c => includeSupportAccess?(c.SupportAccess is {Available:true} a?a.EnclosedRiskMm2:double.PositiveInfinity):0)
            .ThenBy(c => c.OverhangArea).ThenByDescending(c => c.BedArea).ToArray();
    }
}
