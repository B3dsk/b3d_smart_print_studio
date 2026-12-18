using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Nonplanar;

namespace B3D.SmartPrint.Modules.Printing;

// Compiled Studio envelopes retain machine/filament startup, AMS and shutdown.
// Proprietary startup is deliberately opaque and is not claimed to be simulated.
public sealed record B3DBambuCarrier(string Printer,string Prefix,string Suffix,B3DPosition Start,
    B3DPosition Minimum,B3DPosition Maximum,bool RelativeE,string? ArchivePath,string? EntryName,string Sha256,string LayerHook="",double? NormalNozzle=null,double? NormalBed=null)
{
    public static void ValidateMotionlessHook(string hook)
    {
        var commands=hook.Split('\n').Select(row=>row.Split(';')[0].Trim()).Where(row=>row.Length>0).ToArray();
        var expected=new[]{"M622.1 S1","M1002 judge_flag timelapse_record_flag","M622 J1","M971 S11 C10 O0","M1004 S5 P1","M623"};
        if(!commands.SequenceEqual(expected))throw new InvalidDataException("Nepodporovaný timelapse hook; vyžaduje sa tradičný režim bez presunu hlavy.");
    }
    public static B3DBambuCarrier Load(string path,string printer,double nozzleMm=.4)
    {
        if(new FileInfo(path).Length>256L*1024*1024)throw new InvalidDataException("Bambu súbor presahuje 256 MiB.");
        string code;string? entryName=null,archivePath=null;
        if(path.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))
        {
            using var zip=ZipFile.OpenRead(path);
            if(zip.Entries.Count>2048||zip.Entries.Sum(e=>e.Length)>512L*1024*1024||zip.Entries.GroupBy(e=>e.FullName).Any(g=>g.Count()>1))
                throw new InvalidDataException("Neplatný alebo príliš veľký 3MF archív.");
            var entries=zip.Entries.Where(e=>Regex.IsMatch(e.FullName,@"^Metadata/plate_\d+\.gcode$")).ToArray();
            if(entries.Length!=1)throw new InvalidDataException("Vyžaduje sa jedna už naslicovaná podložka Bambu Studio (.gcode.3mf).");
            var entry=entries[0];entryName=entry.FullName;archivePath=Path.GetFullPath(path);
            using var input=entry.Open();using var mem=new MemoryStream();input.CopyTo(mem);var bytes=mem.ToArray();
            var md5=zip.GetEntry(entryName+".md5")??throw new InvalidDataException("Chýba kontrolný súčet G-code.");
            using var reader=new StreamReader(md5.Open());
            if(!reader.ReadToEnd().Trim().Equals(Convert.ToHexString(MD5.HashData(bytes)),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Kontrolný súčet pôvodného G-code nesúhlasí.");
            code=new UTF8Encoding(false,true).GetString(bytes);
        }
        else code=File.ReadAllText(path,new UTF8Encoding(false,true));
        return Parse(code,printer,nozzleMm) with {ArchivePath=archivePath,EntryName=entryName,Sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))};
    }
    public static B3DBambuCarrier Parse(string code,string printer,double nozzleMm=.4)
    {
        if(printer!="P1S"&&printer!="H2S")throw new InvalidDataException("Podporované stroje: P1S a H2S.");
        if(code.Contains(";B3D_BODY_START"))throw new InvalidDataException("Použi pôvodnú referenciu Bambu Studio; export B3D nemožno použiť ako nový štartovací vzor.");
        code=code.Replace("\r\n","\n");var originalLines=code.Split('\n');string layerHook="";
        // Traditional timelapse has no head motion. Preserve/repeat its compiled hook.
        // Smooth timelapse and other conditional motion remain unsupported.
        var scanCode=Regex.Replace(code,@"(?ms)^; SKIPPABLE_START\n; SKIPTYPE: timelapse\n.*?^; SKIPPABLE_END",match=>
        {
            ValidateMotionlessHook(match.Value);
            if(layerHook.Length>0&&layerHook!=match.Value)throw new InvalidDataException("Nejednoznačné timelapse hooky.");
            layerHook=match.Value;
            return string.Join("\n",match.Value.Split('\n').Select(_=>"; validated motionless timelapse"));
        });
        var lines=scanCode.Split('\n');
        string Config(string key)
        {
            var m=Regex.Matches(code,@"(?m)^;\s*"+Regex.Escape(key)+@"\s*=\s*([^\r\n]*)$");
            if(m.Count!=1)throw new InvalidDataException("Chýba jednoznačné nastavenie Bambu Studio: "+key);
            return m[0].Groups[1].Value.Trim().Trim('"');
        }
        if(Config("printer_model")!="Bambu Lab "+printer)throw new InvalidDataException("Referenčný súbor patrí inému modelu tlačiarne.");
        if(Config("filament_diameter")!="1.75")throw new InvalidDataException("Vyžaduje sa jeden filament 1,75 mm.");
        if(nozzleMm is not (.2 or .4 or .6 or .8) ||
            !double.TryParse(Config("nozzle_diameter"),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var actual) ||
            actual!=nozzleMm)throw new InvalidDataException($"Referencia musí mať jednu zvolenú trysku {nozzleMm:0.##} mm (0,2 / 0,4 / 0,6 / 0,8).");
        if(Config("filament_type").IndexOfAny(new[]{';',','})>=0)throw new InvalidDataException("Vyžaduje sa jeden materiál a jeden slot; viacfarebná tlač nie je podporovaná.");
        if(Config("enable_support")!="0"||Config("brim_type")!="no_brim"||Config("skirt_loops")!="0")
            throw new InvalidDataException("Referenčná podložka musí mať vypnuté podpery, brim a skirt.");
        if(Config("timelapse_type")!="0")throw new InvalidDataException("Použi tradičný timelapse (bez presunov hlavy / hladkého timelapse).");
        bool relative=Config("use_relative_e_distances")=="1";
        if(code.Contains("PA_LINE_CALIBRATION_START"))throw new InvalidDataException("Kalibračná podložka nie je referenčný model.");
        int start=Array.FindIndex(lines,l=>l.Trim()=="; MACHINE_START_GCODE_END");
        int layer=Array.FindIndex(lines,l=>l.Trim()=="; CHANGE_LAYER");
        int end=Array.FindIndex(lines,l=>l.Trim()=="; MACHINE_END_GCODE_START");
        if(start<0||layer<=start||end<=layer||lines.Count(l=>l.Trim()=="; MACHINE_END_GCODE_START")!=1)
            throw new InvalidDataException("Nepodporované hranice G-code Bambu Studio.");
        double? x=null,y=null,z=null;double e=0;bool abs=true;int first=-1;
        var normalNozzle=new HashSet<double>();var normalBed=new HashSet<double>();
        B3DPosition begin=default!;var points=new List<B3DPosition>();
        double Value(string text)=>double.Parse(text,NumberStyles.Float,CultureInfo.InvariantCulture);
        for(int i=start+1;i<end;i++)
        {
            var command=lines[i].Split(';')[0].Trim();if(command.Length==0)continue;
            var op=command.Split(' ',StringSplitOptions.RemoveEmptyEntries)[0];
            if(command.Contains('{')||command.Contains('['))throw new InvalidDataException("Neskompilované zástupné hodnoty G-code.");
            var words=Regex.Matches(command,@"(?:^|\s)([XYZEF])(-?\d+(?:\.\d+)?)").ToDictionary(m=>m.Groups[1].Value,m=>Value(m.Groups[2].Value));
            if(first>=0&&new[]{"M104","M109","M140","M190"}.Contains(op))
            {
                var temp=Regex.Match(command,@"(?:^|\s)S(\d+(?:\.\d+)?)");
                if(!temp.Success)throw new InvalidDataException("Neznámy teplotný príkaz modelu.");
                var value=Value(temp.Groups[1].Value);bool nozzle=op=="M104"||op=="M109";
                if(value<(nozzle?150:0)||value>(nozzle?350:150))throw new InvalidDataException("Neplatná tlačová teplota.");
                (nozzle?normalNozzle:normalBed).Add(value);
            }
            if(op=="G90"){abs=true;continue;}if(op=="G91"){abs=false;continue;}
            if(op=="M83"){relative=true;continue;}if(op=="M82"){relative=false;continue;}
            if(op=="G92") {if(words.TryGetValue("E",out var reset))e=reset;if(words.Keys.Any(k=>k!="E"))throw new InvalidDataException("Posun súradníc modelu nie je podporovaný.");continue;}
            if(i>=layer&&(op.StartsWith("T")||op.StartsWith("M622")||op.StartsWith("M623")||op.StartsWith("M620")||op.StartsWith("M621")||new[]{"M620","M621","M622","M623","G2","G3","G28","G29","G150","G150.1","G150.2","G150.3"}.Contains(op)))
                throw new InvalidDataException("Referenčné dráhy obsahujú výmenu materiálu, oblúky alebo podmienené presuny: "+op);
            if(op!="G0"&&op!="G1")
            {
                if(op.StartsWith("G")&&op!="G21") {if(i>=layer)throw new InvalidDataException("Nepodporovaný modelový pohyb: "+op);x=null;y=null;z=null;}
                continue;
            }
            if(!abs)throw new InvalidDataException("Relatívne XYZ v modelových dráhach nie sú podporované.");
            B3DPosition? before=x.HasValue&&y.HasValue&&z.HasValue?new B3DPosition(x.Value,y.Value,z.Value):null;
            if(words.TryGetValue("X",out var nx))x=nx;if(words.TryGetValue("Y",out var ny))y=ny;if(words.TryGetValue("Z",out var nz))z=nz;
            double delta=0;if(words.TryGetValue("E",out var ne)){delta=relative?ne:ne-e;e=ne;}
            if(i>=layer&&delta>0&&words.Keys.Any(k=>k=="X"||k=="Y"||k=="Z"))
            {
                if(before is null||x is null||y is null||z is null)throw new InvalidDataException("Neznáma poloha pred modelovou extrúziou.");
                if(first<0){first=i;begin=before.Value;}
                points.Add(before.Value);points.Add(new(x.Value,y.Value,z.Value));
            }
        }
        if(normalNozzle.Count>1||normalBed.Count>1)throw new InvalidDataException("Teplotné veže a opakované zmeny teploty podľa vrstiev nie sú podporované.");
        if(first<0)throw new InvalidDataException("Chýba extrúzia modelu.");
        var min=new B3DPosition(points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z));
        var max=new B3DPosition(points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z));
        if(min.Y<20)throw new InvalidDataException("Model umiestni aspoň 20 mm od predného okraja mimo čistiacich čiar.");
        // Preserve cleanup immediately before the machine-end marker as well.
        string suffix="M400\nM106 S0\nM106 P2 S0\nM981 S0 P20000\nG90\n"+(relative?"M83\n":"M82\n")+string.Join("\n",lines.Skip(end));
        var firstZ=Regex.Match(suffix,@"(?m)^\s*G[01]\s+Z(-?\d+(?:\.\d+)?)");
        if(!firstZ.Success||Value(firstZ.Groups[1].Value)<max.Z+0.19)
            throw new InvalidDataException("Koncová sekvencia nemá overiteľný prvý zvislý zdvih nad modelom.");
        return new(printer,string.Join("\n",originalLines.Take(first))+"\n",suffix,begin,min,max,relative,null,null,"",layerHook,normalNozzle.Count==0?null:normalNozzle.Single(),normalBed.Count==0?null:normalBed.Single());
    }
    public static string ReadPlaybackFile(string path)
    {
        if(new FileInfo(path).Length>256L*1024*1024)throw new InvalidDataException("Príliš veľký súbor na prehrávanie.");
        if(!path.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))return File.ReadAllText(path);
        using var zip=ZipFile.OpenRead(path);
        var entries=zip.Entries.Where(e=>Regex.IsMatch(e.FullName,@"^Metadata/plate_\d+\.gcode$")).ToArray();
        if(entries.Length!=1||zip.Entries.Count>2048||entries[0].Length>128L*1024*1024)throw new InvalidDataException("Prehrávač vyžaduje jednu naslicovanú podložku do 128 MiB.");
        using var stream=entries[0].Open();using var mem=new MemoryStream();stream.CopyTo(mem);var bytes=mem.ToArray();
        var digest=zip.GetEntry(entries[0].FullName+".md5")??throw new InvalidDataException("Chýba MD5 G-code.");
        using var reader=new StreamReader(digest.Open());
        if(!reader.ReadToEnd().Trim().Equals(Convert.ToHexString(MD5.HashData(bytes)),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("G-code v archíve má nesprávny MD5.");
        return new UTF8Encoding(false,true).GetString(bytes);
    }
    public static IReadOnlyList<B3DPrintMove> ReadBody(string code)
    {
        int start=code.IndexOf(";B3D_BODY_START\n",StringComparison.Ordinal),end=code.IndexOf(";B3D_BODY_END",StringComparison.Ordinal);
        if(start<0||end<start)throw new InvalidDataException("Chýbajú hranice B3D dráh.");
        var body=code[start..end];var m=Regex.Match(body,@"(?m)^;B3D_INITIAL=([0-9.]+),([0-9.]+),([0-9.]+)$");
        if(!m.Success)throw new InvalidDataException("Chýba počiatočná poloha B3D.");
        var position=new B3DPosition(double.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture),double.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture),double.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture));
        int shift=code[..start].Count(c=>c=='\n');
        return B3DGcodeCodec.Decode(body,position).Select(move=>move with {GcodeLine=move.GcodeLine+shift}).ToArray();
    }
    public B3DPrintProfile Configure(B3DPrintProfile p)=>p with {Name="Bambu Lab "+Printer+" / Studio envelope",BedX=Printer=="P1S"?256:340,
        BedY=Printer=="P1S"?256:320,MaxZ=Printer=="P1S"?256:340,BambuBody=true,InitialPosition=Start,BambuLayerHook=LayerHook,BambuNormalNozzle=NormalNozzle,BambuNormalBed=NormalBed};
    public B3DPrintJob Wrap(B3DPrintJob body,bool sameModelConfirmed)
    {
        var issues=body.Issues.ToList();
        if(!sameModelConfirmed)issues.Add(new("BAMBU_REFERENCE_CONFIRM","Potvrď rovnaký STL model, polohu, trysku, podložku, materiál a AMS slot v referenčnom súbore."));
        if(!body.Profile.BambuBody||body.Profile.InitialPosition!=Start)throw new InvalidOperationException("Bambu export vyžaduje znovu vypočítané dráhy s referenčnou polohou.");
        var printed=body.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).SelectMany(m=>new[]{m.From,m.To}).ToArray();
        if(printed.Length==0)throw new InvalidDataException("Prázdny model.");
        var lo=new B3DPosition(printed.Min(p=>p.X),printed.Min(p=>p.Y),printed.Min(p=>p.Z));
        var hi=new B3DPosition(printed.Max(p=>p.X),printed.Max(p=>p.Y),printed.Max(p=>p.Z));
        if(Math.Abs(lo.X-Minimum.X)>0.75||Math.Abs(lo.Y-Minimum.Y)>0.75||Math.Abs(hi.X-Maximum.X)>0.75||Math.Abs(hi.Y-Maximum.Y)>0.75||hi.Z>Maximum.Z+0.001||lo.Y<20)
            issues.Add(new("BAMBU_MODEL_BOUNDS","Poloha alebo rozmery dráh nesúhlasia s referenciou Bambu Studio (tolerancia XY 0,75 mm; Z nesmie presiahnuť referenciu)."));
        if(Printer=="P1S"&&body.Moves.Any(m=>Math.Min(m.From.X,m.To.X)<18.5&&Math.Min(m.From.Y,m.To.Y)<28.5))
            issues.Add(new("BAMBU_EXCLUSION","Pohyb zasahuje prednú ľavú zakázanú oblasť P1S vrátane 0,5 mm rezervy."));
        var shift=Prefix.Count(c=>c=='\n');
        // Close a carrier object block, if enabled, before the original shutdown.
        var code=Prefix+body.Gcode+(Regex.IsMatch(Prefix,@"(?m)^M624(?:\s|$)")?"M625\n":"")+Suffix;
        var parsed=B3DGcodeCodec.Decode(body.Gcode,Start);
        if(parsed.Count!=body.Moves.Count||parsed.Zip(body.Moves).Any(p=>p.First.To!=p.Second.To||p.First.FilamentDelta!=p.Second.FilamentDelta))
            throw new InvalidDataException("Bambu G-code a náhľad sa nezhodujú.");
        issues.Add(new("BAMBU_OPAQUE_ENVELOPE","Náhľad simuluje B3D dráhy. Pôvodný štart/AMS/kalibrácia a ukončenie Bambu Studio sa zachovávajú, ale nesimulujú. Časy a obrázky podložky v 3MF ostávajú referenčné.",Blocking:false));
        return body with {Issues=issues,Gcode=code,BambuEnvelopeHash=EnvelopeHash,Moves=body.Moves.Select(m=>m with {GcodeLine=m.GcodeLine+shift}).ToArray()};
    }
    string EnvelopeHash=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Prefix+Suffix)));
    public void ExportPackage(B3DPrintJob job,string path,bool overwrite)
    {
        if(!job.ExportAllowed)throw new InvalidOperationException("Export blokujú kontroly dráh.");
        if(job.BambuEnvelopeHash!=EnvelopeHash||!job.Gcode.StartsWith(Prefix,StringComparison.Ordinal)||!job.Gcode.EndsWith(Suffix,StringComparison.Ordinal))throw new InvalidOperationException("Dráhy nepatria k tomuto referenčnému archívu. Znova ich vypočítaj.");
        if(ArchivePath is null||EntryName is null)throw new InvalidOperationException("Pre .gcode.3mf načítaj pôvodnú naslicovanú podložku .gcode.3mf.");
        if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ArchivePath)))!=Sha256)throw new InvalidDataException("Referenčný archív sa zmenil. Načítaj ho znovu.");
        if(Path.GetFullPath(path)==ArchivePath)throw new IOException("Referenčný archív nemožno prepísať.");
        var temporary=Path.GetFullPath(path)+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var bytes=new UTF8Encoding(false).GetBytes(job.Gcode);
            using(var source=ZipFile.OpenRead(ArchivePath))
            using(var output=ZipFile.Open(temporary,ZipArchiveMode.Create))
                foreach(var entry in source.Entries)
                {
                    var item=output.CreateEntry(entry.FullName,entry.CompressedLength==entry.Length?CompressionLevel.NoCompression:CompressionLevel.Optimal);
                    item.LastWriteTime=entry.LastWriteTime;item.ExternalAttributes=entry.ExternalAttributes;
                    using var target=item.Open();
                    if(entry.FullName==EntryName)target.Write(bytes);
                    else if(entry.FullName==EntryName+".md5")target.Write(Encoding.ASCII.GetBytes(Convert.ToHexString(MD5.HashData(bytes))));
                    else {using var input=entry.Open();input.CopyTo(target);}
                }
            File.Move(temporary,path,overwrite);
        }
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }
}
