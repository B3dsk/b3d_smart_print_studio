using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using B3D.SmartPrint.Core;
using Microsoft.Win32;

namespace B3D.SmartPrint.UI;

public partial class MainWindow : Window
{
    private const int PreviewLimit = 200_000;
    private GeometryModel3D? preview;
    private double angle = 45;
    private double distance = 3.5;

    public MainWindow()
    {
        InitializeComponent();
        UpdateCamera();
    }

    private async void OpenStl_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "STL modely (*.stl)|*.stl", Title = "Otvoriť STL model" };
        if (dialog.ShowDialog(this) != true) return;
        OpenButton.IsEnabled = false;
        StatusText.Text = "Načítavam a kontrolujem model…";
        try
        {
            var (model, report) = await Task.Run(() =>
            {
                var loaded = StlEngine.Load(dialog.FileName);
                return (loaded, B3DMeshAnalysis.Analyze(loaded));
            });
            var (min, max) = model.Bounds();
            var size = max - min;
            var largest = Math.Max(size.X, Math.Max(size.Y, size.Z));
            if (!float.IsFinite(largest) || largest <= 0) throw new InvalidDataException("Model nemá platné rozmery.");
            // Normalize coordinates for a predictable view regardless of model size or location.
            var center = min / 2 + max / 2;
            var mesh = new MeshGeometry3D();
            int count = Math.Min(model.Count, PreviewLimit);
            for (int i = 0; i < count; i++)
            {
                var triangle = model.Triangles[i];
                foreach (var vertex in new[] { triangle.A, triangle.B, triangle.C })
                {
                    var point = (vertex - center) / largest;
                    mesh.TriangleIndices.Add(mesh.Positions.Count);
                    mesh.Positions.Add(new Point3D(point.X, point.Y, point.Z));
                }
            }
            mesh.Freeze();
            var material = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(90, 177, 235)));
            var next = new GeometryModel3D(mesh, material) { BackMaterial = material };
            if (preview != null) Scene.Children.Remove(preview);
            preview = next;
            Scene.Children.Add(preview);
            Placeholder.Visibility = Visibility.Collapsed;
            ModelInfo.Text = $"Súbor: {model.Name}\nTrojuholníky: {model.Count:N0}\nRozmery X × Y × Z: {size.X:N2} × {size.Y:N2} × {size.Z:N2} mm";
            AnalysisInfo.Text = $"Povrch: {report.SurfaceAreaMm2:N2} mm²\nUzavretá sieť: {(report.IsWatertight ? "áno" : "nie")}\nOtvorené hrany: {report.BoundaryEdges:N0}\nNeštandardné hrany: {report.NonManifoldEdges:N0}\nNesúhlasná orientácia hrán: {report.InconsistentWindingEdges:N0}\nDegenerované trojuholníky: {report.DegenerateTriangles:N0}\n\n" + (report.IsWatertight ? $"Absolútny podpísaný objem: {Math.Abs(report.SignedVolumeMm3):N2} mm³" : string.Join("\n", report.Warnings));
            StatusText.Text = model.Count > PreviewLimit ? $"Náhľad zobrazuje prvých {PreviewLimit:N0} z {model.Count:N0} trojuholníkov; analýza zahŕňa celý model." : "Model načítaný. Náhľad je iba informatívny.";
            angle = 45; distance = 3.5; UpdateCamera();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Model sa nepodarilo načítať.";
            MessageBox.Show(this, ex.Message, "Chyba pri otvorení STL", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { OpenButton.IsEnabled = true; }
    }

    private void RotateLeft_Click(object sender, RoutedEventArgs e) { angle -= 30; UpdateCamera(); }
    private void RotateRight_Click(object sender, RoutedEventArgs e) { angle += 30; UpdateCamera(); }
    private void ResetView_Click(object sender, RoutedEventArgs e) { angle = 45; distance = 3.5; UpdateCamera(); }
    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e) { distance = Math.Clamp(distance * (e.Delta > 0 ? 0.85 : 1.18), 1.3, 10); UpdateCamera(); }
    private void UpdateCamera()
    {
        double radians = angle * Math.PI / 180;
        var position = new Point3D(distance * Math.Cos(radians), distance * Math.Sin(radians), distance * 0.75);
        Camera.Position = position;
        Camera.LookDirection = new Vector3D(-position.X, -position.Y, -position.Z);
        Camera.UpDirection = new Vector3D(0, 0, 1);
    }
}
