using Microsoft.Win32;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    StlModel? importedModel, activeModel;
    Point dragOrigin;
    MouseButton dragButton;
    Vector3D pan;
    Vector3 moveDelta;
    Point3D? moveStart;
    GeometryModel3D? partVisual;
    StlModel? transformBase;
    double yaw=38, pitch=27, zoom=1;
    Vector3 center=Vector3.Zero,modelMin,modelMax;
    MeshGeometry3D? cachedMesh;
    double bedWidth=256, bedDepth=256, bedHeight=256;

    void InitializeModelWorkspace()
    {
        DrawScene();
    }

    static float ReadFloat(TextBox input)
    {
        if(!float.TryParse(input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)||!float.IsFinite(value))
            throw new InvalidOperationException("Neplatná číselná hodnota: "+input.Text);
        return value;
    }

    static double ReadDouble(TextBox input,double min,double max,string label)
    {
        if(!double.TryParse(input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)||
           !double.IsFinite(value)||value<min||value>max)
            throw new InvalidOperationException($"{label}: povolený rozsah {min} až {max}.");
        return value;
    }

    void OpenModel(object sender,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{
            Filter="3D model (*.stl;*.3mf;*.step;*.stp)|*.stl;*.3mf;*.step;*.stp|STL|*.stl|3MF|*.3mf|STEP|*.step;*.stp"
        };
        if(d.ShowDialog()==true)LoadModelFile(d.FileName);
    }

    void ModelDragOver(object sender,DragEventArgs e)
    {
        e.Effects=DragDropEffects.None;
        if(e.Data.GetDataPresent(DataFormats.FileDrop) &&
           e.Data.GetData(DataFormats.FileDrop) is string[] files &&
           files.Length==1 && SupportedModelExtension(files[0]))
            e.Effects=DragDropEffects.Copy;
        e.Handled=true;
    }

    void ModelDrop(object sender,DragEventArgs e)
    {
        if(e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length!=1)return;
        LoadModelFile(files[0]);
    }

    static bool SupportedModelExtension(string path)
    {
        var ext=Path.GetExtension(path);
        return ext.Equals(".stl",StringComparison.OrdinalIgnoreCase)||
               ext.Equals(".3mf",StringComparison.OrdinalIgnoreCase)||
               ext.Equals(".step",StringComparison.OrdinalIgnoreCase)||
               ext.Equals(".stp",StringComparison.OrdinalIgnoreCase);
    }

    void LoadModelFile(string file)
    {
        try
        {
            if(!File.Exists(file))throw new FileNotFoundException("Model neexistuje.",file);
            var ext=Path.GetExtension(file).ToLowerInvariant();
            Status.Text="Načítavam model: "+Path.GetFileName(file);
            StlModel model=ext switch
            {
                ".stl" => StlEngine.Load(file),
                ".3mf" => ThreeMfEngine.Load(file),
                ".step" or ".stp" => throw new NotSupportedException(
                    "STEP import ešte nemá pripojený CAD kernel. B3D ho nebude predstierať konverziou. "+
                    "Pripravujeme samostatný OCCT/STEP modul."),
                _ => throw new InvalidDataException("Nepodporovaný formát.")
            };
            importedModel=model;
            activeModel=ext==".stl"?CenterOnBed(model):model;
            transformBase=activeModel;
            ModelName.Text=model.Name;
            ResetTransformFields();
            UpdateModel(resetZoom:true);
            Status.Text=$"Model načítaný: {model.Name} • {model.Count:N0} triangles";
        }
        catch(Exception ex)
        {
            Status.Text="Import modelu zlyhal.";
            MessageBox.Show(ex.Message,"B3D Model Import",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }

    void ResetTransformFields()
    {
        foreach(var t in new[]{MoveX,MoveY,MoveZ,RotX,RotY,RotZ})t.Text="0";
        ScaleModel.Text="1";
    }

    void TransformModel(object sender,RoutedEventArgs e)
    {
        if(importedModel is null)return;
        try
        {
            var baseMesh=transformBase??importedModel;var (lo,hi)=baseMesh.Bounds();var pivot=(lo+hi)*.5f;
            activeModel=baseMesh.Transform(-pivot,Vector3.Zero,1).Transform(
                pivot+new Vector3(ReadFloat(MoveX),ReadFloat(MoveY),ReadFloat(MoveZ)),
                new Vector3(ReadFloat(RotX),ReadFloat(RotY),ReadFloat(RotZ)),
                ReadFloat(ScaleModel));
            UpdateModel(resetZoom:false);
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Transformácia",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void ResetModel(object sender,RoutedEventArgs e)
    {
        if(importedModel is null)return;
        activeModel=CenterOnBed(importedModel);transformBase=activeModel;
        ResetTransformFields();
        UpdateModel(resetZoom:true);
    }

    void PlaceOnBed(object sender,RoutedEventArgs e)
    {
        if(activeModel is null)return;
        activeModel=activeModel.OnBed();transformBase=activeModel;ResetTransformFields();
        UpdateModel(resetZoom:false);
    }

    void MirrorX(object sender,RoutedEventArgs e)=>MirrorModel('X');
    void MirrorY(object sender,RoutedEventArgs e)=>MirrorModel('Y');
    void MirrorZ(object sender,RoutedEventArgs e)=>MirrorModel('Z');

    void MirrorModel(char axis)
    {
        if(activeModel is null)return;
        activeModel=activeModel.MirrorAxis(axis);transformBase=activeModel;ResetTransformFields();
        UpdateModel(resetZoom:false);
    }

    void SplitBodies(object sender,RoutedEventArgs e)
    {
        if(activeModel is null)return;
        try
        {
            var bodies=activeModel.SplitConnectedShells();
            if(bodies.Count<2){MessageBox.Show("Model obsahuje iba jedno prepojené sieťové telo.","Split Bodies");return;}
            var folder=new OpenFolderDialog{Title="Vyber cieľ pre rozdelené STL telá"};
            if(folder.ShowDialog()!=true)return;
            var output=Path.Combine(folder.FolderName,"B3D_split_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(output);
            foreach(var body in bodies)StlEngine.SaveBinary(body,Path.Combine(output,body.Name));
            Status.Text=$"Split Bodies: {bodies.Count} tiel → {output}";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Split Bodies",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void AnalyzeMesh(object sender,RoutedEventArgs e)
    {
        if(activeModel is null)return;
        try
        {
            var r=B3DMeshAnalysis.Analyze(activeModel);
            var text=$"Triangles: {r.Triangles:N0}\nSurface: {r.SurfaceAreaMm2:N2} mm²\n"+
                $"Signed volume: {r.SignedVolumeMm3:N2} mm³\nBoundary edges: {r.BoundaryEdges}\n"+
                $"Non-manifold edges: {r.NonManifoldEdges}\nDegenerate: {r.DegenerateTriangles}\n"+
                $"Watertight: {(r.IsWatertight?"YES":"NO")}";
            if(r.Warnings.Count>0)text+="\n\n"+string.Join("\n",r.Warnings);
            MessageBox.Show(text,"B3D Mesh Analysis");
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Mesh Analysis",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    async void PreviewSlices(object sender,RoutedEventArgs e)
    {
        if(activeModel is null){MessageBox.Show("Najprv načítaj model.");return;}
        if(activeModel.Count>300000){MessageBox.Show("Vývojový rez je zatiaľ obmedzený na 300 000 triangles.");return;}
        try
        {
            var model=activeModel;
            var h=ReadDouble(NativeLayerHeight,0.02,1.0,"Layer height");
            Status.Text="B3D Engine: počítam vrstvy...";
            var stack=await System.Threading.Tasks.Task.Run(()=>B3DSliceEngine.Slice(model,h,5000));
            MessageBox.Show($"Layers: {stack.Layers.Count:N0}\nClosed contours: {stack.Layers.Sum(x=>x.ClosedContours.Count):N0}\n"+
                $"Open chains: {stack.Layers.Sum(x=>x.OpenChains):N0}\nWarnings: {stack.Warnings.Count}",
                "B3D Layer Sections");
            Status.Text=$"B3D Engine: {stack.Layers.Count:N0} geometrických vrstiev.";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"B3D Layer Sections",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void ExportStl(object sender,RoutedEventArgs e)
    {
        if(activeModel is null)return;
        var d=new SaveFileDialog{Filter="STL|*.stl",FileName=Path.GetFileNameWithoutExtension(activeModel.Name)+"_B3D.stl"};
        if(d.ShowDialog()!=true)return;
        try
        {
            if(File.Exists(d.FileName))throw new IOException("B3D neprepíše existujúci súbor.");
            StlEngine.SaveBinary(activeModel,d.FileName);
            Status.Text="STL exportované: "+d.FileName;
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"STL export",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void ApplyBed(object sender,RoutedEventArgs e)
    {
        try
        {
            bedWidth=ReadDouble(BedX,20,2000,"Bed X");
            bedDepth=ReadDouble(BedY,20,2000,"Bed Y");
            bedHeight=ReadDouble(BedZ,20,3000,"Bed Z");
            DrawScene();
            Status.Text=$"Build volume: {bedWidth:0.#} × {bedDepth:0.#} × {bedHeight:0.#} mm";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Build plate",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void UpdateModel(bool resetZoom)
    {
        if(activeModel is null)return;
        var (min,max)=activeModel.Bounds();
        center=(min+max)*0.5f;modelMin=min;modelMax=max;
        ModelInfo.Text=$"{activeModel.Count:N0} triangles\n"+
            $"Size: {max.X-min.X:0.##} × {max.Y-min.Y:0.##} × {max.Z-min.Z:0.##} mm\n"+
            $"Min: {min.X:0.##}, {min.Y:0.##}, {min.Z:0.##}";
        if(resetZoom){zoom=1;pan=new();}
        cachedMesh=null;
        DrawScene();
    }

    void DrawScene()
    {
        var group=new Model3DGroup();partVisual=null;
        AddBuildPlate(group);
        if(activeModel is not null)AddPart(group);
        SceneVisual.Content=group;
        UpdateCamera();
    }

    void AddPart(Model3DGroup group)
    {
        if(activeModel is null)return;
        var tris=activeModel.Triangles;
        int stride=Math.Max(1,(int)Math.Ceiling(tris.Count/150000.0));
        if(cachedMesh is null)
        {
            var mesh=new MeshGeometry3D();
            for(int i=0;i<tris.Count;i+=stride)
            {
                var t=tris[i];int k=mesh.Positions.Count;
                mesh.Positions.Add(new Point3D(t.A.X,t.A.Y,t.A.Z));
                mesh.Positions.Add(new Point3D(t.B.X,t.B.Y,t.B.Z));
                mesh.Positions.Add(new Point3D(t.C.X,t.C.Y,t.C.Z));
                mesh.TriangleIndices.Add(k);mesh.TriangleIndices.Add(k+1);mesh.TriangleIndices.Add(k+2);
            }
            mesh.Freeze();cachedMesh=mesh;
        }
        var brush=new SolidColorBrush(Color.FromRgb(52,157,232));brush.Freeze();
        var material=new DiffuseMaterial(brush);material.Freeze();
        partVisual=new GeometryModel3D(cachedMesh,material){BackMaterial=material};group.Children.Add(partVisual);
        ModelViewLabel.Text=$"{cachedMesh.TriangleIndices.Count/3:N0} / {tris.Count:N0} triangles"+
            (stride>1?" • preview decimated":"")+" • L: orbit / R: XY / M: pan / wheel: zoom";
    }

    void AddBuildPlate(Model3DGroup group)
    {
        var plane=new MeshGeometry3D();
        plane.Positions.Add(new Point3D(0,0,-0.5));plane.Positions.Add(new Point3D(bedWidth,0,-0.5));
        plane.Positions.Add(new Point3D(bedWidth,bedDepth,-0.5));plane.Positions.Add(new Point3D(0,bedDepth,-0.5));
        foreach(var i in new[]{0,1,2,0,2,3})plane.TriangleIndices.Add(i);
        var plateBrush=new SolidColorBrush(Color.FromRgb(65,83,101));plateBrush.Freeze();
        var plateMat=new DiffuseMaterial(plateBrush);plateMat.Freeze();
        group.Children.Add(new GeometryModel3D(plane,plateMat){BackMaterial=plateMat});

        var grid=new MeshGeometry3D();
        void Line(double ax,double ay,double bx,double by,double width)
        {
            double dx=bx-ax,dy=by-ay,len=Math.Sqrt(dx*dx+dy*dy);if(len<1e-8)return;
            double px=-dy/len*width/2,py=dx/len*width/2;int k=grid.Positions.Count;
            grid.Positions.Add(new Point3D(ax+px,ay+py,0));grid.Positions.Add(new Point3D(ax-px,ay-py,0));
            grid.Positions.Add(new Point3D(bx+px,by+py,0));grid.Positions.Add(new Point3D(bx-px,by-py,0));
            foreach(var n in new[]{0,1,2,2,1,3})grid.TriangleIndices.Add(k+n);
        }
        for(double x=0;x<bedWidth;x+=10)Line(x,0,x,bedDepth,x%50==0?0.55:0.25);
        Line(bedWidth,0,bedWidth,bedDepth,0.65);
        for(double y=0;y<bedDepth;y+=10)Line(0,y,bedWidth,y,y%50==0?0.55:0.25);
        Line(0,bedDepth,bedWidth,bedDepth,0.65);
        var gridBrush=new SolidColorBrush(Color.FromRgb(155,191,218));gridBrush.Freeze();
        var gridMat=new DiffuseMaterial(gridBrush);gridMat.Freeze();
        group.Children.Add(new GeometryModel3D(grid,gridMat){BackMaterial=gridMat});
    }

    StlModel CenterOnBed(StlModel model)
    {
        var (min,max)=model.Bounds();
        return model.Transform(new Vector3((float)(bedWidth/2)-(min.X+max.X)/2,(float)(bedDepth/2)-(min.Y+max.Y)/2,-min.Z),Vector3.Zero,1);
    }
    void CenterModel(object sender,RoutedEventArgs e)
    {
        if(activeModel is null)return;
        activeModel=CenterOnBed(activeModel);transformBase=activeModel;ResetTransformFields();UpdateModel(true);
    }
    void UpdateCamera()
    {
        var min=Vector3.Zero;var max=new Vector3((float)bedWidth,(float)bedDepth,0);
        if(activeModel is not null){min=Vector3.Min(min,modelMin);max=Vector3.Max(max,modelMax);}
        // Fit plate and model together, including parts outside the plate.
        var mid=(min+max)*0.5f;
        var target=new Point3D(mid.X,mid.Y,mid.Z)+pan;
        double radius=Math.Max(1,(max-min).Length()/2);
        double aspect=Math.Max(.05,ModelViewport.ActualWidth/Math.Max(1,ModelViewport.ActualHeight));
        double hfov=ModelCamera.FieldOfView*Math.PI/180;
        double vfov=2*Math.Atan(Math.Tan(hfov/2)/aspect);
        double distance=radius/Math.Sin(Math.Min(hfov,vfov)/2)*1.1*zoom;
        double ya=yaw*Math.PI/180,pi=pitch*Math.PI/180;
        var position=target+new Vector3D(distance*Math.Cos(pi)*Math.Cos(ya),distance*Math.Cos(pi)*Math.Sin(ya),distance*Math.Sin(pi));
        ModelCamera.Position=position;
        ModelCamera.LookDirection=target-position;
        ModelCamera.UpDirection=new Vector3D(0,0,1);
        ModelCamera.NearPlaneDistance=Math.Max(.001,distance/10000);
        ModelCamera.FarPlaneDistance=distance+radius*8+3000;
    }
    Point3D? OnXY(Point mouse,double z)
    {
        if(ModelViewport.ActualWidth<1||ModelViewport.ActualHeight<1)return null;
        var forward=ModelCamera.LookDirection;forward.Normalize();
        var right=Vector3D.CrossProduct(forward,ModelCamera.UpDirection);right.Normalize();
        var up=Vector3D.CrossProduct(right,forward);
        double ratio=2*Math.Tan(ModelCamera.FieldOfView*Math.PI/360)/ModelViewport.ActualWidth;
        var ray=forward+right*((mouse.X-ModelViewport.ActualWidth/2)*ratio)-up*((mouse.Y-ModelViewport.ActualHeight/2)*ratio);
        if(Math.Abs(ray.Z)<1e-8)return null;
        double t=(z-ModelCamera.Position.Z)/ray.Z;
        return t>0?ModelCamera.Position+t*ray:null;
    }
    void FitModel(object sender,RoutedEventArgs e){zoom=1;pan=new();UpdateCamera();}
    void TopModel(object sender,RoutedEventArgs e){yaw=0;pitch=89;FitModel(sender,e);}
    void IsoModel(object sender,RoutedEventArgs e){yaw=45;pitch=35;FitModel(sender,e);}
    void ModelViewportSizeChanged(object sender,SizeChangedEventArgs e){if(ModelCamera is not null)UpdateCamera();}
    void ModelMouseDown(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))return;
        dragOrigin=e.GetPosition(ModelViewport);dragButton=e.ChangedButton;moveStart=null;moveDelta=Vector3.Zero;
        if(dragButton==MouseButton.Right)
        {
            if(activeModel is null||partVisual is null)return;
            moveStart=OnXY(dragOrigin,modelMin.Z);
            if(moveStart is null)return;
        }
        if(sender is UIElement surface&&surface.CaptureMouse()){e.Handled=true;}else moveStart=null;
    }
    void ModelMouseMove(object sender,MouseEventArgs e)
    {
        if(sender is not UIElement surface||!surface.IsMouseCaptured)return;
        var next=e.GetPosition(ModelViewport);var delta=next-dragOrigin;
        if(dragButton==MouseButton.Left)
        {yaw+=delta.X*.45;pitch=Math.Clamp(pitch+delta.Y*.45,5,89);UpdateCamera();}
        else if(dragButton==MouseButton.Middle)
        {
            var forward=ModelCamera.LookDirection;double dist=forward.Length;forward.Normalize();
            var right=Vector3D.CrossProduct(forward,ModelCamera.UpDirection);right.Normalize();
            var up=Vector3D.CrossProduct(right,forward);
            double scale=2*dist*Math.Tan(ModelCamera.FieldOfView*Math.PI/360)/Math.Max(1,ModelViewport.ActualWidth);
            pan+=(-right*delta.X+up*delta.Y)*scale;UpdateCamera();
        }
        else if(moveStart is Point3D start&&activeModel is not null&&partVisual is not null&&OnXY(next,modelMin.Z) is Point3D end)
        {
            var d=end-start;moveDelta=new((float)d.X,(float)d.Y,0);
            partVisual.Transform=new TranslateTransform3D(d.X,d.Y,0);
        }
        dragOrigin=next;e.Handled=true;
    }
    void ModelMouseUp(object sender,MouseButtonEventArgs e)
    {
        if(sender is not UIElement surface||!surface.IsMouseCaptured||e.ChangedButton!=dragButton)return;
        surface.ReleaseMouseCapture();
        if(dragButton==MouseButton.Right&&activeModel is not null&&moveDelta.LengthSquared()>1e-8)
        {
            activeModel=activeModel.Transform(moveDelta,Vector3.Zero,1);transformBase=activeModel;ResetTransformFields();UpdateModel(false);
        }
        moveStart=null;moveDelta=Vector3.Zero;e.Handled=true;
    }
    void ModelLostCapture(object sender,MouseEventArgs e)
    {
        if(partVisual is not null)partVisual.Transform=Transform3D.Identity;
        // Mouse-up releases capture synchronously, so retain delta until it commits.
    }
    void ModelMouseWheel(object sender,MouseWheelEventArgs e)
    {
        zoom=Math.Clamp(zoom*(e.Delta>0?0.86:1.16),0.08,30);
        UpdateCamera();e.Handled=true;
    }
}
