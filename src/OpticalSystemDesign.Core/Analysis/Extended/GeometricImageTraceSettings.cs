namespace OpticalSystemDesign.Core.Analysis;

public enum GeometricImageSource { Uniform, Lambertian }
public enum GeometricImageReference { ChiefRay, SurfaceVertex, PrimaryChiefRay, Centroid }

/// <summary>Physical extended-source inputs; distances elsewhere remain in internal millimeters.</summary>
public sealed record GeometricImageTraceSettings(
    GeometricImageSource Source = GeometricImageSource.Uniform,
    double RotationDegrees = 0, bool OddParity = false,
    bool UsePolarization = false, double NumericalAperture = 0, double TotalWatts = 1,
    GeometricImageReference Reference = GeometricImageReference.ChiefRay,
    bool PixelInterpolation = false, bool RemoveVignettingFactors = false,
    bool DeleteVignetted = true, bool ScatterRays = false)
{
    public void Validate()
    {
        if (!Enum.IsDefined(Source) || !Enum.IsDefined(Reference) || !double.IsFinite(RotationDegrees)
            || !double.IsFinite(NumericalAperture) || NumericalAperture < 0
            || !double.IsFinite(TotalWatts) || TotalWatts <= 0)
            throw new ArgumentException("Invalid geometric-image source, reference, NA or total power.");
    }
}
