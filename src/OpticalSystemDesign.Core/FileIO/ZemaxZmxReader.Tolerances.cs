using System.Globalization;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Core.FileIO;

internal static partial class ZemaxZmxReader
{
    internal static IReadOnlyList<ImportedToleranceRow> ReadToleranceTable(byte[] bytes, Optic optic, string? directory)
    {
        var text = Decode(bytes);
        if (text.Contains('\0')) throw new InvalidDataException("请从 Zemax 公差数据编辑器导出 TOL 表。二进制分析设置不能作为操作数载入。");
        var scale = optic.LensLengthUnit.Millimeters();
        var document = new ZemaxDocument { LengthScaleToMillimeters = scale };
        foreach (var surface in optic.SurfaceGroup.Items)
            document.Surfaces.Add(new ZemaxSurface(document.Surfaces.Count, scale, directory)
            {
                Type = surface.Geometry switch
                {
                    EvenAsphereGeometry => "EVENASPH",
                    OddAsphereGeometry => "ODDASPHE",
                    PlaneGeometry or StandardGeometry => "STANDARD",
                    _ => "OTHER"
                }
            });
        using var reader = new StringReader(text);
        var number = 0;
        while (reader.ReadLine() is { } raw)
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("VERS ", StringComparison.Ordinal) && document.Tolerances.Count == 0) continue;
            if (line.StartsWith("TOL ", StringComparison.Ordinal) || line.StartsWith("TOL\t", StringComparison.Ordinal))
                document.Tolerances.Add(line);
            else if (line.StartsWith("TCMM", StringComparison.Ordinal) && document.Tolerances.Count > 0)
                document.ToleranceComments[document.Tolerances.Count - 1] = line[4..].Trim();
            else throw new InvalidDataException($"TOL 第 {number} 行不是有效的公差表记录。");
        }
        if (document.Tolerances.Count == 0) throw new InvalidDataException("TOL 中没有公差操作数。");
        return ReadTolerances(document, Enumerable.Range(0, document.Surfaces.Count).ToArray());
    }

    private static IReadOnlyList<ImportedToleranceRow> ReadTolerances(ZemaxDocument document, int[] surfaces)
    {
        if (document.Tolerances.Count == 0) return [];
        var rows = new List<ImportedToleranceRow>(document.Tolerances.Count);
        var tables = new Dictionary<string, Tolerancing.UserDefinedDistribution>(StringComparer.Ordinal);
        int sourceRow = -1;
        foreach (var line in document.Tolerances)
        {
            sourceRow++;
            // TOL code Int1 Int2 Min Max Int3 ... . A lone, empty TOFF is the default
            // placeholder in files saved without a tolerance prescription.
            var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var code = t.Length > 1 && t[1].Length <= 32 ? t[1].ToUpperInvariant() : "?";
            if (code == "TOFF" && t.Skip(2).All(Zero)) continue;
            if (t.Length < 6 || !Integer(t[2], out var first) || !Integer(t[3], out var second)
                || !Number(t[4], out var min) || !Number(t[5], out var max)
                || !Integer(t.Length > 6 ? t[6] : "0", out var third) || !t.Skip(7).All(Zero))
            {
                rows.Add(new(code, 0, 0, 0, 0, 0, line));
                continue;
            }
            var roll = ToleranceSurfaceReferences.IsRoll(code);
            var start = ToleranceSurfaceReferences.IsControl(code) ? first : Array.IndexOf(surfaces, first);
            var noAdjustment = code == "TTHI" && second == -1;
            var end = ToleranceSurfaceReferences.HasSecondSurface(code) && !noAdjustment
                ? Array.IndexOf(surfaces, second) : second;
            var supported = code switch
            {
                "TMCO" or "CMCO" => first > 0 && second > 0 && third == 0,
                "TWAV" => first == 0 && second == 0 && third == 0,
                "STAT" => first is >= 0 and <= 3 && third == 0 && min == 0 && max == 0,
                "TEZI" or "TEXI" => true,
                "MPVT" => first is >= 0 and <= 4 && second == 0 && third == 0 && min == 0 && max == 0,
                "SEED" => first >= 0 && second == 0 && third == 0 && min == 0 && max == 0,
                "TTHI" or "TEDX" or "TEDY" or "TEDR" or "TETX" or "TETY" or "TETZ" => third == 0,
                "TARX" or "TARY" or "TARR" or "TRLX" or "TRLY" or "TRLR" => third == first || third == second,
                "ISOA" or "ISOB" or "ISOC" or "ISOD" => second is >= 0 and <= 2 && third is 0 or 1
                    && (code != "ISOA" || third == 0),
                "TPAR" or "CPAR" or "TPAI" => second > 0 && third == 0 && document.Surfaces.Any(s =>
                    s.Number == first && s.Type is "EVENASPH" or "ODDASPHE"),
                "TSTX" or "TSTY" or "TSDR" or "TIRX" or "TIRY" => second == 0 && third == 0
                    && document.Surfaces.Any(s => s.Number == first && s.Type == "STANDARD"),
                "TCUR" or "TSDI"
                    or "TUDX" or "TUDY" or "TUTX" or "TUTY" or "TUTZ" => second == 0 && third == 0,
                "TCMU" or "TCIO" or "TCEO" => second > 0 && third == 0,
                "COMP" => second is >= 0 and <= 2 && third == 0,
                "TRAD" or "TIND" or "TABB" or "TCON" or "TSDX" or "TSDY" or "TFRN" or "TIRR"
                    => second == 0 && third == 0,
                _ => false
            };
            var scale = code switch
            {
                "COMP" when second == 1 => 1 / document.LengthScaleToMillimeters,
                "COMP" when second == 2 => 1,
                "COMP" or "TRAD" or "TTHI" or "TEDX" or "TEDY" or "TSDX" or "TSDY" or "TEZI"
                    or "TEDR" or "TSDR" or "TSDI" or "TIRX" or "TIRY" or "TUDX" or "TUDY"
                    or "TRLX" or "TRLY" or "TRLR" => document.LengthScaleToMillimeters,
                "TCUR" => 1 / document.LengthScaleToMillimeters,
                "TPAI" when supported => 1 / ScaleSurfaceParameter(document,
                    document.Surfaces.First(s => s.Number == first).Type, second - 1, 1),
                "TPAR" or "CPAR" when supported => ScaleSurfaceParameter(document,
                    document.Surfaces.First(s => s.Number == first).Type, second - 1, 1),
                _ => 1
            };
            if (!supported || start < 0 || (end < 0 && !noAdjustment) || !double.IsFinite(min * scale) || !double.IsFinite(max * scale))
                rows.Add(new(code, first, second, min, max, third, line));
            else
            {
                var comment = document.ToleranceComments.GetValueOrDefault(sourceRow, "");
                Tolerancing.UserDefinedDistribution? table = null;
                if (code == "STAT" && first == 3 && !tables.TryGetValue(comment, out table)
                    && document.Surfaces.FirstOrDefault()?.AssetDirectory is { } directory)
                {
                    try { tables[comment] = table = Tolerancing.UserDefinedDistribution.Load(comment, directory); }
                    catch (ArgumentException) { /* Keep the editable row. Validation reports the missing or malformed table. */ }
                }
                rows.Add(new(code, start, end, min * scale, max * scale,
                    roll ? Array.IndexOf(surfaces, third) : third, Comment: comment, DistributionTable: table));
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
