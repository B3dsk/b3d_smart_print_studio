using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.NativeSlicer;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    CancellationTokenSource? nativePreviewCancellation;
    bool nativeWindowClosed;

    void CancelNativePreview(object sender,RoutedEventArgs e)
    {
        nativePreviewCancellation?.Cancel();
        NativeCancelButton.IsEnabled=false;
        NativeProgressText.Text="Ruším výpočet...";
    }
    protected override void OnClosed(EventArgs e)
    {
        nativeWindowClosed=true;
        comparison?.Cancel();

        modelPreviewCancellation?.Cancel();
        meshReductionCancellation?.Cancel();
        npCancellation?.Cancel();
        nativePreviewCancellation?.Cancel();
        base.OnClosed(e);
    }
    async void PreviewNativePaths(object sender,RoutedEventArgs e)
    {
        if(nativePreviewCancellation is not null || npCancellation is not null || meshReductionCancellation is not null)return;
        if(activeModel is null){MessageBox.Show("Najprv načítaj STL model.","B3D Native");return;}
        if(activeModel.Count>200000){MessageBox.Show("Model presahuje limit vývojového náhľadu 200 000 trojuholníkov.");return;}
        // Accept both Slovak decimal commas and decimal points; no grouping separator.
        static double Number(TextBox box) => double.Parse(box.Text.Trim().Replace(',', '.'),NumberStyles.Float,CultureInfo.InvariantCulture);
        static int Whole(TextBox box) => int.Parse(box.Text,CultureInfo.InvariantCulture);
        CancellationTokenSource? cancellation=null;
        bool finished=false;
        try
        {
            var height=Number(NpLayer);var lineWidth=Number(NpWidth);
            var density=NpSolidPrint.IsChecked==true?100:Number(NpDensity);
            if(!double.IsFinite(density)||density<1||density>100)throw new ArgumentException("Výplň musí byť 1 až 100 %.");
            var settings=new B3DLayerPathSettings(lineWidth,Whole(NpWalls),
                Whole(NpBottom),Whole(NpTop),lineWidth*100/density,lineWidth,45,true);
            settings.Validate(height);
            var motionSettings=new B3DMotionSettings(LineWidthMm:lineWidth, ExtrusionMultiplier:Number(FlowRatio)/100,TravelSpeedMmPerSecond:Number(TravelFeed),
                FilamentDiameterMm:Number(NpFilament),PrintSpeedMmPerSecond:Number(NpFeed),
                MaxVolumetricFlowMm3PerSecond:Number(NpFlow),RetractionMm:Number(PrintRetract));
            motionSettings.Validate();
            var model=new StlModel{Name=activeModel.Name,Triangles=activeModel.Triangles.ToList()};
            cancellation=new CancellationTokenSource();nativePreviewCancellation=cancellation;
            NativePreviewButton.IsEnabled=false;NativeCancelButton.IsEnabled=true;RefreshWorkspace();
            NativePreviewProgress.Value=0;
            void Report(double percent,string message)
            {
                if(finished || nativeWindowClosed || nativePreviewCancellation!=cancellation)return;
                NativePreviewProgress.Value=percent;NativeProgressText.Text=message;Status.Text=message;
            }
            var sliceProgress=new Progress<int>(percent=>Report(percent*0.35,$"B3D Native: rezy {percent} %"));
            var pathProgress=new Progress<B3DPlanningProgress>(p=>Report(
                35+45.0*p.CompletedLayers/Math.Max(1,p.TotalLayers),
                $"B3D Native: dráhy {p.CompletedLayers}/{p.TotalLayers}"));
            var motionProgress=new Progress<int>(percent=>Report(80+percent*0.2,$"B3D Native: pohyby {percent} %"));
            NativeProgressText.Text="Počítam rezy...";
            var token=cancellation.Token;
            var result=await Task.Run(()=>
            {
                var layers=B3DSliceEngine.Slice(model,height,20000,token,sliceProgress);
                var paths=B3DLayerPathPlanner.Plan(layers,settings,token,pathProgress);
                var motion=B3DMotionPlanner.Plan(layers,paths,motionSettings,token,motionProgress);
                return (Paths:paths,Motion:motion);
            },token);
            token.ThrowIfCancellationRequested();
            finished=true;
            if(nativeWindowClosed)return;
            NativePreviewProgress.Value=100;
            NativeProgressText.Text=$"Hotovo: {result.Paths.LayerCount} vrstiev, {result.Paths.Paths.Count} dráh";
            new B3DNativePreviewWindow(result.Paths,result.Motion){Owner=this}.Show();
            Status.Text=$"B3D Native: {result.Paths.LayerCount} vrstiev, {result.Paths.Paths.Count} dráh. Export vypnutý.";
        }
        catch(OperationCanceledException)
        {
            NativeProgressText.Text="Výpočet zrušený.";Status.Text="B3D Native: výpočet zrušený.";
        }
        catch(Exception ex)
        {
            NativeProgressText.Text="Výpočet zlyhal.";Status.Text="B3D Native Preview zlyhal.";
            if(!nativeWindowClosed)MessageBox.Show(ex.Message,"B3D Native • náhľad",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally
        {
            finished=true;
            nativePreviewCancellation=null;cancellation?.Dispose();
            NativePreviewButton.IsEnabled=true;NativeCancelButton.IsEnabled=false;RefreshWorkspace();
        }
    }
}
