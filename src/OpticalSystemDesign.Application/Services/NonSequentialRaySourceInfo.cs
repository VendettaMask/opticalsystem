using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using Colorimetry = OpticalSystemDesign.Core.NonSequential.NonSequentialColorimetry;
using RayFile = OpticalSystemDesign.Core.NonSequential.RayFileData;
using Sample = OpticalSystemDesign.Core.NonSequential.NonSequentialSpectralSample;

namespace OpticalSystemDesign.Application.Services;

/// <summary>Read-only source spectra; weights are discrete radiant powers, never counts of ray records.</summary>
public sealed record NonSequentialRaySourceInfo(
    Guid Id, string Name, RayFile? File, long RayCount, double? Watts, string Origin,
    IReadOnlyList<Sample> Bands, bool Enabled = true)
{
    public (double X, double Y)? Chromaticity()
    {
        double x = 0, y = 0, z = 0;
        foreach (var band in Bands)
        {
            var v = Colorimetry.Response(band.Nanometers);
            x += band.RelativePower * v.X;
            y += band.RelativePower * v.Y;
            z += band.RelativePower * v.Z;
        }
        var total = x + y + z;
        return total > 0 ? (x / total, y / total) : null;
    }

    public static NonSequentialRaySourceInfo FromFile(RayFile file) =>
        new(Guid.NewGuid(), file.FileName, file, file.Count, null,
            file.HeaderWavelengthNanometers is null ? "无波长信息" : "文件头标称波长",
            file.HeaderWavelengthNanometers is { } nm ? [new(nm, 1)] : []);

    public static IReadOnlyList<NonSequentialRaySourceInfo> FromDocument(NonSequentialDocumentDto document)
    {
        var entries = new List<NonSequentialRaySourceInfo>();
        foreach (var row in document.Objects)
        {
            if (row.Parameters is not SourceFileParameters source) continue;
            // Keep the same precedence as NonSequentialTracingEngine's wavelength sampler.
            var fixedWave = source.WavelengthNumber > 0;
            var spectrum = source.Physics?.Spectrum;
            var bands = fixedWave ? new Sample[] { new(document.Wavelengths[source.WavelengthNumber - 1].Nanometers, 1) }
                : spectrum is { Count: > 0 } ? Normalize(spectrum)
                : Normalize(document.Wavelengths.Select(w => new Sample(w.Nanometers, w.Weight)));
            var origin = fixedWave ? "工程指定波长" : spectrum is { Count: > 0 } ? "光源光谱" : "场景波长与权重";
            entries.Add(new(row.Id, $"{row.ObjectNumber}  {row.Name}", source.Data, source.Data.Count,
                source.PowerWatts * source.Columns * source.Rows, origin, bands, row.Enabled));
        }
        var active = entries.Where(e => e.Enabled && e.Watts > 0).ToArray();
        if (active.Length > 1)
        {
            var bands = Normalize(active.SelectMany(e => e.Bands.Select(b => new Sample(b.Nanometers, b.RelativePower * e.Watts!.Value))));
            entries.Insert(0, new(Guid.Empty, "文件光源合计", null, active.Sum(e => e.RayCount), active.Sum(e => e.Watts),
                "按启用光源的阵列总功率加权", bands));
        }
        return entries;
    }

    public static IReadOnlyList<Sample> ReadSpectrum(string text, string? fileName = null)
    {
        var spcd = string.Equals(Path.GetExtension(fileName), ".spcd", StringComparison.OrdinalIgnoreCase);
        const string spcdError = "SPCD 应包含 3 到 200 行递增波长 (μm) 和非负相对功率。";
        var samples = new List<Sample>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('!')) continue;
            var fields = line.Split([',', ';', '\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (!spcd && fields.Length == 2 && samples.Count == 0 && fields[0].ToLowerInvariant() is "nm" or "wavelength" or "wavelength(nm)" or "波长" or "波长(nm)") continue;
            if (fields.Length != 2 || !double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var nm)
                || !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var weight)
                || !double.IsFinite(nm) || nm <= 0 || !double.IsFinite(weight) || weight < 0 || samples.Count >= 4096)
                throw new InvalidDataException(spcd ? spcdError : "光谱文件应包含波长 (nm) 和非负相对功率两列，最多 4096 行。");
            if (spcd)
            {
                nm *= 1000;
                if (samples.Count >= 200 || !double.IsFinite(nm) || (samples.Count > 0 && nm <= samples[^1].Nanometers))
                    throw new InvalidDataException(spcdError);
            }
            samples.Add(new(nm, weight));
        }
        if (spcd && samples.Count < 3) throw new InvalidDataException(spcdError);
        return Normalize(samples);
    }

    private static Sample[] Normalize(IEnumerable<Sample> input)
    {
        var samples = input.ToArray();
        var max = samples.Length == 0 ? 0 : samples.Max(s => s.RelativePower);
        if (!(max > 0) || !double.IsFinite(max))
            throw new InvalidDataException("光谱中至少需要一个正功率。");
        var sum = samples.Sum(s => s.RelativePower / max);
        return samples.GroupBy(s => s.Nanometers).OrderBy(g => g.Key)
            .Select(g => new Sample(g.Key, g.Sum(s => s.RelativePower / max) / sum)).ToArray();
    }
}
