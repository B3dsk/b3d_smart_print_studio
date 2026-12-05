using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.NativeSlicer;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    async void PreviewNativePaths(object sender,RoutedEventArgs e)
    {
        if(activeModel is null){MessageBox.Show("Najprv načítaj STL model.","B3D Native");return;}
        if(activeModel.Count>200000){MessageBox.Show("Model presahuje limit vývojového náhľadu 200 000 trojuholníkov.");return;}
        static double Number(TextBox box) => double.Parse(box.Text,CultureInfo.InvariantCulture);
        static int Whole(TextBox box) => int.Parse(box.Text,CultureInfo.InvariantCulture);
        try
        {
            var height=Number(NativeLayerHeight);var lineWidth=Number(NativeLineWidth);
            var settings=new B3DLayerPathSettings(lineWidth,Whole(NativeWallCount),
                Whole(NativeBottomLayers),Whole(NativeTopLayers),Number(NativeSparseSpacing),
                lineWidth,45,true);
            settings.Validate(height);
            var model=activeModel;
            Status.Text="B3D Native: počítam geometrické dráhy...";
            var result=await Task.Run(()=>
            {
                var layers=B3DSliceEngine.Slice(model,height,300);
                return B3DLayerPathPlanner.Plan(layers,settings);
            });
            new B3DNativePreviewWindow(result){Owner=this}.Show();
            Status.Text=$"B3D Native: {result.LayerCount} vrstiev, {result.Paths.Count} dráh. Export vypnutý.";
        }
        catch(Exception ex)
        {
            Status.Text="B3D Native Preview zlyhal.";
            MessageBox.Show(ex.Message,"B3D Native • bezpečný náhľad",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
