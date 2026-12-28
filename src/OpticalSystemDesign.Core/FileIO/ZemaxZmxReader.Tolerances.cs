using System.Globalization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Core.FileIO;

internal static partial class ZemaxZmxReader
{
    private static IReadOnlyList<ImportedToleranceRow> ReadTolerances(ZemaxDocument document, int[] surfaces)
    {
        if (document.Tolerances.Count == 0) return [];
        var rows = new List<ImportedToleranceRow>(document.Tolerances.Count);
        var tables = new Dictionary<string, Tolerancing.UserDefinedDistribution>(StringComparer.Ordinal);
        foreach (var line in document.Tolerances)
        {
            // TOL code Int1 Int2 Min Max Int3 ... . A lone, empty TOFF is the default
            // placeholder in files saved without a tolerance prescription.
            var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var code = t.Length > 1 && t[1].Length <= 32 ? t[1].ToUpperInvariant() : "?";
            if (code == "TOFF" && document.Tolerances.Count == 1 && t.Skip(2).All(Zero)) continue;
            if (t.Length < 6 || !Integer(t[2], out var first) || !Integer(t[3], out var second)
                || !Number(t[4], out var min) || !Number(t[5], out var max)
                || !Integer(t.Length > 6 ? t[6] : "0", out var third) || !t.Skip(7).All(Zero))
            {
                rows.Add(new(code, 0, 0, 0, 0, 0, line));
                continue;
            }
            var start = code is "TWAV" or "STAT" ? first : Array.IndexOf(surfaces, first);
            var end = code is "TTHI" or "TEDX" or "TEDY" or "TETX" or "TETY"
                ? Array.IndexOf(surfaces, second) : second;
            var supported = code switch
            {
                "TWAV" => first == 0 && second == 0 && third == 0,
                "STAT" => first is >= 0 and <= 3 && third == 0 && min == 0 && max == 0,
                "TEZI" or "TEXI" => true,
                "TTHI" or "TEDX" or "TEDY" or "TETX" or "TETY" => third == 0,
                "COMP" or "TRAD" or "TIND" or "TABB" or "TCON" or "TSDX" or "TSDY" or "TFRN" or "TIRR"
                    => second == 0 && third == 0,
                _ => false
            };
            var scale = code is "COMP" or "TRAD" or "TTHI" or "TEDX" or "TEDY" or "TSDX" or "TSDY" or "TEZI"
                ? document.LengthScaleToMillimeters : 1;
            if (!supported || start < 0 || end < 0 || !double.IsFinite(min * scale) || !double.IsFinite(max * scale))
                rows.Add(new(code, first, second, min, max, third, line));
            else
            {
                var comment = document.ToleranceComments.GetValueOrDefault(rows.Count, "");
                Tolerancing.UserDefinedDistribution? table = null;
                if (code == "STAT" && first == 3 && !tables.TryGetValue(comment, out table)
                    && document.Surfaces.FirstOrDefault()?.AssetDirectory is { } directory)
                {
                    try { tables[comment] = table = Tolerancing.UserDefinedDistribution.Load(comment, directory); }
                    catch (ArgumentException) { /* Keep the editable row. Validation reports the missing or malformed table. */ }
                }
                rows.Add(new(code, start, end, min * scale, max * scale, third, Comment: comment, DistributionTable: table));
            }
        }
        return rows;

        static bool Integer(string token, out int value) =>
            int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        static bool Number(string token, out double value) =>
            double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        static bool Zero(string token) => Number(token, out var value) && value == 0;
    }
}
