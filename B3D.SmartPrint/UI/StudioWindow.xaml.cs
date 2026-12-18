using Microsoft.Win32;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Media3D;
using System.Numerics;
using System.Windows.Input;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Core.Localization;
namespace B3D.SmartPrint;
public partial class MainWindow : Window {
 string original="",current="",path="",lastSimulationHash="";SimResult? simulation;bool internalEdit=false;
 StlModel? importedModel, activeModel;
 Point dragOrigin;
 MouseButton dragButton;
 Vector3D modelPan;
 Point3D? moveStart;
 Vector3 dragDelta;
 StlModel? transformBase;
 double bedWidth=200,bedDepth=200;
 readonly List<GeometryModel3D> partVisuals=new();
 double yaw=38, pitch=27, zoom=1;
 Vector3 center=Vector3.Zero;
 MeshGeometry3D? cachedMesh;
 Vector3 previewMin,previewMax;
 System.Threading.CancellationTokenSource? modelPreviewCancellation;
 static float ReadFloat(TextBox input){if(!float.TryParse(input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)||!float.IsFinite(value))throw new InvalidOperationException("Neplatná číselná hodnota: "+input.Text);return value;}
 void ResetFields(){foreach(var t in new[]{MoveX,MoveY,MoveZ,RotX,RotY,RotZ})t.Text="0";ScaleModel.Text="1";}
 StlModel CenterOnBed(StlModel m){var (min,max)=m.Bounds();return m.Transform(new Vector3((float)(bedWidth/2)-(min.X+max.X)/2,(float)(bedDepth/2)-(min.Y+max.Y)/2,-min.Z),Vector3.Zero,1);}
 void LoadModel(string file){try{var loaded=Path.GetExtension(file).Equals(".3mf",StringComparison.OrdinalIgnoreCase)?ThreeMfEngine.Load(file):StlEngine.Load(file);importedModel=loaded;activeModel=Path.GetExtension(file).Equals(".stl",StringComparison.OrdinalIgnoreCase)?CenterOnBed(loaded):loaded;transformBase=activeModel;ResetFields();modelPan=new();zoom=1;UpdateModel();}catch(Exception ex){MessageBox.Show(ex.Message,"B3D Model Import",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 void OpenStl(object sender,RoutedEventArgs e){var d=new OpenFileDialog{Filter="Model STL / 3MF|*.stl;*.3mf"};if(d.ShowDialog()==true)LoadModel(d.FileName);}
 void ModelDragOver(object sender,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)&&e.Data.GetData(DataFormats.FileDrop) is string[] f&&f.Length==1&&new[]{".stl",".3mf"}.Contains(Path.GetExtension(f[0]).ToLowerInvariant())?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
 void ModelDrop(object sender,DragEventArgs e){if(e.Data.GetData(DataFormats.FileDrop) is string[] f&&f.Length==1&&new[]{".stl",".3mf"}.Contains(Path.GetExtension(f[0]).ToLowerInvariant()))LoadModel(f[0]);e.Handled=true;}
 void TransformModel(object sender,RoutedEventArgs e){if(importedModel is null)return;try{var baseMesh=transformBase??importedModel;var (lo,hi)=baseMesh.Bounds();var pivot=(lo+hi)*.5f;activeModel=baseMesh.Transform(-pivot,Vector3.Zero,1).Transform(pivot+new Vector3(ReadFloat(MoveX),ReadFloat(MoveY),ReadFloat(MoveZ)),new Vector3(ReadFloat(RotX),ReadFloat(RotY),ReadFloat(RotZ)),ReadFloat(ScaleModel));UpdateModel();}catch(Exception ex){MessageBox.Show(ex.Message,"Transformácia",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 void ResetModel(object sender,RoutedEventArgs e){if(importedModel is null)return;activeModel=CenterOnBed(importedModel);transformBase=activeModel;ResetFields();UpdateModel();}
 void PlaceOnBed(object sender,RoutedEventArgs e){if(activeModel is null)return;activeModel=activeModel.OnBed();transformBase=activeModel;ResetFields();UpdateModel();}
 void CenterModel(object sender,RoutedEventArgs e){if(activeModel is null)return;activeModel=CenterOnBed(activeModel);transformBase=activeModel;ResetFields();modelPan=new();zoom=1;UpdateModel();}
 void ApplyPlate(object sender,RoutedEventArgs e){try{var x=ReadFloat(PrintBedX);var y=ReadFloat(PrintBedY);if(x<20||y<20||x>2000||y>2000)throw new ArgumentException("Rozmery podložky 20–2000 mm.");bedWidth=x;bedDepth=y;AttachModelScenes();FitModel(sender,e);}catch(Exception ex){MessageBox.Show(ex.Message,"Podložka");}}
 async void PreviewSlices(object sender,RoutedEventArgs e)
 {
   if(activeModel is null) {MessageBox.Show("Najprv načítaj STL.","B3D Engine");return;}
   if(activeModel.Count>200000) {MessageBox.Show("Veľký model: náhľad rezov je v tomto štádiu obmedzený na 200 000 trojuholníkov.","B3D Engine");return;}
   try {
     var model=activeModel;
     Status.Text="B3D Engine: počítam geometrické vrstvy 0,2 mm...";
     var stack=await System.Threading.Tasks.Task.Run(()=>B3DSliceEngine.Slice(model,0.2,300));
     int contours=stack.Layers.Sum(l=>l.ClosedContours.Count);
     MessageBox.Show($"Vypočítané vrstvy: {stack.Layers.Count}\nUzavreté obrysy: {contours}\nOtvorené reťazce: {stack.Layers.Sum(l=>l.OpenChains)}\nUpozornenia: {stack.Warnings.Count}\n\nToto je geometrická analýza, NIE hotový slicer ani výrobný G-code.","B3D Engine – vrstvy");
     Status.Text=$"B3D Engine: {stack.Layers.Count} vrstiev / {contours} obrysov (náhľad).";
   } catch(Exception ex) {MessageBox.Show(ex.Message,"B3D Engine",MessageBoxButton.OK,MessageBoxImage.Warning);Status.Text="Analýza vrstiev zlyhala.";}
 }
 void ExportStl(object sender,RoutedEventArgs e){if(activeModel is null)return;var d=new SaveFileDialog{Filter="STL|*.stl",FileName=Path.GetFileNameWithoutExtension(activeModel.Name)+"_B3D.stl"};if(d.ShowDialog()!=true)return;try{StlEngine.SaveBinary(activeModel,d.FileName);Status.Text="STL uložené (nový súbor): "+d.FileName;}catch(Exception ex){MessageBox.Show(ex.Message,"STL export",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 async void UpdateModel()
 {
   if(activeModel is null)return;
   ClearComparison();
   UseActiveMesh.IsChecked=true;
   modelPreviewCancellation?.Cancel();
   using var cancellation=new System.Threading.CancellationTokenSource();modelPreviewCancellation=cancellation;
   nativePreviewCancellation?.Cancel();npCancellation?.Cancel();latestNonplanar=null;latestPrintJob=null;NonplanarReportButton.IsEnabled=false;
   BambuSameModel.IsChecked=false;
   MeshInputChanged();
   var model=activeModel;var (min,max)=model.Bounds();previewMin=min;previewMax=max;center=(min+max)*0.5f;
   ModelName.Text=model.Name;NonplanarModelText.Text=model.Name;
   ModelInfo.Text=$"{model.Count:N0} trojuholníkov\nRozmery: {max.X-min.X:0.##} × {max.Y-min.Y:0.##} × {max.Z-min.Z:0.##} mm\nMin: {min.X:0.##}, {min.Y:0.##}, {min.Z:0.##} mm";
   NonplanarInputInfo.Text=model.Name+" • "+ModelInfo.Text;
   if(model.Count>100_000)NonplanarInputInfo.Text+="\nCelý model sa zobrazí. Výpočet nonplanárnych dráh má samostatný limit 100 000 trojuholníkov; tento vstup ho prekračuje. Použi redukciu siete v ľavom paneli a tlačidlo Do 100 000.";
   NonplanarSummary.Text="Načítaný vstup je zobrazený nižšie. Nastav parametre a vypočítaj nonplanárne dráhy. Výsledné pohyby sa otvoria v prehrávači po výpočte.";
   NonplanarIssues.Clear();NonplanarStage.Text="Vstup načítaný • pripravujem 3D povrch";cachedMesh=null;
   AttachModelScenes();ModelViewLabel.Text=NonplanarViewLabel.Text="Pripravujem celý povrch modelu…";
   DrawModel();
   try
   {
     var mesh=await System.Threading.Tasks.Task.Run(()=>
     {
       var indexed=B3DPreviewMesh.Build(model.Triangles,cancellation.Token);
       var points=new Point3D[indexed.Positions.Length];
       for(int i=0;i<points.Length;i++)
       {
         if((i&4095)==0)cancellation.Token.ThrowIfCancellationRequested();
         var p=indexed.Positions[i];points[i]=new Point3D(p.X,p.Y,p.Z);
       }
       var geometry=new MeshGeometry3D {Positions=new Point3DCollection(points),TriangleIndices=new Int32Collection(indexed.Indices)};
       geometry.Freeze();return geometry;
     },cancellation.Token);
     cancellation.Token.ThrowIfCancellationRequested();
     if(nativeWindowClosed||!ReferenceEquals(activeModel,model))return;
     cachedMesh=mesh;AttachModelScenes();DrawModel();
     if(npCancellation is null)NonplanarStage.Text="Vstup pripravený • náhľad celej siete";
     ModelViewLabel.Text=NonplanarViewLabel.Text=$"Celý povrch • {mesh.TriangleIndices.Count/3:N0} trojuholníkov • {mesh.Positions.Count:N0} zdieľaných vrcholov";
   }
   catch(OperationCanceledException) { }
   catch(Exception ex)
   {
     if(!nativeWindowClosed&&ReferenceEquals(activeModel,model))ModelViewLabel.Text=NonplanarViewLabel.Text="Náhľad sa nepodarilo vytvoriť: "+ex.Message;
   }
   finally {if(ReferenceEquals(modelPreviewCancellation,cancellation))modelPreviewCancellation=null;}
 }
 void ClearModelScenes()
 {
   foreach(var view in new[]{ModelViewport,NonplanarViewport})
     for(int i=view.Children.Count-1;i>=2;i--)view.Children.RemoveAt(i);
 }
 void AttachModelScenes()
 {
   if(ModelViewport is null||NonplanarViewport is null)return;
   ClearModelScenes();partVisuals.Clear();
   var plateMesh=new MeshGeometry3D{Positions=new Point3DCollection{new(0,0,-.5),new(bedWidth,0,-.5),new(bedWidth,bedDepth,-.5),new(0,bedDepth,-.5)},TriangleIndices=new Int32Collection{0,1,2,0,2,3}};
   var plateMat=new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(65,83,101)));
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
   var gridMat=new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(155,191,218)));
   var partMat=new DiffuseMaterial(new SolidColorBrush(System.Windows.Media.Color.FromRgb(48,153,225)));
   plateMesh.Freeze();gridMesh.Freeze();plateMat.Freeze();gridMat.Freeze();partMat.Freeze();
   foreach(var view in new[]{ModelViewport,NonplanarViewport})
   {
     var group=new Model3DGroup();group.Children.Add(new GeometryModel3D(plateMesh,plateMat){BackMaterial=plateMat});
     group.Children.Add(new GeometryModel3D(gridMesh,gridMat){BackMaterial=gridMat});
     if(cachedMesh is not null){var part=new GeometryModel3D(cachedMesh,partMat){BackMaterial=partMat};partVisuals.Add(part);group.Children.Add(part);}
     view.Children.Add(new ModelVisual3D{Content=group});
   }
 }
 void DrawModel()
 {
   if(ModelViewport is null||NonplanarViewport is null)return;
   var min=Vector3.Zero;var max=new Vector3((float)bedWidth,(float)bedDepth,0);
   if(activeModel is not null){min=Vector3.Min(min,previewMin);max=Vector3.Max(max,previewMax);}
   var mid=(min+max)*.5f;var target=new Point3D(mid.X,mid.Y,mid.Z)+modelPan;
   double radius=Math.Max(1,(max-min).Length()/2),ya=yaw*Math.PI/180,pi=pitch*Math.PI/180;
   foreach(var view in new[]{ModelViewport,NonplanarViewport})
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
 void FitModel(object sender,RoutedEventArgs e){zoom=1;modelPan=new();DrawModel();}
 void TopModel(object sender,RoutedEventArgs e){yaw=0;pitch=89;FitModel(sender,e);}
 void IsoModel(object sender,RoutedEventArgs e){yaw=45;pitch=35;FitModel(sender,e);}
 Viewport3D ViewFor(object sender)=>ReferenceEquals(sender,ModelSurface)?ModelViewport:NonplanarViewport;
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
   {activeModel=activeModel.Transform(dragDelta,Vector3.Zero,1);transformBase=activeModel;ResetFields();UpdateModel();}
   moveStart=null;dragDelta=Vector3.Zero;e.Handled=true;
 }
 void ModelLostCapture(object sender,MouseEventArgs e){foreach(var part in partVisuals)part.Transform=Transform3D.Identity;}
 void ModelMouseWheel(object sender,MouseWheelEventArgs e){e.Handled=true;zoom=Math.Clamp(zoom*(e.Delta>0?.85:1.15),.08,30);DrawModel();}
 void MirrorX(object sender,RoutedEventArgs e) => MirrorModel('X');
 void MirrorY(object sender,RoutedEventArgs e) => MirrorModel('Y');
 void MirrorZ(object sender,RoutedEventArgs e) => MirrorModel('Z');
 void MirrorModel(char axis) { if(activeModel is null)return;activeModel=activeModel.MirrorAxis(axis);transformBase=activeModel;ResetFields();UpdateModel(); }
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
 readonly LanguageCatalog language = new();
 void ChangeLanguage(object sender,SelectionChangedEventArgs e){
   if(!IsInitialized)return;
   var selected=new[]{"sk","en","cz","de","pl","fr","es","it","hu"}[Math.Clamp(LanguageSelect.SelectedIndex,0,8)];
   if(!language.Load(selected)){Status.Text="Language file unavailable.";return;}
   AppTitle.Text=language.Get("app.title");AppSubtitle.Text=language.Get("app.subtitle");AlphaWarning.Text=language.Get("app.development");DevBanner.Text=language.Get("app.warning");
   GcodeTab.Header=language.Get("tab.gcode");ModelTab.Header=language.Get("tab.model");PilotTab.Header=language.Get("tab.pilot");
   OpenGcodeButton.Content=language.Get("button.open.gcode");OpenStlButton.Content=language.Get("button.open.stl");
   SimulateButton.Content=language.Get("button.simulate");ExportButton.Content=language.Get("button.export");
   Status.Text=language.Get("status.lang");SavePreferences();
 }
 public MainWindow(){InitializeComponent();language.Load("sk"); LoadPreferences(); InitializeProfileTab(); InitializeMeshReduction(); AttachModelScenes(); DrawModel();
    var defaultExe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"OrcaSlicer","orca-slicer.exe");
    if(File.Exists(defaultExe))OrcaExe.Text=defaultExe;}
 void ChangeTheme(object sender,SelectionChangedEventArgs e){if(!IsInitialized)return;ApplyTheme(ThemeSelect.SelectedIndex);SavePreferences();}
 void ApplyTheme(int index){
  var palettes=new []{
   new[]{"#0B1422","#132439","#18293B","#EEF4FD","#2079D6","#354E6A"},
   new[]{"#F2F5FA","#E2EAF4","#FFFFFF","#14263E","#1671CB","#C0CEDC"},
   new[]{"#111B29","#1D3044","#263C50","#F1F6FF","#3F96E5","#465F78"},
   new[]{"#0A0C17","#171A30","#202540","#F3F0FF","#855CFF","#44466E"},
   new[]{"#25282C","#34393E","#43494F","#F3F3F3","#667F98","#59616A"}};
  var names=new[]{"WindowBg","PanelBg","InputBg","TextFg","AccentBrush","OutlineBrush"};
  var values=palettes[Math.Clamp(index,0,palettes.Length-1)];
  for(int i=0;i<names.Length;i++)Resources[names[i]]=new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(values[i]));
 }
 sealed class UiPreferences{public int Theme{get;set;} public int Language{get;set;}}
 static string PreferencePath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"B3D","SmartPrint Studio","preferences.json");
 void SavePreferences(){try{Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PreferencePath)!);File.WriteAllText(PreferencePath,JsonSerializer.Serialize(new UiPreferences{Theme=ThemeSelect.SelectedIndex,Language=LanguageSelect.SelectedIndex}));}catch(Exception){}}
 void LoadPreferences(){try{if(!File.Exists(PreferencePath))return;var pref=JsonSerializer.Deserialize<UiPreferences>(File.ReadAllText(PreferencePath));if(pref is null)return;ThemeSelect.SelectedIndex=Math.Clamp(pref.Theme,0,4);LanguageSelect.SelectedIndex=Math.Clamp(pref.Language,0,8);ApplyTheme(ThemeSelect.SelectedIndex);}catch(Exception){}}
 void PilotInsertSummary(object sender,RoutedEventArgs e){
   string summary=string.IsNullOrWhiteSpace(current)?"Nie je načítaný G-code.":$"G-code: {current.Split('\n').Length} riadkov. Simulácia: {(simulation is null?"neprebehla":$"{simulation.Moves.Count} pohybov, {simulation.Warnings.Count} upozornení")}.";
   PilotQuestion.Text=summary+Environment.NewLine+"Prosím, vysvetli bezpečné kontroly, bez automatických zmien.";
 }
 async void PilotSend(object sender,RoutedEventArgs e){
   var endpoint=PilotEndpoint.Text.Trim();var model=PilotModel.Text.Trim();var question=PilotQuestion.Text.Trim();
   if(string.IsNullOrWhiteSpace(question)||string.IsNullOrWhiteSpace(model)){MessageBox.Show("Vyplň model a otázku.");return;}
   if(!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||!(uri.Scheme==Uri.UriSchemeHttps||(uri.Scheme==Uri.UriSchemeHttp&&uri.IsLoopback))){MessageBox.Show("Vyžaduje sa HTTPS endpoint alebo HTTP localhost.");return;}
   if(PilotProvider.SelectedIndex==0 && !uri.Host.Equals("api.openai.com",StringComparison.OrdinalIgnoreCase)){MessageBox.Show("Pre OpenAI zvoľ api.openai.com.");return;}
   if(PilotProvider.SelectedIndex==1 && uri.Scheme!=Uri.UriSchemeHttps){MessageBox.Show("Azure vyžaduje HTTPS.");return;}
   PilotSendButton.IsEnabled=false;PilotResponse.Text="Odosielam otázku…";
   try{
    using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(75)};
    var key=PilotKey.Password.Trim();
    if(PilotProvider.SelectedIndex==0 && string.IsNullOrWhiteSpace(key))throw new InvalidOperationException("OpenAI API kľúč je povinný.");
    if(!string.IsNullOrWhiteSpace(key)){
      if(PilotProvider.SelectedIndex==1)client.DefaultRequestHeaders.TryAddWithoutValidation("api-key",key);
      else client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",key);
    }
    var payload=new {model,messages=new object[]{new {role="system",content="You are B3D Pilot, a cautious additive manufacturing adviser. Explain limitations, never claim machine compatibility without verification. No autonomous actions. Reply in the language of the user."},new {role="user",content=question}},temperature=0.2};
    using var content=new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json");
    using var resp=await client.PostAsync(uri,content);var body=await resp.Content.ReadAsStringAsync();
    if(!resp.IsSuccessStatusCode)throw new InvalidOperationException($"HTTP {(int)resp.StatusCode}: {body[..Math.Min(body.Length,350)]}");
    using var json=JsonDocument.Parse(body);
    if(!json.RootElement.TryGetProperty("choices",out var choices)||choices.GetArrayLength()==0)throw new InvalidOperationException("Odpoveď neobsahuje kompatibilný chat formát.");
    PilotResponse.Text=choices[0].GetProperty("message").GetProperty("content").GetString()??"Prázdna odpoveď.";
   }catch(Exception ex){PilotResponse.Text="Pilot nie je dostupný: "+ex.Message;}
   finally{PilotSendButton.IsEnabled=true;}
 }
 void PilotCopy(object sender,RoutedEventArgs e){if(!string.IsNullOrWhiteSpace(PilotResponse.Text))Clipboard.SetText(PilotResponse.Text);}

 void OpenSections(object sender,RoutedEventArgs e) => new UI.MainWindow { Owner=this }.ShowDialog();
 internal void ImportModel(StlModel mesh)
 {
    importedModel = activeModel = mesh;
    ModelTab.IsSelected = true;
    UpdateModel();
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
    exportedPlate=result.ThreeMfFiles.FirstOrDefault();
    resultExecutable=request.Executable;
    OpenPlate.IsEnabled=exportedPlate!=null;
    OrcaSliceLog.AppendText(string.Join(Environment.NewLine,result.ThreeMfFiles.Concat(result.GcodeFiles)));
    orcaLastGcode=result.GcodeFiles.FirstOrDefault();OrcaOpenResult.IsEnabled=orcaLastGcode!=null;
    OrcaSliceStatus.Text=$"Exit code: {result.ExitCode} • G-code súbory: {result.GcodeFiles.Count} • .gcode.3mf: {result.ThreeMfFiles.Count}";
    if(result.ExitCode!=0 || (result.GcodeFiles.Count==0 && result.ThreeMfFiles.Count==0))MessageBox.Show("Rezanie nedokončené alebo sa nenašiel nový výstup. Skontroluj profil a log.","Orca CLI",MessageBoxButton.OK,MessageBoxImage.Warning);
  }catch(OperationCanceledException){OrcaSliceStatus.Text="Rezanie zastavené používateľom.";}
   catch(Exception ex){OrcaSliceStatus.Text="Rezanie zlyhalo: "+ex.Message;}
   finally{if(staging!=null){try{Directory.Delete(staging,true);}catch(IOException){}}orcaCancel?.Dispose();orcaCancel=null;OrcaSliceButton.IsEnabled=true;OrcaStopButton.IsEnabled=false;}
 }
 void LoadOrcaGcode(object s,RoutedEventArgs e){
  if(orcaLastGcode is null||!File.Exists(orcaLastGcode))return;
  try {if(new FileInfo(orcaLastGcode).Length>50_000_000)throw new InvalidOperationException("Náhľad je obmedzený na 50 MB.");
   var bytes=File.ReadAllBytes(orcaLastGcode);if(bytes.Any(b=>b==0))throw new InvalidOperationException("Binárny G-code nie je podporovaný.");
   original=File.ReadAllText(orcaLastGcode);path=orcaLastGcode;FileLabel.Text=path;SetCode(original);GcodeTab.IsSelected=true;SimulateCode(s,e);
  }catch(Exception ex){MessageBox.Show(ex.Message,"Načítanie G-code");}
 }
 void OpenGcode(object sender,RoutedEventArgs e){var d=new OpenFileDialog{Filter="Textový FDM G-code|*.gcode;*.gco;*.gc|Všetky súbory|*.*"};if(d.ShowDialog()!=true)return;
  try{if(new FileInfo(d.FileName).Length>50_000_000)throw new InvalidOperationException("Súbor je väčší ako bezpečný limit náhľadu 50 MB.");var bytes=File.ReadAllBytes(d.FileName);if(bytes.Any(b=>b==0))throw new InvalidOperationException("Binárny G-code nie je podporovaný.");
   original=File.ReadAllText(d.FileName);path=d.FileName;FileLabel.Text=path;SetCode(original);Status.Text="Súbor načítaný; spusti simuláciu.";}
  catch(Exception ex){MessageBox.Show(ex.Message,"Načítanie",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 void SetCode(string code){internalEdit=true;current=code;CodeView.Text=code;internalEdit=false;lastSimulationHash="";simulation=null;DrawPreview();}
 void CodeChanged(object sender,TextChangedEventArgs e){if(internalEdit)return;current=CodeView.Text;lastSimulationHash="";simulation=null;DrawPreview();Status.Text="G-code zmenený – pred exportom znovu simuluj.";}
 List<(double,int)> ParseStages(){var list=new List<(double,int)>();foreach(var line in Stages.Text.Split('\n')){if(string.IsNullOrWhiteSpace(line))continue;var pieces=line.Trim().Split(',',';');if(pieces.Length!=2||!double.TryParse(pieces[0].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out double temp)||!int.TryParse(pieces[1].Trim(),out int seconds))throw new InvalidOperationException("Etapa musí mať formát 100,120 (teplota, sekundy).");list.Add((temp,seconds));}return list;}
 void ModifyCode(object sender,RoutedEventArgs e){try{if(string.IsNullOrWhiteSpace(original))throw new InvalidOperationException("Najprv načítaj pôvodný G-code.");if(Firmware.SelectedIndex==0)throw new InvalidOperationException("Vyber manuálne overený profil firmvéru.");if(!double.TryParse(MaxBed.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out double maximum)||maximum<=0)throw new InvalidOperationException("Zadaj platný limit podložky.");SetCode(GCodeEngine.InsertCooling(original,ParseStages(),maximum));Status.Text="Úprava pripravená, čaká na simuláciu.";}catch(Exception ex){MessageBox.Show(ex.Message,"Kontrola",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 void SimulateCode(object sender,RoutedEventArgs e){try{simulation=GCodeEngine.Simulate(current);lastSimulationHash=GCodeEngine.Hash(current);Summary.Text=$"{simulation.Lines:N0} riadkov • {simulation.Moves.Count:N0} pohybov\nOdhadovaný čas (bez ohrevu): {TimeSpan.FromSeconds(simulation.Seconds)}\n{simulation.Events.Count} udalostí";
 Events.ItemsSource=simulation.Events.Select(ev=>$"{TimeSpan.FromSeconds(ev.Seconds)} | {ev.Description} | r.{ev.Line}").ToList();Warnings.Text=simulation.Warnings.Count==0?"Bez detegovaných upozornení v podporovanej podmnožine. To neznamená certifikovanú kompatibilitu.":string.Join(Environment.NewLine,simulation.Warnings);DrawPreview();Status.Text=simulation.Warnings.Count==0?"Simulácia hotová – pripravené na kontrolu.":"Simulácia má upozornenia – export blokovaný.";}catch(Exception ex){lastSimulationHash="";MessageBox.Show(ex.Message,"Simulácia",MessageBoxButton.OK,MessageBoxImage.Warning);}}
 void CanvasSizeChanged(object sender,SizeChangedEventArgs e)=>DrawPreview();
 void GcodeProgressChanged(object sender,RoutedPropertyChangedEventArgs<double> e)=>DrawPreview();
 void DrawPreview()
 {
    if(CanvasPreview==null||GcodeProgress==null||PreviewLabel==null)return;
    CanvasPreview.Children.Clear();
    if(simulation==null||simulation.Moves.Count<2){GcodeProgress.IsEnabled=false;return;}
    var moves=simulation.Moves;
    GcodeProgress.IsEnabled=true;
    double minX=moves.Min(p=>p.X),maxX=moves.Max(p=>p.X),minY=moves.Min(p=>p.Y),maxY=moves.Max(p=>p.Y);
    double w=Math.Max(1,CanvasPreview.ActualWidth-35),h=Math.Max(1,CanvasPreview.ActualHeight-35);
    double scale=Math.Min(w/Math.Max(1,maxX-minX),h/Math.Max(1,maxY-minY));
    Point Map(Move p)=>new(16+(p.X-minX)*scale,CanvasPreview.ActualHeight-16-(p.Y-minY)*scale);
    int end=(int)Math.Round((moves.Count-1)*GcodeProgress.Value);
    foreach(bool extrude in new[]{false,true})
    {
        var geometry=new StreamGeometry();
        using(var ctx=geometry.Open())
        for(int i=1;i<=end;i++)
        {
            if(moves[i].Extrude!=extrude)continue;
            ctx.BeginFigure(Map(moves[i-1]),false,false);
            ctx.LineTo(Map(moves[i]),true,false);
        }
        geometry.Freeze();
        CanvasPreview.Children.Add(new System.Windows.Shapes.Path{
            Data=geometry,Stroke=extrude?Brushes.DeepSkyBlue:Brushes.SlateGray,
            StrokeThickness=extrude?1.2:0.5,Opacity=extrude?0.85:0.4});
    }
    PreviewLabel.Text=$"Pohyb {end+1:N0}/{moves.Count:N0} • Z {moves[end].Z:F2} mm • riadok {moves[end].Line}\nLineárny náhľad G0/G1; oblúky a makrá vyžadujú Orca náhľad.";
 }
 void ExportCode(object sender,RoutedEventArgs e){try{if(string.IsNullOrEmpty(path)||simulation is null||lastSimulationHash!=GCodeEngine.Hash(current))throw new InvalidOperationException("Najprv simuluj presne aktuálny obsah.");if(simulation.Warnings.Count>0)throw new InvalidOperationException("Simulátor hlási nepodporované/neurčité príkazy. Export zablokovaný.");if(Firmware.SelectedIndex==0)throw new InvalidOperationException("Chýba manuálne overený firmvér.");var d=new SaveFileDialog{Filter="G-code|*.gcode",FileName=Path.GetFileNameWithoutExtension(path)+"_B3D.gcode"};if(d.ShowDialog()!=true)return;if(Path.GetFullPath(d.FileName).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase)||File.Exists(d.FileName))throw new InvalidOperationException("Ochrana pred prepísaním pôvodného alebo existujúceho súboru.");File.WriteAllText(d.FileName,current,new System.Text.UTF8Encoding(false));File.WriteAllText(d.FileName+".sha256.txt",GCodeEngine.Hash(current)+"  "+Path.GetFileName(d.FileName));Status.Text="Export hotový. Pred výrobou fyzicky over na konkrétnej tlačiarni.";}catch(Exception ex){MessageBox.Show(ex.Message,"Export blokovaný",MessageBoxButton.OK,MessageBoxImage.Warning);}}
}
