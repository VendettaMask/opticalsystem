using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Apertures;
foreach (var doublet in new[] { false, true })
{
    var optic = new Optic(doublet ? "Synthetic cemented doublet" : "Synthetic singlet");
    optic.Aperture.Kind = ApertureKind.EntrancePupilDiameter;
    optic.Fields.Add(new() { YAngleDegrees = 0, Weight = 1 });
    optic.Fields.Add(new() { YAngleDegrees = 8, Weight = 1 });
    foreach (var wavelength in new[] { 497d, 550d, 635d })
        optic.Wavelengths.Add(new() { Nanometers = wavelength, Weight = 1, IsPrimary = wavelength == 550 });
    if (doublet)
        optic.SurfaceGroup.ImportLegacySurfaces([
            new() { Thickness = double.PositiveInfinity, SemiDiameter = 4 },
            new() { Radius = 35, Thickness = 3, Material = "N-BK7", IsStop = true, SemiDiameter = 4 },
            new() { Radius = -42, Thickness = 1, Material = "N-F2", SemiDiameter = 4 },
            new() { Radius = -80, Thickness = 47, Material = "Air", SemiDiameter = 4 },
            new() { SemiDiameter = 10 }
        ]);
    else
        optic.SurfaceGroup.ImportLegacySurfaces([
            new() { Thickness = double.PositiveInfinity, SemiDiameter = 4 },
            new() { Radius = 46, Thickness = 3, Material = "N-BK7", IsStop = true, SemiDiameter = 4 },
            new() { Radius = -44, Thickness = 42, Material = "Air", SemiDiameter = 4 },
            new() { SemiDiameter = 10 }
        ]);
    optic.RayAimingEnabled = false;
    foreach(var index in new[] { 0, 1, 2 })
    {
        optic.Aperture.Value = 1.2 + .3 * index;
        var wave = optic.Wavelengths[index];
        var f = (.05 * (index - 1), -.10 - .05 * index);
        const int n = 256, knots = 401;
        const double radius = 5;
        DiffractionEngine.StreamedFourierEnergy Run(long memory) => DiffractionEngine.ComputeStreamedFocalFftEnergy(
            optic, f, wave, n, radius, knots, true, AnalysisResourceLimits.MaximumAnalysisRayWork, memory);
        using var measurement = SequentialTraceMeasurement.Begin();
        var retained = Run(AnalysisResourceLimits.MaximumAggregateGridCells);
        var retainedRays = measurement.RayCount;
        var independent = Run(retained.Diagnostics.FourierWorkingCells - n*n);
        if (retained.Center != independent.Center || retained.Phase != independent.Phase || retained.Actual is null || retained.Ideal is null)
            throw new InvalidOperationException("phase or centroid mismatch");
        double delta = 0;
        for (var i=0;i<knots;i++)
        {
            var r = radius * i / (knots - 1);
            delta = Math.Max(delta, Math.Abs(retained.Actual.Fraction(r) - independent.Actual!.Fraction(r)));
            delta = Math.Max(delta, Math.Abs(retained.Ideal.Fraction(r) - independent.Ideal!.Fraction(r)));
        }
        if (delta != 0) throw new InvalidOperationException("curve mismatch");
        Console.WriteLine(JsonSerializer.Serialize(new { optic.Name, wavelength=wave.Nanometers, apertureKind=optic.Aperture.Kind.ToString(), aperture=optic.Aperture.Value, hx=f.Item1, hy=f.Item2, retainedRays, independentRays=measurement.RayCount-retainedRays, centerX=retained.Center.X, centerY=retained.Center.Y, points=2*knots, delta }));
    }
}
