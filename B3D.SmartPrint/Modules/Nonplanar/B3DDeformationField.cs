using System;
using System.IO;
using System.Numerics;
using System.Threading;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.Nonplanar;

// Monotonic 3-axis deformation. X and Y are unchanged; the bed remains Z=0.
// Physical Z = flat Z - smoothstep(flat Z / transition) * offset(X,Y).
public sealed class B3DDeformationField
{
    readonly double[,] values;
    public double MinX {get;}
    public double MinY {get;}
    public double StepX {get;}
    public double StepY {get;}
    public double TransitionMm {get;}
    public int CountX=>values.GetLength(0);
    public int CountY=>values.GetLength(1);
    public double MaximumOffsetMm {get;}
    public double GradientBound {get;}
    public double MinimumJacobian=>1-1.5*MaximumOffsetMm/TransitionMm;

    public B3DDeformationField(double minX,double minY,double stepX,double stepY,
        double transitionMm,double[,] offsets)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        if(!double.IsFinite(minX)||!double.IsFinite(minY)||!double.IsFinite(stepX)||!double.IsFinite(stepY)||
            stepX<=0||stepY<=0||!double.IsFinite(transitionMm)||transitionMm<=0||
            offsets.GetLength(0)<2||offsets.GetLength(1)<2||offsets.GetLength(0)>129||offsets.GetLength(1)>129)
            throw new ArgumentException("Invalid deformation grid.");
        MinX=minX;MinY=minY;StepX=stepX;StepY=stepY;TransitionMm=transitionMm;
        values=(double[,])offsets.Clone();
        double maximum=0,gradient=0;
        foreach(var value in values)
        {
            if(!double.IsFinite(value)||value<0||value>1000)throw new ArgumentException("Invalid field offset.");
            maximum=Math.Max(maximum,value);
        }
        for(int x=0;x<CountX-1;x++)for(int y=0;y<CountY-1;y++)
        {
            // The gradient of a bilinear patch is bounded by its four corner gradients.
            var dx0=(values[x+1,y]-values[x,y])/StepX;
            var dx1=(values[x+1,y+1]-values[x,y+1])/StepX;
            var dy0=(values[x,y+1]-values[x,y])/StepY;
            var dy1=(values[x+1,y+1]-values[x+1,y])/StepY;
            foreach(var dx in new[]{dx0,dx1})foreach(var dy in new[]{dy0,dy1})
                gradient=Math.Max(gradient,Math.Sqrt(dx*dx+dy*dy));
        }
        MaximumOffsetMm=maximum;GradientBound=gradient;
        if(MinimumJacobian<0.2)throw new ArgumentException("Field would collapse/invert layers; increase transition height or reduce offset.");
    }
    public double Offset(double x,double y)
    {
        if(!double.IsFinite(x)||!double.IsFinite(y))throw new ArgumentException("Invalid query coordinates.");
        var gx=Math.Clamp((x-MinX)/StepX,0,CountX-1);
        var gy=Math.Clamp((y-MinY)/StepY,0,CountY-1);
        int ix=Math.Min(CountX-2,(int)gx),iy=Math.Min(CountY-2,(int)gy);
        double tx=gx-ix,ty=gy-iy;
        return (1-ty)*((1-tx)*values[ix,iy]+tx*values[ix+1,iy])+
            ty*((1-tx)*values[ix,iy+1]+tx*values[ix+1,iy+1]);
    }
    public double PhysicalZ(double x,double y,double flatZ)
    {
        if(!double.IsFinite(flatZ)||flatZ<0)throw new ArgumentOutOfRangeException(nameof(flatZ));
        double t=Math.Clamp(flatZ/TransitionMm,0,1);
        return flatZ-t*t*(3-2*t)*Offset(x,y);
    }
    public double FlattenZ(double x,double y,double physicalZ)
    {
        if(!double.IsFinite(physicalZ)||physicalZ<0)throw new ArgumentOutOfRangeException(nameof(physicalZ));
        double low=physicalZ,high=physicalZ+Offset(x,y);
        for(int i=0;i<50;i++)
        {
            var mid=(low+high)*0.5;
            if(PhysicalZ(x,y,mid)>physicalZ)high=mid;else low=mid;
        }
        return (low+high)*0.5;
    }
    public Vector3 Flatten(Vector3 p)=>new(p.X,p.Y,(float)FlattenZ(p.X,p.Y,Math.Max(0,p.Z)));

    // Uniform refinement preserves matching edge vertices; no adaptive T-junctions.
    public StlModel FlattenMesh(StlModel source,double toleranceMm=0.02,int triangleLimit=300_000,
        CancellationToken cancellation=default)
    {
        if(!double.IsFinite(toleranceMm)||toleranceMm<=0||toleranceMm>0.2||triangleLimit<4)
            throw new ArgumentOutOfRangeException(nameof(toleranceMm));
        var triangles=source.Triangles;
        for(int depth=0;depth<=7;depth++)
        {
            cancellation.ThrowIfCancellationRequested();
            if(triangles.Count>triangleLimit)throw new InvalidDataException("Nonplanar mesh refinement limit exceeded.");
            bool refine=false;
            foreach(var tri in triangles)
            {
                cancellation.ThrowIfCancellationRequested();
                var a=Flatten(tri.A);var b=Flatten(tri.B);var c=Flatten(tri.C);
                bool Edge(Vector3 p,Vector3 q,Vector3 fp,Vector3 fq)=>
                    (MaximumOffsetMm>0 && new Vector2(p.X-q.X,p.Y-q.Y).Length()>Math.Min(StepX,StepY)) ||
                    Math.Abs(Flatten((p+q)*0.5f).Z-(fp.Z+fq.Z)*0.5)>toleranceMm;
                if(Edge(tri.A,tri.B,a,b)||Edge(tri.B,tri.C,b,c)||Edge(tri.C,tri.A,c,a)||
                    Math.Abs(Flatten((tri.A+tri.B+tri.C)/3).Z-(a.Z+b.Z+c.Z)/3)>toleranceMm)
                {refine=true;break;}
            }
            if(!refine)return new StlModel{Name=source.Name,Triangles=triangles.ConvertAll(t=>new Triangle(Flatten(t.A),Flatten(t.B),Flatten(t.C)))};
            if(depth==7||triangles.Count>triangleLimit/4)
                throw new InvalidDataException("Deformation tolerance not achieved within mesh budget; plan rejected.");
            var next=new System.Collections.Generic.List<Triangle>(triangles.Count*4);
            foreach(var tri in triangles)
            {
                cancellation.ThrowIfCancellationRequested();
                var ab=(tri.A+tri.B)*0.5f;var bc=(tri.B+tri.C)*0.5f;var ca=(tri.C+tri.A)*0.5f;
                next.Add(new(tri.A,ab,ca));next.Add(new(ab,tri.B,bc));next.Add(new(ca,bc,tri.C));next.Add(new(ab,bc,ca));
            }
            triangles=next;
        }
        throw new InvalidDataException("Deformation did not converge.");
    }
}
