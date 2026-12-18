using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace B3D.SmartPrint.Modules.Profiles;

public enum ProfileKind { MachineModel, Machine, Filament, Process }
public sealed class B3DProfile
{
    public required ProfileKind Kind { get; init; }
    public required string Name { get; init; }
    public required string Vendor { get; init; }
    public required string SourcePath { get; init; }
    public required string SourceProject { get; init; }
    public string? CatalogRoot { get; init; }
    public required IReadOnlyDictionary<string, JsonElement> Fields { get; init; }
    public string Parent => FieldText("inherits");
    public bool Selectable => !Fields.TryGetValue("instantiation", out var v) || !string.Equals(Scalar(v), "false", StringComparison.OrdinalIgnoreCase);
    public string FieldText(string key) => Fields.TryGetValue(key, out var value) ? Scalar(value) : "";
    public IReadOnlyList<string> FieldList(string key) => Fields.TryGetValue(key, out var value) ? Strings(value) : Array.Empty<string>();
    public static string Scalar(JsonElement value) => value.ValueKind switch {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true", JsonValueKind.False => "false",
        JsonValueKind.Array when value.GetArrayLength() == 1 => Scalar(value[0]),
        _ => value.GetRawText()
    };
    public static IReadOnlyList<string> Strings(JsonElement value) => value.ValueKind switch {
        JsonValueKind.Array => value.EnumerateArray().Select(Scalar).ToArray(),
        JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? Array.Empty<string>() : new[]{value.GetString()!},
        _ => Array.Empty<string>()
    };
}
public sealed record B3DProfileIssue(string Message, string SourcePath);
public sealed record B3DProfileResolution(B3DProfile Profile, IReadOnlyDictionary<string, JsonElement> Fields,
    IReadOnlyList<B3DProfileIssue> Issues)
{
    public string Get(string key) => Fields.TryGetValue(key,out var v) ? B3DProfile.Scalar(v) : "";
    public IReadOnlyList<string> GetList(string key) => Fields.TryGetValue(key,out var v) ? B3DProfile.Strings(v) : Array.Empty<string>();
}
public sealed class B3DProfileCatalog
{
    public List<B3DProfile> Entries { get; } = new();
    readonly Dictionary<string,int> indices = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,List<B3DProfile>> byName=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<B3DProfile,IReadOnlyList<string>> compatiblePrinters=new();
    public List<B3DProfileIssue> Issues { get; } = new();
    public int Count(ProfileKind type) => Entries.Count(p=>p.Kind==type);
    public IEnumerable<B3DProfile> Selectable(ProfileKind type) => Entries.Where(x=>x.Kind==type && x.Selectable)
        .OrderBy(x=>x.Vendor,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase);
    public void ImportOrcaDirectory(string directory, int maxFiles = 25000)
    {
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        if (maxFiles < 1 || maxFiles > 100000) throw new ArgumentOutOfRangeException(nameof(maxFiles));
        var root=Path.GetFullPath(directory);int found=0;
        var options=new EnumerationOptions { RecurseSubdirectories=true, AttributesToSkip=FileAttributes.ReparsePoint,
            MaxRecursionDepth=20,IgnoreInaccessible=true };
        foreach (var path in Directory.EnumerateFiles(root, "*.json", options))
        {
            if (++found>maxFiles) {Issues.Add(new("Import zastavený: prekročený limit počtu súborov.",root));break;}
            try
            {
                if (new FileInfo(path).Length > 2_000_000) {Issues.Add(new("Príliš veľký profil, preskočený.",path));continue;}
                using var doc=JsonDocument.Parse(File.ReadAllText(path));if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                var obj=doc.RootElement;
                if (!obj.TryGetProperty("type",out var t) || t.ValueKind!=JsonValueKind.String) continue;
                if (!TryKind(t.GetString(),out var kind)) continue;
                if (!obj.TryGetProperty("name",out var n) || n.ValueKind!=JsonValueKind.String) continue;
                var name=n.GetString(); if (string.IsNullOrWhiteSpace(name)) continue;
                var parts=Path.GetRelativePath(root,path).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                var subdir=Array.FindIndex(parts,s=>s.Equals("machine",StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("filament",StringComparison.OrdinalIgnoreCase) || s.Equals("process",StringComparison.OrdinalIgnoreCase));
                var vendor=subdir>0 ? parts[subdir-1] : parts.Length>1 ? parts[0] : "Local";
                var fields=new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
                foreach(var property in obj.EnumerateObject()) fields[property.Name]=property.Value.Clone();
                Add(new B3DProfile {Kind=kind,Name=name!,Vendor=vendor,SourcePath=Path.GetFullPath(path),CatalogRoot=root,SourceProject="Orca-compatible JSON",Fields=fields});
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {Issues.Add(new("Chybný alebo neprístupný JSON: "+ex.Message,path));}
        }
    }
    public void Add(B3DProfile profile)
    {
        compatiblePrinters.Clear();
        var key=profile.Kind+"|"+profile.SourcePath;
        if (indices.TryGetValue(key,out var index))
        {
            var old=Entries[index];if(byName.TryGetValue(old.Kind+"|"+old.Name,out var previous))previous.Remove(old);Entries[index]=profile;
        }
        else {indices[key]=Entries.Count;Entries.Add(profile);}
        var nameKey=profile.Kind+"|"+profile.Name;if(!byName.TryGetValue(nameKey,out var matches))byName[nameKey]=matches=new();matches.Add(profile);
    }
    static bool TryKind(string? value,out ProfileKind kind)
    {
        kind=value?.Trim().ToLowerInvariant() switch {"machine_model"=>ProfileKind.MachineModel,
            "machine"=>ProfileKind.Machine,"filament"=>ProfileKind.Filament,"process"=>ProfileKind.Process,_=>(ProfileKind)(-1)};
        return (int)kind>=0;
    }
    public B3DProfileResolution Resolve(B3DProfile profile)
    {
        var issues=new List<B3DProfileIssue>();var seen=new HashSet<B3DProfile>();
        var remaining=512;
        Dictionary<string,JsonElement> Flatten(B3DProfile item)
        {
            if(seen.Count>=64 || --remaining<0)
            {
                issues.Add(new("Príliš zložité dedenie profilov.",item.SourcePath));
                return new(StringComparer.OrdinalIgnoreCase);
            }
            if (!seen.Add(item)) {issues.Add(new("Cyklické dedenie profilov.",item.SourcePath));return new(StringComparer.OrdinalIgnoreCase);}
            var result=new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
            void Merge(string name)
            {
                var parents=byName.TryGetValue(item.Kind+"|"+name,out var named)?named.ToList():new List<B3DProfile>();
                // Multiple local installations often contain identical vendor preset names.
                var sameSource=parents.Where(p=>string.Equals(p.CatalogRoot,item.CatalogRoot,StringComparison.OrdinalIgnoreCase)).ToList();
                if(sameSource.Count>0)parents=sameSource;
                var local=parents.Where(p=>p.Vendor.Equals(item.Vendor,StringComparison.OrdinalIgnoreCase)).ToList();
                var siblings=local.Where(p=>Path.GetDirectoryName(p.SourcePath)==Path.GetDirectoryName(item.SourcePath)).ToList();
                if (siblings.Count==1) parents=siblings;
                else if (local.Count>0) parents=local;
                else if (item.Kind==ProfileKind.Filament)
                    parents=parents.Where(p=>p.Vendor.Equals("OrcaFilamentLibrary",StringComparison.OrdinalIgnoreCase)).ToList();
                if (parents.Count==1)
                    foreach(var pair in Flatten(parents[0]))result[pair.Key]=pair.Value;
                else issues.Add(new(parents.Count==0 ? "Chýba zdedený profil: "+name : "Nejednoznačný rodič: "+name,item.SourcePath));
            }
            if (!string.IsNullOrWhiteSpace(item.Parent)) Merge(item.Parent);
            foreach(var include in item.FieldList("include"))
            {
                if(remaining<0)break;
                Merge(include);
            }
            foreach(var pair in item.Fields) result[pair.Key]=pair.Value;seen.Remove(item);return result;
        }
        return new(profile,Flatten(profile),issues);
    }
    public static bool? IsCompatible(B3DProfileResolution preset,string machinePresetName)
    {
        if (preset.Get("compatible_printers_condition").Length>0) return null;
        var list=preset.GetList("compatible_printers");if (list.Count==0) return null;
        return list.Contains(machinePresetName,StringComparer.OrdinalIgnoreCase);
    }

    // Filtering as the user types should not flatten thousands of presets every keystroke.
    public bool CanSelect(B3DProfile preset,string machineName)
    {
        if(!compatiblePrinters.TryGetValue(preset,out var names))
        {
            var resolved=Resolve(preset);
            names=resolved.Get("compatible_printers_condition").Length>0
                ? Array.Empty<string>() : resolved.GetList("compatible_printers");
            compatiblePrinters[preset]=names;
        }
        return names.Count==0 || names.Contains(machineName,StringComparer.OrdinalIgnoreCase);
    }
}
