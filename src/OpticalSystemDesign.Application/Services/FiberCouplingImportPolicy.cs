namespace OpticalSystemDesign.Application.Services;

/// <summary>Retain observed native options until their semantics are established.</summary>
public static class FiberCouplingImportPolicy
{
    public const string UnresolvedOptionKey = "_ImportedFiberOption132";

    public static bool HasUnresolvedOptions(IReadOnlyDictionary<string, string> settings) =>
        settings.TryGetValue(UnresolvedOptionKey, out var value) && value != "0";

    public static void Preserve(string canonicalKey, IReadOnlyDictionary<string, string> source,
        IDictionary<string, string> normalized)
    {
        if (canonicalKey == "Fiber Coupling" && source.TryGetValue(UnresolvedOptionKey, out var value))
            normalized[UnresolvedOptionKey] = value;
    }
}
