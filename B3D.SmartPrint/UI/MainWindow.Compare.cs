using System.Windows.Controls.Primitives;
using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    record PlanOption(double Height, int Layers, double Minutes, double Metres, string? Error, int Mode = -1, double Offset = 0, double Risk = 0);

    static List<PlanOption> ComparePlans(StlModel source, B3DNonplanarSettings settings,
        B3DPrintProfile profile, CancellationToken token, bool compareModes = false)
    {
        var options = new List<PlanOption>();
        var heights = QualityHeights(settings.NozzleDiameterMm);
        for (int i = 0; i < 3; i++)
        {
            var height = compareModes ? settings.LayerHeightMm : heights[i];
            var mode = compareModes ? i : -1;
            var config = compareModes
                ? settings with { MaximumOffsetMm = mode == 0 ? 0 : settings.MaximumOffsetMm, ConformalTop = mode == 1 }
                : settings with { LayerHeightMm = height };
            token.ThrowIfCancellationRequested();
            try
            {
                var paths = B3DNonplanarPlanner.Plan(source, config, token);
                var job = B3DPrintJobBuilder.Build(paths, profile, token);
                var material = job.Moves.Sum(m => m.FilamentDelta) / 1000;
                options.Add(new(height, paths.LayerCount, job.Seconds / 60, material,
                    job.Issues.FirstOrDefault(i => i.Blocking && i.Code is not ("UNVERIFIED_NOZZLE" or "UNCONFIRMED_MACHINE"))?.Message, mode, paths.Field.MaximumOffsetMm, paths.DeformedRisk.UnsupportedAreaSumMm2));
            }
            catch (Exception e) when (e is ArgumentException or System.IO.InvalidDataException or InvalidOperationException)
            {
                options.Add(new(height, 0, 0, 0, e.Message, mode));
            }
        }
        return options;
    }

    void ChoosePlan(List<PlanOption> options, double diameter)
    {
        bool modes = options[0].Mode >= 0;
        var names = new[] { "Rovinné vrstvy", "Nonplanar • horný povrch", "Nonplanar • menší previs" };
        var panel = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window { Owner = this, Title = "B3D • Porovnanie vrstiev", Width = 590,
            SizeToContent = SizeToContent.Height, MaxHeight = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Brushes.White,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        panel.Children.Add(new TextBlock { Text = modes ? "Čo zmení zakrivenie vrstiev?" : "Ako ovplyvní výška vrstvy tento model?", FontSize = 21 });
        panel.Children.Add(new TextBlock { Text = "Odhad z dráh B3D bez ohrevu, zrýchlenia a externých sekvencií. Kliknutím použiješ variant. Pred exportom zopakuj výpočet a kontroly.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,12) });
        var prices = new UniformGrid { Columns = 3 };
        panel.Children.Add(prices);
        var estimates = new List<(PlanOption Plan, TextBlock Label)>();
        TextBox Input(string caption, string initial)
        {
            var column = new StackPanel { Margin = new Thickness(4) };
            column.Children.Add(new TextBlock { Text = caption });
            var field = new TextBox { Text = initial, Padding = new Thickness(5) };
            column.Children.Add(field);
            prices.Children.Add(column);
            return field;
        }
        var density = Input("Hustota (g/cm³)", "1,24");
        var spool = Input("Filament (€/kg)", "20");
        var machine = Input("Prevádzka (€/h)", "0");
        void Estimate()
        {
            static double Value(TextBox box) => double.TryParse(box.Text.Replace(',', '.'),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out var n) && n >= 0 && n <= 100000 ? n : double.NaN;
            foreach (var (plan, label) in estimates)
            {
                double grams = plan.Metres * Math.PI * diameter * diameter / 4 * Value(density);
                double euro = grams * Value(spool) / 1000 + plan.Minutes * Value(machine) / 60;
                label.Text = double.IsFinite(euro) && grams > 0
                    ? $"Odhad {grams:0.00} g   •   materiál a prevádzka {euro:0.00} €"
                    : "Skontroluj hustotu a ceny.";
            }
        }
        foreach (var field in new[] {density, spool, machine}) field.TextChanged += (_,_) => Estimate();
        var best = options.Where(o => o.Error == null).MinBy(o => o.Minutes);
        var longest = options.Max(o => o.Minutes);
        foreach (var option in options)
        {
            var row = new StackPanel();
            if (modes)
                row.Children.Add(new TextBlock { Text = names[option.Mode] +
                    $"   •   posun Z {option.Offset:0.###} mm   •   bez opory {option.Risk:0.##} mm²", Foreground = Brushes.Turquoise });
            row.Children.Add(new TextBlock { Text = $"{option.Height:0.00} mm    {option.Layers} vrstiev    {option.Minutes:0.0} min    {option.Metres:0.00} m" +
                (option == best ? "    • najkratší čas" : ""), FontSize = 15 });
            row.Children.Add(new ProgressBar { Height = 5, Margin = new Thickness(0,8,0,3),
                Maximum = Math.Max(1,longest), Value = option.Minutes, Foreground = Brushes.Turquoise });
            if (option.Layers > 0)
            {
                var estimate = new TextBlock { Foreground = Brushes.LightGreen };
                estimates.Add((option, estimate));
                row.Children.Add(estimate);
            }
            if (option.Error != null) row.Children.Add(new TextBlock { Text = option.Error, Foreground = Brushes.Wheat, TextWrapping = TextWrapping.Wrap });
            var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12), Margin = new Thickness(0,5,0,5), Background = new SolidColorBrush(Color.FromRgb(32,57,79)),
                Foreground = Brushes.White, IsEnabled = option.Layers > 0 };
            button.Click += (_,_) => { if (modes) NpObjective.SelectedIndex = option.Mode; else NpLayer.Text = option.Height.ToString("0.00"); dialog.Close(); };
            panel.Children.Add(button);
        }
        Estimate();
        dialog.ShowDialog();
    }
}
