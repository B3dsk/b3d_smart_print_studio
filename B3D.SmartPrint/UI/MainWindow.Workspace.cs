using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.IO;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    void InitializeWorkspace()
    {
        var file=Path.Combine(AppContext.BaseDirectory,"build-info.txt");
        string build=File.Exists(file)?File.ReadAllText(file).Trim():"lokálny";
        BuildLabel.Text="DEV "+build;
        Title="B3D SmartPrint Studio • DEV "+build;
        // Only edits of actual slicer settings invalidate a completed print job.
        foreach(var box in new[]{NpLayer,NpWidth,NpWalls,NpBottom,NpTop,NpDensity,NpOffset,NpTransition,NpSlope,NpFilament,NpFeed,NpFlow,NpZSpeed,
            NpTipRadius,NpBodyRadius,NpBodyStart,NpBodyTop,PrintBedX,PrintBedY,PrintMaxZ,PrintOffsetX,PrintOffsetY,
            PrintNozzleTemp,PrintBedTemp,PrintRetract,PrintRetractSpeed,PrintClearance,PrintFan})
            box.TextChanged+=(_,_)=>SettingsChanged();
        foreach(var box in new[]{NpSolidPrint,NpMeasured,PrintConfirmed,BambuSameModel})
        {box.Checked+=(_,_)=>SettingsChanged();box.Unchecked+=(_,_)=>SettingsChanged();}
        NpPrinter.SelectionChanged+=(_,_)=>SettingsChanged();
        NpObjective.SelectionChanged+=(_,_)=>SettingsChanged();
        ShowPrepare(this,new RoutedEventArgs());
        var args=Environment.GetCommandLineArgs();
        if(args.Length==4&&args[1]=="--workspace-smoke")Loaded+=async (_,_)=>await WorkspaceSmoke(args[2],args[3]);
    }
    async Task WorkspaceSmoke(string source,string receipt)
    {
        try
        {
            LoadModel(source);
            for(int i=0;i<600&&modelPreviewCancellation is not null;i++)await Task.Delay(100);
            if(activeModel is null||cachedMesh is null||cachedMesh.TriangleIndices.Count!=activeModel.Count*3||partVisuals.Count!=1)throw new InvalidOperationException("Full mesh not attached.");
            RunNonplanar(this,new RoutedEventArgs());
            for(int i=0;i<1200&&npCancellation is not null;i++)await Task.Delay(100);
            if(latestPrintJob is null||latestPrintJob.Moves.Count==0||PrintPreviewHost.Content is not B3DPrintPreview||!PreviewModeButton.IsEnabled)throw new InvalidOperationException("Embedded print preview not created: "+NonplanarIssues.Text);
            if(latestPrintJob.ExportAllowed)throw new InvalidOperationException("Unconfirmed profile unexpectedly allowed export.");
            ShowPrepare(this,new RoutedEventArgs());ShowPrintPreview(this,new RoutedEventArgs());
            File.WriteAllText(receipt,$"PASS: {activeModel.Count} complete triangles; {latestPrintJob.Moves.Count} native moves; embedded preview; export blocked without confirmation.");
            Application.Current.Shutdown(0);
        }
        catch(Exception ex){File.WriteAllText(receipt,ex.ToString());Application.Current.Shutdown(1);}
    }
    void SettingsChanged()
    {
        npCancellation?.Cancel();
        if(latestPrintJob is not null){InvalidatePrintPreview();NonplanarSummary.Text="Nastavenia zmenené • naslicuj znova.";}
    }
    void InvalidatePrintPreview()
    {
        if(PrintPreviewHost.Content is B3DPrintPreview old)old.Pause();
        PrintPreviewHost.Content=null;latestNonplanar=null;latestPrintJob=null;
        NonplanarReportButton.IsEnabled=false;PreviewModeButton.IsEnabled=false;ShowPrepare(this,new RoutedEventArgs());
    }
    void ShowPrepare(object sender,RoutedEventArgs e)
    {
        if(PrintPreviewHost.Content is B3DPrintPreview preview)preview.Pause();
        PrintPreviewHost.Visibility=Visibility.Collapsed;PrepareHost.Visibility=Visibility.Visible;
        PrepareModeButton.Background=Brushes.Teal;
        PreviewModeButton.SetResourceReference(Control.BackgroundProperty,"AccentBrush");
    }
    void ShowPrintPreview(object sender,RoutedEventArgs e)
    {
        if(PrintPreviewHost.Content is null)return;
        PrepareHost.Visibility=Visibility.Collapsed;PrintPreviewHost.Visibility=Visibility.Visible;
        PreviewModeButton.Background=Brushes.Teal;
        PrepareModeButton.SetResourceReference(Control.BackgroundProperty,"AccentBrush");
    }
    void RemoveModel(object sender,RoutedEventArgs e)
    {
        npCancellation?.Cancel();nativePreviewCancellation?.Cancel();modelPreviewCancellation?.Cancel();meshReductionCancellation?.Cancel();
        activeModel=null;importedModel=null;transformBase=null;cachedMesh=null;ClearComparison();MeshInputChanged();InvalidatePrintPreview();
        ModelName.Text="Žiadny model";ModelInfo.Text="";NonplanarModelText.Text="Žiadny model";NonplanarInputInfo.Text="";
        NonplanarSummary.Text="Pridaj model.";NonplanarIssues.Clear();NonplanarStage.Text="Pripravené";
        ModelViewLabel.Text="Presuň sem STL / 3MF alebo otvor model";
        ResetFields();AttachModelScenes();FitModel(sender,e);
    }
}
