using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.Printing;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    CancellationTokenSource? npCancellation;
    B3DNonplanarResult? latestNonplanar;
    B3DPrintJob? latestPrintJob;
    B3DBambuCarrier? bambuCarrier;
    void NonplanarPrinterChanged(object sender,SelectionChangedEventArgs e)
    {
        if(PrintBedX is null)return;
        bambuCarrier=null;BambuSameModel.IsChecked=false;
        BambuCarrierText.Text="Načítaj novú referenciu pre zvolený stroj.";
        var h=NpPrinter.SelectedIndex==2;var b=NpPrinter.SelectedIndex>0;
        PrintBedX.Text=b?(h?"340":"256"):"200";PrintBedY.Text=b?(h?"320":"256"):"200";PrintMaxZ.Text=b?(h?"340":"256"):"200";
        PrintBedX.IsReadOnly=b;PrintBedY.IsReadOnly=b;PrintMaxZ.IsReadOnly=b;
        if(ModelViewport is not null&&NonplanarViewport is not null&&PrintBedX is not null)ApplyPlate(sender,e);
    }
    void LoadBambuCarrier(object sender,RoutedEventArgs e)
    {
        if(NpPrinter.SelectedIndex==0){MessageBox.Show("Najprv vyber Bambu P1S alebo H2S.");return;}
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Naslicovaná podložka Bambu Studio|*.3mf;*.gcode"};
        if(dialog.ShowDialog()!=true)return;
        try
        {
            var loaded=B3DBambuCarrier.Load(dialog.FileName,NpPrinter.SelectedIndex==1?"P1S":"H2S");
            bambuCarrier=loaded;BambuSameModel.IsChecked=false;
            BambuCarrierText.Text=System.IO.Path.GetFileName(dialog.FileName)+$" • {loaded.Printer} • XY {loaded.Minimum.X:0.##},{loaded.Minimum.Y:0.##}–{loaded.Maximum.X:0.##},{loaded.Maximum.Y:0.##}";
            MessageBox.Show("Referencia načítaná. Nastav posun modelu X/Y na rovnaké umiestnenie ako v Bambu Studio. Znova vypočítaj dráhy.");
        }
        catch(Exception ex){bambuCarrier=null;BambuCarrierText.Text="Referencia odmietnutá: "+ex.Message;}
    }
    void SaveNonplanarReport(object sender,RoutedEventArgs e)
    {
        if(latestNonplanar is null)return;
        var dialog=new Microsoft.Win32.SaveFileDialog {Filter="JSON report|*.json",FileName="B3D_Nonplanar_Report.json",OverwritePrompt=true};
        if(dialog.ShowDialog()!=true)return;
        try {System.IO.File.WriteAllText(dialog.FileName,System.Text.Json.JsonSerializer.Serialize(new {
            Nonplanar=System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(B3DNonplanarReport.ToJson(latestNonplanar)),
            PrintJob=latestPrintJob is null?null:new {latestPrintJob.Profile,latestPrintJob.ExportAllowed,latestPrintJob.Issues,MoveCount=latestPrintJob.Moves.Count,
                GcodeSha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(latestPrintJob.Gcode))) }
        },new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));}
        catch(Exception ex){MessageBox.Show(ex.Message,"Report sa nepodarilo uložiť");}
    }
    void OpenNonplanarPlayback(object sender,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="B3D G-code / Bambu podložka|*.gcode;*.3mf"};
        if(dialog.ShowDialog()!=true)return;
        try
        {
            var code=B3DBambuCarrier.ReadPlaybackFile(dialog.FileName);
            if(!code.Contains(";END_B3D")&&!code.Contains(";B3D_BODY_START"))throw new System.IO.InvalidDataException("Tento prehrávač podporuje exportovaný B3D XYZ/M83 G-code; iný dialekt otvor v G-code Studio.");
            var moves=code.Contains(";B3D_BODY_START")?B3DBambuCarrier.ReadBody(code):B3DGcodeCodec.Decode(code);
            var imported=new B3DPrintJob(moves,new B3DPrintProfile(Name:"Načítaný B3D G-code"),
                new[]{new B3DPrintIssue("REPLAY_ONLY","Načítaný súbor sa iba prehráva. Profil a geometrické overenie treba obnoviť zo zdrojového modelu.")},code,"");
            new B3DNonplanarPreviewWindow(imported){Owner=this}.Show();
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Prehrávanie G-code");}
    }
    void OpenNonplanarStl(object sender,RoutedEventArgs e)
    {
        OpenStl(sender,e);NonplanarModelText.Text=activeModel?.Name??"Žiadny model";
    }
    void CancelNonplanar(object sender,RoutedEventArgs e)
    {
        npCancellation?.Cancel();NonplanarCancelButton.IsEnabled=false;NonplanarStage.Text="Ruším výpočet...";
    }
    async void RunNonplanar(object sender,RoutedEventArgs e)
    {
        if(npCancellation is not null||nativePreviewCancellation is not null||meshReductionCancellation is not null)return;
        if(activeModel is null){MessageBox.Show("Najprv otvor STL model.");return;}
        static double N(TextBox box)=>double.Parse(box.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture);
        using var cts=new CancellationTokenSource();bool finished=false;
        try
        {
            var settings=new B3DNonplanarSettings(LayerHeightMm:N(NpLayer),LineWidthMm:N(NpWidth),
                MaximumOffsetMm:NpObjective.SelectedIndex==0?0:N(NpOffset),TransitionHeightMm:N(NpTransition),MaximumSlopeDegrees:N(NpSlope),
                FilamentDiameterMm:N(NpFilament),PrintSpeedMmPerSecond:N(NpFeed),MaxFlowMm3PerSecond:N(NpFlow),
                MaximumZSpeedMmPerSecond:N(NpZSpeed),GridSize:9,NozzleTipRadiusMm:N(NpTipRadius),
                NozzleBodyRadiusMm:N(NpBodyRadius),NozzleBodyStartHeightMm:N(NpBodyStart),
                NozzleBodyTopHeightMm:N(NpBodyTop),NozzleDimensionsVerified:NpMeasured.IsChecked==true,
                ConformalTop:NpObjective.SelectedIndex==1,SolidInfill:NpSolidPrint.IsChecked==true);
            settings.Validate();
            var printProfile=new B3DPrintProfile(BedX:N(PrintBedX),BedY:N(PrintBedY),MaxZ:N(PrintMaxZ),
                OffsetX:N(PrintOffsetX),OffsetY:N(PrintOffsetY),NozzleTemperature:N(PrintNozzleTemp),BedTemperature:N(PrintBedTemp),
                ZSpeed:N(NpZSpeed),Retraction:N(PrintRetract),RetractionSpeed:N(PrintRetractSpeed),
                TravelClearance:N(PrintClearance),ParametersConfirmed:PrintConfirmed.IsChecked==true,
                FanPercent:int.Parse(PrintFan.Text,System.Globalization.CultureInfo.InvariantCulture));
            var carrier=NpPrinter.SelectedIndex>0?bambuCarrier:null;
            if(NpPrinter.SelectedIndex>0&&carrier is null)throw new InvalidOperationException("Načítaj naslicovanú referenciu pre zvolenú tlačiareň Bambu.");
            if(carrier is not null)
            {
                if(Math.Abs(settings.FilamentDiameterMm-1.75)>0.001)throw new InvalidOperationException("Bambu export vyžaduje filament 1,75 mm.");
                printProfile=carrier.Configure(printProfile);
            }
            bool sameModel=BambuSameModel.IsChecked==true;
            printProfile.Validate();
            var source=new StlModel{Name=activeModel.Name,Triangles=activeModel.Triangles.ToList()};
            npCancellation=cts;NonplanarModelText.Text=source.Name;
            latestNonplanar=null;latestPrintJob=null;NonplanarReportButton.IsEnabled=false;
            NonplanarRunButton.IsEnabled=false;NativePreviewButton.IsEnabled=false;
            NonplanarCancelButton.IsEnabled=true;NonplanarProgress.IsIndeterminate=true;
            NonplanarIssues.Clear();
            IProgress<string> progress=new Progress<string>(message=>
            {
                if(finished||nativeWindowClosed)return;
                NonplanarStage.Text=message;Status.Text="B3D Slicer: "+message;
            });
            var calculation=await Task.Run(()=>
            {
                var paths=B3DNonplanarPlanner.Plan(source,settings,cts.Token,progress);
                progress.Report("Pohyby, kontrola podopretosti, kolízie a G-code");
                var job=B3DPrintJobBuilder.Build(paths,printProfile,cts.Token);
                if(carrier is not null)job=carrier.Wrap(job,sameModel);
                return (Result:paths,Job:job);
            },cts.Token);
            var result=calculation.Result;var printJob=calculation.Job;
            cts.Token.ThrowIfCancellationRequested();finished=true;
            if(nativeWindowClosed)return;
            latestNonplanar=result;latestPrintJob=printJob;NonplanarReportButton.IsEnabled=true;
            NonplanarSummary.Text=$"{source.Name}\n{result.LayerCount} vrstiev • {result.Paths.Count:N0} dráh • {(result.Field.MaximumOffsetMm==0?"rovinné":"nonplanárne")} vrstvy\n"+
                $"Max. deformácia {result.Field.MaximumOffsetMm:0.###} mm • sieť po zjemnení {result.WarpedTriangleCount:N0} trojuholníkov\n"+
                $"Konzervatívny rozsah hrúbky {result.MinimumLayerMm:0.###}–{result.MaximumLayerMm:0.###} mm\n\n"+
                $"Rovinné vrstvy: súčet rizikových plôch {result.PlanarRisk.UnsupportedAreaSumMm2:0.##} mm², {result.PlanarRisk.FlaggedLayers} rizikových vrstiev.\n"+
                $"Deformačný priestor: {result.DeformedRisk.UnsupportedAreaSumMm2:0.##} mm², {result.DeformedRisk.FlaggedLayers} rizikových vrstiev.\n"+
                "Geometrické skóre nie je objem podpier.\n"+
                (result.SupportAccess is {Available:true} access?$"Dutiny: {access.EnclosedVoidVolumeMm3:0.##} mm³ • riziková plocha nad uzavretým vzduchom {access.EnclosedRiskMm2:0.##} mm² • nad vonkajším vzduchom {access.AccessibleRiskMm2:0.##} mm² (mriežka {access.CellSizeMm:0.##} mm).\n":"Analýza dutín nedostupná.\n")+
                $"Pohyby {printJob.Moves.Count:N0} • export: {(printJob.ExportAllowed?"povolený pre zadaný profil":"odmietnutý – pozri problémy")}";
            NonplanarIssues.Text=(result.SupportAccess?.Note??"")+"\n\n"+string.Join("\n\n",printJob.Issues.Select(i=>(i.Blocking?"BLOKUJE EXPORT":"INFO")+" • "+i.Code+"\n"+i.Message));
            NonplanarStage.Text="Výpočet dokončený";Status.Text="B3D Slicer: výpočet a porovnanie dokončené.";
            new B3DNonplanarPreviewWindow(printJob,carrier){Owner=this}.Show();
        }
        catch(OperationCanceledException){NonplanarStage.Text="Výpočet zrušený.";}
        catch(Exception ex)
        {
            NonplanarStage.Text="Výpočet odmietnutý.";NonplanarIssues.Text=ex.Message;
            Status.Text="B3D Slicer: výpočet odmietnutý – podrobnosti v karte.";
        }
        finally
        {
            finished=true;npCancellation=null;NonplanarProgress.IsIndeterminate=false;
            NonplanarRunButton.IsEnabled=true;NativePreviewButton.IsEnabled=true;NonplanarCancelButton.IsEnabled=false;
        }
    }
}
