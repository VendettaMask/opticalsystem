using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.InitialStructure.Engine;

// Read-only compatibility for persisted assessments. Every physical component,
// field, wavelength and numerical setting still participates in the exact hash.
internal static class HistoricalOpticFingerprints
{
    private static readonly string[] DefaultCatalogs =
        ["SCHOTT", "OHARA", "HOYA", "HIKARI", "NIKON-HIKARI", "SUMITA", "CDGM", "CHENGDU", "GBJ", "NHG", "555CHINESES"];

    internal static bool Matches(OpticSnapshot snapshot, string fingerprint)
    {
        if (fingerprint is not { Length: 64 }) return false;
        return Fingerprints(snapshot).Any(variant => variant.Fingerprint == fingerprint);
    }

    internal static IEnumerable<(int Schema, bool RetiredCatalog, bool OmitNullNotes, string Fingerprint)> Fingerprints(OpticSnapshot snapshot)
    {
        var options = new JsonSerializerOptions
        {
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        foreach (var variant in Variants(snapshot).Prepend((Schema: snapshot.SchemaVersion, RetiredCatalog: false, Snapshot: snapshot)))
        {
            yield return (variant.Schema, variant.RetiredCatalog, false, ContentFingerprint.Compute(variant.Snapshot));
            // Older encodings predate the optional notes member. Only absent/null
            // notes are equivalent; never discard actual notes or physical fields.
            if (variant.Snapshot.SystemNotes is not null) continue;
            var node = JsonSerializer.SerializeToNode(variant.Snapshot, options)!;
            node.AsObject().Remove("systemNotes");
            yield return (variant.Schema, variant.RetiredCatalog, true,
                Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(node, options))));
        }
    }

    internal static IEnumerable<(int Schema, bool RetiredCatalog, OpticSnapshot Snapshot)> Variants(OpticSnapshot snapshot)
    {
        // Schema 6 introduced these stored assessments; later versions added
        // optional fields. Do not drop those fields or load an old glass model.
        for (var schema = 6; schema < snapshot.SchemaVersion; schema++)
        {
            var historical = snapshot with { SchemaVersion = schema };
            yield return (schema, false, historical);
            if (snapshot.GlassCatalogs is not { } catalogs || !catalogs.SequenceEqual(DefaultCatalogs)) continue;
            var historicalCatalogs = catalogs.ToList();
            // This retired selection key is provenance only. The complete
            // current material component bytes remain unchanged in the hash.
            historicalCatalogs.Insert(6, "CDGM-ZEMAX202309");
            yield return (schema, true, historical with { GlassCatalogs = historicalCatalogs });
        }
    }
}
