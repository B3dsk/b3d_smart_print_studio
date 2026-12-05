using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace B3D.SmartPrint.Modules.Profiles;

public static class B3DPrusaIniImporter
{
    public static int Import(string file,B3DProfileCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!File.Exists(file) || !file.EndsWith(".ini",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Vyber existujúci vendor INI súbor.",nameof(file));
        if (new FileInfo(file).Length > 12_000_000) throw new InvalidOperationException("INI je príliš veľký.");
        var vendor=Path.GetFileNameWithoutExtension(file);
        int imported=0;
        ProfileKind? currentKind=null; string? currentName=null;
        var fields=new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
        void Commit()
        {
            if (currentKind is null || string.IsNullOrWhiteSpace(currentName)) return;
            fields["name"]=JsonSerializer.SerializeToElement(currentName);
            catalog.Add(new B3DProfile {Kind=currentKind.Value,Name=currentName,Vendor=vendor,
                SourcePath=Path.GetFullPath(file)+"#"+currentKind+":"+currentName,
                SourceProject="PrusaSlicer vendor INI",Fields=new Dictionary<string,JsonElement>(fields,StringComparer.OrdinalIgnoreCase)});
            imported++;
        }
        foreach(var raw in File.ReadLines(file))
        {
            var line=raw.Trim();
            if (line.Length==0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                Commit();currentKind=null;currentName=null;fields.Clear();
                var section=line[1..^1];var i=section.IndexOf(':');if(i<0)continue;
                currentKind=section[..i].ToLowerInvariant() switch {"printer"=>ProfileKind.Machine,
                    "filament"=>ProfileKind.Filament,"print"=>ProfileKind.Process,
                    "printer_model"=>ProfileKind.MachineModel,_=>null};
                currentName=section[(i+1)..].Trim();
                continue;
            }
            if(currentKind is null)continue;
            var eq=line.IndexOf('=');if(eq<1)continue;
            var key=line[..eq].Trim();var value=line[(eq+1)..].Trim();
            if(key.Length==0)continue;
            fields[key]=JsonSerializer.SerializeToElement(value);
        }
        Commit();return imported;
    }
}
