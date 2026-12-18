using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        BuildLabel.Text = "DEV  " + version?.Split('+')[0];
        Title = "B3D SmartPrint Studio • " + BuildLabel.Text;
        InitializeProfileTab();
        InitializeMeshReduction();
        AttachModelScenes();
        DrawModel();

        Nozzle.ItemsSource = Diameters.Select(d => d.ToString("0.##", CultureInfo.GetCultureInfo("sk-SK")));
        Nozzle.SelectedIndex = Array.IndexOf(Diameters, .4);
        Nozzle.SelectionChanged += (_,_) => ApplyNozzle();
        UpdateQualityHints();
        var hotend = new[] { NpTipRadius, NpBodyRadius, NpBodyStart, NpBodyTop };
        foreach (var box in new[] { FlowRatio, TravelFeed, NpLayer, NpWidth, SupportPitch, SupportAngle, NpWalls, NpBottom, NpTop, NpDensity, NpOffset,
            NpTransition, NpSlope, NpFilament, NpFeed, NpFlow, NpZSpeed, PrintBedX, PrintBedY, PrintMaxZ,
            PrintOffsetX, PrintOffsetY, PrintNozzleTemp, PrintBedTemp, PrintRetract, PrintRetractSpeed,
            PrintClearance, PrintFan }.Concat(hotend))
        {
            box.TextChanged += (_, _) =>
            {
                if (hotend.Contains(box)) NpMeasured.IsChecked = false;
                ContactCalibrated.IsChecked = false;
                PrintConfirmed.IsChecked = false;
                if (box == PrintBedX || box == PrintBedY || box == PrintMaxZ) ApplyPlate();
                SettingsChanged();
            };
        }
        foreach (var box in new[] { DenseSupports, ContactCalibrated, BedSupports, NpSolidPrint, NpMeasured, PrintConfirmed, BambuSameModel })
        {
            box.Checked += (_, _) => SettingsChanged();
            box.Unchecked += (_, _) => SettingsChanged();
        }
        foreach (var box in new[] { BedSupports, DenseSupports, NpSolidPrint })
            box.Unchecked += (_, _) => ContactCalibrated.IsChecked = false;
        NpObjective.SelectionChanged += (_, _) => ContactCalibrated.IsChecked = false;
        NpPrinter.SelectionChanged += (_, _) => ContactCalibrated.IsChecked = false;
        NpPrinter.SelectionChanged += NonplanarPrinterChanged;
        NpObjective.SelectionChanged += (_, _) => SettingsChanged();
        ShowPrepare(this, new RoutedEventArgs());
        RefreshWorkspace();
        var args = Environment.GetCommandLineArgs();
        if (args.Length == 2 && IsModel(args[1])) Loaded += async (_, _) => await ImportFiles(new[] { args[1] });
#if WORKSPACE_TEST
        if (args.Length == 4 && args[1] == "--workspace-smoke") Loaded += async (_, _) => await WorkspaceSmoke(args[2], args[3]);
#endif
    }

    void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) OpenStl(sender, e);
        else if (!ModelTab.IsSelected) return;
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && WorkspaceSlice.IsEnabled) RunNonplanar(sender, e);
        else if (e.Key == Key.Escape && npCancellation != null) CancelNonplanar(sender, e);
        else if (Keyboard.FocusedElement is TextBox) return;
        else if (e.Key == Key.Delete) RemoveModel(sender, e);
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) UndoEdit(sender, e);
        else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control) RedoEdit(sender, e);
        else return;
        e.Handled = true;
    }

    static bool BedValue(TextBox box, double minimum, out double value) =>
        double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && value >= minimum && value <= 2000;

    void ApplyPlate()
    {
        if (!BedValue(PrintBedX, 20, out var x) || !BedValue(PrintBedY, 20, out var y)) return;
        if (x == bedWidth && y == bedDepth) return;
        bedWidth = x;
        bedDepth = y;
        PlateStatus.Text = $"{x:0.##} × {y:0.##} mm";
        AttachModelScenes();
        DrawModel();
    }

    void RefreshWorkspace()
    {
        UpdateFlowHint();
        bool ready = activeModel != null && !loading;
        bool free = npCancellation == null && nativePreviewCancellation == null && meshReductionCancellation == null;
        bool validBed = BedValue(PrintMaxZ, 10, out var height) && BedValue(PrintBedX, 20, out _) && BedValue(PrintBedY, 20, out _);
        CompareModes.IsEnabled = CompareLayers.IsEnabled = WorkspaceSlice.IsEnabled = ready && free && validBed;
        NativePreviewButton.IsEnabled = ready && free;
        ModelActions.IsEnabled = ready;
        OpenStlButton.IsEnabled = !loading;
        UndoButton.IsEnabled = !loading && undo.Count > 0;
        RedoButton.IsEnabled = !loading && redo.Count > 0;
        bool dense = DenseSupports.IsChecked == true;
        DenseOptions.Visibility = dense ? Visibility.Visible : Visibility.Collapsed;
        SupportPitch.IsEnabled = !dense;
        GridNote.Visibility = dense ? Visibility.Collapsed : Visibility.Visible;
        SupportSettings.Visibility = BedSupports.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SparseOptions.Visibility = NpSolidPrint.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        CurveOptions.Visibility = NpObjective.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        BedWarning.Text = !validBed ? "Rozmery X a Y musia byť 20 až 2 000 mm, Z 10 až 2 000 mm." :
            !ready ? "" : Math.Abs(previewMin.Z) > 0.001 ? "Použi tlačidlo Na podložku, aby bol spodok na Z = 0." :
            previewMin.X < 0 || previewMin.Y < 0 || previewMax.X > bedWidth || previewMax.Y > bedDepth || previewMax.Z > height
                ? "Model presahuje pracovný priestor. Vycentruj ho alebo zmenši." : "";
        BedWarning.Visibility = BedWarning.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    static readonly double[] Diameters = { .2, .25, .3, .35, .4, .5, .6, .8, 1, 1.2 };
    double NozzleMm => Nozzle.SelectedIndex < 0 ? .4 : Diameters[Nozzle.SelectedIndex];
    static double[] QualityHeights(double nozzle) =>
        new[] { .30, .50, .70 }.Select(r => Math.Min(.8, Math.Round(r * nozzle, 2, MidpointRounding.AwayFromZero))).ToArray();

    void ApplyNozzle()
    {
        bambuCarrier = null;
        BambuSameModel.IsChecked = NpMeasured.IsChecked = PrintConfirmed.IsChecked = ContactCalibrated.IsChecked = false;
        BambuCarrierText.Text = "Načítaj referenciu s rovnakou tryskou.";
        NpLayer.Text = QualityHeights(NozzleMm)[1].ToString("0.00");
        NpWidth.Text = (NozzleMm * 1.05).ToString("0.###");
        NpTipRadius.Text = (NozzleMm / 2 + .05).ToString("0.###");
        UpdateQualityHints();
        SettingsChanged();
    }

    void UpdateQualityHints()
    {
        var heights = QualityHeights(NozzleMm);
        foreach (var b in new[] { Quality0, Quality1, Quality2 })
            b.ToolTip = $"Vrstva {heights[int.Parse((string)b.Tag)]:0.00} mm";
    }

    void SetQuality(object sender, RoutedEventArgs e) =>
        NpLayer.Text = QualityHeights(NozzleMm)[int.Parse((string)((Button)sender).Tag)].ToString("0.00");

    void UpdateFlowHint()
    {
        static double Read(TextBox box) => double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0;
        double h = Read(NpLayer), w = Read(NpWidth), speed = Read(NpFeed), max = Read(NpFlow), ratio = Read(FlowRatio)/100;
        double area = (h * (w-h) + Math.PI*h*h/4)*ratio;
        FlowHint.Text = ratio is < .7 or > 1.3 ? "Prietok musí byť 70 až 130 %." :
            h < .06 || h > Math.Min(.8,Math.Min(w,NozzleMm)*.8) || area <= 0 ? "Skontroluj výšku vrstvy a šírku stopy." :
            speed <= 0 || max <= 0 ? "Skontroluj rýchlosť a maximálny tok." :
            $"Rovinná stopa • {Math.Min(max,area*speed):0.##} mm³/s" +
            (area*speed > max ? $" • limit {max/area:0.#} mm/s" : $" • {speed:0.#} mm/s");
    }

    void ShowExportSettings(object sender, RoutedEventArgs e)
    {
        Checks.IsExpanded = false;
        ExportSettings.IsExpanded = true;
        ExportSettings.UpdateLayout();
        ExportSettings.BringIntoView();
    }

    void SettingsChanged()
    {
        npCancellation?.Cancel();
        nativePreviewCancellation?.Cancel();
        if (latestPrintJob != null)
        {
            InvalidatePrintPreview();
            NonplanarSummary.Text = "Nastavenia sa zmenili. Vypočítaj vrstvy znova.";
        }
        RefreshWorkspace();
    }

    void InvalidatePrintPreview()
    {
        if (PrintPreviewHost.Content is B3DPrintPreview old) old.Pause();
        PrintPreviewHost.Content = null;
        latestNonplanar = null;
        latestPrintJob = null;
        NonplanarReportButton.IsEnabled = false;
        PreviewModeButton.IsEnabled = false;
        NonplanarIssues.Clear();
        Checks.IsExpanded = false;
        NonplanarStage.Text = "Pripravené";
        ShowPrepare(this, new RoutedEventArgs());
    }

    void ShowPrepare(object sender, RoutedEventArgs e)
    {
        if (PrintPreviewHost.Content is B3DPrintPreview preview) preview.Pause();
        PrintPreviewHost.Visibility = Visibility.Collapsed;
        PrepareHost.Visibility = ToolPanel.Visibility = Visibility.Visible;
        ToolsColumn.Width = new GridLength(258);
        PrepareModeButton.Background = Brushes.Teal;
        PreviewModeButton.ClearValue(BackgroundProperty);
        MouseHelp.Text = "Ľavé tlačidlo otáča pohľad, pravé presúva model. Koliesko približuje.";
    }

    void ShowPrintPreview(object sender, RoutedEventArgs e)
    {
        if (PrintPreviewHost.Content is null) return;
        PrepareHost.Visibility = ToolPanel.Visibility = Visibility.Collapsed;
        ToolsColumn.Width = new GridLength(0);
        PrintPreviewHost.Visibility = Visibility.Visible;
        PreviewModeButton.Background = Brushes.Teal;
        PrepareModeButton.ClearValue(BackgroundProperty);
        MouseHelp.Text = "Zvislým posuvníkom vyber vrstvu. Vodorovným prejdi jednotlivé pohyby.";
    }

    void RemoveModel(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        npCancellation?.Cancel();
        nativePreviewCancellation?.Cancel();
        modelPreviewCancellation?.Cancel();
        meshReductionCancellation?.Cancel();
        activeModel = importedModel = null;
        cachedMesh = null;
        undo.Clear();
        redo.Clear();
        ClearComparison();
        MeshInputChanged();
        InvalidatePrintPreview();
        BambuSameModel.IsChecked = false;

        ModelName.Text = "Žiadny model";
        ModelInfo.Text = MeshStatus.Text = "";
        NonplanarSummary.Text = "Pridaj model.";
        ModelViewLabel.Text = "Podložka 01";
        ModelHint.Visibility = Visibility.Visible;
        ResetFields();
        AttachModelScenes();
        FitModel(sender, e);
        RefreshWorkspace();
        Status.Text = "Podložka je prázdna.";
    }
}
