using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static NonSequentialSpectralCoating? ReadSpectralCoating(ZemaxNscRecord[] rows,
        List<ZemaxNscRecord> records, string? directory)
    {
        var named = rows.Where(r => r.Keyword == "NSCS" && r.Values is ["1", "1" or "2", var name]
            && name is not ("_NONE_" or "") && !IsIdealCoatingRow(r)).ToArray();
        if (named.Length != 1 || directory is null || ReadCoatingCatalog(records, directory) is not { } lines)
            return null;
        var name = named[0].Values[2];
        NonSequentialSpectralTransmission[]? result = null;
        for (int i = 0; i < lines.Length; ++i)
        {
            if (lines[i].Length < 2 || !lines[i][1].Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (lines[i][0].ToUpperInvariant() is "COAT" or "IDEAL" or "ENCRYPTED") return null;
            if (!lines[i][0].Equals("TABLE", StringComparison.OrdinalIgnoreCase)) continue;
            if (lines[i].Length != 2 || i + 1 >= lines.Length ||
                lines[i + 1] is not ["ANGL", var angle] || Number(angle) != 0) return null;
            var current = new List<NonSequentialSpectralTransmission>();
            for (int j = i + 2; j < lines.Length; ++j)
            {
                var entry = lines[j];
                if (entry[0].ToUpperInvariant() is "TABLE" or "COAT" or "MATE" or "IDEAL" or "ENCRYPTED") break;
                if (entry is not ["WAVE", var wave, var rs, var rp, var ts, var tp, _, _, _, _]
                    || Number(rs) != Number(rp) || Number(ts) != Number(tp)
                    || Number(rs) + Number(ts) != 1 || entry.Skip(6).Any(c => Number(c) != 0)) return null;
                current.Add(new(Number(wave) * 1000, Number(ts)));
            }
            // Factory data can repeat a table verbatim. Never select between competing definitions.
            if (current.Count == 0 || result is not null && !current.SequenceEqual(result)) return null;
            result = current.ToArray();
        }
        return result is null ? null : new(name, Integer(named[0].Values[1]), result);
    }
}
