using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace B3D.SmartPrint.Core;

public sealed record OrcaSliceRequest(string Executable, string Model, string MachineProfile, string ProcessProfile, string FilamentProfile, string OutputDirectory);
public sealed record OrcaSliceResult(int ExitCode, IReadOnlyList<string> GcodeFiles, IReadOnlyList<string> ThreeMfFiles, string Log);
public static class OrcaCliBridge
{
    public static void Validate(OrcaSliceRequest request)
    {
        if (!File.Exists(request.Executable) || !request.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Zvoľ skutočný OrcaSlicer EXE súbor.");
        if (!File.Exists(request.Model) || !(request.Model.EndsWith(".stl", StringComparison.OrdinalIgnoreCase) || request.Model.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Zvoľ existujúci STL alebo 3MF model.");
        foreach (var (value,label) in new [] {(request.MachineProfile,"Stroj"),(request.ProcessProfile,"Proces"),(request.FilamentProfile,"Filament")})
            if (!File.Exists(value) || !value.EndsWith(".json",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"{label}: musíš vybrať existujúci JSON profil.");
        if (string.IsNullOrWhiteSpace(request.OutputDirectory) || !Directory.Exists(request.OutputDirectory)) throw new InvalidOperationException("Zvoľ existujúci výstupný priečinok.");
        if (new [] {request.MachineProfile,request.ProcessProfile,request.FilamentProfile}.Any(x=>x.Contains(';'))) throw new InvalidOperationException("Cesta k profilu nemôže obsahovať bodkočiarku (CLI používa ; ako oddeľovač).");
    }
    public static IReadOnlyList<string> Arguments(OrcaSliceRequest r) => new [] {r.Model,"--load-settings",r.MachineProfile + ";" + r.ProcessProfile,"--load-filaments",r.FilamentProfile,"--ensure-on-bed","--slice","0","--outputdir",r.OutputDirectory};
    public static async Task<OrcaSliceResult> RunAsync(OrcaSliceRequest request, Action<string>? onLine, CancellationToken token)
    {
        Validate(request);
        var before = Directory.EnumerateFiles(request.OutputDirectory,"*",SearchOption.TopDirectoryOnly).ToDictionary(x=>Path.GetFullPath(x), x=>File.GetLastWriteTimeUtc(x),StringComparer.OrdinalIgnoreCase);
        var info=new ProcessStartInfo(request.Executable){WorkingDirectory=Path.GetDirectoryName(request.Executable)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var argument in Arguments(request)) info.ArgumentList.Add(argument);
        var lines=new System.Collections.Concurrent.ConcurrentQueue<string>();using var process=new Process{StartInfo=info};
        if (!process.Start()) throw new InvalidOperationException("Nepodarilo sa spustiť OrcaSlicer.");
        using var cancel=token.Register(()=>{try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch{}});
        async Task DrainAsync(StreamReader reader){string? line;while((line=await reader.ReadLineAsync())!=null){lines.Enqueue(line);onLine?.Invoke(line);}}
        await Task.WhenAll(DrainAsync(process.StandardOutput),DrainAsync(process.StandardError),process.WaitForExitAsync(token));token.ThrowIfCancellationRequested();
        string[] Changed(string ending)=>Directory.EnumerateFiles(request.OutputDirectory,"*",SearchOption.TopDirectoryOnly)
            .Where(p=>p.EndsWith(ending,StringComparison.OrdinalIgnoreCase)).Where(p=>!before.TryGetValue(Path.GetFullPath(p),out var t)||File.GetLastWriteTimeUtc(p)>t).Where(p=>new FileInfo(p).Length>0).ToArray();
        var gcode=Changed(".gcode"); var mf=Changed(".gcode.3mf");return new OrcaSliceResult(process.ExitCode,gcode,mf,string.Join(Environment.NewLine,lines));
    }
}
