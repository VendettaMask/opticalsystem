using OpticalSystemDesign.Core.NonSequential;
using System.Globalization;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    // Resolve data only. Never search outside a local prescription folder or the configured data tree.
    private static string[][]? ReadCoatingCatalog(List<ZemaxNscRecord> records, string directory)
    {
        var catalog = records.LastOrDefault(r => r.Keyword == "COFN")?.Values;
        var refName = catalog?.ElementAtOrDefault(catalog.FirstOrDefault() == "QF" ? 1 : 0);
        if (string.IsNullOrWhiteSpace(refName) || Path.GetFileName(refName) != refName
            || !refName.EndsWith(".DAT", StringComparison.OrdinalIgnoreCase)
            || refName.Any(c => c < 32 || "/\\:<>\"|?*".Contains(c))) return null;
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var path = Path.Combine(directory, refName);
        if (!File.Exists(path) && docs.Length > 0) path = Path.Combine(docs, "Zemax", "Coatings", refName);
        string[][] lines;
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4_194_304) return null;
            lines = File.ReadLines(path).Select(s => s.Split('!')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Where(line => line.Length > 0).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return lines;
    }

    private static NonSequentialLayeredCoating? ReadFilm(ZemaxNscRecord[] rows, List<ZemaxNscRecord> records,
        string? directory)
    {
        var named = rows.Where(r => r.Keyword == "NSCS" && r.Values is ["1", "1" or "2", var name]
            && name != "_NONE_" && !IsIdealCoatingRow(r)).ToArray();
        if (named.Length != 1 || directory is null || ReadCoatingCatalog(records, directory) is not { } lines) return null;
        var name = named[0].Values[2];
        var layers = new List<NonSequentialFilmLayer>();
        foreach (var row in Body("COAT", name))
        {
            if (row.Length != 2 || !Numeric(row[1], out var waves) || waves <= 0) return null;
            var samples = new List<FilmIndexPoint>();
            foreach (var sample in Body("MATE", row[0]))
            {
                if (sample.Length != 3 || !Numeric(sample[0], out var w) || !Numeric(sample[1], out var n)
                    || !Numeric(sample[2], out var k) || k != 0 || samples.Count >= 2048) return null;
                samples.Add(new(w * 1000, n));
            }
            if (samples.Count == 0 || layers.Count >= 128) return null;
            layers.Add(new(row[0], waves, samples.ToArray()));
        }
        if (layers.Count == 0) return null;
        var primary = records.FirstOrDefault(r => r.Keyword == "PWAV")?.Values.FirstOrDefault() ?? "1";
        var wave = records.FirstOrDefault(r => r.Keyword == "WAVM" && r.Values.Count >= 2 && r.Values[0] == primary);
        if (wave is null) return null;
        return new(Integer(named[0].Values[1]), name, Number(wave.Values[1]) * 1000, layers.ToArray());

        static bool Numeric(string v, out double x) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out x)
            && double.IsFinite(x);
        IEnumerable<string[]> Body(string kind, string key)
        {
            var starts = Enumerable.Range(0, lines.Length).Where(i => lines[i].Length >= 2
                && lines[i][0].Equals(kind, StringComparison.OrdinalIgnoreCase)
                && lines[i][1].Equals(key, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (starts.Length != 1 || lines[starts[0]].Length != 2) yield break;
            for (var i = starts[0] + 1; i < lines.Length; ++i)
            {
                if (lines[i][0].ToUpperInvariant() is "MATE" or "COAT" or "TABLE" or "IDEAL") yield break;
                yield return lines[i];
            }
        }
    }
}
