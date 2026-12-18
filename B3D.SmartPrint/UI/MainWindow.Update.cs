using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    async void UpdateStudio(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("B3D-SmartPrint/1.7");
            var url = "https://api.github.com/repos/B3dsk/b3d_smart_print_studio/releases/tags/dev";
            using var doc = JsonDocument.Parse(await client.GetStringAsync(url + "?v=" + DateTime.UtcNow.Ticks));
            var title = doc.RootElement.GetProperty("name").GetString();
            var assembly = Assembly.GetExecutingAssembly();
            var current = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];
            if (!Version.TryParse(title?.Split(' ').Last(), out var latest) || !Version.TryParse(current, out var installed))
                throw new InvalidDataException("Neznáma verzia zostavy.");
            if (nativeWindowClosed) return;
            if (latest <= installed) { MessageBox.Show(this, $"Používaš aktuálnu verziu B3D {installed}."); return; }
            if (MessageBox.Show(this, $"Dostupná verzia {latest}. Aplikácia sa zavrie a spúšťač overí a nainštaluje nové vydanie do miestneho priečinka B3D. Neuložené zmeny sa stratia. Pokračovať?",
                "Aktualizácia B3D", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var folder = Directory.CreateTempSubdirectory("B3D-update-").FullName;
            using var stream = assembly.GetManifestResourceStream("B3D.Updater") ?? throw new InvalidDataException();
            using (var file = File.Create(Path.Combine(folder, "update.bat"))) stream.CopyTo(file);
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"), "/d /c update.bat")
                { UseShellExecute = false, WorkingDirectory = folder };
            start.Environment["B3D_WAIT_PID"] = Environment.ProcessId.ToString();
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Spúšťač sa neotvoril.");
            Application.Current.Shutdown();
        }
        catch (Exception ex) { if (!nativeWindowClosed) MessageBox.Show(this, ex.Message, "Chyba aktualizácie"); }
        finally { button.IsEnabled = true; }
    }
}
