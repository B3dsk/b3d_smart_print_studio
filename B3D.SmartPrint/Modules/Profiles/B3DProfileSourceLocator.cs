using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace B3D.SmartPrint.Modules.Profiles;

public sealed record B3DProfileSource(string Name,string Folder,string Format);
public static class B3DProfileSourceLocator
{
    public static string? FindOrcaExecutable()
    {
        var programFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new[] {programFiles,Path.Combine(local,"Programs"),local}
            .Where(Path.IsPathFullyQualified)
            .Select(root=>Path.Combine(root,"OrcaSlicer","orca-slicer.exe"))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>Best effort discovery. Never download or redistribute external profiles.</summary>
    public static IReadOnlyList<B3DProfileSource> DetectLocalSources(string? selectedExecutable=null, bool includeUserPresets=true)
    {
        var found=new List<B3DProfileSource>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Consider(string name,string? folder)
        {
            if(string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))return;
            var path=Path.GetFullPath(folder);
            if(seen.Add(path))found.Add(new B3DProfileSource(name,path,"Orca-compatible JSON"));
        }
        var appData=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var executable=AppContext.BaseDirectory;
        if(!string.IsNullOrWhiteSpace(selectedExecutable) && File.Exists(selectedExecutable))
            Consider("OrcaSlicer",Path.Combine(Path.GetDirectoryName(Path.GetFullPath(selectedExecutable))!,"resources","profiles"));
        Consider("B3D portable Orca profiles",Path.Combine(executable,"OrcaProfiles"));
        Consider("B3D portable Orca profiles",Path.Combine(executable,"resources","profiles"));
        Consider("B3D external Orca profiles",Path.Combine(executable,"External","OrcaSlicer","resources","profiles"));
        foreach(var vendor in new[]{"OrcaSlicer","BambuStudio"})
        {
            Consider(vendor+" - installed resources",Path.Combine(programFiles,vendor,"resources","profiles"));
            Consider(vendor+" - installed resources",Path.Combine(local,"Programs",vendor,"resources","profiles"));
            if(!includeUserPresets)continue;
            Consider(vendor+" - local user/system",Path.Combine(appData,vendor,"system"));
            Consider(vendor+" - user presets",Path.Combine(appData,vendor,"user"));
        }
        return found;
    }
}
