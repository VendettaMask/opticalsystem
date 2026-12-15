using System.Security.Cryptography;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private sealed record AbgCatalog(string Name, string Sha256, Dictionary<string, List<List<string>>> Profiles);

    private static AbgCatalog ReadAbgCatalog(List<ZemaxNscRecord> records, string? assetDirectory)
    {
        var names = records.Where(r => r.Keyword == "COFN").Select(r =>
            r.Values.ElementAtOrDefault(r.Values.FirstOrDefault() == "QF" ? 3 : 2))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names is not [string name] || !name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)
            || name.Length > 255 || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new InvalidDataException("ABg 散射需要唯一有效的 COFN 数据目录文件名。");
        try
        {
            var path = FindAsset(assetDirectory, name, catalogFolder: "ABg_Data");
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (path is null && assetDirectory is not null && !string.IsNullOrWhiteSpace(documents))
            {
                var local = Path.Combine(documents, "Zemax", "ABg_Data", name);
                if (File.Exists(local)) path = local;
            }
            if (path is null) throw new InvalidDataException($"未找到 ABg 数据文件 {name}，请将其放入设计目录或 ABg_Data 子目录。");
            var bytes = BoundedFile.ReadAllBytes(path, BoundedFile.MaximumSettingsBytes, "ABg");
            var profiles = new Dictionary<string, List<List<string>>>(StringComparer.OrdinalIgnoreCase);
            List<List<string>>? active = null;
            foreach (var line in ZemaxZmxReader.Decode(bytes).Split('\n'))
            {
                var fields = Tokens(line.Split('!', 2)[0]);
                if (fields.Count == 0) continue;
                if (fields is ["NM", var profile])
                {
                    if (!profiles.TryAdd(profile, active = []))
                        throw new InvalidDataException($"ABg 数据文件中的名称重复：{profile}。");
                }
                else if (active is null) throw new InvalidDataException("ABg 数据文件缺少 NM 标题。");
                else active.Add(fields);
            }
            return new(name, Convert.ToHexString(SHA256.HashData(bytes)), profiles);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"读取 ABg 数据文件 {name} 失败。", e);
        }
    }

    private static (NonSequentialAbgScattering? Model, HashSet<ZemaxNscRecord> Rows) MapAbgScattering(
        string type, ZemaxNscRecord[] rows, bool pureNonSequential, Lazy<AbgCatalog> catalog)
    {
        if (!pureNonSequential || type is not ("NSC_RECT" or "NSC_SSUR" or "NSC_ANNU" or "NSC_ELLI" or "NSC_SPHE")
            || rows.Single(r => r.Keyword == "NSOP").Values.ElementAtOrDefault(6) != "MIRROR")
            return (null, []);
        var config = rows.SingleOrDefault(r => r.Keyword == "NSCS"
            && r.Values is ["2", "0", "3", _, _, _, _, _, _, _]);
        if (config is null || Number(config.Values[3]) != 0 || Number(config.Values[4]) != 0
            || config.Values.Skip(6).Any(x => Number(x) != 0)) return (null, []);
        var profile = rows.SingleOrDefault(r => r.Keyword == "NSCS" && r.Values is ["5", "0", "_NONE_", _, _]);
        if (profile is null || !profile.Values[3].Equals(profile.Values[4], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("ABg 镜面需要明确且一致的面散射数据名。");
        var name = profile.Values[3];
        var data = catalog.Value;
        if (!data.Profiles.TryGetValue(name, out var entries))
            throw new InvalidDataException($"ABg 文件 {data.Name} 中没有 {name} 数据。");
        if (entries.Count is < 2 or > 1025 || entries[0] is not ["WV", var wave])
            throw new InvalidDataException($"ABg 数据 {name} 缺少参考波长或角度数据。");
        var angles = new List<NonSequentialAbgRow>();
        foreach (var fields in entries.Skip(1))
        {
            if (fields is not ["DT", var index, var angle, var a, var b, var g] || Integer(index) != angles.Count)
                throw new InvalidDataException($"ABg 数据 {name} 的 DT 记录不完整。");
            angles.Add(new(Number(angle), Number(a), Number(b), Number(g)));
        }
        return (new(data.Name, data.Sha256, name, Number(wave), Integer(config.Values[5]), angles), [config, profile]);
    }
}
