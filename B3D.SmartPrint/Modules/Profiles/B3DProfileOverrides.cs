using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace B3D.SmartPrint.Modules.Profiles;

public sealed record B3DLocalOverrides(string OriginPath,string OriginName,string OriginProject,
    string ModifiedUtc,IReadOnlyDictionary<string,string> Overrides,bool ManufacturerVerified = false);

public static class B3DProfileOverrides
{
    public static string Save(B3DProfile source,IReadOnlyDictionary<string,string> changes,string? directory=null)
    {
        ArgumentNullException.ThrowIfNull(source);ArgumentNullException.ThrowIfNull(changes);
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "B3D","SmartPrint Studio","profiles","overrides");
        Directory.CreateDirectory(directory);
        var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(source.SourcePath+"|"+source.Name)))[..20];
        var path=Path.Combine(directory,key+".b3d.json");
        var value=new B3DLocalOverrides(source.SourcePath,source.Name,source.SourceProject,
            DateTime.UtcNow.ToString("O"),new Dictionary<string,string>(changes),false);
        var temp=path+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(value,new JsonSerializerOptions{WriteIndented=true}));
        File.Move(temp,path,true);
        return path;
    }

    public static B3DLocalOverrides Read(string path)
    {
        if(new FileInfo(path).Length>1024*1024)throw new InvalidOperationException("Profil je príliš veľký.");
        return JsonSerializer.Deserialize<B3DLocalOverrides>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Chybná konfigurácia používateľa.");
    }
}
