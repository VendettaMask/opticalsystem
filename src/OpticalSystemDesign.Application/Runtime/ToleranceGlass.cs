using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Runtime;

/// <summary>Transient TIND/TABB offset relative to the same unperturbed melt in every trial.</summary>
internal sealed class ToleranceGlass : IMaterial
{
    private const double MinimumNm = 300;
    private const double MaximumNm = 2500;
    internal static bool InModelBand(double nm) => nm is >= MinimumNm and <= MaximumNm;

    internal static IEnumerable<string> AbbeErrors(Optic optic, IReadOnlyList<ToleranceOperandDto> operands)
    {
        var surfaces = optic.SurfaceGroup.Items;
        List<string>? affected = null;
        double[]? outside = null;
        foreach (var row in operands)
        {
            if (!row.Enabled || row.Kind != ToleranceOperandKind.AbbeNumber
                || row.SurfaceNumber < 0 || row.SurfaceNumber >= surfaces.Count) continue;
            var material = surfaces[row.SurfaceNumber].MaterialAfter;
            var location = $"第 {row.Index} 行 TABB，表面 {row.SurfaceNumber}（{material.Name}）";
            if (material is CatalogGlassMaterial)
            {
                outside ??= optic.Wavelengths.Select(w => w.Nanometers).Where(nm => !InModelBand(nm)).Distinct().ToArray();
                if (outside.Length > 0)
                {
                    (affected ??= []).Add(location);
                    continue;
                }
            }
            var vd = Describe(material).Vd;
            if (!(vd > 0) || !double.IsFinite(vd))
                yield return $"{location} 缺少有效的色散数据。请更换玻璃或停用该行 TABB。";
            else if (vd + row.Minimum <= 0.1)
                yield return $"{location} 会产生无效的阿贝数。";
        }
        if (affected != null && outside != null)
            yield return $"工作波长 {string.Join("、", outside.Select(nm => $"{nm:G12} nm"))} " +
                $"超出目录玻璃阿贝数模型的适用范围（{MinimumNm}–{MaximumNm} nm）。" +
                "请检查系统波长，或停用以下阿贝数公差后再运行。" +
                Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, affected);
    }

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
