using System.IO;
using System.Numerics;
using B3D.SmartPrint.Modules.Nesting;

namespace B3D.SmartPrint.Core;

public static class BuildPlate
{
    public static StlModel SupportSample()
    {
        var cube = SampleCube();
        var reference = cube.Transform(Vector3.Zero, Vector3.Zero, .5f);
        var raised = cube.Transform(new Vector3(15,0,2), Vector3.Zero, .21f);
        return new() { Name = "Skúška podpier.stl", Triangles = reference.Triangles.Concat(raised.Triangles).ToList() };
    }

    public static StlModel SampleCube()
    {
        var triangles = new List<Triangle>();
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            triangles.Add(new(a, b, c));
            triangles.Add(new(a, c, d));
        }
        var x = 20 * Vector3.UnitX;
        var y = 20 * Vector3.UnitY;
        var z = 20 * Vector3.UnitZ;
        Face(Vector3.Zero, y, x+y, x);
        Face(z, x+z, x+y+z, y+z);
        Face(Vector3.Zero, x, x+z, z);
        Face(y, y+z, x+y+z, x+y);
        Face(Vector3.Zero, z, y+z, y);
        Face(x, x+y, x+y+z, x+z);
        return new() { Name = "Kocka 20 mm.stl", Triangles = triangles };
    }

    public static StlModel Center(StlModel model, double width, double depth)
    {
        var (min, max) = model.Bounds();
        return model.Transform(new Vector3((float)(width/2) - (min.X+max.X)/2,
            (float)(depth/2) - (min.Y+max.Y)/2, -min.Z), Vector3.Zero, 1);
    }

    public static StlModel Arrange(IReadOnlyList<StlModel> models, double width, double depth, double gap)
    {
        if (models.Count is < 1 or > 100 || !double.IsFinite(gap) || gap < 0.1 || gap > 100)
            throw new ArgumentException("Umiestni 1 až 100 dielov s medzerou od 0,1 do 100 mm.");
        if (models.Sum(m => (long)m.Count) > 2_000_000)
            throw new InvalidDataException("Spoločný model presahuje dva milióny trojuholníkov.");
        var bounds = models.Select(m => m.Bounds()).ToArray();
        var parts = bounds.Select((b, i) => new NestPart(i.ToString(), b.Max.X-b.Min.X, b.Max.Y-b.Min.Y)).ToArray();
        var plan = B3DNestingEngine.Pack(parts, width, depth, gap);
        if (plan.Unplaced.Count != 0)
            throw new InvalidDataException("Diely sa pri zvolenom rozstupe nezmestia na podložku.");
        var combined = new List<Triangle>(models.Sum(m => m.Count));
        foreach (var placement in plan.Placed)
        {
            var i = int.Parse(placement.Id);
            var position = new Vector3((float)placement.Xmm, (float)placement.Ymm, 0);
            combined.AddRange(models[i].Transform(position - bounds[i].Min, Vector3.Zero, 1).Triangles);
        }
        return Center(new StlModel { Name = $"Zostava ({models.Count} dielov).stl", Triangles = combined }, width, depth);
    }
}
