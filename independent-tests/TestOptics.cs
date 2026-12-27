using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;

namespace IndependentAcceptance;

internal static class TestOptics
{
    public const double DLineNanometers = 587.6;
    public const double FrontRadius = 100d;
    public const double RearRadius = -100d;
    public const double CenterThickness = 6d;
    public const double SemiDiameter = 20d;
    public const double ImageDistance = 50d;

    /// <summary>A fresh, symmetric biconvex singlet built only from public Core inputs.</summary>
    public static Optic CreateSinglet(string name = "Independent validation singlet")
    {
        var optic = new Optic(name);
        optic.Aperture.Kind = ApertureKind.EntrancePupilDiameter;
        optic.Aperture.Value = 8d;
        optic.Fields.Add(new FieldPoint { Label = "On axis", YAngleDegrees = 0, Weight = 1 });
        optic.Wavelengths.Add(new Wavelength
        {
            Label = "d", Nanometers = DLineNanometers, Weight = 1, IsPrimary = true
        });
        optic.SurfaceGroup.ImportLegacySurfaces(new[]
        {
            new OpticalSurface
            {
                Label = "Object", Radius = 0, Thickness = double.PositiveInfinity,
                Material = "Air", SemiDiameter = SemiDiameter
            },
            new OpticalSurface
            {
                Label = "Front", Radius = FrontRadius, Thickness = CenterThickness,
                Material = "N-BK7", SemiDiameter = SemiDiameter
            },
            new OpticalSurface
            {
                Label = "Rear", Radius = RearRadius, Thickness = ImageDistance,
                Material = "Air", SemiDiameter = SemiDiameter
            },
            new OpticalSurface
            {
                Label = "Image", Radius = 0, Thickness = 0,
                Material = "Air", SemiDiameter = SemiDiameter
            }
        });
        return optic;
    }
}
