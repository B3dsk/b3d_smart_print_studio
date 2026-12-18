#if WORKSPACE_TEST
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using B3D.SmartPrint.Modules.Printing;

namespace B3D.SmartPrint;

// Compiled only for the Windows workflow. Exercises the real WPF event handlers.
public partial class MainWindow
{
    async Task WorkspaceSmoke(string source, string folder)
    {
        static void Check(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        async Task Render(string name)
        {
            UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var view = (FrameworkElement)Content;
            var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(view);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(output);
        }

        async Task<B3DPrintPreview> Slice()
        {
            Check(WorkspaceSlice.IsEnabled, "Slice unavailable");
            WorkspaceSlice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (npCancellation != null) await Task.Delay(50);
            Check(latestPrintJob?.Moves.Count > 0 && PreviewModeButton.IsEnabled &&
                PrintPreviewHost.IsVisible, "Preview failed. " + NonplanarIssues.Text);
            return (B3DPrintPreview)PrintPreviewHost.Content;
        }

        var receipt = Path.Combine(folder, "result.txt");
        try
        {
            var examples = MoreSamples.ContextMenu.Items.OfType<MenuItem>().Where(i => i.Tag is string).ToArray();
            Check(examples.Length == 5 && examples.All(i => SampleModel(i).Count > 0), "Missing example");
            await LoadModels(new[] { source });
            while (modelPreviewCancellation != null) await Task.Delay(50);
            Check(activeModel != null && cachedMesh?.TriangleIndices.Count == activeModel.Count * 3 && partVisuals.Count == 1, "Model incomplete");
            Check(focusPart, "Part not in focus");
            await Render("model");
            var preview = await Slice();
            Check(!latestPrintJob!.ExportAllowed, "Unconfirmed profile allowed export");
            preview.CurrentLayer = 2;
            await Render("layers");
            Check(preview.CurrentLayer == 2 && preview.VisibleSegments > 0, "No paths on layer two");
            int move = preview.CurrentMove;
            preview.CurrentLayer = 1;
            Check(preview.CurrentMove < move, "Layer change did not seek");

            OpenSample(this, new RoutedEventArgs());
            ScaleModel.Text = "50";
            TransformModel(this, new RoutedEventArgs());
            Check(activeModel!.Bounds().Max.Z == 10, "Scaling failed");
            UndoEdit(this, new RoutedEventArgs());
            Check(activeModel.Bounds().Max.Z == 20, "Undo failed");
            while (modelPreviewCancellation != null) await Task.Delay(50);
            // Synthetic parameters only. The test job never reaches a device.
            NpMeasured.IsChecked = PrintConfirmed.IsChecked = true;
            preview = await Slice();
            Check(preview.LayerCount == 100 && latestPrintJob!.ExportAllowed, "Cube export failed. " + NonplanarIssues.Text);
            var options = ComparePlans(activeModel!, latestNonplanar!.Settings!, latestPrintJob!.Profile, CancellationToken.None);
            Check(options.Select(o => o.Layers).SequenceEqual(new[] {167,100,72}) &&
                options.All(o => o.Minutes > 0 && o.Metres > 0), "Comparison did not slice all qualities");
            using (var updater = typeof(MainWindow).Assembly.GetManifestResourceStream("B3D.Updater"))
                Check(updater?.Length > 1000, "Missing embedded updater");
            string file = Path.Combine(folder, "test.gcode");
            latestPrintJob!.Export(file);
            var moves = B3DGcodeCodec.Decode(await File.ReadAllTextAsync(file));
            Check(moves.Count == latestPrintJob.Moves.Count, "G-code did not replay");
            NpLayer.Text = "0,12";
            Check(latestPrintJob == null && PrintPreviewHost.Content == null && !PreviewModeButton.IsEnabled
                && PrintConfirmed.IsChecked == false, "Stale export after changing settings");
            NpLayer.Text = "abc";
            WorkspaceSlice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(latestPrintJob == null && NonplanarIssues.Text.Contains("Výška vrstvy"), "Missing invalid field hint");
            NpLayer.Text = "0,2";
            GcodeTab.IsSelected = true;
            await Viewer.LoadFileAsync(file);
            Check(Viewer.MoveCount > 0, "Empty G-code viewer");
            await Render("gcode");
            File.Delete(file);
            File.WriteAllText(receipt, $"PASS: 3 quality plans, embedded updater, 5 embedded models, STL, mesh, layer navigation, scale, undo, 100 layers, {moves.Count} replayed moves, stale job invalidation, invalid fields, G-code viewer.");
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(receipt, ex.ToString());
            Application.Current.Shutdown(1);
        }
    }
}
#endif
