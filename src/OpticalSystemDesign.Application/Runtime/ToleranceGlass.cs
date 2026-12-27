using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Runtime;

/// <summary>Transient TIND/TABB offset relative to the same unperturbed melt in every trial.</summary>
internal sealed class ToleranceGlass : IMaterial
{
    private readonly IMaterial _basis;
    private readonly GlassMapCoordinates _nominal;
    private readonly GlassMapCoordinates _current;
    private readonly ModelGlassMaterial? _before;
    private readonly ModelGlassMaterial? _after;

    private ToleranceGlass(IMaterial basis, GlassMapCoordinates nominal, GlassMapCoordinates current, bool dispersive)
    {
        _basis = basis;
        _nominal = nominal;
        _current = current;
        if (dispersive)
        {
            _before = new ModelGlassMaterial(Name, nominal.Nd, nominal.Vd, nominal.DPgF);
            _after = new ModelGlassMaterial(Name, current.Nd, current.Vd, current.DPgF);
        }
    }

    internal static GlassMapCoordinates Describe(IMaterial material) => material switch
    {
        ToleranceGlass offset => offset._current,
        ModelGlassMaterial model => new(model.Name, model.Nd, model.Vd, model.DPgF),
        AbbeMaterial abbe => new(abbe.Name, abbe.Nd, abbe.Vd, 0),
        CatalogGlassMaterial catalog when ReasonableGlassMetrics.Coordinates(catalog) is { } data => data,
        CatalogGlassMaterial { ZemaxData: { ReferenceIndexD: > 1, ReferenceAbbeNumber: > 0 } z } glass =>
            new(glass.Name, z.ReferenceIndexD, z.ReferenceAbbeNumber, z.RelativePartialDispersionDeviation ?? 0),
        _ => new(material.Name, material.RefractiveIndex(587.5618), 0, 0)
    };

    internal static IMaterial WithParameters(IMaterial material, double nd, double vd, bool inModelBand)
    {
        // Compose an index and an Abbe error on one glass without accumulating
        // model substitutions. Restoring both parameters gives back the original.
        var previous = material as ToleranceGlass;
        var basis = previous?._basis ?? material;
        var nominal = previous?._nominal ?? Describe(basis);
        var dispersive = nominal.Vd > 0 && (basis is ModelGlassMaterial or AbbeMaterial
            || basis is CatalogGlassMaterial && inModelBand);
        var current = nominal with { Nd = nd, Vd = dispersive ? vd : nominal.Vd };
        return current == nominal ? basis : new ToleranceGlass(basis, nominal, current, dispersive);
    }

    public string Name => _basis.Name;
    public IPropagationModel PropagationModel => _basis.PropagationModel;

    public double RefractiveIndex(double wavelengthNanometers)
    {
        var delta = _before is null
            ? _current.Nd - _nominal.Nd
            : _after!.RefractiveIndex(wavelengthNanometers) - _before.RefractiveIndex(wavelengthNanometers);
        return _basis.RefractiveIndex(wavelengthNanometers) + delta;
    }

    public double ExtinctionCoefficient(double wavelengthNanometers) => _basis.ExtinctionCoefficient(wavelengthNanometers);
    public IMaterial Clone() => new ToleranceGlass(_basis.Clone(), _nominal, _current, _before is not null);
}
