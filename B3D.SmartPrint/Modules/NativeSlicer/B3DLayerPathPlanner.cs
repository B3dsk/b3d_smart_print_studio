using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using B3D.SmartPrint.Core;
using Clipper2Lib;

namespace B3D.SmartPrint.Modules.NativeSlicer;

// B3D preview planner with Clipper2 polygon normalization and offsets.
// Even-odd nesting defines holes independently of incoming mesh winding.
// This module does not emit manufacturing G-code.
public enum B3DPathRole { OuterWall, InnerWall, SolidInfill, SparseInfill, Support, Interface }
public sealed record B3DLayerPathSettings(
    double LineWidthMm, int WallCount, int BottomSolidLayers, int TopSolidLayers,
    double SparseLineSpacingMm, double SolidLineSpacingMm,
    double SparseAngleDegrees, bool AlternateAngle, double InfillOverlapMm=0)
{
    public void Validate(double layerHeightMm)
    {
        if (!double.IsFinite(layerHeightMm) || layerHeightMm < 0.02 || layerHeightMm > 1.0)
            throw new ArgumentOutOfRangeException(nameof(layerHeightMm));
        if (!double.IsFinite(LineWidthMm) || LineWidthMm < 0.1 || LineWidthMm > 2.5)
            throw new ArgumentOutOfRangeException(nameof(LineWidthMm));
        if (layerHeightMm > LineWidthMm * 0.8)
            throw new ArgumentException("Layer height exceeds experimental line-width limit.");
        if (WallCount < 1 || WallCount > 20) throw new ArgumentOutOfRangeException(nameof(WallCount));
        if (BottomSolidLayers < 0 || TopSolidLayers < 0 || BottomSolidLayers > 100 || TopSolidLayers > 100)
            throw new ArgumentOutOfRangeException(nameof(BottomSolidLayers));
        if (!double.IsFinite(SparseLineSpacingMm) || SparseLineSpacingMm < LineWidthMm || SparseLineSpacingMm > 100)
            throw new ArgumentOutOfRangeException(nameof(SparseLineSpacingMm));
        if (!double.IsFinite(SolidLineSpacingMm) || SolidLineSpacingMm < LineWidthMm * 0.8 || SolidLineSpacingMm > LineWidthMm * 1.2)
            throw new ArgumentOutOfRangeException(nameof(SolidLineSpacingMm));
        if(!double.IsFinite(InfillOverlapMm)||InfillOverlapMm<0||InfillOverlapMm>LineWidthMm*0.5)throw new ArgumentOutOfRangeException(nameof(InfillOverlapMm));
        if (!double.IsFinite(SparseAngleDegrees)) throw new ArgumentOutOfRangeException(nameof(SparseAngleDegrees));
    }
}

public sealed record B3DLayerPath(B3DPathRole Role, int LayerIndex, double Z,
    IReadOnlyList<PathPoint> Points, double LengthMm);
public sealed record B3DLayerPreview(IReadOnlyList<B3DLayerPath> Paths, IReadOnlyList<string> Warnings,
    int LayerCount, bool ManufacturingReady);

public sealed record B3DPlanningProgress(int CompletedLayers, int TotalLayers);

public static class B3DLayerPathPlanner
{
    const double Eps = 1e-7;
    const int Precision = 5;
    const int MaxPaths = 600_000;

    internal static PathsD Normalize(SliceLayer layer, CancellationToken cancellation)
    {
        var input = new PathsD();
        var totalVertices = 0;
        foreach (var contour in layer.ClosedContours)
        {
            cancellation.ThrowIfCancellationRequested();
            if (contour.Count < 4 || contour[0] != contour[^1])
                throw new InvalidDataException("Contour is not explicitly closed.");
            var path = new PathD();
            foreach (var p in contour)
            {
                if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X)>1_000_000 || Math.Abs(p.Y)>1_000_000)
                    throw new InvalidDataException("Invalid or excessive polygon coordinates.");
                if (path.Count==0 || Math.Abs(path[^1].x-p.X)>Eps || Math.Abs(path[^1].y-p.Y)>Eps)
                    path.Add(new PointD(p.X,p.Y));
            }
            if (path.Count>1) path.RemoveAt(path.Count-1);
            path=Clipper.TrimCollinear(path, Precision);
            totalVertices+=path.Count;
            if (path.Count<3 || Math.Abs(Clipper.Area(path))<1e-8)
                throw new InvalidDataException("Degenerate polygon.");
            if (totalVertices>20_000) throw new InvalidDataException("Preview vertex limit exceeded.");
            input.Add(path);
        }
        // Resolve winding, nesting, concavity and island topology before offsetting.
        return Clipper.BooleanOp(ClipType.Union, input, null, FillRule.EvenOdd, Precision);
    }

    static PathsD Inset(PathsD region, double distance) =>
        Clipper.InflatePaths(region,-distance,JoinType.Miter,EndType.Polygon,2.0,Precision);

    static void AddPath(List<B3DLayerPath> paths, IReadOnlyList<PathPoint> points,
        int layer,double z,B3DPathRole role)
    {
        if (paths.Count>=MaxPaths) throw new InvalidDataException("Viac než 600 000 dráh. Skús väčšiu výšku vrstvy alebo redšiu výplň.");
        double length=0;
        for (int i=1;i<points.Count;i++)
            length+=Math.Sqrt(Math.Pow(points[i].X-points[i-1].X,2)+Math.Pow(points[i].Y-points[i-1].Y,2));
        if (length>Eps) paths.Add(new(role,layer,z,points,length));
    }

    internal static void AddWalls(List<B3DLayerPath> output, PathsD region,int layer,double z,B3DPathRole role)
    {
        foreach (var ring in region)
        {
            if (ring.Count<3) continue;
            var points=ring.Select(p=>new PathPoint(p.x,p.y)).ToList();
            points.Add(points[0]);
            AddPath(output,points,layer,z,role);
        }
    }

    internal static void Raster(List<B3DLayerPath> paths, PathsD region,int layer,double z,
        double spacing,double angle,B3DPathRole role,CancellationToken cancellation)
    {
        if (region.Count==0) return;
        double rad=(angle%360)*Math.PI/180,cos=Math.Cos(rad),sin=Math.Sin(rad);
        var rings=region.Select(r=>r.Select(p=>new PathPoint(p.x*cos+p.y*sin,-p.x*sin+p.y*cos)).ToArray()).ToArray();
        double low=rings.Min(r=>r.Min(p=>p.Y)), high=rings.Max(r=>r.Max(p=>p.Y));
        int rows=checked((int)Math.Ceiling((high-low)/spacing));
        if(rows>200_000) throw new InvalidDataException("Preview scanline limit exceeded.");
        for(int row=0;row<rows;row++)
        {
            cancellation.ThrowIfCancellationRequested();
            double y=low+(row+0.5)*spacing;
            if(y>=high) break;
            var xs=new List<double>();
            foreach (var ring in rings)
            for(int j=0;j<ring.Length;j++)
            {
                var a=ring[j];var b=ring[(j+1)%ring.Length];
                if((a.Y<=y&&b.Y>y)||(b.Y<=y&&a.Y>y))
                    xs.Add(a.X+(y-a.Y)*(b.X-a.X)/(b.Y-a.Y));
            }
            xs.Sort();
            if(xs.Count%2!=0) throw new InvalidDataException("Unpaired scanline intersections.");
            // Pair crossings across ALL rings: gaps and holes never receive fill segments.
            for(int offset=0;offset<xs.Count;offset+=2)
            {
                // Reverse the order of the intervals too. Otherwise the nozzle
                // jumps across a hole and back again on every odd row.
                int pair = row%2==0 ? offset : xs.Count - 2 - offset;
                double a=xs[pair],b=xs[pair+1];
                if(b-a<=Eps) continue;
                if(row%2!=0) (a,b)=(b,a);
                PathPoint Unrotate(double x)=>new(x*cos-y*sin,x*sin+y*cos);
                AddPath(paths,new[]{Unrotate(a),Unrotate(b)},layer,z,role);
            }
        }
    }

    public static B3DLayerPreview Plan(SliceStack slices,B3DLayerPathSettings settings,
        CancellationToken cancellation=default,IProgress<B3DPlanningProgress>? progress=null)
    {
        ArgumentNullException.ThrowIfNull(slices);ArgumentNullException.ThrowIfNull(settings);
        settings.Validate(slices.Height);
        if(slices.Layers.Count>20_000) throw new InvalidDataException("Too many layers.");
        var output=new List<B3DLayerPath>();var warnings=new List<string>(slices.Warnings);
        var regions=new PathsD?[slices.Layers.Count];
        PathsD Region(int index)
        {
            cancellation.ThrowIfCancellationRequested();
            if(index<0 || index>=slices.Layers.Count) return new PathsD();
            if(regions[index] is not null) return regions[index]!;
            var source=slices.Layers[index];
            return regions[index]=source.OpenChains!=0 || source.ClosedContours.Count==0
                ? new PathsD() : Normalize(source,cancellation);
        }
        PathsD Op(ClipType operation, PathsD a, PathsD b) =>
            Clipper.BooleanOp(operation,a,b,FillRule.NonZero,Precision);
        progress?.Report(new(0,slices.Layers.Count));
        for(int i=0;i<slices.Layers.Count;i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var layer=slices.Layers[i];
            if (!double.IsFinite(layer.Z)) throw new InvalidDataException("Invalid layer Z.");
            if(layer.OpenChains!=0 || layer.ClosedContours.Count==0)
                warnings.Add($"Layer {i+1}: closed, non-branching contours required; layer skipped.");
            else
            {
                var region=Region(i);
                if(region.Count==0) warnings.Add($"Layer {i+1}: empty polygon region after normalization; layer skipped.");
                else
                {
                    if(region.Count != layer.ClosedContours.Count)
                        warnings.Add($"Layer {i+1}: intersecting or collapsed contours changed the number of rings.");
                    for(int wall=0;wall<settings.WallCount;wall++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var inset=Inset(region,(wall+0.5)*settings.LineWidthMm);
                        if(inset.Count==0)
                        { warnings.Add($"Layer {i+1}: wall #{wall+1} would collapse; walls stopped.");break; }
                        if(inset.Count != region.Count)
                            warnings.Add($"Layer {i+1}: wall #{wall+1} split or collapsed a feature.");
                        AddWalls(output,inset,i,layer.Z,wall==0?B3DPathRole.OuterWall:B3DPathRole.InnerWall);
                    }
                    var inner=Inset(region,(settings.WallCount+0.5)*settings.LineWidthMm-settings.InfillOverlapMm);
                    var angle=settings.SparseAngleDegrees+(settings.AlternateAngle && i%2==1?90:0);
                    if(inner.Count==0) warnings.Add($"Layer {i+1}: no internal fill region.");
                    else if(settings.SparseLineSpacingMm==settings.SolidLineSpacingMm)
                    {
                        // One continuous raster prevents doubled lines and gaps where a
                        // top/bottom skin meets a fully dense core.
                        Raster(output,inner,i,layer.Z,settings.SolidLineSpacingMm,angle,B3DPathRole.SolidInfill,cancellation);
                    }
                    else
                    {
                        // A point is internal only when it remains covered through ALL
                        // requested adjacent layers. This finds ledges, hole roofs and
                        // new islands, rather than marking only the ends of the stack.
                        var coveredBelow=inner;
                        for(int depth=1;depth<=settings.BottomSolidLayers && coveredBelow.Count>0;depth++)
                            coveredBelow=Op(ClipType.Intersection,coveredBelow,Region(i-depth));
                        var coveredAbove=inner;
                        for(int depth=1;depth<=settings.TopSolidLayers && coveredAbove.Count>0;depth++)
                            coveredAbove=Op(ClipType.Intersection,coveredAbove,Region(i+depth));
                        var bottom=Op(ClipType.Difference,inner,coveredBelow);
                        var top=Op(ClipType.Difference,inner,coveredAbove);
                        var solid=Op(ClipType.Union,bottom,top);
                        var sparse=Op(ClipType.Difference,inner,solid);
                        Raster(output,solid,i,layer.Z,settings.SolidLineSpacingMm,angle,B3DPathRole.SolidInfill,cancellation);
                        Raster(output,sparse,i,layer.Z,settings.SparseLineSpacingMm,angle,B3DPathRole.SparseInfill,cancellation);
                    }
                }
            }
            progress?.Report(new(i+1,slices.Layers.Count));
        }
        cancellation.ThrowIfCancellationRequested();
        warnings.Add("DEVELOPMENT PREVIEW: no extrusion, travel, retraction, supports or firmware validation. Solid regions use adjacent layer coverage; bridges and supporting structures are not validated. Manufacturing G-code is disabled.");
        return new(output,warnings,slices.Layers.Count,false);
    }
}
