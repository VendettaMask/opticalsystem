using System.Globalization;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Core.Tolerancing;

/// <summary>Immutable STAT 3 table. Only the file name and table text are serialized.</summary>
public sealed class UserDefinedDistribution : IEquatable<UserDefinedDistribution>
{
    private const int MaxBytes = 32 * 1024;
    private readonly double[] _x;
    private readonly double[] _cdf;
    public string Name { get; }
    public string Data { get; }

    public UserDefinedDistribution(string name, string data)
    {
        CheckName(name);
        if (string.IsNullOrWhiteSpace(data) || data.Length > MaxBytes)
            throw new ArgumentException("UDD 概率表为空或过长。");
        Name = name;
        Data = data;
        var points = new List<double>();
        var weights = new List<double>();
        using var reader = new StringReader(data);
        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length != 2 || !Number(tokens[0], out var x) || !Number(tokens[1], out var weight)
                || x < 0 || x > 1 || weight < 0 || (points.Count > 0 && x <= points[^1]))
                throw new ArgumentException($"{name} 第 {lineNumber} 行无效，要求两列有限数值，X 在 [0,1] 内严格递增，权重非负。");
            if (points.Count == 200) throw new ArgumentException($"{name} 不能超过 200 个点。");
            points.Add(x);
            weights.Add(weight);
        }
        if (points.Count < 2 || points[0] != 0 || points[^1] != 1)
            throw new ArgumentException($"{name} 须从 X=0 开始，至 X=1 结束。");
        var scale = weights.Max();
        if (scale == 0) throw new ArgumentException($"{name} 至少需要一个正权重。");
        _x = points.ToArray();
        _cdf = new double[_x.Length];
        // Integrate each interval by the trapezoid rule. Normalize before summing to avoid overflow.
        for (int i = 1; i < _x.Length; i++)
            _cdf[i] = _cdf[i - 1] + (_x[i] - _x[i - 1]) * (weights[i - 1] / scale + weights[i] / scale);
        if (!(_cdf[^1] > 0)) throw new ArgumentException($"{name} 的概率积分为零。");
        for (int i = 1; i < _cdf.Length; i++) _cdf[i] /= _cdf[^1];
    }

    private static bool Number(string token, out double value) =>
        double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static void CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length is <= 4 or > 255
            || name.IndexOfAny(['/', '\\', ':', '"', '*', '?', '<', '>', '|']) >= 0 || name.Any(char.IsControl)
            || !name.EndsWith(".udd", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("STAT 3 的备注须为带 .UDD 扩展名的文件名，不含路径。");
    }

    public static UserDefinedDistribution Load(string name, string? designDirectory = null)
    {
        CheckName(name);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string?[] folders = [designDirectory, designDirectory is null ? null : Path.Combine(designDirectory, "Tolerance"),
            documents.Length == 0 ? null : Path.Combine(documents, "Zemax", "Tolerance")];
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) continue;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException($"UDD 概率表不能使用链接文件 {name}。");
                return new(name, BoundedFile.ReadAllText(path, MaxBytes, "UDD"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new ArgumentException($"无法读取 {name}，请检查文件和编码。", e);
            }
        }
        throw new ArgumentException($"找不到 {name}，请将文件放在镜头同目录、其 Tolerance 子目录或文档中的 Zemax/Tolerance 目录。");
    }

    internal double Quantile(double probability)
    {
        // The recorded STAT 3 samples are uniform inside each cumulative-mass interval.
        // Upper bound skips flat CDF intervals, including a leading zero-weight plateau.
        int low = 0, high = _cdf.Length - 1;
        while (high - low > 1)
        {
            var mid = (low + high) / 2;
            if (_cdf[mid] <= probability) low = mid;
            else high = mid;
        }
        return double.Lerp(_x[low], _x[high], (probability - _cdf[low]) / (_cdf[high] - _cdf[low]));
    }

    public bool Equals(UserDefinedDistribution? other) => other is not null && Name == other.Name && Data == other.Data;
    public override bool Equals(object? obj) => Equals(obj as UserDefinedDistribution);
    public override int GetHashCode() => HashCode.Combine(Name, Data);
}
