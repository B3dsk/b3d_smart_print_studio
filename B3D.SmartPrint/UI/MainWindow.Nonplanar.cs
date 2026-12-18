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
        PrintConfirmed.IsChecked=NpMeasured.IsChecked=false;
        BambuOptions.Visibility=b?Visibility.Visible:Visibility.Collapsed;
        TemperatureOptions.Visibility=b?Visibility.Collapsed:Visibility.Visible;
        SettingsChanged();
        FitModel(sender,e);
    }
    void LoadBambuCarrier(object sender,RoutedEventArgs e)
    {
        if(NpPrinter.SelectedIndex==0){MessageBox.Show("Najprv vyber Bambu P1S alebo H2S.");return;}
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Naslicovaná podložka Bambu Studio|*.3mf;*.gcode"};
        if(dialog.ShowDialog()!=true)return;
        BambuSameModel.IsChecked=false;
        SettingsChanged();
        try
        {
            var loaded=B3DBambuCarrier.Load(dialog.FileName,NpPrinter.SelectedIndex==1?"P1S":"H2S",NozzleMm);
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
                GcodeSha256=latestPrintJob.Gcode.Length==0?null:Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(latestPrintJob.Gcode))) }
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
            if(!code.Contains(";END_B3D")&&!code.Contains(";B3D_BODY_START"))throw new System.IO.InvalidDataException("Tento prehrávač podporuje exportovaný B3D XYZ/M83 G-code; ostatné súbory otvor v karte Kontrola G-code.");
            var moves=code.Contains(";B3D_BODY_START")?B3DBambuCarrier.ReadBody(code):B3DGcodeCodec.Decode(code);
            var imported=new B3DPrintJob(moves,new B3DPrintProfile(Name:"Načítaný B3D G-code"),
                new[]{new B3DPrintIssue("REPLAY_ONLY","Načítaný súbor sa iba prehráva. Profil a geometrické overenie treba obnoviť zo zdrojového modelu.")},code,"");
            new B3DNonplanarPreviewWindow(imported){Owner=this}.Show();
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"Prehrávanie G-code");}
    }
    void CancelNonplanar(object sender,RoutedEventArgs e)
    {
        npCancellation?.Cancel();NonplanarCancelButton.IsEnabled=false;NonplanarStage.Text="Ruším výpočet...";
    }
    static FormatException InvalidValue(TextBox box, string message)
    {
        for (DependencyObject? element = box; element != null; element = LogicalTreeHelper.GetParent(element))
            if (element is Expander expander) expander.IsExpanded = true;
        box.Focus();
        box.SelectAll();
        box.BringIntoView();
        return new FormatException($"{System.Windows.Automation.AutomationProperties.GetName(box)} – {message}");
    }

    static double N(TextBox box) =>
        double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
            out var value) && double.IsFinite(value) ? value : throw InvalidValue(box, "zadaj platné číslo.");

    static int WholeNumber(TextBox box) =>
        int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value : throw InvalidValue(box, "zadaj celé číslo.");

    async void RunNonplanar(object sender,RoutedEventArgs e)
    {
        if(!WorkspaceSlice.IsEnabled)return;
        if(activeModel is null){MessageBox.Show("Najprv otvor STL alebo 3MF, prípadne zvoľ Ukážka.");return;}
        using var cts=new CancellationTokenSource();bool finished=false;
        try
        {
            bool compareModes = sender == CompareModes;
            var width = N(NpWidth);
            if (width < NozzleMm*.8 || width > NozzleMm*1.6)
                throw InvalidValue(NpWidth, $"zvoľ {NozzleMm*.8:0.###} až {NozzleMm*1.6:0.###} mm pre zvolenú trysku.");
            var settings=new B3DNonplanarSettings(LayerHeightMm:N(NpLayer),LineWidthMm:width,
                NozzleDiameterMm:NozzleMm, ExtrusionMultiplier:N(FlowRatio)/100,
                MaximumNormalLayerMm:Math.Min(.8,Math.Min(width,NozzleMm)*.8),
                MaximumOffsetMm:NpObjective.SelectedIndex==0 && !compareModes ?0:N(NpOffset),TransitionHeightMm:NpObjective.SelectedIndex==0 && !compareModes ?4:N(NpTransition),MaximumSlopeDegrees:NpObjective.SelectedIndex==0 && !compareModes ?12:N(NpSlope),
                FilamentDiameterMm:N(NpFilament),PrintSpeedMmPerSecond:N(NpFeed),MaxFlowMm3PerSecond:N(NpFlow),
                MaximumZSpeedMmPerSecond:N(NpZSpeed),GridSize:9,NozzleTipRadiusMm:N(NpTipRadius),
                NozzleBodyRadiusMm:N(NpBodyRadius),NozzleBodyStartHeightMm:N(NpBodyStart),
                NozzleBodyTopHeightMm:N(NpBodyTop),NozzleDimensionsVerified:NpMeasured.IsChecked==true,
                ConformalTop:NpObjective.SelectedIndex==1,SolidInfill:NpSolidPrint.IsChecked==true,
                BedSupports:BedSupports.IsChecked==true, SupportPitch:BedSupports.IsChecked==true && DenseSupports.IsChecked!=true?N(SupportPitch):2.5,
                DenseSupports:BedSupports.IsChecked==true && DenseSupports.IsChecked==true,
                ContactCalibrated:ContactCalibrated.IsChecked==true,
                OverhangDegrees:BedSupports.IsChecked==true?N(SupportAngle):45,
                WallCount:WholeNumber(NpWalls),BottomLayers:WholeNumber(NpBottom),
                TopLayers:WholeNumber(NpTop),InfillPercent:NpSolidPrint.IsChecked==true?100:N(NpDensity));
            settings.Validate();
            var printProfile=new B3DPrintProfile(BedX:N(PrintBedX),BedY:N(PrintBedY),MaxZ:N(PrintMaxZ),
                OffsetX:N(PrintOffsetX),OffsetY:N(PrintOffsetY),NozzleTemperature:NpPrinter.SelectedIndex==0?N(PrintNozzleTemp):220,BedTemperature:NpPrinter.SelectedIndex==0?N(PrintBedTemp):60,
                TravelSpeed:N(TravelFeed),ZSpeed:N(NpZSpeed),Retraction:N(PrintRetract),RetractionSpeed:N(PrintRetractSpeed),
                TravelClearance:N(PrintClearance),ParametersConfirmed:PrintConfirmed.IsChecked==true,
                FanPercent:WholeNumber(PrintFan));
            var carrier=NpPrinter.SelectedIndex>0?bambuCarrier:null;
            bool missingCarrier=NpPrinter.SelectedIndex>0&&carrier is null;
            if(carrier is not null)
            {
                if(Math.Abs(settings.FilamentDiameterMm-1.75)>0.001)throw new InvalidOperationException("Bambu export vyžaduje filament 1,75 mm.");
                printProfile=carrier.Configure(printProfile);
            }
            bool sameModel=BambuSameModel.IsChecked==true;
            printProfile.Validate();
            var source=activeModel;
            if (Math.Abs(previewMin.Z)>0.001) throw new InvalidOperationException("Polož model na Z = 0 tlačidlom Na podložku.");
            npCancellation=cts;
            InvalidatePrintPreview();
            RefreshWorkspace();
            NonplanarCancelButton.Visibility=NonplanarProgress.Visibility=Visibility.Visible;
            NonplanarCancelButton.IsEnabled=true;NonplanarProgress.IsIndeterminate=true;
            NonplanarIssues.Clear();
            IProgress<string> progress=new Progress<string>(message=>
            {
                if(finished||nativeWindowClosed||cts.IsCancellationRequested)return;
                NonplanarStage.Text=message;Status.Text="B3D Slicer: "+message;
            });
            if (sender == CompareLayers || compareModes)
            {
                var options = await Task.Run(() => ComparePlans(source, settings, printProfile, cts.Token, compareModes), cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                finished = true;
                NonplanarStage.Text = Status.Text = "Porovnanie dokončené.";
                if (!nativeWindowClosed)
                {
                    npCancellation = null;
                    ChoosePlan(options,settings.FilamentDiameterMm);
                }
                return;
            }
            var calculation=await Task.Run(()=>
            {
                var paths=B3DNonplanarPlanner.Plan(source,settings,cts.Token,progress);
                progress.Report("Pohyby, kontrola podopretosti, kolízie a G-code");
                var job=B3DPrintJobBuilder.Build(paths,printProfile,cts.Token);
                if(carrier is not null)job=carrier.Wrap(job,sameModel);
                if(missingCarrier)job=job with {Issues=job.Issues.Append(new B3DPrintIssue("BAMBU_REFERENCE","Na export Bambu treba načítať zodpovedajúcu referenčnú podložku. Náhľad je dostupný.")).ToArray()};
                return (Result:paths,Job:job);
            },cts.Token);
            var result=calculation.Result;var printJob=calculation.Job;
            cts.Token.ThrowIfCancellationRequested();finished=true;
            if(nativeWindowClosed)return;
            latestNonplanar=result;latestPrintJob=printJob;NonplanarReportButton.IsEnabled=true;
            NonplanarSummary.Text=$"{result.LayerCount} vrstiev • {result.Paths.Count:N0} dráh\n{printJob.Seconds/60:0.0} min pohybov • export: {(printJob.ExportAllowed?"povolený":"blokovaný")}";
            var supportPaths = result.Paths.Where(p => p.Role is Modules.NativeSlicer.B3DPathRole.Support or Modules.NativeSlicer.B3DPathRole.Interface).ToArray();
            if (settings.BedSupports)
                NonplanarSummary.Text += $"\nPodpery {supportPaths.Length} dráh • {supportPaths.Sum(p => p.FilamentMm)/1000:0.000} m";
            if (settings.MaximumOffsetMm > 0)
                NonplanarSummary.Text += $"\nZakrivenie Z {result.Field.MaximumOffsetMm:0.###} mm";
            var messages = printJob.Issues.OrderByDescending(i => i.Blocking)
                .Select(i => (i.Blocking ? "• " : "Info  ") + i.Message);
            var metrics = $"Hrúbka vrstvy {result.MinimumLayerMm:0.###}–{result.MaximumLayerMm:0.###} mm\n" +
                $"Plocha bez opory v rovinných rezoch {result.PlanarRisk.UnsupportedAreaSumMm2:0.##} mm²\n";
            if (settings.MaximumOffsetMm > 0)
                metrics += $"Plocha bez opory po zakrivení {result.DeformedRisk.UnsupportedAreaSumMm2:0.##} mm²\n";
            if (result.SupportAccess is {Available:true} access)
                metrics += $"Uzavreté dutiny {access.EnclosedVoidVolumeMm3:0.##} mm³ • riziko {access.EnclosedRiskMm2:0.##} mm²\n";
            NonplanarIssues.Text = string.Join("\n", messages) + "\n\n" + metrics + result.SupportAccess?.Note;
            NonplanarIssues.ScrollToHome();
            Checks.IsExpanded=!printJob.ExportAllowed;
            NonplanarStage.Text="Výpočet dokončený";
            Status.Text=printJob.ExportAllowed?"Skontroluj dráhy pred exportom.":"Výsledky kontrol vysvetľujú, prečo je export zablokovaný.";
            PrintPreviewHost.Content=new B3DPrintPreview(printJob,carrier);PreviewModeButton.IsEnabled=true;ShowPrintPreview(this,new RoutedEventArgs());
        }
        catch(OperationCanceledException){Status.Text=NonplanarStage.Text="Výpočet zrušený.";}
        catch(Exception ex)
        {
            InvalidatePrintPreview();
            Checks.IsExpanded = true;
            NonplanarStage.Text = "Výpočet sa nepodaril.";
            NonplanarSummary.Text = ex is FormatException or ArgumentException ? "Skontroluj nastavenia." : "Skontroluj model a nastavenia.";
            NonplanarIssues.Text = Status.Text = ex.Message;
        }
        finally
        {
            finished=true;npCancellation=null;NonplanarProgress.IsIndeterminate=false;
            NonplanarCancelButton.Visibility=NonplanarProgress.Visibility=Visibility.Collapsed;
            RefreshWorkspace();
        }
    }
}
