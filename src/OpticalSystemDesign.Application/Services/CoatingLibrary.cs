using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.CoatingDesign.Engine;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Services;

public enum CoatingSource { Project, ProjectFile, Personal, Example, Laboratory }

public sealed record CoatingEntry(string Id, string Name, CoatingSource Source, string Location,
    Func<CoatingDefinition> Open);

public sealed record LibraryFilm(string Side, int Number, string Material, double ThicknessNm,
    double IndexOffset = 0, double ExtinctionOffset = 0);

public sealed record CoatingDefinition(string Name, string Description, LibraryFilm[] Films,
    AnalysisSpectrumOptions Defaults, double CenterNm, Func<double, double, SurfaceCoatingResponse> Response,
    Experiment? Design = null, double[]? NativeNm = null, bool Discrete = false, bool ConstantPower = false,
    bool OpaqueMirror = false)
{
    public bool AngleEnabled => NativeNm is null && !ConstantPower;

    public AngleDisplaySpectrum Sample(AnalysisSpectrumOptions options, double probeNm,
        IReadOnlyList<double> systemNm, CancellationToken token = default)
    {
        options.Validate();
        if (options.AnglesDegrees.Length != 1) throw new ArgumentException("请选择一个入射角。");
        using var scope = ComputationCancellation.Push(token);
        token.ThrowIfCancellationRequested();
        var (lo, hi, step, angles) = options;
        var angle = angles[0];
        if (!double.IsFinite(probeNm) || probeNm <= 0) throw new ArgumentException("查询波长必须为正数。");
        var response = Response(lo, hi);
        IEnumerable<double> wavelengths;
        if (Discrete)
        {
            // TABLE in a non-sequential box only defines the supplied lines.
            _ = response.Power(probeNm, angle, ThinFilmPolarization.Unpolarized);
            wavelengths = NativeNm!;
        }
        else
        {
            if (probeNm < lo || probeNm > hi) throw new ArgumentException($"查询波长应在 {lo:G10}–{hi:G10} nm 范围内。");
            if (NativeNm is { } knots)
            {
                if (lo != knots[0] || hi != knots[^1]) throw new ArgumentException("光谱表范围由原始数据决定。");
                wavelengths = knots;
            }
            else
            {
                var count = (int)Math.Floor((hi - lo) / step);
                wavelengths = Enumerable.Range(0, count + 1).Select(i => lo + i * step).Where(w => w < hi).Append(hi);
            }
            wavelengths = wavelengths.Concat(systemNm.Where(w => w >= lo && w <= hi)).Append(probeNm);
        }
        var grid = wavelengths.Distinct().Order().ToArray();
        ThinFilmSample[] Evaluate(ThinFilmPolarization polarization) => ThinFilmSpectrum.Sample(nm =>
        {
            var power = response.Power(nm, angle, polarization);
            if (response.OpaqueMirror) power = new(power.Reflectance, 0, 1 - power.Reflectance, double.NegativeInfinity);
            if (!double.IsFinite(power.Transmittance + power.Reflectance + power.Absorptance)
                || Math.Min(power.Transmittance, Math.Min(power.Reflectance, power.Absorptance)) < -1e-9
                || Math.Abs(power.Transmittance + power.Reflectance + power.Absorptance - 1) > 1e-8)
                throw new InvalidDataException($"{nm:G10} nm 的膜层功率数据无效。");
            return power;
        }, grid);
        return new(angle, new(Evaluate(ThinFilmPolarization.Unpolarized), Evaluate(ThinFilmPolarization.S), Evaluate(ThinFilmPolarization.P)));
    }
}

/// <summary>The personal collection is independent of document-relative named coating resolution.</summary>
public sealed class CoatingLibrary(string directory, string examples)
{
    public static string DefaultDirectory => Path.Combine(OpticalUserDirectories.Root, "Coatings");
    private const string Suffix = ".coating.json";
    public string DirectoryPath { get; } = Path.GetFullPath(directory);

    public IReadOnlyList<CoatingEntry> Catalog(string? documentPath, IReadOnlyList<ProjectCoating> assigned,
        IReadOnlyList<double> systemNm, CancellationToken token = default)
    {
        var local = Path.GetDirectoryName(documentPath) is { Length: > 0 } parent ? Path.Combine(parent, "Coatings") : null;
        var result = new List<CoatingEntry>();
        foreach (var coating in assigned)
        {
            token.ThrowIfCancellationRequested();
            result.Add(new(coating.Id, coating.Name, CoatingSource.Project, coating.Location,
                () => coating.Reference is { } name ? Referenced(name) : FromProject(coating, systemNm)));
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Files(string? folder, CoatingSource source)
        {
            if (folder is null || !Directory.Exists(folder) || !seen.Add(Path.GetFullPath(folder))) return;
            foreach (var path in Directory.EnumerateFiles(folder, "*" + Suffix).Order(StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                result.Add(new(path, Path.GetFileName(path)[..^Suffix.Length], source, path, () => ReadFile(path)));
            }
        }
        Files(local, CoatingSource.ProjectFile);
        Files(DirectoryPath, CoatingSource.Personal);
        foreach (var preset in ReferenceExamples.Presets)
            result.Add(new(preset.Id, preset.MenuLabel, CoatingSource.Laboratory, preset.Id,
                () => FromDesign(ReferenceExamples.Create(preset.Id), visibleBand: true)));
        Files(examples, CoatingSource.Example);
        return result;

        CoatingDefinition Referenced(string name)
        {
            if (name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException($"无效的膜系名称 {name}。");
            var file = name + Suffix;
            var path = local is null ? null : Path.Combine(local, file);
            if (!File.Exists(path)) path = Path.Combine(examples, file);
            if (!File.Exists(path)) throw new FileNotFoundException($"找不到膜系 {name}。请将 {file} 放入工程旁的 Coatings 文件夹。");
            var definition = ReadFile(path);
            return definition with { Description = $"{definition.Description} · {path}" };
        }
    }

    public string Import(string path, CancellationToken token = default)
    {
        var name = Path.GetFileName(path);
        if (!name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) || name.Length <= Suffix.Length)
            throw new InvalidDataException("请选择 .coating.json 文件。");
        var json = ReadJson(path);
        token.ThrowIfCancellationRequested();
        _ = Parse(json);
        Directory.CreateDirectory(DirectoryPath);
        var destination = Path.Combine(DirectoryPath, name);
        var temporary = Path.Combine(DirectoryPath, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporary, json);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            return destination;
        }
        finally { File.Delete(temporary); }
    }

    private static string ReadJson(string path) =>
        BoundedFile.ReadAllText(path, BoundedFile.MaximumOpticalDocumentBytes, "膜层文件");

    public static CoatingDefinition ReadFile(string path) => Parse(ReadJson(path));

    private static CoatingDefinition Parse(string json)
    {
        if (CoatingResponseTable.Read(json) is not { } table) return FromDesign(ExperimentStore.ReadDesign(json));
        var nm = table.Rows.Select(r => r.WavelengthNm).ToArray();
        return new(table.Name, "单角度功率表", [], new(nm[0], nm[^1], nm[^1] - nm[0], [table.AngleDegrees]),
            (nm[0] + nm[^1]) / 2, (_, _) => new(table.Name, table.Power), NativeNm: nm);
    }

    private static CoatingDefinition FromDesign(Experiment design, bool visibleBand = false)
    {
        var materials = design.Materials.ToDictionary(m => m.Id, m => m.Name);
        var back = design.Duplex?.Evaluate == CoatingEvaluationSurface.Back;
        var plate = design.Duplex?.Evaluate == CoatingEvaluationSurface.WholePlate
            || design.Duplex is null && design.StackGeometry?.IncludeBackSurface == true;
        var films = new List<LibraryFilm>();
        void AddFilms(string side, IEnumerable<FilmLayer> layers) => films.AddRange(layers.Select((l, i) =>
            new LibraryFilm(side, i + 1, materials[l.MaterialId], l.ThicknessNm)));
        if (!back) AddFilms("正面", design.Layers);
        if (back || plate) AddFilms("背面", design.EffectiveBackLayers);
        var media = $"{materials[back ? design.StackGeometry!.ExitMediumId : design.IncidentId]} → {materials[design.SubstrateId]}";
        if (plate) media += $" → {materials[design.StackGeometry!.ExitMediumId]}";
        var target = design.Target;
        var lo = target.MinimumNm;
        var hi = target.MaximumNm;
        if (visibleBand)
        {
            // Lab examples have placeholder merit targets. Show their supported visible band.
            var lower = Math.Max(400, design.Materials.Max(m => m.MinimumNm));
            var upper = Math.Min(700, design.Materials.Min(m => m.MaximumNm));
            if (lower < upper) (lo, hi) = (lower, upper);
        }
        return new(design.Name, media, films.ToArray(), Defaults(lo, hi, target.AngleDegrees),
            Math.Clamp(target.CenterNm, lo, hi), (a, b) => DesignService.SurfaceResponse(design, a, b), design);
    }

    private static AnalysisSpectrumOptions Defaults(double lo, double hi, double angle = 0) =>
        new(lo, hi, Math.Max((hi - lo) / 2000, Math.Min(1, (hi - lo) / 200)), [angle]);

    private static CoatingDefinition FromProject(ProjectCoating item, IReadOnlyList<double> systemNm)
    {
        if (item.Open is null) throw new InvalidDataException(item.Description);
        var response = item.Open();
        var films = item.Layers?.Select((l, i) => new LibraryFilm("表面", i + 1, l.Material.Name,
            l.ThicknessNanometers * l.Adjustment.Multiplier, l.Adjustment.IndexOffset, l.Adjustment.ExtinctionOffset)).ToArray() ?? [];
        var lines = item.DiscreteNm;
        var lo = lines?[0] ?? Math.Min(400, systemNm.DefaultIfEmpty(400).Min());
        var hi = lines?[^1] ?? Math.Max(700, systemNm.DefaultIfEmpty(700).Max());
        if (lo == hi) { lo *= .99; hi *= 1.01; }
        return new(item.Name, item.Description, films, Defaults(lo, hi), lines?[0] ?? 550, (_, _) => response,
            NativeNm: lines, Discrete: lines is not null, ConstantPower: item.ConstantPower, OpaqueMirror: response.OpaqueMirror);
    }
}
