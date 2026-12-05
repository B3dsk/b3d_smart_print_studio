namespace B3D.SmartPrint.Modules.Toolpaths;

/// <summary>Explicit safety gate: slicing geometry does not constitute verified machine instructions.</summary>
public static class B3DToolpathStatus
{
    public static bool ManufacturingExportAvailable => false;
    public static string Explanation => "B3D Engine ešte neobsahuje validované perimetre, výplne, podpery, plánovanie extrúzie ani firmware postprocessor. Výrobný export je zablokovaný.";
}
