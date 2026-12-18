using B3D.SmartPrint.Core;
using B3D.SmartPrint.Modules.Nonplanar;
using B3D.SmartPrint.Modules.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    record PlanOption(double Height, int Layers, double Minutes, double Metres, string? Error);

    static List<PlanOption> ComparePlans(StlModel source, B3DNonplanarSettings settings,
        B3DPrintProfile profile, CancellationToken token)
    {
        var options = new List<PlanOption>();
        foreach (var height in new[] { .12, .20, .28 })
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var paths = B3DNonplanarPlanner.Plan(source, settings with { LayerHeightMm = height }, token);
                var job = B3DPrintJobBuilder.Build(paths, profile, token);
                var material = job.Moves.Sum(m => m.FilamentDelta) / 1000;
                options.Add(new(height, paths.LayerCount, job.Seconds / 60, material,
                    job.Issues.FirstOrDefault(i => i.Blocking && i.Code is not ("UNVERIFIED_NOZZLE" or "UNCONFIRMED_MACHINE"))?.Message));
            }
            catch (Exception e) when (e is ArgumentException or System.IO.InvalidDataException or InvalidOperationException)
            {
                options.Add(new(height, 0, 0, 0, e.Message));
            }
        }
        return options;
    }

    void ChoosePlan(List<PlanOption> options)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window { Owner = this, Title = "B3D • Porovnanie vrstiev", Width = 590,
            SizeToContent = SizeToContent.Height, MaxHeight = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Brushes.White,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        panel.Children.Add(new TextBlock { Text = "Ako ovplyvní výška vrstvy tento model?", FontSize = 21 });
        panel.Children.Add(new TextBlock { Text = "Odhad z dráh B3D bez ohrevu, zrýchlenia a externých sekvencií. Výber zmení výšku vrstvy. Pred exportom zopakuj výpočet a kontroly.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,12) });
        var best = options.Where(o => o.Error == null).MinBy(o => o.Minutes);
        var longest = options.Max(o => o.Minutes);
        foreach (var option in options)
        {
            var row = new StackPanel();
            row.Children.Add(new TextBlock { Text = $"{option.Height:0.00} mm    {option.Layers} vrstiev    {option.Minutes:0.0} min    {option.Metres:0.00} m" +
                (option == best ? "    • najkratší čas" : ""), FontSize = 15 });
            row.Children.Add(new ProgressBar { Height = 5, Margin = new Thickness(0,8,0,3),
                Maximum = Math.Max(1,longest), Value = option.Minutes, Foreground = Brushes.Turquoise });
            if (option.Error != null) row.Children.Add(new TextBlock { Text = option.Error, Foreground = Brushes.Wheat, TextWrapping = TextWrapping.Wrap });
            var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12), Margin = new Thickness(0,5,0,5), Background = new SolidColorBrush(Color.FromRgb(32,57,79)),
                Foreground = Brushes.White, IsEnabled = option.Layers > 0 };
            button.Click += (_,_) => { NpLayer.Text = option.Height.ToString("0.00"); dialog.Close(); };
            panel.Children.Add(button);
        }
        dialog.ShowDialog();
    }
}
