using System.Reflection;

namespace OpticalSystemDesign.Core.Materials;

internal static class BundledZemaxGlassCatalogDatabase
{
    private const string ResourceName =
        "OpticalSystemDesign.Core.Materials.Data.zemax-glass-catalogs.ogdb";
    private static readonly object Gate = new();
    private static bool _loaded;
    private static readonly Dictionary<string, OpticalGlassDefinition> SellmeierGlasses = new(StringComparer.OrdinalIgnoreCase);

    public static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (_loaded)
            {
                return;
            }

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"Embedded glass database '{ResourceName}' was not found.");
            var bundle = OpticalSystemDesignGlassCatalogStore.LoadBundle(stream);
            foreach (var catalog in bundle.Catalogs)
            {
                ExternalGlassCatalogDatabase.RegisterIfMissing(catalog);
                foreach (var glass in catalog.Glasses)
                    if (glass.DispersionFormulaNumber == 2)
                        SellmeierGlasses[catalog.CatalogName + ":" + glass.Name] = glass;
            }

            _loaded = true;
        }
    }

    // The auxiliary library stores a leading constant; AGF pads the six coefficients with zeros.
    internal static OpticalGlassDefinition? MatchingGlass(string manufacturer, string name,
        string formula, IReadOnlyList<double> coefficients)
    {
        if (formula != "formula 2" || coefficients.Count != 7 || coefficients[0] != 0) return null;
        EnsureLoaded();
        if (!SellmeierGlasses.TryGetValue(manufacturer + ":" + name, out var glass)
            || !glass.DispersionCoefficients.Take(6).SequenceEqual(coefficients.Skip(1))
            || glass.DispersionCoefficients.Skip(6).Any(c => c != 0)) return null;
        return glass;
    }
}
