using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.UI;

public partial class MainWindow : Window
{
    readonly string[] settings = new string[5];
    SliceStack? stack;
    StlModel? loadedMesh;
    string? model, result;
    CancellationTokenSource? active;
    double left, top;

    public MainWindow()
    {
        InitializeComponent();
        Layer.ValueChanged += (_, _) => RenderSection();
        Closing += (_, _) => active?.Cancel();
    }

    void RefreshRun() => RunButton.IsEnabled = model != null && settings.All(s => !string.IsNullOrEmpty(s));

    void ClearResult()
    {
        result = null;
        ShowResult.IsEnabled = false;
    }

    async Task Execute(string message, Func<CancellationToken,Task> work)
    {
        if (active != null) return;
        ClearResult();
        using var source = new CancellationTokenSource();
        active = source;
        Inputs.IsEnabled = false;
        StopButton.IsEnabled = true;
        Busy.Visibility = Visibility.Visible;
        Busy.IsIndeterminate = true;
        Report.Text = message;
        try { await work(source.Token); }
        catch (OperationCanceledException) { Report.Text = "Operácia zrušená."; }
        catch (Exception ex) { Report.Text = ex.Message; }
        finally
        {
            active = null;
            Busy.IsIndeterminate = false;
            Busy.Visibility = Visibility.Hidden;
            Inputs.IsEnabled = true;
            StopButton.IsEnabled = false;
            RefreshRun();
        }
    }

    void OpenStudio(object sender, RoutedEventArgs e)
    {
        if (Owner is global::B3D.SmartPrint.MainWindow parent)
        {
            if (loadedMesh != null) parent.ImportModel(loadedMesh);
            Close();
            return;
        }
        var studio = new global::B3D.SmartPrint.MainWindow { Owner = this };
        if(loadedMesh != null)studio.ImportModel(loadedMesh);
        studio.ShowDialog();
    }

    void Stop(object sender, RoutedEventArgs e) => active?.Cancel();

    async void LoadModel(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "STL (*.stl)|*.stl" };
        if (dialog.ShowDialog(this) != true) return;
        string file = dialog.FileName;
        model = null;
        loadedMesh = null;
        stack = null;
        Layer.IsEnabled = false;
        Section.Data = null;
        Caption.Text = "";
        ModelInfo.Text = Path.GetFileName(file);
        await Execute("Počítam prierezy STL…", async token =>
        {
            var data = await Task.Run(() =>
            {
                var mesh = StlEngine.Load(file);
                token.ThrowIfCancellationRequested();
                var (min, max) = mesh.Bounds();
                var slices = B3DSliceEngine.Slice(mesh, 0.2, cancellation: token);
                return (mesh, min, max, slices);
            }, token);
            token.ThrowIfCancellationRequested();
            loadedMesh = data.mesh;
            var size = data.max - data.min;
            ModelInfo.Text += $"   •   {data.mesh.Count:N0} trojuholníkov\n{size.X:F2} × {size.Y:F2} × {size.Z:F2} mm";
            left = data.min.X;
            top = data.max.Y;
            Section.Width = Math.Max(0.01, size.X);
            Section.Height = Math.Max(0.01, size.Y);
            Section.StrokeThickness = Math.Max(0.001, Math.Max(size.X, size.Y) / 400);
            stack = data.slices;
            Layer.Maximum = stack.Layers.Count - 1;
            Layer.Value = stack.Layers.Count / 2;
            Layer.IsEnabled = true;
            RenderSection();
            model = file;
            Report.Text = stack.Warnings.Count == 0 ? "Náhľad geometrie pripravený. Pre externé slicovanie vyber profily." :
                string.Join(Environment.NewLine, stack.Warnings.Take(10));
        });
    }

    void RenderSection()
    {
        if (stack == null) return;
        int index = Math.Clamp((int)Layer.Value, 0, stack.Layers.Count - 1);
        var layer = stack.Layers[index];
        var geometry = new StreamGeometry();
        Point Map(SlicePoint p) => new(p.X - left, top - p.Y);
        using (var ctx = geometry.Open())
            foreach (var segment in layer.Segments)
            {
                ctx.BeginFigure(Map(segment.A), false, false);
                ctx.LineTo(Map(segment.B), true, false);
            }
        geometry.Freeze();
        Section.Data = geometry;
        Caption.Text = $"Rez {index + 1}/{stack.Layers.Count}   •   Z {layer.Z:F2} mm   •   uzavreté obrysy {layer.ClosedContours.Count}   •   otvorené {layer.OpenChains}\nGeometria STL po 0,20 mm • bez dráh tlače";
    }

    void Choose(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        int i = int.Parse((string)button.Tag);
        if (i == 4)
        {
            var folder = new OpenFolderDialog();
            if (folder.ShowDialog(this) != true) return;
            settings[i] = folder.FolderName;
        }
        else
        {
            var file = new OpenFileDialog { Filter = i == 0 ? "OrcaSlicer (*.exe)|*.exe" : "Profil JSON|*.json" };
            if (file.ShowDialog(this) != true) return;
            settings[i] = file.FileName;
        }
        ClearResult();
        string[] labels = { "Orca", "Tlačiareň", "Proces", "Filament", "Výstup" };
        button.ToolTip = settings[i];
        button.Content = new TextBlock { Text = labels[i] + " • " + Path.GetFileName(settings[i]), TextTrimming = TextTrimming.CharacterEllipsis };
        Report.Text = settings[i];
        RefreshRun();
    }

    async void RunOrca(object sender, RoutedEventArgs e)
    {
        if (model == null) return;
        var request = new OrcaSliceRequest(settings[0], model, settings[1], settings[2], settings[3], settings[4]);
        await Execute("OrcaSlicer spracúva model…", async token =>
        {
            var output = await OrcaCliBridge.RunAsync(request, null, token);
            token.ThrowIfCancellationRequested();
            if (output.ExitCode != 0)
                throw new InvalidOperationException($"OrcaSlicer skončil s kódom {output.ExitCode}.\n{output.Log}");
            var files = output.GcodeFiles.Concat(output.ThreeMfFiles).ToArray();
            result = Path.GetDirectoryName(files[0]);
            Report.Text = "Vytvorené súbory • obsah neoverený\n" + string.Join(Environment.NewLine, files);
            ShowResult.IsEnabled = true;
        });
    }

    void Reveal(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(result)) Process.Start(new ProcessStartInfo(result) { UseShellExecute = true });
            else Report.Text = "Priečinok výsledku sa nenašiel.";
        }
        catch (Exception ex) { Report.Text = ex.Message; }
    }
}
