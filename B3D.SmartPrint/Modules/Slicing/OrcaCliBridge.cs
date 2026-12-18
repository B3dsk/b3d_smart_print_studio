using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace B3D.SmartPrint.Core;

public sealed record OrcaSliceRequest(string Executable, string Model, string MachineProfile, string ProcessProfile, string FilamentProfile, string OutputDirectory);
public sealed record OrcaSliceResult(int ExitCode, IReadOnlyList<string> GcodeFiles, IReadOnlyList<string> ThreeMfFiles, string Log);
public static class OrcaCliBridge
{
    public static void Validate(OrcaSliceRequest request)
    {
        if (!File.Exists(request.Executable) || OperatingSystem.IsWindows() && !request.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Zvoľ skutočný OrcaSlicer EXE súbor.");
        if (!File.Exists(request.Model) || !(request.Model.EndsWith(".stl", StringComparison.OrdinalIgnoreCase) || request.Model.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Zvoľ existujúci STL alebo 3MF model.");
        foreach (var (value,label,expected) in new [] {(request.MachineProfile,"Stroj","machine"),(request.ProcessProfile,"Proces","process"),(request.FilamentProfile,"Filament","filament")})
        {
            if (!File.Exists(value) || !value.EndsWith(".json",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"{label}: musíš vybrať existujúci JSON profil.");
            if(new FileInfo(value).Length>2_000_000)throw new InvalidDataException($"{label}: súbor profilu presahuje 2 MB.");
            using var document=JsonDocument.Parse(File.ReadAllText(value));
            var root=document.RootElement;
            if(root.ValueKind!=JsonValueKind.Object || !root.EnumerateObject().Any() ||
                root.TryGetProperty("type",out var kind) && !string.Equals(kind.ToString(),expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{label}: vyber profil typu {expected}.");
        }
        if (string.IsNullOrWhiteSpace(request.OutputDirectory) || !Directory.Exists(request.OutputDirectory)) throw new InvalidOperationException("Zvoľ existujúci výstupný priečinok.");
        if (new [] {request.MachineProfile,request.ProcessProfile,request.FilamentProfile}.Any(x=>x.Contains(';'))) throw new InvalidOperationException("Cesta k profilu nemôže obsahovať bodkočiarku (CLI používa ; ako oddeľovač).");
    }
    public static IReadOnlyList<string> Arguments(OrcaSliceRequest r) => new [] {r.Model,"--load-settings",r.MachineProfile + ";" + r.ProcessProfile,"--load-filaments",r.FilamentProfile,"--ensure-on-bed","--slice","0","--export-3mf","print.gcode.3mf","--outputdir",r.OutputDirectory};
    public static async Task<OrcaSliceResult> RunAsync(OrcaSliceRequest request, Action<string>? onLine, CancellationToken token)
    {
        Validate(request);
        token.ThrowIfCancellationRequested();
        // The child's working directory is the install folder, not the caller's directory.
        request = request with { Executable=Path.GetFullPath(request.Executable), Model=Path.GetFullPath(request.Model),
            MachineProfile=Path.GetFullPath(request.MachineProfile), ProcessProfile=Path.GetFullPath(request.ProcessProfile),
            FilamentProfile=Path.GetFullPath(request.FilamentProfile) };
        // Keep concurrent jobs and previous results separate.
        var folder = Path.Combine(Path.GetFullPath(request.OutputDirectory), "B3D-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        request = request with { OutputDirectory = folder };
        var info=new ProcessStartInfo(request.Executable){WorkingDirectory=Path.GetDirectoryName(request.Executable)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var argument in Arguments(request)) info.ArgumentList.Add(argument);
        var lines=new System.Collections.Concurrent.ConcurrentQueue<string>();using var process=new Process{StartInfo=info};
        if (!process.Start()) throw new InvalidOperationException("Nepodarilo sa spustiť OrcaSlicer.");
        using var cancel=token.Register(()=>{try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch{}});
        async Task DrainAsync(StreamReader reader){string? line;while((line=await reader.ReadLineAsync())!=null){lines.Enqueue(line);onLine?.Invoke(line);}}
        await Task.WhenAll(DrainAsync(process.StandardOutput),DrainAsync(process.StandardError),process.WaitForExitAsync(token));token.ThrowIfCancellationRequested();
        return await Task.Run(()=>CollectOutput(folder, process.ExitCode, string.Join(Environment.NewLine, lines),token),token);
    }

    internal static OrcaSliceResult CollectOutput(string folder, int exitCode, string log,CancellationToken token=default)
    {
        if (exitCode != 0)
            return new(exitCode, Array.Empty<string>(), Array.Empty<string>(), log);
        var files = Directory.GetFiles(folder).Where(p => new FileInfo(p).Length > 0)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] Match(string suffix) => files.Where(p => p.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)).ToArray();
        var plain = Match(".gcode");
        var packed = Match(".gcode.3mf");
        if (plain.Length + packed.Length == 0)
            throw new InvalidDataException($"OrcaSlicer nevytvoril neprázdny G-code ani G-code.3mf v {folder}.");
        foreach(var file in plain)
        {
            using var stream=File.OpenRead(file);
            CheckToolpath(stream,Path.GetFileName(file),token);
        }
        foreach(var file in packed)
        {
            using var archive=ZipFile.OpenRead(file);
            var plates=archive.Entries.Where(entry=>entry.FullName.StartsWith("Metadata/plate_",StringComparison.OrdinalIgnoreCase)
                && entry.Name.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(plates.Length==0)throw new InvalidDataException("V balíku OrcaSlicer chýba G-code podložky.");
            foreach(var plate in plates)
            {
                using var stream=plate.Open();
                CheckToolpath(stream,plate.Name,token);
            }
        }
        return new(exitCode, plain, packed, log);
    }

    // Detect a settings-only or empty export. This does not certify printer compatibility.
    static void CheckToolpath(Stream stream,string name,CancellationToken token)
    {
        using var reader=new StreamReader(stream);
        while(reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            var code=line.AsSpan().TrimStart();
            if(!code.StartsWith("G",StringComparison.OrdinalIgnoreCase))continue;
            int comment=line.IndexOf(';');
            var fields=(comment<0?line:line[..comment]).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length<3 || fields[0].ToUpperInvariant() is not ("G1" or "G01" or "G2" or "G3"))continue;
            static bool HasNumber(string field) => double.TryParse(field.AsSpan(1),NumberStyles.Float,CultureInfo.InvariantCulture,out var number)
                && double.IsFinite(number);
            if(fields.Any(f=>char.ToUpperInvariant(f[0]) is 'X' or 'Y' && HasNumber(f))
                && fields.Any(f=>char.ToUpperInvariant(f[0])=='E' && HasNumber(f)))return;
        }
        throw new InvalidDataException($"Súbor {name} neobsahuje rozpoznateľný pohyb XY s extrúziou. Skontroluj výstup v OrcaSliceri.");
    }
}
