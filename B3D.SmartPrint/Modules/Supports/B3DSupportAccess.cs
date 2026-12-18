using B3D.SmartPrint.Core;
using Clipper2Lib;

namespace B3D.SmartPrint.Modules.Supports;

public sealed record B3DSupportAccessLayer(int LayerIndex,double AccessibleRiskMm2,double EnclosedRiskMm2);
public sealed record B3DSupportAccessResult(bool Available,double CellSizeMm,double EnclosedVoidVolumeMm3,
    IReadOnlyList<B3DSupportAccessLayer> Layers,string Note)
{
    public double AccessibleRiskMm2=>Layers.Sum(l=>l.AccessibleRiskMm2);
    public double EnclosedRiskMm2=>Layers.Sum(l=>l.EnclosedRiskMm2);
}

// Samples air in the COMPLETE part, not just layers printed so far.
// 6-connected exterior flood distinguishes enclosed voids from exterior-connected air.
// Connectivity is a geometric proxy, not a removable-support or tool-clearance proof.
public static class B3DSupportAccess
{
    const int Budget=2_000_000;
    public static B3DSupportAccessResult Analyze(SliceStack stack,double angleDegrees=45,
        double requestedCellMm=0.5,CancellationToken token=default)
    {
        if(!double.IsFinite(requestedCellMm)||requestedCellMm<0.1||requestedCellMm>10||
            !double.IsFinite(angleDegrees)||angleDegrees<=0||angleDegrees>=90)throw new ArgumentOutOfRangeException();
        B3DSupportAccessResult Unavailable(string reason)=>new(false,0,0,Array.Empty<B3DSupportAccessLayer>(),reason);
        if(stack.Layers.Count==0||stack.Layers.Any(l=>l.OpenChains!=0))
            return Unavailable("Neúplné rezy – dostupnosť dutín sa nedá vyhodnotiť.");
        double minX=double.PositiveInfinity,minY=minX,maxX=double.NegativeInfinity,maxY=maxX;
        foreach(var layer in stack.Layers)foreach(var contour in layer.ClosedContours)foreach(var p in contour)
        {
            token.ThrowIfCancellationRequested();
            minX=Math.Min(minX,p.X);minY=Math.Min(minY,p.Y);maxX=Math.Max(maxX,p.X);maxY=Math.Max(maxY,p.Y);
        }
        if(!double.IsFinite(minX)||!double.IsFinite(maxX)||maxX<=minX||maxY<=minY)
            return Unavailable("Prázdne rezy.");
        int nz=stack.Layers.Count+2;
        double cell=requestedCellMm;
        int nx,ny;
        long vertexCount=stack.Layers.Sum(l=>l.ClosedContours.Sum(c=>(long)c.Count));
        while(true)
        {
            token.ThrowIfCancellationRequested();
            double w=Math.Ceiling((maxX-minX)/cell)+2,h=Math.Ceiling((maxY-minY)/cell)+2;
            if(w*h*nz<=Budget&&h*vertexCount<=100_000_000){nx=(int)w;ny=(int)h;break;}
            cell*=1.25;
            if(cell>10)return Unavailable("Prekročený rozpočet analýzy dutín.");
        }
        double x0=minX-cell*0.5,y0=minY-cell*0.5;
        int plane=nx*ny;
        var grid=new byte[plane*nz]; // 0 air, 1 material, 2 exterior air.
        var regions=new PathsD[stack.Layers.Count];
        // Rasterize by even-odd crossings on horizontal sample rows. Holes retain air.
        void Raster(PathsD paths,Action<int,int> visit)
        {
            var crossings=new List<double>();
            for(int y=1;y<ny-1;y++)
            {
                token.ThrowIfCancellationRequested();crossings.Clear();double py=y0+y*cell;
                foreach(var ring in paths)
                for(int i=0;i<ring.Count;i++)
                {
                    var a=ring[i];var b=ring[(i+1)%ring.Count];
                    if((a.y>py)!=(b.y>py))crossings.Add(a.x+(py-a.y)*(b.x-a.x)/(b.y-a.y));
                }
                crossings.Sort();
                for(int i=1;i<crossings.Count;i+=2)
                {
                    int start=Math.Max(1,(int)Math.Ceiling((crossings[i-1]-x0)/cell));
                    int end=Math.Min(nx-2,(int)Math.Ceiling((crossings[i]-x0)/cell)-1);
                    for(int x=start;x<=end;x++)visit(x,y);
                }
            }
        }
        for(int i=0;i<regions.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            regions[i]=Clipper.BooleanOp(ClipType.Union,new PathsD(stack.Layers[i].ClosedContours.Select(
                c=>new PathD(c.Select(p=>new PointD(p.X,p.Y))))),null,FillRule.EvenOdd,5);
            int z=i+1;Raster(regions[i],(x,y)=>grid[z*plane+y*nx+x]=1);
        }
        // Padding surrounds the complete object; one corner reaches every outer boundary.
        var queue=new Queue<int>();grid[0]=2;queue.Enqueue(0);
        void Flood(int id){if(grid[id]==0){grid[id]=2;queue.Enqueue(id);}}
        while(queue.Count>0)
        {
            token.ThrowIfCancellationRequested();int id=queue.Dequeue(),x=id%nx,y=id/nx%ny,z=id/plane;
            if(x>0)Flood(id-1);if(x+1<nx)Flood(id+1);
            if(y>0)Flood(id-nx);if(y+1<ny)Flood(id+nx);
            if(z>0)Flood(id-plane);if(z+1<nz)Flood(id+plane);
        }
        double volume=0;var metrics=new List<B3DSupportAccessLayer>();double cellArea=cell*cell;
        for(int i=0;i<regions.Length;i++)
        {
            token.ThrowIfCancellationRequested();int count=0;
            for(int j=0;j<plane;j++)if(grid[(i+1)*plane+j]==0)count++;
            volume+=count*cellArea*stack.Layers[i].ThicknessMm;
            if(i==0)continue;
            double growth=stack.Height/Math.Tan(angleDegrees*Math.PI/180);
            var supported=Clipper.InflatePaths(regions[i-1],growth,JoinType.Round,EndType.Polygon,2,5);
            var missing=Clipper.BooleanOp(ClipType.Difference,regions[i],supported,FillRule.NonZero,5);
            int accessible=0,enclosed=0;
            Raster(missing,(x,y)=>
            {
                byte below=grid[i*plane+y*nx+x];
                if(below==2)accessible++;else if(below==0)enclosed++;
            });
            if(accessible+enclosed>0)metrics.Add(new(i,accessible*cellArea,enclosed*cellArea));
        }
        return new(true,cell,volume,metrics,
            "Vzorkovaná konektivita vzduchu v celom modeli; malé otvory môžu uniknúť rozlíšeniu. Vonkajšie spojenie nepreukazuje vyberateľnosť podpier. Plochy sú súčty cez vrstvy, nie objem podpier.");
    }
}
