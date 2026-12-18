using System.IO;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.NativeSlicer;
using Clipper2Lib;

namespace B3D.SmartPrint.Modules.Supports;

// Bed-only support in slicing coordinates. The same inverse deformation as the
// part is applied afterwards. One empty layer separates each roof from the part.
public static class B3DBedSupports
{
    static PathsD Op(ClipType type, PathsD a, PathsD b) =>
        Clipper.BooleanOp(type, a, b, FillRule.NonZero, 5);
    static PathsD Offset(PathsD paths, double delta) =>
        Clipper.InflatePaths(paths, delta, JoinType.Round, EndType.Polygon, 2, 5);

    public static List<B3DLayerPath> Plan(SliceStack stack, double width, double angle,
        double pitch, CancellationToken token, bool dense = false)
    {
        if (!(width > 0 && angle > 0 && angle < 90 && pitch >= width && pitch <= 20))
            throw new ArgumentException("Skontroluj uhol previsu a rozstup podpier.");
        var count = stack.Layers.Count;
        var roofs = new PathsD[count];
        var previous = new PathsD();
        var blocked = new PathsD();
        double growth = stack.Height / Math.Tan(angle * Math.PI / 180);
        long vertices = 0;
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            var layer = stack.Layers[i];
            if (layer.OpenChains != 0) throw new InvalidDataException("Podpery vyžadujú uzavreté rezy.");
            var part = layer.ClosedContours.Count == 0 ? new PathsD() : B3DLayerPathPlanner.Normalize(layer, token);
            // The complete column must clear all geometry below the contact.
            var overhang = i < 2 ? new PathsD() : Op(ClipType.Difference, part, Offset(previous, growth));
            roofs[i] = overhang.Count == 0 ? new PathsD() :
                Op(ClipType.Difference, Op(ClipType.Intersection, part,
                    Offset(overhang, growth + width)), Offset(blocked, .25));
            vertices += roofs[i].Sum(r => (long)r.Count);
            if (vertices > 1000000) throw new InvalidDataException("Príliš zložitá geometria podpier.");
            blocked = Op(ClipType.Union, blocked, previous);
            previous = part;
        }
        var result = new List<B3DLayerPath>();
        var footprint = new PathsD();
        for (int i = count - 3; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            // Union successive narrow ledges before offsetting for bead width.
            var raw = Op(ClipType.Union, footprint, roofs[i+2]);
            var center = Offset(raw, -width/2);
            footprint = raw;
            if (center.Count == 0) continue;
            var contact = roofs[i+2];
            if (i+3 < count) contact = Op(ClipType.Union, contact, roofs[i+3]);
            contact = Op(ClipType.Intersection, center, contact);
            var body = Op(ClipType.Difference, center, contact);
            double z = stack.Layers[i].PrintZ;
            if (dense)
            {
                // All columns carry full infill. Keep the raster aligned through the stack.
                var role = contact.Count > 0 ? B3DPathRole.Interface : B3DPathRole.Support;
                B3DLayerPathPlanner.AddWalls(result, center, i, z, role);
                B3DLayerPathPlanner.Raster(result, Offset(center,-width/2), i, z, width, 0, role, token);
                continue;
            }
            B3DLayerPathPlanner.AddWalls(result, center, i, z, B3DPathRole.Support);
            B3DLayerPathPlanner.Raster(result, Offset(body,-width/2), i, z, i == 0 ? width : pitch,
                i%2*90, B3DPathRole.Support, token);
            B3DLayerPathPlanner.Raster(result, Offset(contact,-width/2), i, z, width,
                i%2*90, B3DPathRole.Interface, token);
        }
        return result.OrderBy(p => p.LayerIndex).ToList();
    }
}
