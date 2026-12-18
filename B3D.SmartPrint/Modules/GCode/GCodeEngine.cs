using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
namespace B3D.SmartPrint.Core;
public record Move(double X,double Y,double Z,double E,bool Extrude,int Line);
public record Event(double Seconds, string Description, double? Bed, double? Nozzle, int? Fan, int Line);
public record SimResult(List<Move> Moves,List<Event> Events,List<string> Warnings,double Seconds,int Lines);
public static class GCodeEngine {
  static readonly CultureInfo Ci=CultureInfo.InvariantCulture;
  static readonly Regex Code=new(@"(?<!\S)([A-Z])\s*([-+]?(?:\d+(?:\.\d*)?|\.\d+))",RegexOptions.Compiled|RegexOptions.IgnoreCase);
  static Dictionary<char,double> Args(string s){var d=new Dictionary<char,double>();foreach(Match m in Code.Matches(s)) if(double.TryParse(m.Groups[2].Value,NumberStyles.Float,Ci,out double x)) d[char.ToUpperInvariant(m.Groups[1].Value[0])]=x;return d;}
  static bool P(Dictionary<char,double> d,char c,out double v)=>d.TryGetValue(c,out v);
  public static SimResult Simulate(string src){
    var moves=new List<Move>();var events=new List<Event>();var warnings=new List<string>();
    double x=0,y=0,z=0,e=0,f=1800,t=0,bed=0,nozzle=0;int fan=0;bool absolute=true,eAbsolute=true;
    int index=0;
    foreach(var raw in src.Split('\n')){index++;var line=raw.Split(';')[0].Trim().ToUpperInvariant();if(line.Length==0)continue;
      if(line.StartsWith("N")&&Regex.IsMatch(line,@"^N\d+\s")){warnings.Add($"Riadok {index}: číslované príkazy nie sú podporované na úpravu.");continue;}
      var d=Args(line);double g=0,m=0;bool hasG=d.TryGetValue('G',out g);bool hasM=d.TryGetValue('M',out m);if(!hasG&&!hasM){if(line.StartsWith("T")||line.StartsWith("%"))warnings.Add($"Riadok {index}: špeciálny príkaz {line}.");continue;}
      if(hasG){
        if(g==90){absolute=true;continue;}if(g==91){absolute=false;continue;}if(g==92){if(P(d,'X',out var v))x=v;if(P(d,'Y',out v))y=v;if(P(d,'Z',out v))z=v;if(P(d,'E',out v))e=v;continue;}
        if(g is 0 or 1){double nx=x,ny=y,nz=z,ne=e;if(P(d,'X',out var v))nx=absolute?v:x+v;if(P(d,'Y',out v))ny=absolute?v:y+v;if(P(d,'Z',out v))nz=absolute?v:z+v;if(P(d,'E',out v))ne=eAbsolute?v:e+v;if(P(d,'F',out v)&&v>0)f=v;
          double length=Math.Sqrt(Math.Pow(nx-x,2)+Math.Pow(ny-y,2)+Math.Pow(nz-z,2));if(length>0)t+=length/f*60;
          if(length>0)moves.Add(new Move(nx,ny,nz,ne,ne>e+1e-7,index));x=nx;y=ny;z=nz;e=ne;continue;
        }
        if(g==4){double seconds=P(d,'S',out var s)?s:P(d,'P',out var ms)?ms/1000:0;if(seconds<0||seconds>86400)warnings.Add($"Riadok {index}: neplatná alebo neobvyklá pauza.");else {t+=seconds;events.Add(new(t,$"Pauza {seconds:0.##} s",bed,nozzle,fan,index));}continue;}
        if(g is 2 or 3)warnings.Add($"Riadok {index}: oblúk G{g:0} nie je vizualizovaný (výsledok neúplný).");
      } else {
        if(m==82){eAbsolute=true;continue;}if(m==83){eAbsolute=false;continue;}
        if(m is 104 or 109){if(P(d,'S',out var s)){nozzle=s;events.Add(new(t,$"Tryska → {s:0.#} °C",bed,nozzle,fan,index));}if(m==109)warnings.Add($"Riadok {index}: čakanie M109 – skutočný čas ohrevu nemožno odvodiť.");continue;}
        if(m is 140 or 190){if(P(d,'S',out var s)){bed=s;events.Add(new(t,$"Podložka → {s:0.#} °C",bed,nozzle,fan,index));}if(m==190)warnings.Add($"Riadok {index}: čakanie M190 – skutočný čas ohrevu nemožno odvodiť.");continue;}
        if(m==106){fan=P(d,'S',out var s)?(int)s:255;events.Add(new(t,$"Ventilátor → {fan}/255",bed,nozzle,fan,index));continue;}
        if(m==107){fan=0;events.Add(new(t,"Ventilátor vypnutý",bed,nozzle,fan,index));continue;}
      }
    }
    return new(moves,events,warnings,t,index);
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
