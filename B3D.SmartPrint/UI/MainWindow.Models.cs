using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using B3D.SmartPrint.Core;
using Microsoft.Win32;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    readonly List<StlModel> undo = new(), redo = new();
    bool loading;
    static float ReadFloat(TextBox box)
    {
        if (float.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
            out var value) && float.IsFinite(value)) return value;
        box.Focus();
        throw new ArgumentException("Neplatná číselná hodnota „" + box.Text + "“.");
    }

    void ResetFields()
    {
        foreach (var t in new[] { MoveX, MoveY, MoveZ, RotX, RotY, RotZ }) t.Text = "0";
        ScaleModel.Text = "100";
    }

    StlModel CenterOnBed(StlModel m) => BuildPlate.Center(m, bedWidth, bedDepth);
    static bool IsModel(string file) => Path.GetExtension(file).ToLowerInvariant() is ".stl" or ".3mf";

    async void OpenStl(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        var dialog = new OpenFileDialog { Filter = "Modely STL a 3MF|*.stl;*.3mf", Multiselect = true };
        if (dialog.ShowDialog(this) == true) await ImportFiles(dialog.FileNames);
    }

    void ModelDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !loading && e.Data.GetData(DataFormats.FileDrop) is string[] files
            && files.Length is > 0 and <= 100 && files.All(IsModel) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    async void ModelDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await ImportFiles(files);
    }

    async Task ImportFiles(string[] files)
    {
        if (loading) return;
        try { await LoadModels(files); }
        catch (Exception ex) { Status.Text = "Import zlyhal."; MessageBox.Show(this, ex.Message, "Import modelov"); }
    }

    async Task LoadModels(string[] files)
    {
        if (files.Length is < 1 or > 100 || !files.All(IsModel))
            throw new InvalidDataException("Vyber 1 až 100 súborov STL alebo 3MF.");
        loading = true;
        Status.Text = "Načítavam modely…";
        RefreshWorkspace();
        try
        {
            double width = bedWidth, depth = bedDepth;
            var model = await Task.Run(() =>
            {
                var parts = new List<StlModel>();
                int total = 0;
                foreach (var file in files)
                {
                    bool stl = Path.GetExtension(file).Equals(".stl", StringComparison.OrdinalIgnoreCase);
                    var part = stl ? StlEngine.Load(file) : ThreeMfEngine.Load(file);
                    CheckCoordinates(part);
                    total += part.Count;
                    if (total > 2_000_000) throw new InvalidDataException("Priveľa trojuholníkov pre jednu podložku.");
                    if (files.Length == 1) return stl ? BuildPlate.Center(part, width, depth) : part;
                    parts.Add(part);
                }
                return BuildPlate.Arrange(parts, width, depth, 5);
            });
            if (nativeWindowClosed) return;
            ReplaceModel(model);
            Status.Text = files.Length > 1 ? "Diely sú rozložené ako jedna zostava s medzerou 5 mm." :
                files[0].EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)
                ? "Načítaná geometria 3MF so zachovanou polohou. Nastavenia, farby a materiály sa neprenášajú."
                : "STL je vycentrované. Rozmery sú v milimetroch.";
        }
        finally { loading = false; RefreshWorkspace(); }
    }

    static void CheckCoordinates(StlModel model)
    {
        var (min, max) = model.Bounds();
        var span = Vector3.Max(Vector3.Abs(min), Vector3.Abs(max));
        if (!(span.X <= 1e6 && span.Y <= 1e6 && span.Z <= 1e6))
            throw new InvalidDataException("Súradnice sú mimo rozsahu. Skontroluj mierku a jednotky.");
    }

    void ShowSamples(object sender, RoutedEventArgs e)
    {
        MoreSamples.ContextMenu.PlacementTarget = MoreSamples;
        MoreSamples.ContextMenu.IsOpen = true;
    }

    static StlModel SampleModel(MenuItem item)
    {
        using var input = typeof(MainWindow).Assembly.GetManifestResourceStream("Examples." + item.Tag)
            ?? throw new InvalidDataException("V aplikácii chýba ukážkový súbor.");
        return StlEngine.Read(input, item.Header + ".stl");
    }

    void OpenSupportSample(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        NpObjective.SelectedIndex = 0;
        NpSolidPrint.IsChecked = BedSupports.IsChecked = DenseSupports.IsChecked = true;
        ContactCalibrated.IsChecked = PrintConfirmed.IsChecked = false;
        NpLayer.Text = "0,20";
        ReplaceModel(CenterOnBed(BuildPlate.SupportSample()));
        Status.Text = "Malá kocka je 2 mm nad podložkou. Rozrež model a skontroluj podperu pod ňou.";
    }

    void OpenSample(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        try
        {
            var model = sender is MenuItem { Tag: string } item ? SampleModel(item) : BuildPlate.SampleCube();
            ReplaceModel(CenterOnBed(model));
            Status.Text = model.Name + " • Klikni na Rozrezať na vrstvy.";
        }
        catch (Exception ex) { Status.Text = "Otvorenie ukážky zlyhalo. " + ex.Message; }
    }

    void ReplaceModel(StlModel next)
    {
        undo.Clear();
        redo.Clear();
        importedModel = activeModel = next;
        ResetFields();
        // Frame small parts at a usable size while retaining the surrounding grid.
        focusPart = true;
        modelPan = new();
        zoom = 1.4;
        UpdateModel();
    }

    void EditModel(Func<StlModel, StlModel> transform)
    {
        if (activeModel is null || loading) return;
        try
        {
            var next = transform(activeModel);
            CheckCoordinates(next);
            undo.Add(activeModel);
            while (undo.Count > 20 || undo.Sum(m => (long)m.Count) > 2_000_000) undo.RemoveAt(0);
            redo.Clear();
            activeModel = next;
            ResetFields();
            UpdateModel();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Úprava modelu"); }
    }

    void RestoreHistory(List<StlModel> from, List<StlModel> to)
    {
        if (from.Count == 0 || activeModel is null || loading) return;
        to.Add(activeModel);
        activeModel = from[^1];
        from.RemoveAt(from.Count - 1);
        ResetFields();
        UpdateModel();
    }

    void UndoEdit(object sender, RoutedEventArgs e) => RestoreHistory(undo, redo);
    void RedoEdit(object sender, RoutedEventArgs e) => RestoreHistory(redo, undo);
    void ResetModel(object sender, RoutedEventArgs e) => EditModel(m => importedModel ?? m);
    void PlaceOnBed(object sender, RoutedEventArgs e) => EditModel(m => m.OnBed());
    void CenterModel(object sender, RoutedEventArgs e) => EditModel(CenterOnBed);

    static StlModel RotateScale(StlModel model, Vector3 rotation, float scale, Vector3 offset)
    {
        var (lo, hi) = model.Bounds();
        var pivot = (lo + hi) / 2;
        var result = model.Transform(-pivot, Vector3.Zero, 1).Transform(pivot, rotation, scale);
        // Keep the bottom of a part on its original plane, unless moved explicitly.
        offset.Z += lo.Z - result.Bounds().Min.Z;
        return result.Transform(offset, Vector3.Zero, 1);
    }

    void TransformModel(object sender, RoutedEventArgs e) => EditModel(m => RotateScale(m,
        new(ReadFloat(RotX), ReadFloat(RotY), ReadFloat(RotZ)), ReadFloat(ScaleModel)/100,
        new(ReadFloat(MoveX), ReadFloat(MoveY), ReadFloat(MoveZ))));

    void TurnModel(object sender, RoutedEventArgs e) => EditModel(m => RotateScale(m,
        90 * (((Button)sender).Tag switch { "X" => Vector3.UnitX, "Y" => Vector3.UnitY, _ => Vector3.UnitZ }),
        1, Vector3.Zero));

    void MirrorModel(object sender, RoutedEventArgs e) => EditModel(m =>
    {
        var mirrored = m.MirrorAxis(((string)((Button)sender).Tag)[0]);
        return mirrored.Transform(m.Bounds().Min - mirrored.Bounds().Min, Vector3.Zero, 1);
    });

    void ArrangeCopies(object sender, RoutedEventArgs e) => EditModel(m =>
    {
        if (!int.TryParse(Copies.Text, out int count) || count is < 2 or > 100)
            throw new ArgumentException("Počet dielov musí byť od 2 do 100.");
        return BuildPlate.Arrange(Enumerable.Repeat(m, count).ToArray(), bedWidth, bedDepth, ReadFloat(Gap));
    });
}
