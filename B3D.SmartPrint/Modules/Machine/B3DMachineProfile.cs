using System;
using System.Collections.Generic;
using System.Numerics;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint.Modules.Machine;

public sealed record MachineLimits(string Name, double Xmm, double Ymm, double Zmm, double MaxBedC,
    double MaxNozzleC, bool VerifiedByManufacturer = false)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || !Valid(Xmm) || !Valid(Ymm) || !Valid(Zmm) ||
            !double.IsFinite(MaxBedC) || MaxBedC < 0 || MaxBedC > 250 ||
            !double.IsFinite(MaxNozzleC) || MaxNozzleC < 0 || MaxNozzleC > 600)
            throw new ArgumentException("Neplatný strojový profil.");
    }
    static bool Valid(double v) => double.IsFinite(v) && v > 0 && v <= 10000;
}

public static class B3DMachineValidator
{
    public static IReadOnlyList<string> ValidateModel(StlModel model, MachineLimits limits)
    {
        limits.Validate(); var warnings = new List<string>();
        var (min,max) = model.Bounds(); var dimensions = max-min;
        if (min.X < -0.001 || min.Y < -0.001 || min.Z < -0.001)
            warnings.Add("Model zasahuje do záporných súradníc pracovného priestoru.");
        if (max.X > limits.Xmm || max.Y > limits.Ymm || max.Z > limits.Zmm)
            warnings.Add("Model presahuje pracovný priestor stroja.");
        if (!limits.VerifiedByManufacturer)
            warnings.Add("Parametre profilu nie sú overené výrobcom; export pre výrobu nie je schválený.");
        return warnings;
    }
}
