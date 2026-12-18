using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Stock name is persisted independently of the one-based native PROFILE.GRD row.</summary>
public sealed record NonSequentialGradium(string Stock, double OffsetMillimeters, double MaximumStep)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, GradiumProfile> Blanks = new(StringComparer.OrdinalIgnoreCase);
    private GradiumProfile Blank => Blanks.GetOrAdd(Stock, key => GradiumProfile.FromStock(key, 0, 0));

    internal void Validate(NonSequentialObjectDefinition item, StandardLensParameters lens)
    {
        if (string.IsNullOrWhiteSpace(Stock) || !GradiumProfile.HasStock(Stock)
            || !double.IsFinite(MaximumStep) || MaximumStep <= 0 || !double.IsFinite(OffsetMillimeters)
            || OffsetMillimeters < 0 || OffsetMillimeters + lens.CenterThicknessMillimeters > Blank.Thickness)
            throw new InvalidDataException("GRADIUM 坯料、轴向偏移或积分步长无效。");
        if (lens is not
            {
                FrontRadiusMillimeters: >= 0, BackRadiusMillimeters: 0, InnerRadiusMillimeters: 0,
                Fresnel: null, Toroid: null, MaterialSourceId: null, Behavior: NonSequentialSurfaceBehavior.Refractive,
                Grating: null, Gradient: null, IdealCoatings: null, LayeredCoating: null, Waveplate: null,
                Slide: null, BulkScatter: null, GaussianScattering: null, AbgScattering: null, LambertianSettings: null
            }
            || !string.Equals(lens.Material, "Air", StringComparison.OrdinalIgnoreCase)
            || (lens.FrontClearRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || (lens.BackClearRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || (lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || item.ContainingObjectId is not null || item.SurfaceBsdf is not null)
            throw new NotSupportedException("轴向梯度介质需要独立的等径平凸或平端透镜。");
    }

    internal (double Index, Vector3D Force) Sample(Vector3D point, double wavelength)
    {
        // The native axial model evaluates the dispersion at each local z,
        // without the sequential surface's wavelength-polynomial approximation.
        var stock = Blank;
        var z = (point.Z + OffsetMillimeters) / stock.Thickness;
        var terms = stock.Coefficients;
        var reference = terms[^1];
        var derivative = 0d;
        for (int i = terms.Count - 2; i >= 0; --i)
        {
            derivative = derivative * z + reference;
            reference = reference * z + terms[i];
        }
        var (index, slope) = stock.Dispersion.GradiumTransport(reference, wavelength);
        return (index, new(0, 0, index * slope * derivative / stock.Thickness));
    }
}
