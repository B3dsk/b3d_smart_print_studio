using Microsoft.Win32;
using System.Globalization;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Numerics;
using System.Windows.Input;
using B3D.SmartPrint.Core;
namespace B3D.SmartPrint;
public partial class MainWindow : Window {

 StlModel? importedModel, activeModel;
 Point dragOrigin;
 MouseButton dragButton;
 Vector3D modelPan;
 Point3D? moveStart;
 Vector3 dragDelta;
 double bedWidth=200,bedDepth=200;
 readonly List<GeometryModel3D> partVisuals=new();
 double yaw=38, pitch=27, zoom=1;
 bool focusPart;
 MeshGeometry3D? cachedMesh;
 Vector3 previewMin,previewMax;
 System.Threading.CancellationTokenSource? modelPreviewCancellation;
 void ExportStl(object sender,RoutedEventArgs e){if(activeModel is null)return;var d=new SaveFileDialog{Filter="STL|*.stl",FileName=Path.GetFileNameWithoutExtension(activeModel.Name)+"_B3D.stl"};if(d.ShowDialog()!=true)return;try{StlEngine.SaveBinary(activeModel,d.FileName);Status.Text="STL uložené (nový súbor): "+d.FileName;}catch(Exception ex){MessageBox.Show(ex.Message,"STL export",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 async void UpdateModel()
 {
   if(activeModel is null)return;
   ClearComparison();
   MeshStatus.Text="Kontrolujem geometriu…";
   ModelHint.Visibility=Visibility.Collapsed;
   ModelTab.IsSelected = true;
   UseActiveMesh.IsChecked=true;
   modelPreviewCancellation?.Cancel();
   using var cancellation=new System.Threading.CancellationTokenSource();modelPreviewCancellation=cancellation;
   nativePreviewCancellation?.Cancel();npCancellation?.Cancel();InvalidatePrintPreview();
   BambuSameModel.IsChecked=false;
   MeshInputChanged();
   var model=activeModel;var (min,max)=model.Bounds();previewMin=min;previewMax=max;
   ModelName.Text=model.Name;
   ModelInfo.Text=$"{max.X-min.X:0.##} × {max.Y-min.Y:0.##} × {max.Z-min.Z:0.##} mm\nX {min.X:0.##}    Y {min.Y:0.##}    Z {min.Z:0.##} mm";
   RefreshWorkspace();
   NonplanarSummary.Text=model.Count>100_000?"Pre výpočet použi redukciu siete do 100 000 trojuholníkov.":"Na náhľad stačí rozrezať model na vrstvy.";
   NonplanarIssues.Clear();NonplanarStage.Text="Vstup načítaný • pripravujem 3D povrch";cachedMesh=null;
   AttachModelScenes();ModelViewLabel.Text="Pripravujem celý povrch modelu…";
   DrawModel();
   try
   {
     var (mesh,report)=await System.Threading.Tasks.Task.Run(()=>
     {
       var indexed=B3DPreviewMesh.Build(model.Triangles,cancellation.Token);
       var points=new Point3D[indexed.Positions.Length];
       for(int i=0;i<points.Length;i++)
       {
         if((i&4095)==0)cancellation.Token.ThrowIfCancellationRequested();
         var p=indexed.Positions[i];points[i]=new Point3D(p.X,p.Y,p.Z);
       }
       var geometry=new MeshGeometry3D {Positions=new Point3DCollection(points),TriangleIndices=new Int32Collection(indexed.Indices)};
       geometry.Freeze();
       cancellation.Token.ThrowIfCancellationRequested();
       return (geometry, B3DMeshAnalysis.Analyze(model));
     },cancellation.Token);
     cancellation.Token.ThrowIfCancellationRequested();
     if(nativeWindowClosed||!ReferenceEquals(activeModel,model))return;
     cachedMesh=mesh;AttachModelScenes();DrawModel();
     MeshStatus.Text=report.IsWatertight
         ? $"Uzavretá sieť   •   {report.SurfaceAreaMm2:N1} mm²\nObjem   {Math.Abs(report.SignedVolumeMm3)/1000:N2} cm³"
         : string.Join("\n",report.Warnings);
     MeshStatus.Foreground = report.IsWatertight ? Brushes.LightGreen : Brushes.SandyBrown;
     RefreshWorkspace();
     if(npCancellation is null)NonplanarStage.Text="Vstup pripravený • náhľad celej siete";
     ModelViewLabel.Text=$"{model.Count:N0} trojuholníkov";
   }
   catch(OperationCanceledException) { }
   catch(Exception ex)
   {
     if(!nativeWindowClosed&&ReferenceEquals(activeModel,model))
     {
       MeshStatus.Text=ex.Message;
       ModelViewLabel.Text="Náhľad sa nepodarilo vytvoriť.";
     }
   }
   finally {if(ReferenceEquals(modelPreviewCancellation,cancellation))modelPreviewCancellation=null;}
 }
 void ClearModelScenes()
 {
   foreach(var view in new[]{ModelViewport})
     for(int i=view.Children.Count-1;i>=2;i--)view.Children.RemoveAt(i);
 }
 void AttachModelScenes()
 {
   if(ModelViewport is null)return;
   ClearModelScenes();partVisuals.Clear();
   var plateMesh=new MeshGeometry3D{Positions=new Point3DCollection{new(0,0,-.5),new(bedWidth,0,-.5),new(bedWidth,bedDepth,-.5),new(0,bedDepth,-.5)},TriangleIndices=new Int32Collection{0,1,2,0,2,3}};
   var plateMat=new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(37,49,61)));
   var gridMesh=new MeshGeometry3D();
   void LineGrid(double ax,double ay,double bx,double by,double width)
   {
     int k=gridMesh.Positions.Count;double dx=bx-ax,dy=by-ay,len=Math.Sqrt(dx*dx+dy*dy);
     double px=-dy/len*width/2,py=dx/len*width/2;
     foreach(var pt in new[]{new Point3D(ax+px,ay+py,0),new Point3D(ax-px,ay-py,0),new Point3D(bx+px,by+py,0),new Point3D(bx-px,by-py,0)})gridMesh.Positions.Add(pt);
     foreach(int idx in new[]{0,1,2,2,1,3})gridMesh.TriangleIndices.Add(k+idx);
   }
   for(double x=0;x<bedWidth;x+=10)LineGrid(x,0,x,bedDepth,x%50==0?.55:.25);
   for(double y=0;y<bedDepth;y+=10)LineGrid(0,y,bedWidth,y,y%50==0?.55:.25);
   LineGrid(bedWidth,0,bedWidth,bedDepth,.65);LineGrid(0,bedDepth,bedWidth,bedDepth,.65);
   var gridMat=new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(88,112,130)));
   var partMat=new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(76,176,208)));
   plateMesh.Freeze();gridMesh.Freeze();plateMat.Freeze();gridMat.Freeze();partMat.Freeze();
   foreach(var view in new[]{ModelViewport})
   {
     var group=new Model3DGroup();group.Children.Add(new GeometryModel3D(plateMesh,plateMat){BackMaterial=plateMat});
     group.Children.Add(new GeometryModel3D(gridMesh,gridMat){BackMaterial=gridMat});
     if(cachedMesh is not null){var part=new GeometryModel3D(cachedMesh,partMat){BackMaterial=partMat};partVisuals.Add(part);group.Children.Add(part);}
     view.Children.Add(new ModelVisual3D{Content=group});
   }
 }
 void DrawModel()
 {
   if(ModelViewport is null)return;
   var min=Vector3.Zero;var max=new Vector3((float)bedWidth,(float)bedDepth,0);
   if(activeModel is not null){if(focusPart){min=previewMin;max=previewMax;}else{min=Vector3.Min(min,previewMin);max=Vector3.Max(max,previewMax);}}
   var mid=(min+max)*.5f;var target=new Point3D(mid.X,mid.Y,mid.Z)+modelPan;
   double radius=Math.Max(1,(max-min).Length()/2),ya=yaw*Math.PI/180,pi=pitch*Math.PI/180;
   foreach(var view in new[]{ModelViewport})
   {
     if(view.Camera is not PerspectiveCamera camera)continue;
     double aspect=Math.Max(.05,view.ActualWidth/Math.Max(1,view.ActualHeight)),hfov=camera.FieldOfView*Math.PI/180;
     double vfov=2*Math.Atan(Math.Tan(hfov/2)/aspect);
     double distance=radius/Math.Sin(Math.Min(hfov,vfov)/2)*1.12*zoom;
     var position=target+new Vector3D(distance*Math.Cos(pi)*Math.Cos(ya),distance*Math.Cos(pi)*Math.Sin(ya),distance*Math.Sin(pi));
     camera.Position=position;camera.LookDirection=target-position;camera.UpDirection=new Vector3D(0,0,1);
     camera.NearPlaneDistance=Math.Max(.001,distance/10000);camera.FarPlaneDistance=distance+radius*8+3000;
   }
 }
 void ModelViewportSizeChanged(object sender,SizeChangedEventArgs e)=>DrawModel();
 void FitModel(object sender,RoutedEventArgs e){focusPart=false;zoom=1;modelPan=new();DrawModel();}
 void FocusModel(object sender,RoutedEventArgs e){focusPart=true;zoom=1;modelPan=new();DrawModel();}
 void TopModel(object sender,RoutedEventArgs e){yaw=-90;pitch=89.99;FitModel(sender,e);}
 void IsoModel(object sender,RoutedEventArgs e){yaw=45;pitch=35;FitModel(sender,e);}
 Viewport3D ViewFor(object sender)=>ModelViewport;
 Point3D? OnXY(Viewport3D view,Point mouse,double z)
 {
   if(view.Camera is not PerspectiveCamera camera||view.ActualWidth<1||view.ActualHeight<1)return null;
   var forward=camera.LookDirection;forward.Normalize();var right=Vector3D.CrossProduct(forward,camera.UpDirection);right.Normalize();var up=Vector3D.CrossProduct(right,forward);
   double ratio=2*Math.Tan(camera.FieldOfView*Math.PI/360)/view.ActualWidth;
   var ray=forward+right*((mouse.X-view.ActualWidth/2)*ratio)-up*((mouse.Y-view.ActualHeight/2)*ratio);
   if(Math.Abs(ray.Z)<1e-8)return null;double t=(z-camera.Position.Z)/ray.Z;
   return t>0?camera.Position+t*ray:null;
 }
 void ModelMouseDown(object sender,MouseButtonEventArgs e)
 {
   if(sender is not UIElement surface||e.ChangedButton is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right))return;
   var view=ViewFor(sender);
   if(view==ModelViewport&&e.ChangedButton==MouseButton.Left&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){PickProtectedPoint(e);e.Handled=true;return;}
   dragOrigin=e.GetPosition(view);dragButton=e.ChangedButton;moveStart=null;dragDelta=Vector3.Zero;
   if(dragButton==MouseButton.Right){if(activeModel is null||cachedMesh is null)return;moveStart=OnXY(view,dragOrigin,previewMin.Z);if(moveStart is null)return;}
   if(surface.CaptureMouse())e.Handled=true;
 }
 void ModelMouseMove(object sender,MouseEventArgs e)
 {
   if(sender is not UIElement surface||!surface.IsMouseCaptured)return;
   var view=ViewFor(sender);var next=e.GetPosition(view);var delta=next-dragOrigin;
   if(dragButton==MouseButton.Left){yaw+=delta.X*.45;pitch=Math.Clamp(pitch+delta.Y*.45,5,89);DrawModel();}
   else if(dragButton==MouseButton.Middle&&view.Camera is PerspectiveCamera camera)
   {var forward=camera.LookDirection;double dist=forward.Length;forward.Normalize();var right=Vector3D.CrossProduct(forward,camera.UpDirection);right.Normalize();var up=Vector3D.CrossProduct(right,forward);double scale=2*dist*Math.Tan(camera.FieldOfView*Math.PI/360)/Math.Max(1,view.ActualWidth);modelPan+=(-right*delta.X+up*delta.Y)*scale;DrawModel();}
   else if(moveStart is Point3D start&&OnXY(view,next,previewMin.Z) is Point3D end)
   {var d=end-start;dragDelta=new((float)d.X,(float)d.Y,0);foreach(var part in partVisuals)part.Transform=new TranslateTransform3D(d.X,d.Y,0);}
   dragOrigin=next;e.Handled=true;
 }
 void ModelMouseUp(object sender,MouseButtonEventArgs e)
 {
   if(sender is not UIElement surface||!surface.IsMouseCaptured||e.ChangedButton!=dragButton)return;
   surface.ReleaseMouseCapture();
   if(dragButton==MouseButton.Right&&activeModel is not null&&dragDelta.LengthSquared()>1e-8)
   {
     var previous=activeModel;
     EditModel(model => model.Transform(dragDelta,Vector3.Zero,1));
     if(focusPart && previous!=activeModel)
     {
       modelPan-=new Vector3D(dragDelta.X,dragDelta.Y,0);
       DrawModel();
     }
   }
   moveStart=null;dragDelta=Vector3.Zero;e.Handled=true;
 }
 void ModelLostCapture(object sender,MouseEventArgs e){foreach(var part in partVisuals)part.Transform=Transform3D.Identity;}
 void ModelMouseWheel(object sender,MouseWheelEventArgs e){e.Handled=true;zoom=Math.Clamp(zoom*(e.Delta>0?.85:1.15),.08,30);DrawModel();}
 void SplitBodies(object sender,RoutedEventArgs e) {
   if(activeModel is null)return;
   try { var bodies=activeModel.SplitConnectedShells();
     if (bodies.Count<2) {MessageBox.Show("Model obsahuje iba jedno prepojené sieťové telo.","Split Bodies");return;}
     var dialog=new SaveFileDialog{Title="Vyber cieľový priečinok (názov súboru sa nepoužije)",Filter="Priečinok|*.folder",FileName="B3D_split.folder"};
     if(dialog.ShowDialog()!=true)return;
     var destination=System.IO.Path.GetDirectoryName(dialog.FileName)!;
     // Prevent partial overwrite; create a unique export folder.
     var output=System.IO.Path.Combine(destination,"B3D_split_"+Guid.NewGuid().ToString("N")[..8]);
     Directory.CreateDirectory(output);
     foreach(var body in bodies)StlEngine.SaveBinary(body,System.IO.Path.Combine(output,body.Name));
     Status.Text=$"Split Bodies: {bodies.Count} tiel exportovaných: {output}";
   }catch(Exception ex){MessageBox.Show(ex.Message,"Split Bodies",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }
 string? exportedPlate, resultExecutable;
 void OpenSlicedPlate(object sender, RoutedEventArgs e)
 {
    if (exportedPlate is null || resultExecutable is null) return;
    try {
        var start = new System.Diagnostics.ProcessStartInfo(resultExecutable) { UseShellExecute = false };
        start.ArgumentList.Add(exportedPlate);
        System.Diagnostics.Process.Start(start);
    } catch (Exception ex) { MessageBox.Show(ex.Message, "Náhľad exportu"); }
 }
 System.Threading.CancellationTokenSource? orcaCancel;
 string? orcaLastGcode;
 void PickOrcaExe(object s,RoutedEventArgs e)=>PickOrcaFile(OrcaExe,"OrcaSlicer executable|*.exe");
 void PickSliceModel(object s,RoutedEventArgs e){
    var d=new OpenFileDialog{Filter="Model|*.stl;*.3mf"};
    if(d.ShowDialog()==true){OrcaModel.Text=d.FileName;UseActiveMesh.IsChecked=false;}
 }
 void PickOrcaMachine(object s,RoutedEventArgs e)=>PickOrcaFile(OrcaMachine,"JSON profile|*.json");
 void PickOrcaProcess(object s,RoutedEventArgs e)=>PickOrcaFile(OrcaProcess,"JSON profile|*.json");
 void PickOrcaFilament(object s,RoutedEventArgs e)=>PickOrcaFile(OrcaFilament,"JSON profile|*.json");
 void PickOrcaFile(TextBox target,string filter){var d=new OpenFileDialog{Filter=filter};if(d.ShowDialog()==true)target.Text=d.FileName;}
 void PickOrcaOutput(object s,RoutedEventArgs e){var d=new OpenFolderDialog{Title="Výstup G-code"};if(d.ShowDialog()==true)OrcaOutput.Text=d.FolderName;}
 void StopOrcaSlice(object s,RoutedEventArgs e)=>orcaCancel?.Cancel();
 async void RunOrcaSlice(object s,RoutedEventArgs e){
  var request=new OrcaSliceRequest(OrcaExe.Text,OrcaModel.Text,OrcaMachine.Text,OrcaProcess.Text,OrcaFilament.Text,OrcaOutput.Text);
  if(orcaCancel != null)return;
  var mesh=UseActiveMesh.IsChecked==true ? activeModel : null;
  if(UseActiveMesh.IsChecked==true && mesh==null){MessageBox.Show("Najprv načítaj STL do Model Studia.");return;}
  string? staging=null;
  exportedPlate=null;OpenPlate.IsEnabled=false;
  orcaLastGcode=null;OrcaOpenResult.IsEnabled=false;OrcaSliceLog.Clear();OrcaSliceButton.IsEnabled=false;OrcaStopButton.IsEnabled=true;orcaCancel=new System.Threading.CancellationTokenSource();
  OrcaSliceStatus.Text="OrcaSlicer počíta vrstvy…";
  try{
    if(mesh!=null)
    {
        staging=Directory.CreateTempSubdirectory("B3D-mesh-").FullName;
        request=request with {Model=Path.Combine(staging,"model.stl")};
        await Task.Run(()=>StlEngine.SaveBinary(mesh,request.Model));
    }
    var result=await OrcaCliBridge.RunAsync(request,line=>Dispatcher.BeginInvoke(new Action(()=>{OrcaSliceLog.AppendText(line+Environment.NewLine);OrcaSliceLog.ScrollToEnd();})),orcaCancel.Token);
    orcaCancel.Token.ThrowIfCancellationRequested();
    if(result.ExitCode != 0 || (result.GcodeFiles.Count==0 && result.ThreeMfFiles.Count==0))
        throw new InvalidDataException($"OrcaSlicer neposkytol platný výstup (kód {result.ExitCode}). Skontroluj profily a záznam.");
    exportedPlate=result.ThreeMfFiles.FirstOrDefault();
    resultExecutable=request.Executable;
    OpenPlate.IsEnabled=exportedPlate!=null;
    OrcaSliceLog.AppendText(string.Join(Environment.NewLine,result.ThreeMfFiles.Concat(result.GcodeFiles)));
    orcaLastGcode=result.GcodeFiles.FirstOrDefault();OrcaOpenResult.IsEnabled=orcaLastGcode!=null;
    OrcaSliceStatus.Text=$"Exit code: {result.ExitCode} • G-code súbory: {result.GcodeFiles.Count} • .gcode.3mf: {result.ThreeMfFiles.Count}";
  }catch(OperationCanceledException){OrcaSliceStatus.Text="Rezanie zastavené používateľom.";}
   catch(Exception ex){OrcaSliceStatus.Text="Rezanie zlyhalo: "+ex.Message;}
   finally{if(staging!=null){try{Directory.Delete(staging,true);}catch(Exception ex) when (ex is IOException or UnauthorizedAccessException) {Status.Text=ex.Message;}}orcaCancel?.Dispose();orcaCancel=null;OrcaSliceButton.IsEnabled=true;OrcaStopButton.IsEnabled=false;}
 }
 async void LoadOrcaGcode(object sender, RoutedEventArgs e)
 {
    if(orcaLastGcode is null) return;
    GcodeTab.IsSelected = true;
    await Viewer.LoadFileAsync(orcaLastGcode);
 }
}
