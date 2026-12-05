using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.NativeSlicer;

// FIRST-PASS, INDEPENDENT B3D 2D PATH PLANNER. Supports strictly convex, single-island
// closed cross sections only. It explicitly refuses holes, concave/island layers and
// open/non-manifold geometry rather than emitting dangerously incomplete paths.
public enum B3DPathRole { OuterWall, InnerWall, SolidInfill, SparseInfill }
public sealed record B3DLayerPathSettings(
    double LineWidthMm, int WallCount, int BottomSolidLayers, int TopSolidLayers,
    double SparseLineSpacingMm, double SolidLineSpacingMm,
    double SparseAngleDegrees, bool AlternateAngle)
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
        if (!double.IsFinite(SparseAngleDegrees)) throw new ArgumentOutOfRangeException(nameof(SparseAngleDegrees));
    }
}

public sealed record B3DLayerPath(B3DPathRole Role, int LayerIndex, double Z,
    IReadOnlyList<PathPoint> Points, double LengthMm);
public sealed record B3DLayerPreview(IReadOnlyList<B3DLayerPath> Paths, IReadOnlyList<string> Warnings,
    int LayerCount, bool ManufacturingReady);

public static class B3DLayerPathPlanner
{
    const double Eps = 1e-7;
    static double Cross(PathPoint a, PathPoint b) => a.X*b.Y-a.Y*b.X;
    static PathPoint Minus(PathPoint a, PathPoint b) => new(a.X-b.X,a.Y-b.Y);
    static PathPoint Plus(PathPoint a, PathPoint b) => new(a.X+b.X,a.Y+b.Y);
    static PathPoint Scale(PathPoint a,double scale) => new(a.X*scale,a.Y*scale);
    static double Length(PathPoint a) => Math.Sqrt(a.X*a.X+a.Y*a.Y);
    static double Area(IReadOnlyList<PathPoint> p)
    {
        double a=0;
        for(var i=0;i<p.Count;i++)a+=Cross(p[i],p[(i+1)%p.Count]);
        return a*0.5;
    }
    static PathPoint[] Clean(IReadOnlyList<SlicePoint> input)
    {
        var list=new List<PathPoint>();
        foreach(var p in input)
        {
            if(!double.IsFinite(p.X) || !double.IsFinite(p.Y))throw new InvalidDataException("Invalid polygon coordinates.");
            var candidate=new PathPoint(p.X,p.Y);
            if(list.Count==0 || Length(Minus(candidate,list[^1]))>Eps)list.Add(candidate);
        }
        if(list.Count>1 && Length(Minus(list[0],list[^1]))<=Eps)list.RemoveAt(list.Count-1);
        bool changed=true;
        while(changed && list.Count>=3)
        {
            changed=false;
            for(int i=0;i<list.Count;i++)
            {
                var prev=list[(i-1+list.Count)%list.Count];var at=list[i];var next=list[(i+1)%list.Count];
                var first=Minus(at,prev);var second=Minus(next,at);
                if(Length(first)<Eps || Length(second)<Eps ||
                    (Math.Abs(Cross(first,second)) <= 1e-8*Length(first)*Length(second) &&
                     first.X*second.X+first.Y*second.Y > 0))
                {list.RemoveAt(i);changed=true;break;}
            }
        }
        return list.ToArray();
    }
    static bool IsStrictlyConvex(PathPoint[] polygon)
    {
        if(polygon.Length<3)return false;
        var sign=Math.Sign(Area(polygon));
        if(sign==0)return false;
        for(var i=0;i<polygon.Length;i++)
        {
            var a=Minus(polygon[(i+1)%polygon.Length],polygon[i]);
            var b=Minus(polygon[(i+2)%polygon.Length],polygon[(i+1)%polygon.Length]);
            if(Cross(a,b)*sign < -Eps)return false;
        }
        return true;
    }
    static PathPoint[]? OffsetConvex(PathPoint[] polygon,double distance)
    {
        if(distance<0 || !double.IsFinite(distance))throw new ArgumentOutOfRangeException(nameof(distance));
        var orientation=Math.Sign(Area(polygon));
        var lines=new (PathPoint P,PathPoint D)[polygon.Length];
        for(int i=0;i<polygon.Length;i++)
        {
            var a=polygon[i];var d=Minus(polygon[(i+1)%polygon.Length],a);
            double len=Length(d);
            if(len<=Eps)return null;
            var inside=new PathPoint(-orientation*d.Y/len,orientation*d.X/len);
            lines[i]=(Plus(a,Scale(inside,distance)),d);
        }
        var result=new PathPoint[polygon.Length];
        for(int i=0;i<polygon.Length;i++)
        {
            var before=lines[(i-1+lines.Length)%lines.Length];var current=lines[i];
            double denom=Cross(before.D,current.D);
            if(Math.Abs(denom)<Eps)return null;
            double t=Cross(Minus(current.P,before.P),current.D)/denom;
            result[i]=Plus(before.P,Scale(before.D,t));
            if(!double.IsFinite(result[i].X)||!double.IsFinite(result[i].Y))return null;
        }
        if(Area(result)*orientation<=1e-8)return null;
        for(var i=0;i<polygon.Length;i++)
        {
            var edge=Minus(polygon[(i+1)%polygon.Length],polygon[i]);
            var required=distance*Length(edge);
            foreach(var v in result)
                if(Cross(edge,Minus(v,polygon[i]))*orientation < required-1e-6)return null;
        }
        return result;
    }
    static void AddClosed(List<B3DLayerPath> result,PathPoint[] polygon,int layer,double z,B3DPathRole role)
    {
        var points=new PathPoint[polygon.Length+1];Array.Copy(polygon,points,polygon.Length);points[^1]=points[0];
        double distance=0;
        for(int i=1;i<points.Length;i++)distance+=Length(Minus(points[i],points[i-1]));
        result.Add(new(role,layer,z,points,distance));
    }
    static void Raster(List<B3DLayerPath> paths,PathPoint[] polygon,int layer,double z,
        double spacing,double angle,B3DPathRole role,CancellationToken cancellation)
    {
        double rad=(angle%360)*Math.PI/180,cos=Math.Cos(rad),sin=Math.Sin(rad);
        var poly=polygon.Select(p=>new PathPoint(p.X*cos+p.Y*sin,-p.X*sin+p.Y*cos)).ToArray();
        double low=poly.Min(p=>p.Y),high=poly.Max(p=>p.Y);
        int rows=checked((int)Math.Ceiling((high-low)/spacing));
        if(rows>200000)throw new InvalidDataException("Preview scanline limit exceeded.");
        for(int row=0;row<rows;row++)
        {
            cancellation.ThrowIfCancellationRequested();
            var y=low+(row+0.5)*spacing;
            var xs=new List<double>();
            for(int j=0;j<poly.Length;j++)
            {
                var a=poly[j];var b=poly[(j+1)%poly.Length];
                if((a.Y<=y&&b.Y>y)||(b.Y<=y&&a.Y>y))
                    xs.Add(a.X+(y-a.Y)*(b.X-a.X)/(b.Y-a.Y));
            }
            xs.Sort();
            // The final centered scanline can legitimately land just outside the polygon
            // when the span is not an exact multiple of spacing. Vertex touches may also
            // produce numerically duplicated crossings. Both cases are safe to normalize.
            if(xs.Count==0)continue;
            var unique=new List<double>(xs.Count);
            foreach(var x in xs)
                if(unique.Count==0 || Math.Abs(x-unique[^1])>Eps)unique.Add(x);
            if(unique.Count==0)continue;
            if(unique.Count!=2)
                throw new InvalidDataException($"Unsafe scanline intersection count for convex path: {unique.Count}.");
            if(unique[1]-unique[0]<=Eps)continue;
            var first=(row%2==0)?unique[0]:unique[1];var second=(row%2==0)?unique[1]:unique[0];
            PathPoint Unrotate(double x)=>new(x*cos-y*sin,x*sin+y*cos);
            paths.Add(new(role,layer,z,new[]{Unrotate(first),Unrotate(second)},Math.Abs(second-first)));
        }
    }
    public static B3DLayerPreview Plan(SliceStack slices,B3DLayerPathSettings settings,
        CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(slices);ArgumentNullException.ThrowIfNull(settings);
        settings.Validate(slices.Height);
        if(slices.Layers.Count>20000)throw new InvalidDataException("Too many layers.");
        var output=new List<B3DLayerPath>();var warnings=new List<string>(slices.Warnings);
        for(int i=0;i<slices.Layers.Count;i++)
        {
            cancellation.ThrowIfCancellationRequested();var layer=slices.Layers[i];
            if(layer.OpenChains!=0 || layer.ClosedContours.Count!=1)
            {
                warnings.Add($"Layer {i+1}: single closed contour required; layer skipped.");continue;
            }
            var polygon=Clean(layer.ClosedContours[0]);
            if(!IsStrictlyConvex(polygon))
            {
                warnings.Add($"Layer {i+1}: non-convex or invalid polygon; layer skipped.");continue;
            }
            var initialCount=output.Count;
            for(int wall=0;wall<settings.WallCount;wall++)
            {
                var path=OffsetConvex(polygon,(wall+0.5)*settings.LineWidthMm);
                if(path is null){warnings.Add($"Layer {i+1}: wall #{wall+1} would collapse; walls stopped.");break;}
                AddClosed(output,path,i,layer.Z,wall==0?B3DPathRole.OuterWall:B3DPathRole.InnerWall);
            }
            if(output.Count==initialCount)continue;
            var inner=OffsetConvex(polygon,(settings.WallCount+0.5)*settings.LineWidthMm);
            if(inner is null){warnings.Add($"Layer {i+1}: no safe internal fill region.");continue;}
            var full=i<settings.BottomSolidLayers || i>=slices.Layers.Count-settings.TopSolidLayers;
            var spacing=full?settings.SolidLineSpacingMm:settings.SparseLineSpacingMm;
            var angle=settings.SparseAngleDegrees+(settings.AlternateAngle && i%2==1?90.0:0.0);
            Raster(output,inner,i,layer.Z,spacing,angle,full?B3DPathRole.SolidInfill:B3DPathRole.SparseInfill,cancellation);
            if(output.Count>200_000)throw new InvalidDataException("Preview path limit exceeded.");
        }
        warnings.Add("DEVELOPMENT PREVIEW ONLY: complex meshes, firmware, extrusion, supports and travel are not validated. Manufacturing G-code is disabled.");
        return new B3DLayerPreview(output,warnings,slices.Layers.Count,false);
    }
}
