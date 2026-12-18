using B3D.SmartPrint.Core;

internal static class GCodePreviewRegression
{
    internal static void Run(Action<bool, string> check)
    {
        var gcode = """
            ;LAYER:0
            G90
            M83
            G1Z.2F600
            G1X10Y0E.2
            G1 E-1
            G1 Z.6
            G1 Z.2
            G1 E1
            G1X20E.1
            ; CHANGE_LAYER
            G1 Z.4
            G1 X0 Y5 E.22
            """;
        var parsed = GCodeEngine.Simulate(gcode);
        check(parsed.LayerStarts.SequenceEqual(new[] { 0, 5 }) &&
              parsed.Moves.Count(m => m.Extrude) == 3 && parsed.Moves[^1].Line == 13,
              "G-code viewer: compact coordinates, relative extrusion, layer markers and Z hop");
        var inferred = GCodeEngine.Simulate(gcode.Replace(";LAYER:0", "").Replace("; CHANGE_LAYER", ""));
        check(inferred.InferredLayers && inferred.LayerStarts.SequenceEqual(new[] { 0, 6 }),
            "G-code viewer: infer layers from extrusion height, not travel");
        var arc = GCodeEngine.Simulate("G1 X1 E1\nG2 X9 Y4 E3 I4 J0\nG1 X10 E3\nG92 X0 E0\nG1 X1 E1");
        check(arc.Moves.Count == 3 && arc.Moves[1].StartX == 9 && arc.Moves[1].StartY == 4 &&
              !arc.Moves[1].Extrude && arc.Moves[2].StartX == 0 && arc.Warnings.Count == 1,
              "G-code viewer: no false connecting extrusion across skipped arcs or coordinate resets");
        var relative = GCodeEngine.Simulate("G20\nG91\nG1 X1 F60\nG1 X-0.5\nG21\nG1 Y1 F60");
        check(Math.Abs(relative.Seconds - 2.5) < 1e-8 && relative.Moves[^1].X == 12.7,
            "G-code viewer: inch conversion, relative travel and duration");
        foreach (var invalid in new[] { "G1 XNaN", "G0 X4 Y7 Y8", "G1 X2\0Y1", "G1 X1 F0" })
        {
            try { GCodeEngine.Simulate(invalid); throw new Exception("Invalid motion accepted."); }
            catch (InvalidDataException) { }
        }
        check(true, "G-code viewer: invalid motion values, duplicate axes and binary input rejected");
    }
}
