using System.Text;
using System.Text.RegularExpressions;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Services;

/// <summary>User-owned source inputs. Catalog files are read only on selection, never during tracing.</summary>
public sealed class NonSequentialSourceLibrary
{
    public enum Kind { Rays, Spectrum, Photometry }
    public sealed record Entry(Kind Type, string Name, string? Companion = null)
    {
        public string DisplayName => VendorName(Name) is { Success: true } match
            ? $"{match.Groups[1].Value.Replace('_', ' ')}  ·  {match.Groups[2].Value}"
            : Path.GetFileNameWithoutExtension(Name);
    }

    public sealed record Preview(NonSequentialRaySourceInfo? Source, string? Photometry = null, string? Warning = null);

    public string Root { get; }

    public NonSequentialSourceLibrary(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public static NonSequentialSourceLibrary Default()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(documents)) documents = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        ArgumentException.ThrowIfNullOrWhiteSpace(documents);
        return new(Path.Combine(documents, "OpticalSystemDesign", "Objects", "Sources"));
    }

    public string Folder(Kind type) => Path.Combine(Root, type switch
    {
        Kind.Rays => "Source Files",
        Kind.Spectrum => "Spectrum Files",
        Kind.Photometry => "IESNA",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    });

    private static Kind? Classify(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".dat" => Kind.Rays,
        ".spcd" or ".csv" or ".txt" => Kind.Spectrum,
        ".ies" => Kind.Photometry,
        _ => null
    };

    private static void CheckName(string name, Kind type)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name != Path.GetFileName(name)
            || name.Any(c => c < 32 || "/\\:<>\"|?*".Contains(c)) || Classify(name) != type)
            throw new InvalidDataException("光源文件名或格式无效。");
    }

    private static Match VendorName(string name) => Regex.Match(Path.GetFileNameWithoutExtension(name),
        @"^rayfile_(.+)_([0-9]+[km]?)_([0-9]{8})_Zemax$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public IReadOnlyList<Entry> Scan()
    {
        var rows = new List<Entry>();
        foreach (var type in Enum.GetValues<Kind>())
        {
            var folder = Directory.CreateDirectory(Folder(type));
            rows.AddRange(folder.EnumerateFiles().Where(f => Classify(f.Name) == type)
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(f => new Entry(type, f.Name)));
        }
        var spectra = rows.Where(e => e.Type == Kind.Spectrum)
            .ToLookup(e => Path.GetFileNameWithoutExtension(e.Name), e => e.Name, StringComparer.OrdinalIgnoreCase);
        return rows.Select(e => e.Type == Kind.Rays ? e with { Companion = MatchSpectrum(e.Name, spectra) } : e).ToArray();
    }

    // Match the complete part number and revision, never a substring or nominal wavelength.
    private static string? MatchSpectrum(string name, ILookup<string, string> spectra)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var vendor = VendorName(name);
        var candidates = spectra[stem].Concat(spectra[stem + "_spectrum"]);
        if (vendor.Success) candidates = candidates.Concat(spectra[$"{vendor.Groups[1].Value}_{vendor.Groups[3].Value}_spectrum"]);
        var unique = candidates.Take(2).ToArray();
        return unique.Length == 1 ? unique[0] : null;
    }

    private static int Limit(Kind type) => type == Kind.Spectrum ? 1024 * 1024 : RayFileData.MaximumBytes;

    private static byte[] Read(Stream stream, Kind type)
    {
        if (stream.Length < 1 || stream.Length > Limit(type)) throw new InvalidDataException("文件为空或超出读取限额。");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static Preview Parse(string name, Kind type, byte[] bytes)
    {
        if (type == Kind.Rays)
            return new(NonSequentialRaySourceInfo.FromFile(new RayFileData(name, Convert.ToBase64String(bytes))));
        var text = Encoding.UTF8.GetString(bytes);
        if (type == Kind.Photometry)
        {
            new PhotometricSourceDistribution(text).Validate();
            return new(null, text);
        }
        var bands = NonSequentialRaySourceInfo.ReadSpectrum(text, name);
        return new(new(Guid.NewGuid(), name, null, 0, null, name, bands));
    }

    public Preview Load(Entry entry)
    {
        CheckName(entry.Name, entry.Type);
        using var input = File.OpenRead(Path.Combine(Folder(entry.Type), entry.Name));
        var preview = Parse(entry.Name, entry.Type, Read(input, entry.Type));
        if (entry.Type != Kind.Rays || entry.Companion is not { } spectrum) return preview;
        try
        {
            var paired = Load(new(Kind.Spectrum, spectrum)).Source!;
            return new(preview.Source! with { Origin = spectrum, Bands = paired.Bands });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // A missing or damaged sidecar must not hide valid ray records.
            return preview with { Warning = spectrum + " · " + ex.Message };
        }
    }

    public string Import(string name, Stream input)
    {
        var type = Classify(name) ?? throw new InvalidDataException("光源文件名或格式无效。");
        CheckName(name, type);
        var bytes = Read(input, type);
        Parse(name, type, bytes);
        var folder = Directory.CreateDirectory(Folder(type)).FullName;
        var destination = Path.Combine(folder, name);
        if (File.Exists(destination))
        {
            using var existing = File.OpenRead(destination);
            if (existing.Length == bytes.Length && Read(existing, type).AsSpan().SequenceEqual(bytes)) return name;
            throw new IOException("库中已有同名文件，请重命名后再导入。");
        }
        var temporary = Path.Combine(folder, Path.GetRandomFileName());
        using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
        {
            try { output.Write(bytes); }
            catch { output.Dispose(); File.Delete(temporary); throw; }
        }
        try { File.Move(temporary, destination); }
        finally { File.Delete(temporary); }
        return name;
    }
}
