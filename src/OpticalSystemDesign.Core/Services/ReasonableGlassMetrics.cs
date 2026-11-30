using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.Services;

public sealed record GlassMapCoordinates(string Name, double Nd, double Vd, double DPgF);

public static class ReasonableGlassMetrics
{
    public static IReadOnlyList<GlassMapCoordinates> CatalogCoordinates(MaterialRegistry registry) =>
        registry.PreferredCatalogGlasses().Select(Coordinates).Where(value => value is not null).Cast<GlassMapCoordinates>().ToArray();

    private static GlassMapCoordinates? Coordinates(CatalogGlassMaterial glass)
    {
        var nominal = glass.ZemaxData;
        var constants = CatalogGlassConstants.Calculate(glass);
        var nd = nominal?.ReferenceIndexD is > 1 ? nominal.ReferenceIndexD : constants.IndexD ?? double.NaN;
        var vd = nominal?.ReferenceAbbeNumber is > 0 ? nominal.ReferenceAbbeNumber : constants.AbbeNumber ?? double.NaN;
        var partial = nominal?.RelativePartialDispersionDeviation ?? double.NaN;
        if (!double.IsFinite(partial) && constants.Status == GlassConstantsStatus.Available
            && glass.MinimumWavelengthNanometers <= 435.8343 && glass.MaximumWavelengthNanometers >= 435.8343)
        {
            var ng = glass.RefractiveIndex(435.8343);
            partial = (ng - constants.IndexF!.Value) / (constants.IndexF.Value - constants.IndexC!.Value)
                - (.6438 - .001682 * vd);
        }
        return double.IsFinite(nd) && double.IsFinite(vd) && double.IsFinite(partial) && nd > 1 && vd > 0
            ? new(glass.Manufacturer + ":" + glass.CatalogName, nd, vd, partial) : null;
    }

    public static double NearestDistance(ModelGlassMaterial model, IReadOnlyList<GlassMapCoordinates> catalog,
        double wn = 0, double wa = 0, double wp = 0)
    {
        if (new[] { wn, wa, wp }.Any(value => !double.IsFinite(value) || value < 0) || model.Vd <= 0)
            throw new ArgumentException("RGLA requires nonnegative finite weights and a dispersive model glass.");
        if (catalog.Count == 0) throw new InvalidOperationException("No selected catalog has valid Nd, Vd and partial-dispersion data.");
        if (wn == 0) wn = 1; if (wa == 0) wa = 1e-4; if (wp == 0) wp = 1e2;
        var best = double.PositiveInfinity;
        foreach (var glass in catalog)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var dn = model.Nd - glass.Nd; var dv = model.Vd - glass.Vd; var dp = model.DPgF - glass.DPgF;
            best = Math.Min(best, Math.Sqrt(wn * dn * dn + wa * dv * dv + wp * dp * dp));
        }
        return best;
    }
}
