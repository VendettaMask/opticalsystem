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

public sealed record NanoScene(NanoStructure[] Structures, double BaseX, double BaseY, double Thickness,
    NanoMaterial BaseMaterial, double SourceZ, double MonitorZ, double Margin, double MeshStep, double Wavelength)
{
    public static NanoScene Example => new([NanoStructure.Pillars], 2400, 2400, 300,
        NanoMaterial.Silica, 1080, 850, 120, 20, 600);

    internal static bool Positive(params double[] numbers) =>
        numbers.All(v => double.IsFinite(v) && v is > 0 and <= 1e9);

    public NanoScene Validate()
    {
        if (Structures == null || Structures.Length > 64 || !Enum.IsDefined(BaseMaterial) ||
            !Positive(BaseX, BaseY, Thickness, SourceZ, MonitorZ, Margin, MeshStep, Wavelength))
            throw new InvalidDataException("请检查基底、光源、监视器与仿真区域参数。");
        int cells = 0;
        foreach (var obj in Structures)
        {
            if (obj is null) throw new InvalidDataException("请检查结构名称、形状及材料。");
            obj.Check();
            cells += obj.CountX * obj.CountY;
        }
        if (cells > 4096) throw new InvalidDataException("当前预览最多显示 4096 个单元。");
        return this;
    }

    public NanoScene Replace(int index, NanoStructure structure)
    {
        var items = Structures.ToArray();
        items[index] = structure;
        return (this with { Structures = items }).Validate();
    }
}

public static class NanoSceneFile
{
    private sealed record FileData(string Format, NanoScene Scene);
    private const string FormatId = "micro-optics-scene-v1";
    private const int Limit = 256 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter<NanoShape>(allowIntegerValues: false),
            new JsonStringEnumConverter<NanoMaterial>(allowIntegerValues: false) }
    };

    public static Task SaveAsync(string path, NanoScene scene) =>
        BoundedApplicationFile.WriteAllTextAtomicAsync(path, JsonSerializer.Serialize(
            new FileData(FormatId, scene.Validate()), Options), Limit, "Micro optics JSON");

    public static async Task<NanoScene> LoadAsync(string path)
    {
        var text = await BoundedApplicationFile.ReadAllTextAsync(path, Limit, "Micro optics JSON");
        try
        {
            var data = JsonSerializer.Deserialize<FileData>(text, Options);
            if (data is not { Format: FormatId, Scene: not null }) throw new JsonException();
            return data.Scene.Validate();
        }
        catch (JsonException e) { throw new InvalidDataException("微纳工程文件无效或版本不受支持。", e); }
    }
}
