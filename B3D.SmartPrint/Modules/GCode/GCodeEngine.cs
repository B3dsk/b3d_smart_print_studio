using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace B3D.SmartPrint.Core;

public record Move(double X, double Y, double Z, double E, bool Extrude, int Line)
{
    public double StartX { get; init; }
    public double StartY { get; init; }
    public string Command { get; init; } = "";
}

public record Event(double Seconds, string Description, double? Bed, double? Nozzle, int? Fan, int Line);
public record SimResult(List<Move> Moves, List<Event> Events, List<string> Warnings, double Seconds, int Lines)
{
    // Half-open ranges into Moves. Explicit slicer comments take precedence over Z changes.
    public IReadOnlyList<int> LayerStarts { get; init; } = Array.Empty<int>();
    public bool InferredLayers { get; init; }
}

public static class GCodeEngine
{
    static readonly CultureInfo Ci = CultureInfo.InvariantCulture;
    static readonly Regex Word = new(@"\G\s*([A-Za-z])\s*([-+]?(?:\d+(?:\.\d*)?|\.\d+))", RegexOptions.Compiled);
    static readonly Regex Layer = new(@"^;\s*(?:LAYER_CHANGE\b|CHANGE_LAYER\b|LAYER\s*:\s*-?\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Comments = new(@"\([^()]*\)", RegexOptions.Compiled);

    // Read-only XY inspection of FDM files, never a firmware compatibility check.
    public static SimResult Simulate(string src, CancellationToken cancellation = default)
    {
        if (src.Contains('\0') || src.StartsWith("GCDE", StringComparison.Ordinal))
            throw new InvalidDataException("Binárny G-code nie je podporovaný.");
        var moves = new List<Move>();
        var events = new List<Event>();
        var warnings = new List<string>();
        var markers = new List<int>();
        var heights = new List<int>();
        double x = 0, y = 0, z = 0, e = 0, f = 1800, seconds = 0, bed = 0, nozzle = 0;
        double unit = 1, lastPrintZ = double.NaN;
        int lineNo = 0, fan = 0, omitted = 0;
        bool absolute = true, eAbsolute = true;
        bool native = src.StartsWith("; B3D Native 3-axis DEV /", StringComparison.Ordinal);
        bool numbered = false;
        void Warn(string message)
        {
            if (warnings.Count < 100) warnings.Add($"Riadok {lineNo}: {message}");
            else omitted++;
        }
        void AddEvent(string description)
        {
            if (events.Count < 10000) events.Add(new(seconds, description, bed, nozzle, fan, lineNo));
            else if (events.Count == 10000)
                events.Add(new(seconds, "Ďalšie udalosti sa nezobrazujú.", bed, nozzle, fan, lineNo));
        }

        using var reader = new StringReader(src);
        var values = new Dictionary<char, double>();
        while (reader.ReadLine() is { } raw)
        {
            cancellation.ThrowIfCancellationRequested();
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line[0] == ';')
            {
                if (native && line == ";LAYER:-1") continue; // Intro purge, not a model layer.
                if (Layer.IsMatch(line) && (markers.Count == 0 || markers[^1] != moves.Count))
                    markers.Add(moves.Count);
                continue;
            }
            if (line.Length > 16384) throw new InvalidDataException($"Príliš dlhý príkaz na riadku {lineNo}.");
            int end = line.AsSpan().IndexOfAny(';', '*');
            if (end >= 0) line = line[..end];
            if (line.Contains('(')) line = Comments.Replace(line, "").Trim();
            if (line.Length == 0) continue;
            var command = Word.Match(line);
            if (command.Success && char.ToUpperInvariant(command.Groups[1].Value[0]) == 'N')
            {
                if (!numbered) Warn("Čísla riadkov a kontrolné súčty sa neoverujú.");
                numbered = true;
                command = command.NextMatch();
            }
            if (!command.Success)
            {
                Warn("Neznáme makro sa v náhľade vynechalo.");
                continue;
            }

            var op = char.ToUpperInvariant(command.Groups[1].Value[0]);
            string id = command.Groups[2].Value;
            if (!int.TryParse(id, NumberStyles.None, Ci, out int number) || (op != 'G' && op != 'M'))
            {
                Warn("Špeciálny príkaz nie je podporovaný.");
                continue;
            }
            values.Clear();
            int consumed = command.Index + command.Length;
            for (var word = command.NextMatch(); word.Success; word = word.NextMatch())
            {
                char key = char.ToUpperInvariant(word.Groups[1].Value[0]);
                if (!double.TryParse(word.Groups[2].Value, NumberStyles.Float, Ci, out double v)
                    || !double.IsFinite(v) || Math.Abs(v) > 1e9 || !values.TryAdd(key, v))
                    throw new InvalidDataException($"Neplatná alebo duplicitná hodnota {key} na riadku {lineNo}.");
                consumed = word.Index + word.Length;
            }
            double Get(char key, double fallback = 0) => values.GetValueOrDefault(key, fallback);
            double Target(char key, double position, bool abs) =>
                values.TryGetValue(key, out double v) ? (abs ? 0 : position) + v * unit : position;

            if (op == 'M')
            {
                switch (number)
                {
                    case 82: eAbsolute = true; break;
                    case 83: eAbsolute = false; break;
                    case 104: case 109:
                        nozzle = Get('S', Get('R', nozzle));
                        AddEvent($"Tryska → {nozzle:0.#} °C");
                        if (number == 109) Warn("Čas čakania na trysku sa nezapočítal.");
                        break;
                    case 140: case 190:
                        bed = Get('S', Get('R', bed));
                        AddEvent($"Podložka → {bed:0.#} °C");
                        if (number == 190) Warn("Čas čakania na podložku sa nezapočítal.");
                        break;
                    case 106: case 107:
                        fan = number == 107 ? 0 : (int)Get('S', 255);
                        AddEvent($"Ventilátor → {fan}/255");
                        break;
                    case 84: case 400: break;
                    default: Warn($"M{number} sa nesimuluje."); break;
                }
                continue;
            }

            if (number is 0 or 1 or 2 or 3 or 92 && line.AsSpan(consumed).Trim().Length > 0)
                throw new InvalidDataException($"Neúplné súradnice na riadku {lineNo}.");
            switch (number)
            {
                case 20: unit = 25.4; continue;
                case 21: unit = 1; continue;
                case 90: absolute = true; continue;
                case 91: absolute = false; continue;
                case 92:
                    x = Target('X', x, true);
                    y = Target('Y', y, true);
                    z = Target('Z', z, true);
                    e = Target('E', e, true);
                    continue;
                case 4:
                    double duration = Get('S', Get('P') / 1000);
                    if (duration < 0 || duration > 86400) Warn("Neobvyklá pauza sa nezapočítala.");
                    else { seconds += duration; AddEvent($"Pauza {duration:0.##} s"); }
                    continue;
                case 28:
                    Warn("Domovská poloha stroja nie je známa.");
                    continue;
                case 0: case 1: case 2: case 3: break;
                default: Warn($"G{number} sa nesimuluje."); continue;
            }
            double nx = Target('X', x, absolute), ny = Target('Y', y, absolute);
            double nz = Target('Z', z, absolute), ne = Target('E', e, eAbsolute);
            if (values.TryGetValue('F', out double feed)) f = feed * unit;
            if (f < 0.001 || Math.Max(Math.Abs(nx), Math.Max(Math.Abs(ny), Math.Abs(nz))) > 1e6)
                throw new InvalidDataException($"Neplatná rýchlosť alebo poloha na riadku {lineNo}.");
            if (number is 2 or 3)
                Warn($"Oblúk G{number} sa nezobrazuje ani nezapočítava do času.");
            else
            {
                double length = Math.Sqrt((nx-x)*(nx-x) + (ny-y)*(ny-y) + (nz-z)*(nz-z));
                if (length > 0)
                {
                    if (moves.Count >= 1_500_000) throw new InvalidDataException("Náhľad podporuje najviac 1,5 milióna pohybov.");
                    bool extrude = ne > e + 1e-7;
                    if (extrude && (double.IsNaN(lastPrintZ) || Math.Abs(lastPrintZ - nz) > 0.0001))
                    {
                        heights.Add(moves.Count);
                        lastPrintZ = nz;
                    }
                    moves.Add(new Move(nx, ny, nz, ne, extrude, lineNo) { StartX = x, StartY = y, Command = raw.Trim() });
                    seconds += length / f * 60;
                }
            }
            // Even skipped arcs change XYZ/E. Never connect across an unsupported arc.
            x = nx; y = ny; z = nz; e = ne;
        }
        if (omitted > 0) warnings.Add($"Ďalšie nezobrazené upozornenia: {omitted:N0}.");
        if (markers.Count > 0 && markers[^1] == moves.Count) markers.RemoveAt(markers.Count - 1);
        // The native encoder emits a final layer marker for retraction and parking.
        if (native && markers.Count > 1 && !moves.Skip(markers[^1]).Any(m => m.Extrude))
            markers.RemoveAt(markers.Count - 1);
        var starts = markers.Count > 0 ? markers : heights;
        if (starts.Count == 0 && moves.Count != 0) starts.Add(0);
        else if (starts.Count != 0) starts[0] = 0;
        return new(moves, events, warnings, seconds, lineNo) { LayerStarts = starts, InferredLayers = markers.Count == 0 };
    }
  public static string InsertCooling(string original,IReadOnlyList<(double temp,int seconds)> stages,double maxBed){
    if(stages.Count==0||stages.Count>30)throw new InvalidOperationException("Počet etáp musí byť 1 až 30.");
    double previous=double.MaxValue;foreach(var (temp,seconds) in stages){if(!double.IsFinite(temp)||temp<0||temp>maxBed||temp>previous||seconds<1||seconds>86400)throw new InvalidOperationException("Nedovolená teplota, postupnosť alebo čas.");previous=temp;}
    if(original.Contains("B3D_COOL_BEGIN",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Chladiaci cyklus už existuje.");
    if(original.Contains("BGCOD",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Binárny G-code nie je podporovaný.");
    if(Regex.IsMatch(original,@"(?im)^\s*N\d+\s"))throw new InvalidOperationException("Číslované riadky nie je bezpečné prepisovať.");
    if(Regex.IsMatch(original,@"(?im)^\s*(M1002|M622|M623)\b"))throw new InvalidOperationException("Výrobcom špecifický G-code: potrebný schválený profil.");
    var lines=original.Replace("\r\n","\n").Split('\n').ToList();int end=-1;
    for(int i=0;i<lines.Count;i++)if(Regex.IsMatch(lines[i],@"^\s*M140\s+S0(?:\.0+)?\s*(?:;.*)?$",RegexOptions.IgnoreCase))end=i;
    if(end<0)throw new InvalidOperationException("Nenájdené jednoznačné vypnutie podložky M140 S0.");
    if(!lines.Take(end).Any(l=>Regex.IsMatch(l,@"^\s*G1\b.*\bE[-+]?\d",RegexOptions.IgnoreCase)))throw new InvalidOperationException("Nepotvrdená tlač pred koncovými príkazmi.");
    if(lines.Skip(end+1).Any(l=>Regex.IsMatch(l,@"^\s*G[01]\b.*\b[XYZ]",RegexOptions.IgnoreCase)))throw new InvalidOperationException("Po vypnutí podložky nasledujú pohyby; nie je overený bezpečný bod vloženia.");
    var addition=new List<string>{"; B3D_COOL_BEGIN - overit kompatibilitu stroja"};
    foreach(var (temp,seconds) in stages){addition.Add($"M140 S{temp.ToString("0.###",Ci)} ; nastav ciel podlozky");addition.Add($"G4 S{seconds} ; cakaj {seconds} sekund (nie na dosiahnutie teploty)");}
    addition.Add("; B3D_COOL_END");lines.InsertRange(end,addition);return string.Join("\n",lines);
  }
  public static string Hash(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
