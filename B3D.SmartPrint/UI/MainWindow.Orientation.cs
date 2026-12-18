using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Supports;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    Triangle? protectedFacet;
    CancellationTokenSource? comparison;
    void ClearComparison()
    {
        comparison?.Cancel();
        protectedFacet = null;
        Orientations.ItemsSource = null;
        ProtectedLabel.Text = "Shift + klik na rovinnú plochu zvýrazní jej význam pri porovnaní.";
    }

    void PickProtectedPoint(MouseButtonEventArgs e)
    {
        var hit = VisualTreeHelper.HitTest(ModelViewport, e.GetPosition(ModelViewport)) as RayMeshGeometry3DHitTestResult;
        if (hit == null || cachedMesh == null || hit.MeshHit != cachedMesh) return;
        Vector3 Point(int i)
        {
            var p = cachedMesh.Positions[i];
            return new((float)p.X, (float)p.Y, (float)p.Z);
        }
        ClearComparison();
        protectedFacet = new(Point(hit.VertexIndex1), Point(hit.VertexIndex2), Point(hit.VertexIndex3));
        ProtectedLabel.Text = $"Označená rovina pri bode {hit.PointHit.X:F1}, {hit.PointHit.Y:F1}, {hit.PointHit.Z:F1} mm.";
    }

    async void CompareOrientation(object sender, RoutedEventArgs e)
    {
        if (activeModel == null) return;
        comparison?.Cancel();
        using var source = new CancellationTokenSource();
        comparison = source;
        var mesh = activeModel;
        var plane = protectedFacet;
        bool cavities=CompareCavities.IsChecked==true;
        Status.Text="Porovnávam orientácie a dutiny...";
        try
        {
            var choices = await Task.Run(() => B3DOrientationAnalysis.Compare(mesh, plane, source.Token,cavities));
            source.Token.ThrowIfCancellationRequested();
            Orientations.ItemsSource = choices;
            Orientations.SelectedIndex = 0;
            Status.Text="Porovnanie orientácií dokončené.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Orientácia"); }
        finally { if (comparison == source) comparison = null; }
    }

    void ApplyOrientation(object sender, RoutedEventArgs e)
    {
        if (activeModel == null || Orientations.SelectedItem is not OrientationChoice choice) return;
        activeModel = CenterOnBed(activeModel.Transform(Vector3.Zero, choice.Rotation, 1));
        transformBase=activeModel;ResetFields();
        UpdateModel();
    }
}
