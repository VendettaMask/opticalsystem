using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record FilmIndexPoint(double Nanometers, double Index);
public sealed record NonSequentialFilmLayer(string Material, double OpticalWaves, IReadOnlyList<FilmIndexPoint> Samples)
{
    internal double Index(double wavelength)
    {
        if (wavelength <= Samples[0].Nanometers) return Samples[0].Index;
        for (var i = 1; i < Samples.Count; ++i)
        {
            var a = Samples[i - 1];
            var b = Samples[i];
            if (wavelength <= b.Nanometers)
                return a.Index + (b.Index - a.Index) * ((wavelength - a.Nanometers) / (b.Nanometers - a.Nanometers));
        }
        return Samples[^1].Index;
    }
}

/// <summary>Lossless isotropic optical-thickness layers in ambient-to-substrate order.</summary>
public sealed record NonSequentialLayeredCoating(int FaceNumber, string Name, double ReferenceNanometers,
    IReadOnlyList<NonSequentialFilmLayer> Layers)
{
    internal void Validate(StandardLensParameters lens)
    {
        if (FaceNumber is not (1 or 2) || string.IsNullOrWhiteSpace(Name) || Name.Length > 128
            || !double.IsFinite(ReferenceNanometers) || ReferenceNanometers <= 0 || Layers is null || Layers.Count is 0 or > 128
            || lens.IdealCoatings?.Transmission(FaceNumber) is not null || lens.Gradient is not null
            || lens.Behavior != NonSequentialSurfaceBehavior.Refractive || lens.Grating is not null && FaceNumber == 1
            || lens.Waveplate is not null || lens.Toroid is not null || lens.Fresnel is not null)
            throw new InvalidDataException("逐面薄膜要求明确的面号、参考波长和未叠加其他膜层的折射界面。");
        foreach (var layer in Layers)
        {
            if (layer is null || string.IsNullOrWhiteSpace(layer.Material) || layer.Material.Length > 128
                || !double.IsFinite(layer.OpticalWaves) || layer.OpticalWaves <= 0 || layer.Samples is null || layer.Samples.Count is 0 or > 2048)
                throw new InvalidDataException("无效的薄膜材料或光学厚度。");
            double last = 0;
            foreach (var p in layer.Samples)
            {
                if (p is null || !double.IsFinite(p.Nanometers) || p.Nanometers <= last || !double.IsFinite(p.Index) || p.Index <= 0)
                    throw new InvalidDataException("薄膜折射率表需要递增的波长和正折射率。");
                last = p.Nanometers;
            }
        }
    }

    internal CoherentMultilayerCoating Build(double wavelength) => new(Layers.Select(layer =>
        new CoherentFilm(new ConstantIndexMaterial(layer.Material, layer.Index(wavelength)),
            ReferenceNanometers * layer.OpticalWaves / layer.Index(ReferenceNanometers))));
}

public sealed partial class NonSequentialDocumentTracer
{
    /// <summary>View the same stack as an entering ray, including linked glass and the surrounding solid.</summary>
    public static (SurfaceCoatingResponse Response, string Incident, string Substrate, IReadOnlyList<CoherentFilm> Layers)
        CaptureLayeredCoating(NonSequentialDocument document, NonSequentialObjectDefinition item, MaterialRegistry registry)
    {
        if (item.Parameters is not StandardLensParameters { LayeredCoating: { } film } lens)
            throw new ArgumentException("请选择含多层膜的标准透镜。");
        var materials = document.ResolveMaterials(registry);
        var incident = materials.Resolve(OutsideMaterial(document, item)).Clone();
        var substrate = materials.Resolve(document.ResolveLensMaterial(lens)).Clone();
        // Match realFilmPorts in the NSC tracer. Bulk attenuation belongs to propagation.
        ThinFilmPower Power(double nm, double angle, ThinFilmPolarization polarization) =>
            new CoherentThinFilmSolver(new ConstantIndexMaterial(incident.Name, incident.RefractiveIndex(nm)),
                new ConstantIndexMaterial(substrate.Name, substrate.RefractiveIndex(nm)), film.Build(nm).Layers)
                .Evaluate(nm, angle, polarization);
        return (new(film.Name, Power), incident.Name, substrate.Name, film.Build(film.ReferenceNanometers).Layers);
    }
}
