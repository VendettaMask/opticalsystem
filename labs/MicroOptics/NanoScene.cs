using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.MicroOptics;

// Coordinates are in nm. The substrate's top surface defines z = 0.
public enum NanoShape { Cylinder, Box, Prism, Ellipsoid, Voxels, Cone, Wedge }
public enum NanoOperation { Union, Difference, Intersection }
public readonly record struct NanoVertex(double X, double Y);
public enum NanoMaterial { Titania, Silica, Silicon, SiliconNitride }

public sealed record NanoStructure(string Name, NanoShape Shape, NanoMaterial Material,
    double Radius, double Width, double Length, double Height, double PitchX, double PitchY,
    int CountX, int CountY, double X, double Y, double Z)
{
    public static NanoStructure Pillars => new("纳米柱阵列", NanoShape.Cylinder, NanoMaterial.Titania,
        95, 190, 190, 600, 300, 300, 7, 7, 0, 0, 300);

    public double CenterX(int i) => X + (i - (CountX - 1) * .5) * PitchX;
    public double CenterY(int j) => Y + (j - (CountY - 1) * .5) * PitchY;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public NanoOperation Operation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoVertex[]? Vertices { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoxelMask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TopRadius { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? WedgeDegrees { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double WedgeStartDegrees { get; init; }

    // Convert a stack of binary XY sections to libctl block components.
    // Layers grow along Z. The top row of a section is the +Y edge.
    public IEnumerable<NanoStructure> Parts()
    {
        if (Shape != NanoShape.Voxels) { yield return this; yield break; }
        const string invalid = "体素各层须为等大的 0、1 矩阵，层间空一行，至少含一个 1。";
        if (VoxelMask is not { Length: > 0 and <= 65536 }) throw new InvalidDataException(invalid);
        var layers = VoxelMask.Trim().ReplaceLineEndings("\n").Split("\n\n")
            .Select(l => l.Split('\n', StringSplitOptions.TrimEntries)).ToArray();
        int nx = layers[0][0].Length, ny = layers[0].Length, nz = layers.Length;
        if (nx == 0 || !VoxelMask.Contains('1') || layers.Any(l => l.Length != ny ||
            l.Any(row => row.Length != nx || row.Any(c => c is not ('0' or '1')))))
            throw new InvalidDataException(invalid);
        double dx = Width / nx, dy = Length / ny, dz = Height / nz;
        for (int k = 0; k < nz; k++)
        for (int j = 0; j < ny; j++)
        for (int i = 0; i < nx; i++)
            if (layers[k][j][i] == '1')
                yield return this with
                {
                    Shape = NanoShape.Box, VoxelMask = null, Width = dx, Length = dy, Height = dz,
                    X = X + (i - (nx - 1) * .5) * dx, Y = Y + ((ny - 1) * .5 - j) * dy,
                    Z = Z + (k - (nz - 1) * .5) * dz
                };
    }
    [JsonIgnore] public bool Radial => Shape is NanoShape.Cylinder or NanoShape.Cone or NanoShape.Wedge;
    [JsonIgnore] public double SizeX => Radial ? 2 * Math.Max(Radius, TopRadius ?? 0) :
        Shape == NanoShape.Prism && Vertices is { Length: > 0 } ? Vertices.Max(p => p.X) - Vertices.Min(p => p.X) : Width;
    [JsonIgnore] public double SizeY => Radial ? SizeX :
        Shape == NanoShape.Prism && Vertices is { Length: > 0 } ? Vertices.Max(p => p.Y) - Vertices.Min(p => p.Y) : Length;
    internal bool FiniteOnly => Shape is not (NanoShape.Box or NanoShape.Cylinder) || Operation != NanoOperation.Union;

    internal void Check()
    {
        if ((Shape == NanoShape.Cone) != TopRadius.HasValue ||
            TopRadius is double top && !(top >= 0 && top <= 1e9 && (top > 0 || Radius > 0)) ||
            (Shape == NanoShape.Wedge) != WedgeDegrees.HasValue ||
            WedgeDegrees is double angle && !(Math.Abs(angle) is > 0 and <= 360) ||
            !double.IsFinite(WedgeStartDegrees) || Math.Abs(WedgeStartDegrees) > 360 ||
            Shape != NanoShape.Wedge && WedgeStartDegrees != 0)
            throw new InvalidDataException("请检查圆台半径和扇形角度。");
        if (!Enum.IsDefined(Operation) || (Shape == NanoShape.Prism) != (Vertices != null) ||
            (Shape == NanoShape.Voxels) != (VoxelMask != null))
            throw new InvalidDataException("请检查布尔运算和棱柱顶点。");
        if (Vertices is { } points)
        {
            if (points.Length is < 3 or > 256 || points.Where((p, i) =>
                    !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1e9 || Math.Abs(p.Y) > 1e9 ||
                    p == points[(i + 1) % points.Length]).Any() || points.All(p =>
                    (p.X - points[0].X) * (points[1].Y - points[0].Y) ==
                    (p.Y - points[0].Y) * (points[1].X - points[0].X)))
                throw new InvalidDataException("棱柱需要不共线的顶点，相邻点不能相同。");
        }
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || !Enum.IsDefined(Shape) || !Enum.IsDefined(Material))
            throw new InvalidDataException("请检查结构名称、形状及材料。");
        if (!NanoScene.Positive(Shape == NanoShape.Cone && Radius == 0 ? 1 : Radius, Width, Length, Height, PitchX, PitchY) ||
            new[] { X, Y, Z }.Any(v => !double.IsFinite(v) || Math.Abs(v) > 1e9))
            throw new InvalidDataException("尺寸和周期须为正，坐标须在有效范围内。");
        if (CountX is < 1 or > 100 || CountY is < 1 or > 100)
            throw new InvalidDataException("每个方向的数量须为 1 到 100。");
        if ((CountX > 1 && SizeX > PitchX) || (CountY > 1 && SizeY > PitchY))
            throw new InvalidDataException("相邻单元重叠，请增大周期或减小单元尺寸。");
    }
}

public sealed record NanoBlochBand(int FirstNm, int LastNm, bool AutoExtend = true);

// Meep v1.25.0 scheme/meep.scm.in: pml with the default u^2 profile.
// Thickness is physical and is held fixed across mesh refinements.
public sealed record NanoPmlOptions(double ThicknessNm, double AsymptoticReflection = 1e-15, double MeanStretch = 1)
{
    internal void Validate()
    {
        if (!NanoScene.Positive(ThicknessNm) || !(AsymptoticReflection is > 0 and < 1) ||
            !double.IsFinite(MeanStretch) || MeanStretch < 1 || !double.IsFinite(4 * (MeanStretch - 1)))
            throw new InvalidDataException("PML 厚度须为正数，渐近反射系数须在 0 和 1 之间，平均拉伸须不小于 1。");
    }
}

public sealed record NanoScene(NanoStructure[] Structures, double BaseX, double BaseY, double Thickness,
    NanoMaterial BaseMaterial, double SourceZ, double MonitorZ, double Margin, double MeshStep, double Wavelength)
{
    public string Name { get; init; } = "超表面单元阵列";
    public NanoSolver Solver { get; init; } = NanoSolver.Rcwa;
    public int FourierOrder { get; init; } = NanoSpectrumSolver.DefaultOrder;
    public bool AutoMesh { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SubpixelInterfaces { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckMesh { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoPmlOptions? Pml { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoFiniteDomain? Finite { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoFieldMonitor? FieldMonitor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoFieldMonitor[]? AdditionalMonitors { get; init; }
    [JsonIgnore] public IEnumerable<NanoFieldMonitor> Monitors =>
        FieldMonitor == null ? [] : (AdditionalMonitors ?? []).Prepend(FieldMonitor);
    // Null keeps the full 450-750 nm range recorded by earlier projects.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoBlochBand? BlochBand { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoPrecisionBand? Precision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NanoS4Options? S4 { get; init; }
    [JsonIgnore] public NanoS4Options RcwaOptions => Precision?.CircularNormals == true
        ? new(NanoS4Form.Normal) : S4 ?? new();
    [JsonIgnore] public bool UsesBloch => UsesFrequencyMaterial || IncidenceDegrees != 0;
    internal bool UsesFrequencyMaterial => BlochBand != null || Precision != null || SubpixelInterfaces;
    public double TimeWindowFs { get; init; } = 600;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? GaussianWidthFs { get; init; }
    public double IncidenceDegrees { get; init; }
    public double AzimuthDegrees { get; init; }
    public NanoDetector TransmittedDetector { get; init; } = new();
    public NanoDetector ReflectedDetector { get; init; } = new();

    [JsonIgnore] public NanoDirection Incident => NanoDirection.FromAngles(IncidenceDegrees, AzimuthDegrees);
    internal bool UniformX => Structures.All(s => s.Shape == NanoShape.Box && s.Width == s.PitchX);
    internal bool UniformY => Structures.All(s => s.Shape == NanoShape.Box && s.Length == s.PitchY);
    [JsonIgnore] public int MaxFourierOrder => UniformX != UniformY ? 25 : 5;

    internal void CheckOrder(int order)
    {
        if (order < 1 || order > MaxFourierOrder)
            throw new InvalidDataException(MaxFourierOrder == 25
                ? "一维光栅的 RCWA 傅里叶阶数须为 1 到 25。" : "RCWA 傅里叶阶数须为 1 到 5。");
    }

    public static NanoScene Example => new([NanoStructure.Pillars], 2400, 2400, 300,
        NanoMaterial.Silica, 1080, 850, 120, 20, 600)
    { AutoMesh = true };

    internal static bool Positive(params double[] numbers) =>
        numbers.All(v => double.IsFinite(v) && v is > 0 and <= 1e9);

    public NanoScene Validate()
    {
        Precision?.Validate();
        S4?.Validate();
        Pml?.Validate();
        if (AdditionalMonitors != null && (FieldMonitor == null || AdditionalMonitors.Length is < 1 or > 15))
            throw new InvalidDataException("请设置 1 到 16 个场监视器。");
        foreach (var monitor in Monitors)
        {
            if (monitor == null) throw new InvalidDataException("请设置 1 到 16 个场监视器。");
            monitor.Validate();
        }
        Finite?.Validate(this);
        if (Precision?.CircularNormals == true && S4 != null)
            throw new InvalidDataException("请检查 S4 分解选项、分辨率和 Lanczos 参数。");
        if (BlochBand is { } band && (band.FirstNm < NanoSpectrumSolver.FirstNm ||
            band.LastNm > NanoSpectrumSolver.LastNm || band.FirstNm > band.LastNm))
            throw new InvalidDataException("Bloch FDTD 波段须为 450–750 nm 内的递增整数，单点可填相同波长。");
        if (!double.IsFinite(IncidenceDegrees) || Math.Abs(IncidenceDegrees) >= 90)
            throw new InvalidDataException("入射角必须在 −90° 与 90° 之间。");
        if (!double.IsFinite(AzimuthDegrees) || Math.Abs(AzimuthDegrees) > 360)
            throw new InvalidDataException("方位角须在 −360° 到 360° 之间。");
        if (TransmittedDetector is not { Valid: true } || ReflectedDetector is not { Valid: true })
            throw new InvalidDataException("探测倾角和接收半角须在 0° 到 90° 之间，方位角须在 −360° 到 360° 之间。");
        if (GaussianWidthFs is { } width && (!double.IsFinite(width) || width <= 0))
            throw new InvalidDataException("高斯脉冲宽度须为正数。");
        if (!double.IsFinite(TimeWindowFs) || TimeWindowFs is < 100 or > 3000)
            throw new InvalidDataException("FDTD 采样时长须为 100 到 3000 fs。");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 96 || Structures == null || Structures.Length > 64 ||
            !Enum.IsDefined(BaseMaterial) || !Enum.IsDefined(Solver) ||
            !Positive(BaseX, BaseY, Thickness, SourceZ, MonitorZ, Margin, MeshStep, Wavelength))
            throw new InvalidDataException("请检查基底、光源、监视器与仿真区域参数。");
        long cells = 0;
        foreach (var obj in Structures)
        {
            if (obj is null) throw new InvalidDataException("请检查结构名称、形状及材料。");
            obj.Check();
            if (obj.FiniteOnly && Finite == null)
                throw new InvalidDataException("棱柱、椭球和布尔运算仅适用于有限器件。");
            cells += (long)obj.CountX * obj.CountY * obj.Parts().Count();
        }
        CheckOrder(FourierOrder);
        if (cells > 4096) throw new InvalidDataException("当前预览最多显示 4096 个单元。");
        return this;
    }

    public NanoScene WithMonitors(IReadOnlyList<NanoFieldMonitor> monitors)
    {
        if (Monitors.SequenceEqual(monitors)) return this;
        return (this with
        {
            FieldMonitor = monitors.FirstOrDefault(),
            AdditionalMonitors = monitors.Count < 2 ? null : monitors.Skip(1).ToArray()
        }).Validate();
    }

    public NanoScene WithSources(IReadOnlyList<NanoExcitation> sources)
    {
        if (Finite == null || sources.Count == 0) throw new InvalidDataException("请设置 1 到 16 个光源。");
        if (Finite.Sources(this).SequenceEqual(sources)) return this;
        var first = sources[0];
        return (this with
        {
            Wavelength = first.WavelengthNm, GaussianWidthFs = first.GaussianWidthFs,
            Finite = Finite with
            {
                Dipole = first.Dipole, Source = first.Profile,
                AdditionalSources = sources.Count == 1 ? null : sources.Skip(1).ToArray()
            }
        }).Validate();
    }

    public NanoScene WithStructures(NanoStructure[] items)
    {
        var next = this with { Structures = items };
        // A second periodic axis turns a linear harmonic list into a square basis.
        if (FourierOrder > 5 && MaxFourierOrder == 25 && next.MaxFourierOrder == 5)
            next = next with { FourierOrder = 5 };
        if (Precision is { CircularNormals: true } band && !NanoPrecisionBand.SupportsCircularNormals(next))
            next = next with { Precision = band with { CircularNormals = false } };
        return next.Validate();
    }

    public NanoScene Replace(int index, NanoStructure structure)
    {
        var items = Structures.ToArray();
        items[index] = structure;
        return WithStructures(items);
    }
}

public static partial class NanoSceneFile
{
    private sealed record FileData(string Format, NanoScene Scene)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SavedResults? Results { get; init; }
    }
    private const string StandardFormat = "micro-optics-scene-v4";
    private const string PrecisionFormat = "micro-optics-scene-v5";
    private const string S4Format = "micro-optics-scene-v6";
    private const string PmlFormat = "micro-optics-scene-v7";
    private const string FieldFormat = "micro-optics-scene-v8";
    private const string TraceFormat = "micro-optics-scene-v9";
    private const string PulseFormat = "micro-optics-scene-v10";
    private const string FiniteFormat = "micro-optics-scene-v11";
    private const string MagneticFormat = "micro-optics-scene-v12";
    private const string ExtendedFormat = "micro-optics-scene-v13";
    private const string MultipleFormat = "micro-optics-scene-v14";
    private const string AdvancedFormat = "micro-optics-scene-v15";
    private const string MediaFormat = "micro-optics-scene-v16";
    private const int Limit = 256 * 1024;
    private static long SceneLimit(string format) =>
        format == MediaFormat ? BoundedApplicationFile.MaximumExportBytes : Limit;

    public static string FormatParameters<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T ReadParameters<T>(string? text) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(text ?? "", Options) ?? throw new JsonException(); }
        catch (JsonException e)
        {
            throw new InvalidDataException($"JSON · {e.Path} · {(e.LineNumber ?? 0)+1} / {(e.BytePositionInLine ?? 0)+1}", e);
        }
    }
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        Converters = { new ComplexPair(), new JsonStringEnumConverter<NanoShape>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoOperation>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoSolver>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoS4Form>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoFieldPlane>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoFieldComponent>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoMaterial>(allowIntegerValues: false) }
    };

    private static string FormatFor(NanoScene scene) => scene switch
    {
        { Finite.Boundaries: not null } or { Finite.Media: not null } or { Finite.Radiation.CenteredFlux: true } or
        { Finite.Radiation.EnergyVolume: not null } or { Finite.SolveCw.EigenSearch: not null } => MediaFormat,
        _ when scene.Finite?.Sources(scene).Any(s => s?.Profile is { Beam: not null } or
            { Amplitudes: not null } or { Current: not null }) == true => MediaFormat,
        { Finite.Radiation: not null } or { Finite.Nonlinearity: not null } or { Finite: not null, SubpixelInterfaces: true } => AdvancedFormat,
        { Finite.SolveCw: not null } or { Finite.Threads: not null } => AdvancedFormat,
        _ when scene.Finite?.Sources(scene).Any(s => s?.Profile?.VacuumMode == true) == true => AdvancedFormat,
        _ when scene.Monitors.Any(m => m?.Probe?.Resonance != null) => AdvancedFormat,
        { Structures: { } solids } when solids.Any(o => o?.Shape is NanoShape.Cone or NanoShape.Wedge) => AdvancedFormat,
        { AdditionalMonitors: not null } or { Finite.AdditionalSources: not null } => MultipleFormat,
        { Structures: { } shapes } when shapes.Any(o => o?.Shape == NanoShape.Voxels) => MultipleFormat,
        { FieldMonitor.Section: not null } or { Finite.Source: not null } or { Finite.VerifyMesh: true } => ExtendedFormat,
        { Structures: { } items } when items.Any(o => o?.FiniteOnly == true) => ExtendedFormat,
        { Finite.Dipole.IsMagnetic: true } => MagneticFormat,
        { Finite: not null } => FiniteFormat,
        { GaussianWidthFs: not null } => PulseFormat,
        { FieldMonitor.Probe: not null } => TraceFormat,
        { FieldMonitor: not null } => FieldFormat,
        { Pml: not null } => PmlFormat,
        { S4: not null } => S4Format,
        { Precision: not null } => PrecisionFormat,
        _ => StandardFormat
    };

    public static Task SaveAsync(string path, NanoScene scene) =>
        BoundedApplicationFile.WriteAllTextAtomicAsync(path, JsonSerializer.Serialize(
            new FileData(FormatFor(scene), scene.Validate()), Options), SceneLimit(FormatFor(scene)), "Micro optics JSON");

    public static async Task<NanoScene> LoadAsync(string path) => (await LoadProjectAsync(path)).Scene;
}
