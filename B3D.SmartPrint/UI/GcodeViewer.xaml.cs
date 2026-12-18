using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using B3D.SmartPrint.Core;
using Path = System.Windows.Shapes.Path;

namespace B3D.SmartPrint;

public partial class GcodeViewer : UserControl
{
    private CancellationTokenSource? loading;
    private SimResult? simulation;
    private Rect bounds;
    private double zoom = 1;
    private Vector pan;
    private Point anchor;
    private bool updating;
    private int start;
    private int end;
    private int renderedThrough = -1;
    private StreamGeometry? travelPath;
    private StreamGeometry? extrusionPath;
    internal int MoveCount => simulation?.Moves.Count ?? 0;

    public GcodeViewer() => InitializeComponent();

    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Textový G-code|*.gcode;*.gco;*.gc" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await LoadFileAsync(dialog.FileName);
    }

    private static string? DroppedFile(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } paths) return null;
        return System.IO.Path.GetExtension(paths[0]).ToLowerInvariant() is ".gcode" or ".gco" or ".gc" ? paths[0] : null;
    }

    private void InspectDrag(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFile(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void InspectDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DroppedFile(e) is string file) await LoadFileAsync(file);
    }

    private static (SimResult Result, Rect Bounds) Analyze(string path, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 50_000_000) throw new InvalidDataException("Náhľad podporuje súbory do 50 MB.");
        using var reader = new StreamReader(stream);
        var result = GCodeEngine.Simulate(reader.ReadToEnd(), token);
        if (result.Moves.Count == 0) throw new InvalidDataException("V súbore chýbajú podporované pohyby G0/G1.");
        var extent = Rect.Empty;
        var print = Rect.Empty;
        foreach (var m in result.Moves)
        {
            token.ThrowIfCancellationRequested();
            var segment = new Rect(new Point(m.StartX, m.StartY), new Point(m.X, m.Y));
            extent.Union(segment);
            if (m.Extrude) print.Union(segment);
        }
        return (result, print.IsEmpty ? extent : print);
    }

    public async Task LoadFileAsync(string path)
    {
        loading?.Cancel();
        using var source = new CancellationTokenSource();
        loading = source;
        simulation = null;
        renderedThrough = -1;
        travelPath = extrusionPath = null;
        Plot.Children.Clear();
        Placeholder.Visibility = Visibility.Visible;
        Layer.IsEnabled = Position.IsEnabled = false;
        LayerLabel.Text = "Vrstva";
        MoveLabel.Text = "Pohyb vo vrstve";
        Coordinates.Text = Summary.Text = Source.Text = WarningText.Text = "";
        CodeTitle.Text = "Vybraný pohyb";
        WarningTitle.Text = "Upozornenia";
        Timeline.ItemsSource = null;
        string name = System.IO.Path.GetFileName(path);
        FileStatus.Text = $"Analyzujem {name}…";
        try
        {
            var (result, box) = await Task.Run(() => Analyze(path, source.Token), source.Token);
            source.Token.ThrowIfCancellationRequested();
            bounds = box;
            simulation = result;
            FileStatus.Text = name;
            Placeholder.Visibility = Visibility.Collapsed;
            Summary.Text = $"{result.Lines:N0} riadkov  ·  {result.Moves.Count:N0} pohybov\n" +
                $"Odhad času pohybov  {result.Seconds / 60:N1} min\n" +
                (result.InferredLayers ? "Vrstvy odhadnuté z výšky extrúzie." : "Vrstvy podľa značiek slicera.");
            Timeline.ItemsSource = result.Events.Select(evt => $"{evt.Seconds / 60:0.##} min  ·  {evt.Description}");
            WarningTitle.Text = result.Warnings.Count == 0 ? "Bez upozornení náhľadu" : "Obmedzenia náhľadu";
            WarningText.Text = string.Join(Environment.NewLine, result.Warnings);
            zoom = 1;
            pan = default;
            updating = true;
            Layer.Maximum = result.LayerStarts.Count;
            Layer.Value = 1;
            Layer.IsEnabled = Layer.Maximum > 1;
            updating = false;
            ShowLayer();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { FileStatus.Text = $"Nedá sa otvoriť {name}. {ex.Message}"; }
        finally { if (loading == source) loading = null; }
    }

    private void LayerSelected(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating) ShowLayer();
    }

    private void ShowLayer()
    {
        if (simulation == null) return;
        var starts = simulation.LayerStarts;
        int layer = (int)Layer.Value;
        start = starts[layer - 1];
        end = layer == starts.Count ? simulation.Moves.Count : starts[layer];
        LayerLabel.Text = $"Vrstva {layer:N0} / {starts.Count:N0}";
        updating = true;
        Position.Maximum = end - start;
        Position.Value = Position.Maximum;
        Position.IsEnabled = end - start > 1;
        updating = false;
        Draw();
    }

    private void MoveSelected(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating) Draw();
    }

    private void RefreshPlot(object sender, RoutedEventArgs e) => Draw();
    private void PlotResized(object sender, SizeChangedEventArgs e) => Draw();
    private void FitView(object sender, RoutedEventArgs e) { zoom = 1; pan = default; Draw(); }
    private void Zoom(object sender, MouseWheelEventArgs e)
    {
        double old = zoom;
        zoom = Math.Clamp(zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), 0.1, 100);
        var relative = e.GetPosition(Plot) - new Point(Plot.ActualWidth / 2, Plot.ActualHeight / 2);
        pan = relative - (relative - pan) * (zoom / old);
        e.Handled = true;
        Draw();
    }

    private void BeginPan(object sender, MouseButtonEventArgs e)
    {
        anchor = e.GetPosition(Plot);
        Plot.CaptureMouse();
    }

    private void Pan(object sender, MouseEventArgs e)
    {
        if (!Plot.IsMouseCaptured) return;
        var point = e.GetPosition(Plot);
        pan += point - anchor;
        anchor = point;
        Draw();
    }

    private void EndPan(object sender, MouseButtonEventArgs e) => Plot.ReleaseMouseCapture();

    private void Draw()
    {
        if (simulation == null || updating || end <= start) return;
        var moves = simulation.Moves;
        int at = start + (int)Position.Value - 1;
        var current = moves[at];
        MoveLabel.Text = $"Pohyb {at - start + 1:N0} / {end - start:N0}";
        CodeTitle.Text = $"Riadok {current.Line:N0}";
        Source.Text = current.Command;
        Coordinates.Text = $"X {current.X:0.###}  Y {current.Y:0.###}  Z {current.Z:0.###} mm";
        double w = Plot.ActualWidth, h = Plot.ActualHeight;
        if (w < 60 || h < 120) return;
        double scale = zoom * Math.Min((w - 48) / Math.Max(1, bounds.Width), (h - 110) / Math.Max(1, bounds.Height));
        var transform = new MatrixTransform(scale, 0, 0, -scale,
            w / 2 + pan.X - (bounds.X + bounds.Width / 2) * scale,
            h / 2 + pan.Y + (bounds.Y + bounds.Height / 2) * scale);
        Plot.Children.Clear();
        // Keep layer geometry in model coordinates for inexpensive pan and zoom.
        if (renderedThrough != at)
        {
            travelPath = new StreamGeometry();
            extrusionPath = new StreamGeometry();
            using (var travelLines = travelPath.Open())
            using (var printLines = extrusionPath.Open())
            {
                for (int i = start; i <= at; i++)
                {
                    var m = moves[i];
                    var drawing = m.Extrude ? printLines : travelLines;
                    drawing.BeginFigure(new Point(m.StartX, m.StartY), false, false);
                    drawing.LineTo(new Point(m.X, m.Y), true, false);
                }
            }
            travelPath.Freeze();
            extrusionPath.Freeze();
            renderedThrough = at;
        }
        if (Travel.IsChecked == true)
            Plot.Children.Add(new Path { Data = travelPath, RenderTransform = transform, Stroke = Brushes.LightSlateGray, Opacity = 0.6, StrokeThickness = 1 / scale });
        Plot.Children.Add(new Path { Data = extrusionPath, RenderTransform = transform, Stroke = Brushes.DeepSkyBlue, StrokeThickness = 1.7 / scale });
        var head = transform.Transform(new Point(current.X, current.Y));
        var marker = new Ellipse { Width = 10, Height = 10, Fill = Brushes.Orange, Stroke = Brushes.Black };
        Canvas.SetLeft(marker, head.X - 5);
        Canvas.SetTop(marker, head.Y - 5);
        Plot.Children.Add(marker);
    }
}
