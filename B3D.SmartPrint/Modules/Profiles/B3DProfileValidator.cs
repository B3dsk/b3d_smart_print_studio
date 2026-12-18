using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace B3D.SmartPrint.Modules.Profiles;

public enum ProfileSeverity { Info, Warning, Error }
public sealed record ProfileFinding(ProfileSeverity Severity,string Code,string Message);
public sealed record B3DProfileCheck(IReadOnlyList<ProfileFinding> Findings,double? RecommendedFlowLimitedSpeedMmPerS)
{ public bool HasErrors => Findings.Any(x=>x.Severity==ProfileSeverity.Error); }
public static class B3DProfileValidator
{
    public static B3DProfileCheck Evaluate(B3DProfileResolution machine,B3DProfileResolution filament,B3DProfileResolution process)
    {
        if(machine.Profile.Kind!=ProfileKind.Machine || filament.Profile.Kind!=ProfileKind.Filament || process.Profile.Kind!=ProfileKind.Process)
            throw new ArgumentException("Nesprávne typy profilov.");
        var result=new List<ProfileFinding>();void Add(ProfileSeverity severity,string code,string message)=>result.Add(new(severity,code,message));
        foreach(var res in new[]{machine,filament,process}) foreach(var i in res.Issues)Add(ProfileSeverity.Error,"INHERITANCE",$"{res.Profile.Name}: {i.Message}");
        foreach(var preset in new[]{filament,process})
        {
            var compatibility=B3DProfileCatalog.IsCompatible(preset,machine.Profile.Name);
            if(compatibility==false) Add(ProfileSeverity.Error,"PRINTER_INCOMPATIBLE",$"{preset.Profile.Name} nie je určený pre {machine.Profile.Name}.");
            if(compatibility is null) Add(ProfileSeverity.Warning,"PRINTER_COMPATIBILITY_UNKNOWN",$"Nie je overená kompatibilita {preset.Profile.Name} s {machine.Profile.Name}.");
        }
        var nozzle=FirstNumber(machine,"nozzle_diameter");var layer=FirstNumber(process,"layer_height");
        var maxHeight=FirstNumber(machine,"max_layer_height");var minHeight=FirstNumber(machine,"min_layer_height");
        if(nozzle is null || nozzle<=0)Add(ProfileSeverity.Error,"NOZZLE_UNKNOWN","Priemer trysky nie je známy.");
        if(layer is null || layer<=0) Add(ProfileSeverity.Error,"LAYER_UNKNOWN","Nie je nastavená kladná výška vrstvy.");
        if(layer>nozzle)Add(ProfileSeverity.Error,"LAYER_GT_NOZZLE","Výška vrstvy je väčšia ako priemer trysky.");
        if(layer>maxHeight)Add(ProfileSeverity.Error,"LAYER_GT_MACHINE_MAX","Výška vrstvy presahuje limit profilu stroja.");
        if(layer<minHeight)Add(ProfileSeverity.Error,"LAYER_LT_MACHINE_MIN","Výška vrstvy je pod minimom profilu stroja.");
        void CheckTemperatures(string limitKey,string code,string device,params string[] fields)
        {
            var limit=FirstNumber(machine,limitKey);
            if(limit is null || limit<=0)
                Add(ProfileSeverity.Warning,code+"_UNKNOWN","V profile stroja chýba teplotný limit pre "+device+".");
            foreach(var key in fields)
            {
                if(!filament.Fields.TryGetValue(key,out var field))continue;
                var values=field.ValueKind==System.Text.Json.JsonValueKind.Array
                    ? B3DProfile.Strings(field) : new[]{B3DProfile.Scalar(field)};
                foreach(var value in values)
                {
                    if(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var number) || !double.IsFinite(number) || number<0)
                        Add(ProfileSeverity.Error,code+"_INVALID","Neplatná teplota v položke "+key+".");
                    else if(limit>0 && number>limit)
                        Add(ProfileSeverity.Error,code,$"{key} ({number} °C) presahuje limit stroja pre {device} ({limit} °C).");
                }
            }
        }
        CheckTemperatures("max_nozzle_temperature","NOZZLE_TEMPERATURE_LIMIT","trysku","nozzle_temperature","nozzle_temperature_initial_layer");
        CheckTemperatures("max_bed_temperature","BED_TEMPERATURE_LIMIT","podložku","hot_plate_temp","bed_temperature",
            "hot_plate_temp_initial_layer","bed_temperature_initial_layer","first_layer_bed_temperature");
        var filamentType=filament.Get("filament_type");var family=B3DMaterialLibrary.Identify(filamentType.Length>0?filamentType:filament.Profile.Name);
        if(family?.MayBeAbrasive==true)
        {
            var nozzleType=machine.Get("nozzle_type");
            if (nozzleType.Contains("brass",StringComparison.OrdinalIgnoreCase) || nozzleType.Contains("stainless",StringComparison.OrdinalIgnoreCase))
                Add(ProfileSeverity.Warning,"ABRASIVE_NOZZLE","Abrazívny materiál môže vyžadovať odolnejšiu trysku.");
            else if(string.IsNullOrWhiteSpace(nozzleType))Add(ProfileSeverity.Warning,"NOZZLE_MATERIAL_UNKNOWN","Abrazívny materiál: neznáma odolnosť trysky.");
        }
        double? speedCap=null;var volumetric=FirstNumber(filament,"filament_max_volumetric_speed", "max_volumetric_speed");
        var lineWidth=FirstNumber(process,"line_width", "outer_wall_line_width", "default_line_width");if(lineWidth is null || lineWidth<=0) lineWidth=nozzle;
        if (volumetric>0 && layer>0 && lineWidth>0)
        { speedCap=volumetric/(layer*lineWidth);Add(ProfileSeverity.Info,"FLOW_SPEED_ESTIMATE",$"Odhad limitu rýchlosti pri danom prietoku: {speedCap:0.#} mm/s (pred korekciami). "); }
        else Add(ProfileSeverity.Warning,"FLOW_UNVERIFIED","Maximálny objemový prietok alebo šírka čiary nie je overená.");
        Add(ProfileSeverity.Warning,"NOT_CERTIFIED","Kontrola dátových profilov nenahrádza výrobcom overený profil ani skúšobnú tlač.");
        return new(result,speedCap);
    }
    public static double? FirstNumber(B3DProfileResolution item,params string[] keys)
    {
        foreach(var key in keys){var value=item.Get(key);if(double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var numeric) && double.IsFinite(numeric)) return numeric;}
        return null;
    }
}
