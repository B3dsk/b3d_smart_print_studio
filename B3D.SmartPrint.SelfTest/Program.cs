using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.Printing;
using B3D.SmartPrint.Modules.Supports;
using System;
using System.IO;
using System.Numerics;
using B3D.SmartPrint.Core;

if (args is ["--large-preview"]) { LargePreview.Run(); return; }
if (args is ["--profiles", var root])
{
    var vendorCatalog = new B3D.SmartPrint.Modules.Profiles.B3DProfileCatalog();
    vendorCatalog.ImportOrcaDirectory(root);
    foreach(var name in new[]{"Bambu Lab P1S","Bambu Lab H2S","Prusa CORE One","Creality Ender-3 V3 KE","Qidi X-Plus 3","Voron 2.4 350"})
    {
        var vendorMachine = vendorCatalog.Entries.Single(p=>p.Name==name+" 0.4 nozzle");
        var mr = vendorCatalog.Resolve(vendorMachine);
        var process = vendorCatalog.Entries.First(p=>p.Kind==B3D.SmartPrint.Modules.Profiles.ProfileKind.Process && p.Name==mr.Get("default_print_profile") && p.Vendor==vendorMachine.Vendor);
        var filamentName = mr.GetList("default_filament_profile").First();
        var filaments = vendorCatalog.Entries.Where(p=>p.Kind==B3D.SmartPrint.Modules.Profiles.ProfileKind.Filament && p.Name==filamentName).ToArray();
        var filament = filaments.FirstOrDefault(p=>p.Vendor==vendorMachine.Vendor)??filaments.Single();
        var check = B3D.SmartPrint.Modules.Profiles.B3DProfileValidator.Evaluate(mr,vendorCatalog.Resolve(filament),vendorCatalog.Resolve(process));
        Console.WriteLine(name+" | "+string.Join(" | ", check.Findings.Select(f=>f.Code+": "+f.Message)));
        if(check.HasErrors) Environment.ExitCode=1;
    }
    Console.WriteLine("Machine presets: "+vendorCatalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Machine).Count());
    return;
}

if (args is ["--slice", var exe, var meshPath, var machineFile, var processFile, var filamentFile, var directory])
{
    var request = new OrcaSliceRequest(exe, meshPath, machineFile, processFile, filamentFile, directory);
    var result = await OrcaCliBridge.RunAsync(request, Console.WriteLine, default);
    if (result.ExitCode != 0) throw new Exception($"Orca CLI exit {result.ExitCode}");
    var plain = result.GcodeFiles.Single();
    using var archive = System.IO.Compression.ZipFile.OpenRead(result.ThreeMfFiles.Single());
    using var embedded = archive.GetEntry("Metadata/plate_1.gcode")!.Open();
    using var standalone = File.OpenRead(plain);
    if (!System.Security.Cryptography.SHA256.HashData(embedded).SequenceEqual(System.Security.Cryptography.SHA256.HashData(standalone)))
        throw new Exception("Packaged toolpaths differ from standalone export");
    var code = File.ReadAllText(plain);
    if (!GCodeEngine.Simulate(code).Moves.Any(m => m.Extrude)) throw new Exception("No extrusion paths");
    var machineName = System.Text.Json.JsonDocument.Parse(File.ReadAllText(machineFile)).RootElement.GetProperty("name").GetString()!;
    using var settingsStream = archive.GetEntry("Metadata/project_settings.config")!.Open();
    using var settings = System.Text.Json.JsonDocument.Parse(settingsStream);
    if (settings.RootElement.GetProperty("printer_settings_id").GetString() != machineName)
        throw new Exception("Printer identity differs from requested profile");
    Console.WriteLine(string.Join(Environment.NewLine, result.ThreeMfFiles.Concat(result.GcodeFiles)));
    return;
}

var success = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); Console.WriteLine("PASS " + label); success++; }
if(args.Length==1&&args[0]=="--reduction-stress"){MeshReductionRegression.Stress(Check);Console.WriteLine($"ALL REDUCTION STRESS TESTS PASSED: {success} checks.");return;}
var original = "G90\nM82\nG1 X1 Y1 E0.1 F1200\nM140 S0\nM84";
var changed = GCodeEngine.InsertCooling(original, new (double,int)[]{ (100,120),(90,120),(80,120) },110);
Check(changed.Contains("M140 S100"), "vlozenie prvej etapy");
Check(changed.IndexOf("M140 S100") < changed.LastIndexOf("M140 S0"), "pred vypnutim");
Check(GCodeEngine.Simulate(changed).Seconds >= 360, "casove etapy");
try { GCodeEngine.InsertCooling(original,new (double,int)[]{(90,120),(100,120)},110);throw new Exception("not blocked"); } catch(InvalidOperationException){Check(true,"zablokovane zvysovanie teploty");}
var model = new StlModel { Name="test.stl", Triangles = new(){ new Triangle(new Vector3(0,0,2),new Vector3(10,0,2),new Vector3(0,10,2)) } };
Check(model.MirrorAxis('X').Triangles[0].B.X == 0,"mirror X preserves axis");
var separated=new StlModel{Name="two.stl",Triangles=new(){model.Triangles[0],new Triangle(new Vector3(100,100,0),new Vector3(101,100,0),new Vector3(100,101,0))}};
Check(separated.SplitConnectedShells().Count==2,"Split Bodies disconnected shells");
Check(model.OnBed().Bounds().Min.Z == 0,"polozenie na podlozku");
Check(model.Transform(new Vector3(1,2,3),Vector3.Zero,2).Bounds().Max.X == 21,"STL transformacia");
var dir=Path.Combine(Path.GetTempPath(),"b3d_native_test_"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try {
  var stl=Path.Combine(dir,"sample.stl");StlEngine.SaveBinary(model,stl);Check(StlEngine.Load(stl).Count == 1,"binary STL roundtrip");
  try { StlEngine.SaveBinary(model,stl);throw new Exception("overwrite allowed"); } catch(IOException){Check(true,"ochrana pred prepisom STL");}
  File.WriteAllText(Path.Combine(dir,"ascii.stl"),"solid x\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid x");
  Check(StlEngine.Load(Path.Combine(dir,"ascii.stl")).Count == 1,"ASCII STL import");
} finally {Directory.Delete(dir,true);}

ThreeMfRegression.Run(Check);

// Prevent silent WPF startup failures after XAML files are moved into UI folders.
var sourceRoot = new DirectoryInfo(AppContext.BaseDirectory);
while (sourceRoot != null && !File.Exists(Path.Combine(sourceRoot.FullName, "B3D.SmartPrint", "App.xaml")))
    sourceRoot = sourceRoot.Parent;
if (sourceRoot is not null) {
    var appXamlPath = Path.Combine(sourceRoot.FullName, "B3D.SmartPrint", "App.xaml");
    var appDocument = System.Xml.Linq.XDocument.Load(appXamlPath);
    var startupUri = (string?)appDocument.Root?.Attribute("StartupUri");
    Check(!string.IsNullOrWhiteSpace(startupUri), "WPF StartupUri existuje");
    var startupPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(appXamlPath)!, startupUri!.Replace('/', Path.DirectorySeparatorChar)));
    Check(File.Exists(startupPath), "WPF StartupUri ukazuje na skutocny XAML subor");
} else {
    Console.WriteLine("SKIP kontrola StartupUri - zdrojovy adresar nenajdeny (publikovany selftest)");
}

// Test closed cube, adjacent layers and rejection of invalid parameters.
var v0=new Vector3(0,0,0); var v1=new Vector3(10,0,0); var v2=new Vector3(10,10,0); var v3=new Vector3(0,10,0);
var v4=new Vector3(0,0,10); var v5=new Vector3(10,0,10); var v6=new Vector3(10,10,10); var v7=new Vector3(0,10,10);
var cube=new StlModel{Name="cube.stl",Triangles=new(){
 new(v0,v2,v1),new(v0,v3,v2), new(v4,v5,v6),new(v4,v6,v7),
 new(v0,v1,v5),new(v0,v5,v4), new(v1,v2,v6),new(v1,v6,v5),
 new(v2,v3,v7),new(v2,v7,v6), new(v3,v0,v4),new(v3,v4,v7)}};
var towerTest = BuildPlate.SupportSample();
var towerConfig = new B3DNonplanarSettings(LayerHeightMm:.2,MaximumOffsetMm:0,SolidInfill:true,
    BedSupports:true,DenseSupports:true,ContactCalibrated:true,NozzleDimensionsVerified:true);
B3DPrintJob TowerJob(B3DNonplanarSettings config) => B3DPrintJobBuilder.Build(
    B3DNonplanarPlanner.Plan(towerTest,config),new(ParametersConfirmed:true));
var towerJob = TowerJob(towerConfig);
var noInterface = towerJob.Moves.Select(m=>m.Role==B3DPathRole.Interface ? m with {Role=B3DPathRole.Support}:m).ToArray();
Check(B3DPrintValidation.Validate(noInterface,B3DNonplanarPlanner.Plan(towerTest,towerConfig),towerJob.Profile)
    .Any(i=>i.Code=="UNSUPPORTED_DEPOSITION"), "Ordinary supports cannot substitute for a calibrated interface");
Check(towerJob.ExportAllowed && towerJob.Moves.Any(m=>m.Role==B3DPathRole.Interface), "Dense support contact on synthetic fixture");
Check(!TowerJob(towerConfig with {ContactCalibrated=false}).ExportAllowed, "Uncalibrated supports blocked");
Check(!TowerJob(towerConfig with {LayerHeightMm=.25}).ExportAllowed, "Excessive contact gap blocked");
Check(!TowerJob(towerConfig with {BedSupports=false}).ExportAllowed, "Floating body without supports blocked");
var stack=B3DSliceEngine.Slice(cube,1);
Check(stack.Layers.Count==10,"B3D Engine: 10 skutocnych rezov kocky");
Check(stack.Layers.All(l=>l.ClosedContours.Count==1 && l.OpenChains==0),"B3D Engine: uzavrety obrys na kazdej vrstve");
Check(stack.Layers.All(l=>l.Segments.Count==8),"B3D Engine: hranove priesecniky");
try { B3DSliceEngine.Slice(cube,0);throw new Exception("invalid layer allowed"); }
catch(ArgumentOutOfRangeException) {Check(true,"B3D Engine: blokovana nulova vrstva");}
Check(B3DSliceEngine.Slice(cube,2).Layers.Count==5,"B3D Engine: iny pocet vrstiev pre 2mm");

Console.WriteLine($"OK: {success} kontrol");

// Extended engine regression tests
var topology=B3DMeshAnalysis.Analyze(cube);
Check(topology.IsWatertight && topology.BoundaryEdges==0,"Mesh: closed cube");
Check(Math.Abs(topology.SurfaceAreaMm2-600)<0.001,"Mesh: cube area");
Check(Math.Abs(Math.Abs(topology.SignedVolumeMm3)-1000)<0.001,"Mesh: cube volume");
var broken=new StlModel{Name="open",Triangles=cube.Triangles.Take(11).ToList()};
Check(!B3DMeshAnalysis.Analyze(broken).IsWatertight,"Mesh: detects boundary");
Check(B3DMeshAnalysis.Analyze(model).BoundaryEdges==3,"Mesh: triangle has 3 boundary edges");
var overhang=B3D.SmartPrint.Modules.Supports.B3DSupportAnalysis.FindCandidates(cube,45);
Check(overhang.CandidateTriangles==2,"Supports: down-facing triangles");
var machine=new B3D.SmartPrint.Modules.Machine.MachineLimits("test",50,50,50,110,300,true);
Check(B3D.SmartPrint.Modules.Machine.B3DMachineValidator.ValidateModel(cube,machine).Count==0,"Machine: fits");
Check(B3D.SmartPrint.Modules.Machine.B3DMachineValidator.ValidateModel(cube,machine with {Xmm=5}).Count==1,"Machine: out of bounds");
var pack=B3D.SmartPrint.Modules.Nesting.B3DNestingEngine.Pack(new []{
 new B3D.SmartPrint.Modules.Nesting.NestPart("A",10,10),
 new B3D.SmartPrint.Modules.Nesting.NestPart("B",10,10),
 new B3D.SmartPrint.Modules.Nesting.NestPart("C",10,10)},22,22,1);
Check(pack.Placed.Count==1 && pack.Unplaced.Count==2,"Nesting: bounded packing");
Check(!B3D.SmartPrint.Modules.Toolpaths.B3DToolpathStatus.ManufacturingExportAvailable,"Toolpaths: manufacturing export blocked");
Console.WriteLine($"Engine regression suite: {success} checks.");

var orcaArgs=OrcaCliBridge.Arguments(new OrcaSliceRequest("orca.exe","model.stl","machine.json","process.json","filament.json","out"));
Check(orcaArgs.Contains("--slice") && orcaArgs.Contains("--load-settings") && orcaArgs.Contains("--load-filaments"),"Orca CLI arguments");
try{OrcaCliBridge.Validate(new OrcaSliceRequest("missing.exe","missing.stl","missing.json","missing.json","missing.json","out"));throw new Exception("missing executable allowed");}catch(InvalidOperationException){Check(true,"Orca CLI missing exe blocked");}

// Own B3D geometry-to-contour path pipeline (non-manufacturing preview).
var nativePlan = B3D.SmartPrint.Modules.NativeSlicer.B3DContourPlanner.Plan(stack);
Check(nativePlan.Paths.Count == 10, "Native slicer: cube produces one contour path per layer");
Check(Math.Abs(nativePlan.TotalContourLengthMm - 400) < 0.01, "Native slicer: 10 cube contours x 40mm");
Check(nativePlan.Paths.All(p => p.Points[0] == p.Points[^1]), "Native slicer: paths explicitly closed");
Check(!nativePlan.ManufacturingReady, "Native slicer: blocks unvalidated G-code export");
Console.WriteLine($"Native slicer preview checks completed: {success}");

// Native infill algorithm tests: 10x10 cube, horizontal raster, 2mm line spacing.
var previewSettings = new B3D.SmartPrint.Modules.NativeSlicer.B3DProcessSettings(1.0, 1.6, 2.0, 2, 0, false);
var preview = B3D.SmartPrint.Modules.NativeSlicer.B3DInfillPlanner.Plan(stack, previewSettings);
Check(preview.Lines.Count == 50, "Native infill: 5 scanlines x 10 layers");
Check(Math.Abs(preview.TotalLengthMm - 500) < 0.01, "Native infill: raster length 500mm");
Check(!preview.ManufacturingReady, "Native infill: blocks manufacturing export");
var alternating = B3D.SmartPrint.Modules.NativeSlicer.B3DInfillPlanner.Plan(stack, previewSettings with { AlternateAngle = true });
Check(alternating.Lines.Count == 50, "Native infill: alternating 90-degree raster");
try { B3D.SmartPrint.Modules.NativeSlicer.B3DInfillPlanner.Plan(stack, previewSettings with { LineSpacingMm = 0 }); throw new Exception("Invalid spacing accepted"); }
catch (ArgumentOutOfRangeException) { Check(true, "Native infill: rejects zero spacing"); }
Console.WriteLine($"Native infill regression suite: {success} checks.");


// B3D Profile Engine regression: synthesized profiles, no redistributed vendor data.
var catalog=new B3D.SmartPrint.Modules.Profiles.B3DProfileCatalog();
var profileRoot=Path.Combine(Path.GetTempPath(),"b3d_profiles_"+Guid.NewGuid().ToString("N"));
void WriteProfile(string relative,string json)
{
    var name=Path.Combine(profileRoot,relative);
    Directory.CreateDirectory(Path.GetDirectoryName(name)!);
    File.WriteAllText(name,json);
}
try
{
    WriteProfile("Demo/machine/base.json","""{"type":"machine","name":"base","instantiation":"false","max_nozzle_temperature":"300","nozzle_type":"hardened"}""");
    WriteProfile("Demo/machine/Demo Printer.json","""{"type":"machine","name":"Demo A 0.4 nozzle","inherits":"base","instantiation":"true","nozzle_diameter":["0.4"],"max_bed_temperature":"110"}""");
    WriteProfile("Demo/process/standard.json","""{"type":"process","name":"Standard 0.2","instantiation":"true","layer_height":"0.2","line_width":"0.45","compatible_printers":["Demo A 0.4 nozzle"]}""");
    WriteProfile("OrcaFilamentLibrary/filament/base.json","""{"type":"filament","name":"base-filament","instantiation":"false","filament_max_volumetric_speed":["12"]}""");
    WriteProfile("OrcaFilamentLibrary/filament/PETG.json","""{"type":"filament","name":"Generic PETG","inherits":"base-filament","instantiation":"true","filament_type":["PETG"],"nozzle_temperature":["245"],"hot_plate_temp":["75"],"compatible_printers":["Demo A 0.4 nozzle"]}""");
    WriteProfile("OrcaFilamentLibrary/filament/too-hot.json","""{"type":"filament","name":"Too Hot","inherits":"base-filament","nozzle_temperature":["350"],"compatible_printers":["Demo A 0.4 nozzle"]}""");
    WriteProfile("OrcaFilamentLibrary/filament/hot-start.json","""{"type":"filament","name":"Hot Start","inherits":"base-filament","nozzle_temperature":["230"],"nozzle_temperature_initial_layer":["240","330"],"hot_plate_temp":["80"],"hot_plate_temp_initial_layer":["120"]}""");
    WriteProfile("Demo/process/invalid.json","""{"type":"process","name":"Invalid 1mm","layer_height":"1","compatible_printers":["Other machine"]}""");
    WriteProfile("Demo/process/cyclic-a.json","""{"type":"process","name":"cycle-a","inherits":"cycle-b","instantiation":"false"}""");
    WriteProfile("Demo/process/cyclic-b.json","""{"type":"process","name":"cycle-b","inherits":"cycle-a","instantiation":"false"}""");
    catalog.ImportOrcaDirectory(profileRoot);
    Check(catalog.Count(B3D.SmartPrint.Modules.Profiles.ProfileKind.Machine)==2,"Profiles: machine and shared parent imported");
    Check(catalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Machine).Count()==1,"Profiles: internal base not selectable");
    var m=catalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Machine).Single();
    var f=catalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Filament).First(x=>x.Name=="Generic PETG");
    var pr=catalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Process).First(x=>x.Name=="Standard 0.2");
    var mr=catalog.Resolve(m); var fr=catalog.Resolve(f); var proc=catalog.Resolve(pr);
    var portable=Path.Combine(profileRoot,"portable-orca");
    Directory.CreateDirectory(Path.Combine(portable,"resources","profiles"));
    var orcaPath=Path.Combine(portable,"orca-slicer.exe");
    File.WriteAllText(orcaPath,"");
    var localPresets=B3D.SmartPrint.Modules.Profiles.B3DProfileSourceLocator.DetectLocalSources(orcaPath,false);
    Check(localPresets[0].Folder==Path.Combine(portable,"resources","profiles"),"Profiles: discover manually selected portable installation first");
    var modelPath=Path.Combine(profileRoot,"demo.stl");
    StlEngine.SaveBinary(cube,modelPath);
    var assigned=new OrcaSliceRequest(orcaPath,modelPath,m.SourcePath,pr.SourcePath,f.SourcePath,profileRoot);
    OrcaCliBridge.Validate(assigned);
    try { OrcaCliBridge.Validate(assigned with {MachineProfile=f.SourcePath}); throw new Exception("Swapped preset accepted"); }
    catch(InvalidDataException){Check(true,"Orca: reject filament file used as machine before starting CLI");}
    Check(mr.Get("nozzle_type")=="hardened" && mr.Get("nozzle_diameter")=="0.4", "Profiles: printer inheritance resolves");
    Check(fr.Get("filament_max_volumetric_speed")=="12" && fr.Issues.Count==0,"Profiles: global filament inheritance");
    var validated=B3D.SmartPrint.Modules.Profiles.B3DProfileValidator.Evaluate(mr,fr,proc);
    Check(!validated.HasErrors,"Profiles: compatible demo machine, filament and process");
    Check(validated.RecommendedFlowLimitedSpeedMmPerS>130 && validated.RecommendedFlowLimitedSpeedMmPerS<140,
        "Profiles: flow-aware calculated estimate");
    var hot=catalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Filament).First(x=>x.Name=="Too Hot");
    Check(B3D.SmartPrint.Modules.Profiles.B3DProfileValidator.Evaluate(mr,catalog.Resolve(hot),proc).HasErrors,
        "Profiles: reject declared thermal limit exceedance");
    var hotStart=catalog.Entries.Single(p=>p.Name=="Hot Start");
    var hotStartCheck=B3D.SmartPrint.Modules.Profiles.B3DProfileValidator.Evaluate(mr,catalog.Resolve(hotStart),proc);
    Check(hotStartCheck.Findings.Any(v=>v.Code=="NOZZLE_TEMPERATURE_LIMIT") &&
        hotStartCheck.Findings.Any(v=>v.Code=="BED_TEMPERATURE_LIMIT"),"Profiles: check initial layer and second nozzle temperatures");
    Check(catalog.CanSelect(pr,m.Name) && !catalog.CanSelect(pr,"Other machine"),"Profiles: filter printer-specific process");
    var secondSource=Path.Combine(profileRoot,"portable");
    WriteProfile("portable/OrcaFilamentLibrary/filament/base.json","""{"type":"filament","name":"base-filament","instantiation":"false","filament_max_volumetric_speed":["8"]}""");
    catalog.ImportOrcaDirectory(secondSource);
    Check(catalog.Resolve(f).Get("filament_max_volumetric_speed")=="12","Profiles: prefer shared parent from the same installation");
    var wrong=catalog.Selectable(B3D.SmartPrint.Modules.Profiles.ProfileKind.Process).First(x=>x.Name=="Invalid 1mm");
    Check(B3D.SmartPrint.Modules.Profiles.B3DProfileValidator.Evaluate(mr,fr,catalog.Resolve(wrong)).HasErrors,
        "Profiles: incompatible process and excessive layer blocked");
    var cyclic=catalog.Entries.First(x=>x.Name=="cycle-a");
    Check(catalog.Resolve(cyclic).Issues.Any(x=>x.Message.Contains("Cyklické")),"Profiles: inheritance cycle detected");
    Check(B3D.SmartPrint.Modules.Profiles.B3DMaterialLibrary.Known.Count>=40,
        "Materials: 40+ known families without guessed temperatures");
    Check(B3D.SmartPrint.Modules.Profiles.B3DMaterialLibrary.Identify("Generic PA12-CF")?.MayBeAbrasive==true,
        "Materials: composite abrasive warning classification");
    var saved=B3D.SmartPrint.Modules.Profiles.B3DProfileOverrides.Save(m,new Dictionary<string,string>{{"max_bed_temperature","90"}},profileRoot);
    Check(File.Exists(saved) && File.ReadAllText(m.SourcePath).Contains("\"110\""),"Profiles: local override preserves source");
    Check(B3D.SmartPrint.Modules.Profiles.B3DProfileOverrides.Read(saved).ManufacturerVerified==false,
        "Profiles: user modifications never marked manufacturer-verified");
    var ini=Path.Combine(profileRoot,"PrusaDemo.ini");
    File.WriteAllText(ini,"[printer:Demo MK]\nnozzle_diameter = 0.4\n[filament:Generic PLA]\nnozzle_temperature = 215\n[print:Normal]\nlayer_height = 0.2\n");
    var n=B3D.SmartPrint.Modules.Profiles.B3DPrusaIniImporter.Import(ini,catalog);
    Check(n==3,"Profiles: Prusa vendor INI import");
    // Catalog scales by reading profiles, without shipping invented machine parameters.
    for(int i=0;i<120;i++)
        WriteProfile($"Extra/machine/Test_{i}.json", "{\"type\":\"machine\",\"name\":\"Synthetic "+i+"\",\"nozzle_diameter\":[\"0.4\"]}");
    catalog.ImportOrcaDirectory(profileRoot);
    Check(catalog.Count(B3D.SmartPrint.Modules.Profiles.ProfileKind.Machine)>=123,"Profiles: large scalable model index");
    Check(catalog.Issues.Count==0,"Profiles: synthetic input parsed without warnings");
}
finally {Directory.Delete(profileRoot,true);}
Console.WriteLine($"Profile engine regression suite: {success} checks.");

// First independent extrusion-free 2D planner smoke tests.
var previewStack=B3DSliceEngine.Slice(cube,0.2);
var firstPassSettings=new B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathSettings(
    0.4,2,2,2,2.0,0.4,45,true);
var toolPreview=B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(previewStack,firstPassSettings);
Check(toolPreview.LayerCount==50 && !toolPreview.ManufacturingReady,
    "Native preview: 50 layers and no manufacturing export");
Check(toolPreview.Paths.Count(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.OuterWall)==50,
    "Native preview: outer offset wall on every layer");
Check(toolPreview.Paths.Count(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.InnerWall)==50,
    "Native preview: second inset wall on every layer");
Check(toolPreview.Paths.Any(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.SolidInfill) &&
    toolPreview.Paths.Any(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.SparseInfill),
    "Native preview: solid bottom/top and sparse middle layers");
var firstOuter=toolPreview.Paths.First(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.OuterWall);
Check(Math.Abs(firstOuter.LengthMm-38.4)<0.01,
    "Native preview: nozzle-aware 0.2mm first-wall inset for 10mm cube");
Check(toolPreview.Paths.Where(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.SolidInfill ||
    x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.SparseInfill)
    .SelectMany(x=>x.Points).All(p=>p.X>0.8 && p.X<9.2 && p.Y>0.8 && p.Y<9.2),
    "Native preview: raster constrained to inner region");
var concavePoly=new B3D.SmartPrint.Core.SlicePoint[]{new(0,0),new(10,0),new(10,10),new(5,5),new(0,10),new(0,0)};
var concaveSlice=new B3D.SmartPrint.Core.SliceStack(0.2,
    new B3D.SmartPrint.Core.SliceLayer[]{new(0.1,Array.Empty<B3D.SmartPrint.Core.SliceSegment>(),
    new IReadOnlyList<B3D.SmartPrint.Core.SlicePoint>[] {concavePoly},0)},
    Array.Empty<string>());
var rejected=B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(concaveSlice,firstPassSettings);
Check(rejected.Paths.Count>0,
    "Native preview: concave geometry produces offset paths");
var holeSlice=new B3D.SmartPrint.Core.SliceStack(0.2,
    new B3D.SmartPrint.Core.SliceLayer[]{new(0.1,Array.Empty<B3D.SmartPrint.Core.SliceSegment>(),
    new IReadOnlyList<B3D.SmartPrint.Core.SlicePoint>[] {concavePoly, concavePoly},0)},
    Array.Empty<string>());
Check(B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(holeSlice,firstPassSettings).Paths.Count==0,
    "Native preview: identical rings cancel under even-odd fill");
using(var cancelled=new System.Threading.CancellationTokenSource())
{
    cancelled.Cancel();
    try {
        B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(previewStack,firstPassSettings,cancelled.Token);
        throw new Exception("Cancellation was ignored");
    } catch(OperationCanceledException) {Check(true,"Native preview: cancel supported");}
}
Console.WriteLine($"Profile + native preview source tests defined: {success} checks.");

// Prevent inset from reappearing after crossing the polygon centerline.
var tinyPoly=new B3D.SmartPrint.Core.SlicePoint[]{new(0,0),new(1,0),new(1,1),new(0,1),new(0,0)};
var smallSlice=new B3D.SmartPrint.Core.SliceStack(0.2,
    new B3D.SmartPrint.Core.SliceLayer[]{new(0.1,Array.Empty<B3D.SmartPrint.Core.SliceSegment>(),
        new IReadOnlyList<B3D.SmartPrint.Core.SlicePoint>[] {tinyPoly},0)},Array.Empty<string>());
var collapsed=B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(smallSlice,
    firstPassSettings with {LineWidthMm=0.5,WallCount=5,SolidLineSpacingMm=0.5});
Check(collapsed.Paths.Count(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.InnerWall)==0,
    "Native preview: collapsed tiny inner walls are refused");

// An 8mm inner region with 3mm spacing has candidates at 1.5, 4.5, 7.5mm.
// A 3.3mm spacing places the third candidate outside; it must be skipped.
foreach (var spacingCase in new[] { (Spacing: 3.0, Expected: 3), (Spacing: 3.3, Expected: 2), (Spacing: 16.0, Expected: 0) })
{
    var rasterPreview = B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(
        previewStack, firstPassSettings with { BottomSolidLayers=0, TopSolidLayers=0,
            SparseAngleDegrees=0, AlternateAngle=false, SparseLineSpacingMm=spacingCase.Spacing });
    var rasterPaths=rasterPreview.Paths.Where(x=>x.Role==B3D.SmartPrint.Modules.NativeSlicer.B3DPathRole.SparseInfill).ToArray();
    Check(rasterPaths.Length==50*spacingCase.Expected,
        $"Native preview: partial raster row with spacing {spacingCase.Spacing}");
    Check(rasterPaths.SelectMany(x=>x.Points).All(p=>p.X>=1 && p.X<=9 && p.Y>=1 && p.Y<9),
        "Native preview: partial raster stays inside inset");
}
Console.WriteLine($"Basic regression suite: {success} checks.");

PolygonRegression.Run(Check);
MotionRegression.Run(Check);
NonplanarRegression.Run(Check,cube);
PrintRegression.Run(Check,cube);
SupportAccessRegression.Run(Check,cube);
SliceLayer StepLayer(int index, double extent) => new(index*.2+.1, Array.Empty<SliceSegment>(),
    new[] {new SlicePoint[]{new(0,0),new(extent,0),new(extent,10),new(0,10),new(0,0)}},0,.2,(index+1)*.2);
var ledge = new SliceStack(.2, Enumerable.Range(0,10).Select(i=>StepLayer(i,i<8?10:20)).ToArray(),Array.Empty<string>());
var columns = B3DBedSupports.Plan(ledge,.42,45,2.5,default);
Check(columns.Select(p=>p.LayerIndex).Distinct().SequenceEqual(Enumerable.Range(0,7)), "Supports reach bed with one empty layer");
Check(columns.Where(p=>p.Role==B3DPathRole.Interface).Select(p=>p.LayerIndex).Distinct().SequenceEqual(new[]{5,6}), "Supports two contact layers");
Check(columns.SelectMany(p=>p.Points).All(p=>p.X>10.45 && p.X<20), "Supports preserve side clearance");
var closed = ledge with {Layers=ledge.Layers.Prepend(StepLayer(0,20)).ToArray()};
Check(B3DBedSupports.Plan(closed,.42,45,2.5,default).Count==0, "Supports avoid unreachable cavities");
BambuRegression.Run(Check);
PreviewMeshRegression.Run(Check);
MeshReductionRegression.Run(Check);
if(sourceRoot is not null)
{
    foreach(var example in Directory.EnumerateFiles(Path.Combine(sourceRoot.FullName,"Examples"),"*.stl").OrderBy(p=>p))
    {
        var exampleModel=StlEngine.Load(example);
        Check(B3DMeshAnalysis.Analyze(exampleModel).IsWatertight,"Example watertight: "+Path.GetFileName(example));
        if(Path.GetFileName(example).StartsWith("04_"))
        {
            var supported = B3DNonplanarPlanner.Plan(exampleModel,new(LayerHeightMm:.2,MaximumOffsetMm:0,BedSupports:true,SolidInfill:true,NozzleDimensionsVerified:true));
            var curvedSupports = B3DNonplanarPlanner.Plan(exampleModel, towerConfig with
                { MaximumOffsetMm=.3, TransitionHeightMm=1, ConformalTop=true, GridSize=9 });
            Check(curvedSupports.Field.MaximumOffsetMm>0 && curvedSupports.Paths.Any(p=>p.Role==B3DPathRole.Support)
                && curvedSupports.Issues.Any(i=>i.Code=="CONTACT_MODE" && i.Blocking),
                "Nonplanar and dense supports combined remain preview-only");
            var supportJob = B3DPrintJobBuilder.Build(supported,new(ParametersConfirmed:true));
            Check(supportJob.Moves.Any(m=>m.Role==B3DPathRole.Support && m.FilamentDelta>0), "Support extrusion reaches preview");
            Check(!supportJob.ExportAllowed && supportJob.Issues.Any(i=>i.Code=="SUPPORT_PREVIEW"), "Unverified contacts cannot export");
        }
        var examplePlan=B3D.SmartPrint.Modules.NativeSlicer.B3DLayerPathPlanner.Plan(B3DSliceEngine.Slice(exampleModel,0.2),firstPassSettings);
        Check(examplePlan.Paths.Count>0 && !examplePlan.Warnings.Any(w=>w.Contains("skipped")),"Example sliced: "+Path.GetFileName(example));
    }
}
Console.WriteLine($"ALL ENGINE TESTS PASSED: {success} checks.");

if(args.Length==2 && args[0]=="--export-reference")
{
    var folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);
    var source=PrintRegression.Roof();
    var config=new B3D.SmartPrint.Modules.Nonplanar.B3DNonplanarSettings(LayerHeightMm:0.2,GridSize:9,
        MaximumOffsetMm:1,TransitionHeightMm:4,NozzleDimensionsVerified:true,ConformalTop:true,SolidInfill:true);
    var paths=B3D.SmartPrint.Modules.Nonplanar.B3DNonplanarPlanner.Plan(source,config);
    var profile=new B3D.SmartPrint.Modules.Printing.B3DPrintProfile(Name:"Synthetic generic Marlin reference - NOT a printer preset",ParametersConfirmed:true);
    var job=B3D.SmartPrint.Modules.Printing.B3DPrintJobBuilder.Build(paths,profile);
    StlEngine.SaveBinary(source,Path.Combine(folder,"05_Conformal_Roof.stl"));
    job.Export(Path.Combine(folder,"05_Conformal_GenericMarlin.gcode"));
    File.WriteAllText(Path.Combine(folder,"05_Conformal_Report.json"),System.Text.Json.JsonSerializer.Serialize(new {
        Schema="b3d.reference.execution.v1",Profile=profile,job.ExportAllowed,job.Issues,
        SourceSha256=job.SourceHash,GcodeSha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(job.Gcode))),
        MoveCount=job.Moves.Count,Note="Synthetic reference profile; no physical printer certification; not a Bambu/Prusa preset."
    },new System.Text.Json.JsonSerializerOptions {WriteIndented=true}));
    Console.WriteLine($"REFERENCE EXPORT: {job.Moves.Count} moves; geometric/profile checks passed; no physical printer certification.");
}

var jobRoot = Directory.CreateTempSubdirectory("b3d_test_").FullName;
try
{
    var job = Directory.CreateDirectory(Path.Combine(jobRoot, "job")).FullName;
    File.WriteAllText(Path.Combine(jobRoot, "old.gcode"), "G90");
    File.WriteAllText(Path.Combine(job, "empty.gcode"), "");
    File.WriteAllText(Path.Combine(job, "project.3mf"), "project");
    try { OrcaCliBridge.CollectOutput(job, 0, "test"); throw new Exception("Missing output accepted"); }
    catch (InvalidDataException) { Check(true, "Orca: ignore stale, empty and project files"); }
    var part=Path.Combine(job,"part.GCODE");
    File.WriteAllText(part,"G90\nG1 X10 Y10 ; E1\nG1 E0.5");
    try { OrcaCliBridge.CollectOutput(job,0,"test"); throw new Exception("Travel-only export accepted"); }
    catch(InvalidDataException){Check(true,"Orca: travel and priming alone cannot pass as a print");}
    const string toolpath="G90\nM83\nG1 X10 Y10 E0.5 F1200";
    File.WriteAllText(part,toolpath);
    var plate=Path.Combine(job,"plate.gcode.3mf");
    using(var archive=System.IO.Compression.ZipFile.Open(plate,System.IO.Compression.ZipArchiveMode.Create))
        archive.CreateEntry("Metadata/project_settings.config");
    try { OrcaCliBridge.CollectOutput(job,0,"test"); throw new Exception("Empty 3MF accepted"); }
    catch(InvalidDataException){Check(true,"Orca: reject settings-only plate");}
    using(var archive=System.IO.Compression.ZipFile.Open(plate,System.IO.Compression.ZipArchiveMode.Update))
    using(var writer=new StreamWriter(archive.CreateEntry("Metadata/plate_1.gcode").Open()))
        writer.Write(toolpath);
    var outputs = OrcaCliBridge.CollectOutput(job, 0, "ok");
    Check(outputs.GcodeFiles.Count == 1 && outputs.ThreeMfFiles.Count == 1, "Orca: classify output names");
    var failedJob = OrcaCliBridge.CollectOutput(job, 2, "error");
    Check(failedJob.ExitCode == 2 && failedJob.GcodeFiles.Count + failedJob.ThreeMfFiles.Count == 0, "Orca: discard partial output");
    var sample = Path.Combine(jobRoot, "cube.stl");
    StlEngine.SaveBinary(cube, sample);
    var roundTripSections = B3DSliceEngine.Slice(StlEngine.Load(sample), 0.2);
    Check(roundTripSections.Layers.Count == 50 && roundTripSections.Layers.All(l => l.ClosedContours.Count == 1), "STL roundtrip: 50 closed sections");
}
finally { Directory.Delete(jobRoot, true); }

var orientations = B3D.SmartPrint.Modules.Supports.B3DOrientationAnalysis.Compare(cube, cube.Triangles[0]);
Check(orientations.Count == 6 && orientations.All(c => Math.Abs(c.BedArea - 100) < 0.001 && c.OverhangArea == 0),
    "Orientation: bed contact excluded in all six cube poses");
var raised = cube.Transform(new Vector3(3,3,10), Vector3.Zero, 0.5f);
var offset = raised.Transform(new Vector3(8,0,0), Vector3.Zero, 1);
var bracket = new StlModel { Name = "offset", Triangles = cube.Triangles.Concat(offset.Triangles).ToList() };
var unrotated = B3D.SmartPrint.Modules.Supports.B3DOrientationAnalysis.Compare(bracket, offset.Triangles[0]).Single(c => c.Rotation == Vector3.Zero);
Check(Math.Abs(unrotated.ProtectedArea - 25) < 0.001 && Math.Abs(unrotated.OverhangArea - 25) < 0.001,
    "Orientation: both triangles of the protected raised plane counted");

Check(GCodeEngine.Simulate("G90\nM83\nG1 X1 Y2 E.6566\nG1 X2 E-.1").Moves.First().Extrude, "G-code: leading decimal extrusion (Voron/Klipper)");

GCodePreviewRegression.Run(Check);
var demo = BuildPlate.SampleCube();
var demoReport = B3DMeshAnalysis.Analyze(demo);
Check(demoReport.IsWatertight && Math.Abs(demoReport.SignedVolumeMm3 - 8000) < .001, "Demo: 20 mm cube");
var demoPlate = BuildPlate.Arrange(new[] { demo, demo }, 200, 200, 5);
var (plateMin, plateMax) = demoPlate.Bounds();
Check(plateMin == new Vector3(77.5f,90,0) && plateMax == new Vector3(122.5f,110,20), "Plate: copies centered with clearance");
Check(B3DSliceEngine.Slice(demoPlate,.2).Layers.All(layer => layer.ClosedContours.Count == 2), "Plate: both islands present on every layer");
try { BuildPlate.Arrange(new[] { demo, demo }, 30,30, 5); throw new Exception("Partial layout accepted"); }
catch (InvalidDataException) { Check(true, "Plate: reject partial layouts"); }
Console.WriteLine($"Completed {success} checks.");
