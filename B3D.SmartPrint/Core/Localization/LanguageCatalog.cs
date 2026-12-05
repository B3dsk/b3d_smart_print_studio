using System;
using System.IO;
using System.Text.Json;
namespace B3D.SmartPrint.Core.Localization;
public sealed class LanguageCatalog {
  private Dictionary<string,string> strings = new(StringComparer.OrdinalIgnoreCase);
  public string Current {get;private set;} = "sk";
  public IReadOnlyList<string> Available {get;} = new [] {"sk", "en", "cz", "de", "pl", "fr", "es", "it", "hu"};
  public bool Load(string code) {
    if (!Available.Contains(code, StringComparer.OrdinalIgnoreCase)) return false;
    var path=Path.Combine(AppContext.BaseDirectory,"Resources","Languages",code+".json");
    if (!File.Exists(path))return false;
    try {var parsed=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path));if(parsed is null||parsed.Count==0)return false;strings=parsed;Current=code;return true;}
    catch(JsonException){return false;}
  }
  public string Get(string key) => strings.TryGetValue(key,out var value)?value:key;
}
