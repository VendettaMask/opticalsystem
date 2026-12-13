using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class ExitPupilCancellationTests
{
    [Theory]
    [InlineData("paraxial", 1e-8)]
    [InlineData("paraxial", -1e-8)]
    [InlineData("refraction", 1e-8)]
    [InlineData("refraction", -1e-8)]
    [InlineData("reflection", 1e-8)]
    [InlineData("reflection", -1e-8)]
    public void MagnificationIsSignedAndIndependentOfImageTranslation(string system, double scale)
    {
        foreach (double distance in new[] { 5d, 500, 50000 })
        {
            var original = Prescription(system, scale, distance);
            foreach (var optic in new[] { original, Optic.FromSnapshot(original.ToSnapshot()) })
            {
                // Image of a 10 mm stop, 10 mm before the powered surface.
                // Reflection flips the propagation convention and the det sign.
                var power = system switch
                {
                    "paraxial" => 1 / scale,
                    "refraction" => (optic.SurfaceGroup.Items[2].MaterialAfter.RefractiveIndex(550) - 1) / scale,
                    _ => -2 / scale
                };
                var expected = 10 / (1 - 10 * power);
                var diameter = optic.Paraxial.EstimateExitPupilDiameter();
                Assert.InRange(Math.Abs(diameter / expected - 1), 0, 1e-14);
            }
        }
    }

    [Theory]
    [InlineData(50)]
    [InlineData(-50)]
    [InlineData(10)]
    public void OrdinaryAndInfinitePupilsRetainDirectProjection(double focalLength)
    {
        var paraxial = Prescription("paraxial", focalLength, 5).Paraxial;
        var ray = paraxial.MarginalRay(.55);
        var z = paraxial.EstimateExitPupilLocation();
        if (focalLength == 10) Assert.Equal(0d, z);
        var diameter = 2 * (ray.Heights[^1][0] + z * ray.Slopes[^1][0]);
        Assert.Equal(diameter, paraxial.EstimateExitPupilDiameter());
    }

    private static Optic Prescription(string system, double scale, double distance)
    {
        var power = system == "paraxial"
            ? FormattableString.Invariant($"TYPE PARAXIAL\n  PARM 1 {scale:R}\n  PARM 2 1")
            : FormattableString.Invariant($"TYPE STANDARD\n  CURV {1 / scale:R}\n  GLAS {(system == "reflection" ? "MIRROR" : "N-BK7")}");
        var thickness = system == "reflection" ? -distance : distance;
        return OpticalFormatCatalog.Import(FormattableString.Invariant($"""
            MODE SEQ
            UNIT MM
            ENPD 10
            GCAT SCHOTT
            FTYP 0 0 1 1 0 0 0
            XFLN 0
            YFLN 0
            WAVM 1 .55 1
            PWAV 1
            SURF 0
              TYPE STANDARD
              DISZ INFINITY
            SURF 1
              STOP
              TYPE STANDARD
              DISZ 10
              DIAM 5 1
            SURF 2
              {power}
              DISZ {thickness}
              DIAM 12
            SURF 3
              TYPE STANDARD
              DIAM 10
            """), ".zmx");
    }
}
