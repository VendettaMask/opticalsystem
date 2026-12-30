using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.MicroOptics;

// Coordinates are in nm. The substrate's top surface defines z = 0.
public enum NanoShape { Cylinder, Box }
public enum NanoMaterial { Titania, Silica, Silicon, SiliconNitride }

public sealed record NanoStructure(string Name, NanoShape Shape, NanoMaterial Material,
    double Radius, double Width, double Length, double Height, double PitchX, double PitchY,
    int CountX, int CountY, double X, double Y, double Z)
{
    public static NanoStructure Pillars => new("纳米柱阵列", NanoShape.Cylinder, NanoMaterial.Titania,
        95, 190, 190, 600, 300, 300, 7, 7, 0, 0, 300);

    public double CenterX(int i) => X + (i - (CountX - 1) * .5) * PitchX;
    public double CenterY(int j) => Y + (j - (CountY - 1) * .5) * PitchY;
    [JsonIgnore] public double SizeX => Shape == NanoShape.Cylinder ? 2 * Radius : Width;
    [JsonIgnore] public double SizeY => Shape == NanoShape.Cylinder ? 2 * Radius : Length;

    internal void Check()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || !Enum.IsDefined(Shape) || !Enum.IsDefined(Material))
            throw new InvalidDataException("请检查结构名称、形状及材料。");
        if (!NanoScene.Positive(Radius, Width, Length, Height, PitchX, PitchY) ||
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
        FieldMonitor?.Validate();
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
        int cells = 0;
        foreach (var obj in Structures)
        {
            if (obj is null) throw new InvalidDataException("请检查结构名称、形状及材料。");
            obj.Check();
            cells += obj.CountX * obj.CountY;
        }
        CheckOrder(FourierOrder);
        if (cells > 4096) throw new InvalidDataException("当前预览最多显示 4096 个单元。");
        return this;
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

public static class NanoSceneFile
{
    private sealed record FileData(string Format, NanoScene Scene);
    private const string StandardFormat = "micro-optics-scene-v4";
    private const string PrecisionFormat = "micro-optics-scene-v5";
    private const string S4Format = "micro-optics-scene-v6";
    private const string PmlFormat = "micro-optics-scene-v7";
    private const string FieldFormat = "micro-optics-scene-v8";
    private const string TraceFormat = "micro-optics-scene-v9";
    private const string PulseFormat = "micro-optics-scene-v10";
    private const string FiniteFormat = "micro-optics-scene-v11";
    private const int Limit = 256 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter<NanoShape>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoSolver>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoS4Form>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoFieldPlane>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoFieldComponent>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoMaterial>(allowIntegerValues: false) }
    };

    private static string FormatFor(NanoScene scene) => scene switch
    {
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
            new FileData(FormatFor(scene), scene.Validate()), Options), Limit, "Micro optics JSON");

    public static async Task<NanoScene> LoadAsync(string path)
    {
        var text = await BoundedApplicationFile.ReadAllTextAsync(path, Limit, "Micro optics JSON");
        try
        {
            var data = JsonSerializer.Deserialize<FileData>(text, Options);
            if (data is not { Scene: not null }) throw new JsonException();
            bool legacy = data.Format is "micro-optics-scene-v3" or "micro-optics-scene-v2" or "micro-optics-scene-v1";
            var scene = data.Scene;
            if (FormatFor(scene) != (legacy ? StandardFormat : data.Format)) throw new JsonException();
            return (legacy ? scene with { AutoMesh = false } : scene).Validate();
        }
        catch (JsonException e) { throw new InvalidDataException("微纳工程文件无效或版本不受支持。", e); }
    }
}
