namespace OpticalSystemDesign.Core.Analysis;

public enum ScalarBeamComponent { X, Y }

public sealed record GaussianFieldMode(double RadiusXMillimeters = .1, double RadiusYMillimeters = .1,
    double CenterXMillimeters = 0, double CenterYMillimeters = 0,
    double CurvatureXMillimeters = 0, double CurvatureYMillimeters = 0)
{
    public void Validate()
    {
        if (new[] { RadiusXMillimeters, RadiusYMillimeters, CenterXMillimeters, CenterYMillimeters,
                CurvatureXMillimeters, CurvatureYMillimeters }.Any(value => !double.IsFinite(value))
            || RadiusXMillimeters <= 0 || RadiusYMillimeters <= 0)
            throw new ArgumentException("A Gaussian field mode requires positive radii and finite coordinates/curvatures.");
    }
}

/// <summary>A coherent, single-component Gaussian defined on the incident start plane. Curvature 0 means planar phase.</summary>
public sealed record PhysicalOpticsSettings(int StartSurfaceNumber = 1, int EndSurfaceNumber = 0,
    int WavelengthNumber = 1, int FieldNumber = 1, int Sampling = 128, double HalfWidthMillimeters = .5,
    double SourcePowerWatts = 1, GaussianFieldMode? Source = null, GaussianFieldMode? Receiver = null,
    ScalarBeamComponent Component = ScalarBeamComponent.X)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public GaussianFieldMode SourceMode => Source ?? new();
    public void Validate()
    {
        SourceMode.Validate(); Receiver?.Validate();
        if (StartSurfaceNumber < 1 || EndSurfaceNumber < 0 || WavelengthNumber < 1 || FieldNumber < 1
            || Sampling is < 32 or > 1024 || (Sampling & (Sampling - 1)) != 0
            || !double.IsFinite(HalfWidthMillimeters) || HalfWidthMillimeters <= 0
            || !double.IsFinite(SourcePowerWatts) || SourcePowerWatts <= 0 || !Enum.IsDefined(Component))
            throw new ArgumentException("Invalid physical-optics plane, wavelength, sampling, width, power or component.");
        var pitch = 2 * HalfWidthMillimeters / Sampling;
        if (!double.IsFinite(pitch) || pitch <= 0) throw new ArgumentException("The physical grid pitch must be finite and positive.");
        foreach (var mode in Receiver is null ? new[] { SourceMode } : new[] { SourceMode, Receiver })
        {
            if (Math.Min(mode.RadiusXMillimeters, mode.RadiusYMillimeters) < 4 * pitch)
                throw new ArgumentException("Each Gaussian radius needs at least four grid cells; increase sampling or reduce grid width.");
            if (Math.Abs(mode.CenterXMillimeters) + 4 * mode.RadiusXMillimeters > HalfWidthMillimeters
                || Math.Abs(mode.CenterYMillimeters) + 4 * mode.RadiusYMillimeters > HalfWidthMillimeters)
                throw new ArgumentException("The finite grid must contain the Gaussian mode tails; increase grid width.");
        }
    }
}
