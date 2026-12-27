using System.Globalization;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class DesignAdvisor
{
    private static (GlassEvidence, int, List<Trial>) GlassTrials(MultiConfiguration table, DesignSearch options,
        int n, CancellationToken token)
    {
        var nominal = table.Configurations[0];
        var original = (CatalogGlassMaterial)nominal.SurfaceGroup.Items[n].MaterialAfter;
        var waves = table.Configurations.SelectMany(o => o.Wavelengths).Where(w => w.Weight > 0).ToArray();
        double length = nominal.SurfaceGroup.Items[n].Thickness;
        if (waves.Length == 0 || !double.IsFinite(length)) throw new InvalidOperationException("需要有限中心厚度和有效波长。");
        bool thermalGeometry = table.OperandPickups.Any(p => p.Thermal && p.Operand.SurfaceNumber == n);
        var offers = ParseOffers(options.SupplierList);
        double quoteScale = offers.Values.Where(o => o.Stock > 0 && o.Price > 0)
            .Select(o => o.Price).DefaultIfEmpty(1).Min();
        var reference = Evidence(original) ?? throw new NotSupportedException("原玻璃缺少有效的 F、d、C 线色散数据。");
        var candidates = new List<(Trial Trial, double Penalty)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Key(original) };
        foreach (var glass in nominal.Materials.PreferredCatalogGlasses())
        {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(Key(glass)) || offers.Count > 0 && (!offers.TryGetValue(Key(glass), out var offer) || offer.Stock == 0)
                || glass.ZemaxData is { ExcludeSubstitution: true } or { Status: 2 }
                || options.StandardGlassOnly && glass.ZemaxData?.Status is not (0 or 1)
                || thermalGeometry && glass.ExpansionPpmPerK is null
                || waves.Any(w => w.Nanometers < glass.MinimumWavelengthNanometers || w.Nanometers > glass.MaximumWavelengthNanometers))
                continue;
            try
            {
                var data = Evidence(glass);
                if (data is null || options.RequireThermalData && (data.DnDt is null || data.Alpha is null)
                    || options.MaximumRelativeCost is { } max && !(data.Cost <= max)
                    || options.MinimumTransmissionPercent is { } min && !(data.TransmissionPercent >= min))
                    continue;
                // Favor optical similarity in the shortlist, retain cost and availability
                // here as well as in the ranking after the full polychromatic trace.
                candidates.Add((new Trial(n, data, glass), .6 * SimilarityPenalty(data, reference)
                    + .4 * GlassPenalty(data, reference)));
            }
            catch (Exception ex) when (CandidateFailure(ex)) { /* Unsupported catalog model or wavelength. */ }
        }
        return (reference, candidates.Count, candidates.OrderBy(c => c.Penalty)
            .ThenBy(c => c.Trial.Glass!.Name, StringComparer.Ordinal).Take(options.Candidates).Select(c => c.Trial).ToList());

        static string Key(CatalogGlassMaterial g) => ExternalGlassCatalogDatabase.CanonicalCatalogName(g.Manufacturer) + ":" + g.CatalogName;

        GlassEvidence? Evidence(CatalogGlassMaterial g)
        {
            var constants = CatalogGlassConstants.Calculate(g.InEnvironment(default));
            if (constants.IndexD is not double nd || constants.AbbeNumber is not double vd || vd <= 0) return null;
            var data = g.ZemaxData;
            double? price = data?.OtherData is { Count: > 0 } od && double.IsFinite(od[0]) && od[0] >= 0 ? od[0] : null;
            double? dn = null;
            if (g.HasThermalIndexData)
            {
                const double d = CatalogGlassConstants.WavelengthD;
                double change = (g.InEnvironment(new(true, 20.5, 1)).RefractiveIndex(d)
                    - g.InEnvironment(new(true, 19.5, 1)).RefractiveIndex(d)) * 1e6;
                if (double.IsFinite(change)) dn = change;
            }
            var transmission = data?.InternalTransmissions.TakeWhile(x => x.WavelengthMicrometers > 0)
                .Where(x => x.ThicknessMillimeters > 0 && x.Transmission is >= 0 and <= 1)
                .Select(x => x.WavelengthMicrometers * 1000).ToArray() ?? [];
            if (transmission.Length == 0) transmission = g.ExtinctionWavelengthsNanometers.ToArray();
            double? percent = null;
            if (transmission.Length > 0 && waves.All(w => w.Nanometers >= transmission.Min() && w.Nanometers <= transmission.Max()))
            {
                double value = 100 * waves.Sum(w => w.Weight * Math.Exp(-4 * Math.PI * g.ExtinctionCoefficient(w.Nanometers)
                    * length * 1e6 / w.Nanometers)) / waves.Sum(w => w.Weight);
                if (value is >= 0 and <= 100.000000001) percent = Math.Min(value, 100);
            }
            bool quoted = offers.TryGetValue(Key(g), out var offer);
            return new(Key(g), nd, vd, percent, data?.Status, data?.MeltFrequency, price, g.ExpansionPpmPerK, dn,
                quoted ? offer.Stock : null, quoted ? offer.Price : null, quoted ? Fraction(offer.Price, quoteScale) : null);
        }
    }

    private static Dictionary<string, (int Stock, double Price)> ParseOffers(string? source)
    {
        var offers = new Dictionary<string, (int, double)>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(source)) return offers;
        foreach (string line in source.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split([',', '\t', '，'], StringSplitOptions.TrimEntries);
            if (fields.Length != 3 || fields[0].IndexOf(':') < 1 || fields[0].EndsWith(':')
                || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                || !double.TryParse(fields[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double price)
                || !double.IsFinite(price) || !offers.TryAdd(fields[0], (count, price)))
                throw new ArgumentException("供货清单每行应为厂商:牌号、库存数量、单价，用逗号或制表符分隔，牌号不能重复。");
        }
        return offers;
    }

    private static double SimilarityPenalty(GlassEvidence g, GlassEvidence reference) =>
        .55 * Fraction(Math.Abs(g.IndexD - reference.IndexD), .01) + .45 * Fraction(Math.Abs(g.Abbe - reference.Abbe), 3);

    private static double GlassPenalty(GlassEvidence g, GlassEvidence reference)
    {
        double supply = g.Status switch { 1 => .05, 0 => .25, 3 => .8, 4 => .9, _ => .65 };
        if (g.Stock is > 0) supply = 1d / (1 + (double)g.Stock.Value);
        double cost = g.QuotePenalty ?? (g.Cost is double price ? Fraction(price, 3) : .7);
        double loss = g.TransmissionPercent is double percent ? Fraction(100 - percent, 2) : .7;
        double expansion = g.Alpha is double alpha ? Fraction(Math.Abs(alpha - (reference.Alpha ?? 0)), 5) : .7;
        double thermal = g.DnDt is double dn ? Fraction(Math.Abs(dn - (reference.DnDt ?? 0)), 5) : .7;
        return .30 * SimilarityPenalty(g, reference) + .20 * loss + .15 * supply + .15 * cost + .1 * expansion + .1 * thermal;
    }
}
