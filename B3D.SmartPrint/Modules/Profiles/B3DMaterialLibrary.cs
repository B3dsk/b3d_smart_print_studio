using System;
using System.Collections.Generic;
using System.Linq;

namespace B3D.SmartPrint.Modules.Profiles;

/// <summary>
/// Type taxonomy only. These are NOT vendor temperatures or printer-qualified presets.
/// All printable temperatures, flow rates and cooling must come from sourced filament presets.
/// </summary>
public sealed record MaterialFamily(string Code,string Group,bool MayBeAbrasive,bool OftenRequiresEnclosure);
public static class B3DMaterialLibrary
{
    public static readonly IReadOnlyList<MaterialFamily> Known = new MaterialFamily[] {
        new MaterialFamily("PLA","Standard",false,false),new("PLA+","Standard",false,false),
        new("PLA-CF","Composite",true,false),new("PLA-GF","Composite",true,false),
        new("PETG","Standard",false,false),new("PETG-CF","Composite",true,false),
        new("PETG-GF","Composite",true,false),new("PCTG","Standard",false,false),
        new("ABS","Engineering",false,true),new("ABS+","Engineering",false,true),
        new("ASA","Engineering",false,true),new("ASA-CF","Composite",true,true),
        new("PC","Engineering",false,true),new("PC-ABS","Engineering",false,true),
        new("PC-CF","Composite",true,true),new("PA6","Engineering",false,true),
        new("PA6-CF","Composite",true,true),new("PA6-GF","Composite",true,true),
        new("PA12","Engineering",false,true),new("PA12-CF","Composite",true,true),
        new("PA12-GF","Composite",true,true),new("PAHT-CF","Composite",true,true),
        new("PA66","Engineering",false,true),new("PPA","Engineering",false,true),
        new("PPA-CF","Composite",true,true),new("TPU","Flexible",false,false),
        new("TPE","Flexible",false,false),new("TPC","Flexible",false,false),
        new("PP","Engineering",false,true),new("PE","Engineering",false,true),
        new("POM","Engineering",false,true),new("POM-C","Engineering",false,true),
        new("HIPS","Support",false,true),new("PVA","Support",false,false),
        new("BVOH","Support",false,false),new("PEEK","HighTemperature",false,true),
        new("PEKK","HighTemperature",false,true),new("PEI","HighTemperature",false,true),
        new("PPS","HighTemperature",false,true),new("PPS-CF","Composite",true,true),
        new("PPSU","HighTemperature",false,true),new("PVDF","HighTemperature",false,true),
        new("CPE","Engineering",false,false),new("CPE+","Engineering",false,false),
        new("PMMA","Engineering",false,true),new("WOOD PLA","Composite",true,false),
        new("METAL PLA","Composite",true,false),new("SILK PLA","Standard",false,false),
        new("SUPPORT","Support",false,false)
    };
    public static MaterialFamily? Identify(string designation)
    {
        if (string.IsNullOrWhiteSpace(designation)) return null;
        var normalized=designation.Trim().ToUpperInvariant().Replace('_','-');
        return Known.OrderByDescending(m=>m.Code.Length).FirstOrDefault(m=> {
            var start=0;
            while ((start=normalized.IndexOf(m.Code,start,StringComparison.Ordinal))>=0) {
                int end=start+m.Code.Length;
                bool left=start==0 || !char.IsLetterOrDigit(normalized[start-1]);
                bool right=end==normalized.Length || !char.IsLetterOrDigit(normalized[end]);
                if(left && right)return true;
                start++;
            }
            return false;
        });
    }
}
