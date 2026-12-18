namespace B3D.SmartPrint.Modules.Toolpaths;

/// <summary>Explicit safety gate: slicing geometry does not constitute verified machine instructions.</summary>
public static class B3DToolpathStatus
{
    public static bool ManufacturingExportAvailable => false;
    public static string Explanation => "Výrobný export je zablokovaný. Experimentálne dráhy a G-code neboli overené na fyzickej tlačiarni.";
}
