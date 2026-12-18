using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static (NonSequentialBulkScatter? Model, HashSet<ZemaxNscRecord> Rows) ReadBulkScatter(IReadOnlyList<ZemaxNscRecord> rows, double scale,
        IReadOnlyDictionary<string, string>? assets)
    {
        var properties = rows.Where(r => r.Keyword == "NSOB").ToArray(); var mapped = new HashSet<ZemaxNscRecord>();
        if (properties.Length == 0) return (null, mapped);
        var header = properties.Single(r => r.Values.FirstOrDefault() == "0"); var v = header.Values;
        if (assets is not null && v.Count == 6 && v[1] == "3" && v.Skip(2).All(s => Number(s) == 0))
        {
            var settings = properties.SingleOrDefault(p => p.Values.FirstOrDefault() == "229")?.Values;
            if (settings is not { Count: 14 } || settings[7] != "0" || settings[8] != "0" || settings[9] is not ("0" or "1")
                || settings[13] != "0" || properties.Any(r => r.Values.FirstOrDefault() is not ("0" or "225" or "226" or "228" or "229")
                    && (r.Values.Count != 2 || Integer(r.Values[0]) is < 1 or > 16 || Number(r.Values[1]) != 0)))
                return (null, mapped);
            var model = new NonSequentialPhotoluminescence(Read("225", ".zas"), Read("226", ".zes"), Read("228", ".zqe"),
                Number(settings[10]), 1000 * Number(settings[11]), Number(settings[12]));
            return (model.AsBulk(), properties.ToHashSet());

            IReadOnlyList<PhotoluminescencePoint> Read(string id, string suffix)
            {
                var record = properties.SingleOrDefault(p => p.Values.FirstOrDefault() == id);
                if (record?.Values is not [_, var name] || Path.GetFileName(name) != name
                    || !Path.GetExtension(name).Equals(suffix, StringComparison.OrdinalIgnoreCase)
                    || !assets.TryGetValue(name, out var content))
                    throw new InvalidDataException($"Missing or invalid photoluminescence asset {suffix}.");
                using var stream = new MemoryStream(Convert.FromBase64String(content), false);
                using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true);
                string[]? Row()
                {
                    while (reader.ReadLine() is { } line)
                    {
                        var cols = line.Split('!')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if (cols.Length != 0) return cols;
                    }
                    return null;
                }
                var emission = suffix == ".zes";
                var first = Row();
                if (first is null || first.Length != (emission ? 3 : 2) || Number(first[^1]) is not (0 or 1)
                    || Integer(first[0]) is < 1 or > 100000 || emission &&
                    (first[1] != "1" || Row() is not [var incident] || !double.IsFinite(Number(incident))))
                    throw new InvalidDataException($"Invalid or unsupported photoluminescence header {name}.");
                double factor = Number(first[^1]) == 0 ? 1000 : 1;
                var points = new PhotoluminescencePoint[Integer(first[0])];
                for (int i = 0; i < points.Length; i++)
                {
                    if (Row() is not [var nm, var value]) throw new InvalidDataException($"Invalid spectral row in {name}.");
                    points[i] = new(Number(nm) * factor, Number(value));
                }
                if (Row() != null) throw new InvalidDataException($"Extra spectral rows in {name}.");
                return points;
            }
        }
        if (v.Count != 6 || v[1] != "1" || v[2] != "0" || Number(v[5]) != 0) return (null, mapped);
        NonSequentialWavelengthShift? shift = null;
        foreach (var row in properties.Where(r => !ReferenceEquals(r, header)))
        {
            if (row.Values is [var index, var target, var weight] && Integer(index) > 200 && shift is null)
                shift = new(Integer(index) - 200, Integer(target), Number(weight));
            else if (row.Values.Count != 2 || Integer(row.Values[0]) is < 1 or > 16 || Number(row.Values[1]) != 0) return (null, []);
        }
        mapped.UnionWith(properties);
        return (new(Number(v[3]) * scale, Number(v[4])) { WavelengthShift = shift }, mapped);
    }

    private static HashSet<ZemaxNscRecord> EmptyDiffractionProperties(IReadOnlyList<ZemaxNscRecord> rows)
    {
        var properties = rows.Where(r => r.Keyword == "NSOF").ToArray();
        if (properties.Length == 0) return [];
        var header = properties.SingleOrDefault(r => r.Values.FirstOrDefault() == "0");
        if (header?.Values is not ["0", "0", "0", "0"]) return [];
        if (properties.Where(r => !ReferenceEquals(r, header)).Any(r => r.Values.Count != 2
            || Integer(r.Values[0]) is not ((>= 101 and <= 140) or (>= 201 and <= 240)) || Number(r.Values[1]) != 0)) return [];
        return properties.ToHashSet();
    }
}
