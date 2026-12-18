using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Immutable, embedded flux-only ray set. The header's descriptive
/// transform and total flux do not modify the actual records.</summary>
public sealed class RayFileData
{
    public const int MaximumBytes = 16 * 1024 * 1024;
    public readonly record struct Entry(Vector3D Position, Vector3D Direction, double Flux);
    private readonly Entry[] _rows;
    public string FileName { get; }
    public string ContentBase64 { get; }
    [JsonIgnore] public int Count => _rows.Length;
    [JsonIgnore] public double MeanFlux { get; }
    public Entry this[int index] => _rows[index];
    // Descriptive DAT wavelength (µm). Scene tracing always uses the configured source spectrum.
    [JsonIgnore] public double? HeaderWavelengthNanometers { get; }

    [JsonConstructor]
    public RayFileData(string fileName, string contentBase64)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255 || fileName.Any(c => c < 32 || "/\\:".Contains(c))
            || string.IsNullOrEmpty(contentBase64) || contentBase64.Length > (MaximumBytes + 2) / 3 * 4)
            throw new InvalidDataException("光线文件名或内容长度无效。");
        FileName = fileName;
        ContentBase64 = contentBase64;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(contentBase64); }
        catch (FormatException e) { throw new InvalidDataException("光线文件编码无效。", e); }
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("光线文件超过读取限额。");
        if (bytes.AsSpan().Contains((byte)0))
        {
            _rows = Binary(bytes);
            var wave = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(116));
            if (float.IsFinite(wave) && wave > 0) HeaderWavelengthNanometers = wave * 1000d;
        }
        else _rows = Text(bytes);
        MeanFlux = _rows.Sum(r => r.Flux) / _rows.Length;
        if (!(MeanFlux > 0) || !double.IsFinite(MeanFlux)) throw new InvalidDataException("光线文件总通量无效。");
    }

    private static double Scale(int unit) => unit switch
    {
        0 => 1000,
        1 => 25.4,
        2 => 10,
        3 => 304.8,
        4 => 1,
        _ => throw new InvalidDataException("不支持的光线文件长度单位。")
    };

    private static Entry Create(double scale, ReadOnlySpan<double> v)
    {
        var p = scale * new Vector3D(v[0], v[1], v[2]);
        var u = new Vector3D(v[3], v[4], v[5]);
        if (!double.IsFinite(p.Length) || !double.IsFinite(u.Length) || u.Length == 0 || v[6] < 0 || !double.IsFinite(v[6]))
            throw new InvalidDataException("光线文件的位置、方向或通量无效。");
        return new(p, u / u.Length, v[6]);
    }

    private static Entry[] Binary(byte[] bytes)
    {
        int Int(int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
        const int header = 208, stride = 28;
        if (bytes.Length < header || Int(192) != 0 || Int(196) is not (0 or 1))
            throw new InvalidDataException("仅支持二进制 DAT 的独立通量记录，不能忽略逐光线波长。");
        int count = Int(4);
        if (count <= 0 || header + (long)count * stride != bytes.Length)
            throw new InvalidDataException("光线文件的声明数量与记录长度不符。");
        var scale = Scale(Int(136));
        var data = new Entry[count];
        Span<double> values = stackalloc double[7];
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < values.Length; j++)
                values[j] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(header + i * stride + 4 * j));
            data[i] = Create(scale, values);
        }
        return data;
    }

    private static Entry[] Text(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
        string[]? Row()
        {
            while (reader.ReadLine() is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('!'))
                    return line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            }
            return null;
        }
        if (Row() is not [var n, var units] || !int.TryParse(n, out var count) || count < 1 || count > 1_000_000
            || count > bytes.Length / 13 || !int.TryParse(units, out int unit))
            throw new InvalidDataException("光线文件头无效。");
        var scale = Scale(unit);
        var data = new Entry[count];
        Span<double> values = stackalloc double[7];
        for (int i = 0; i < count; i++)
        {
            if (Row() is not { Length: 7 } row) throw new InvalidDataException("每条光线应包含坐标、方向和通量共七项。");
            for (int j = 0; j < values.Length; j++)
                if (!double.TryParse(row[j], NumberStyles.Float, CultureInfo.InvariantCulture, out values[j]))
                    throw new InvalidDataException("无效的光线数值。");
            data[i] = Create(scale, values);
        }
        if (Row() is not null) throw new InvalidDataException("光线文件记录数量超出声明。");
        return data;
    }
}

/// <summary>Ray counts and radiant power are per rectangular array element.</summary>
public sealed record SourceFileParameters(
    RayFileData Data, bool Randomize = false, double PowerWatts = 1, int WavelengthNumber = 1,
    int LayoutRayCount = 1, int AnalysisRayCount = 1, double PrePropagation = 0,
    int Columns = 1, int Rows = 1, double PitchX = 0, double PitchY = 0)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    internal static SourceFileParameters Default() => new(new RayFileData("axial.dat",
        Convert.ToBase64String("1 4\n0 0 0 0 0 1 1\n"u8)));
    internal void Validate()
    {
        if (Data is null || Columns <= 0 || Rows <= 0 || AnalysisRayCount <= 0 || LayoutRayCount <= 0 || !double.IsFinite(PitchX) || !double.IsFinite(PitchY)
            || !double.IsFinite(PrePropagation) || LayoutRayCount > AnalysisRayCount || AnalysisRayCount > Data.Count
            || (long)Rows * Columns > NonSequentialDocument.MaximumAnalysisRaysPerSource / AnalysisRayCount)
            throw new InvalidDataException("文件光源的阵列、预传播、布局或分析射线数无效。");
    }

    internal Vector3D Offset(int cell) => new(((cell % Columns) - (Columns - 1) * .5) * PitchX, ((cell / Columns) - (Rows - 1) * .5) * PitchY, 0);

    internal int[]? Order(int count, int seed)
    {
        if (count > Data.Count) throw new InvalidOperationException("请求的射线数超过光线文件的记录数量。");
        if (!Randomize) return null;
        var order = Enumerable.Range(0, Data.Count).ToArray();
        new Random(seed).Shuffle(order);
        return order;
    }

    // A mathematical emitter has no refracting solid. Show its measured
    // launch envelope, including pre-propagation and the array extents.
    internal (Vector3D Center, Vector3D Size) Envelope()
    {
        var a = new Vector3D(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        var b = -a;
        for (int i = 0; i < Data.Count; i++)
        {
            var r = Data[i]; var p = r.Position + PrePropagation * r.Direction;
            a = new(Math.Min(p.X, a.X), Math.Min(p.Y, a.Y), Math.Min(p.Z, a.Z));
            b = new(Math.Max(p.X, b.X), Math.Max(p.Y, b.Y), Math.Max(p.Z, b.Z));
        }
        var width = b - a;
        return ((b + a) * .5, new(width.X + (Columns - 1) * Math.Abs(PitchX), width.Y + (Rows - 1) * Math.Abs(PitchY), width.Z));
    }
}
