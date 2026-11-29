using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.FileIO;

/// <summary>A portable source document when some native NSC physics is unavailable.</summary>
public sealed partial class ZemaxNscSource
{
    public ZemaxNscSource(string fileName, string originalFileBase64, IReadOnlyList<ZemaxNscDiagnostic> blockers,
        IReadOnlyDictionary<string, string>? assetContents = null)
    {
        if (string.IsNullOrWhiteSpace(fileName) || originalFileBase64 is null ||
            originalFileBase64.Length > 4 * ((ZemaxNonSequentialReader.MaximumInputBytes + 2) / 3))
            throw new InvalidDataException("无效的非序列源文件。");
        var bytes = Convert.FromBase64String(originalFileBase64);
        if (bytes.Length > ZemaxNonSequentialReader.MaximumInputBytes) throw new InvalidDataException("非序列源文件过大。");
        FileName = Path.GetFileName(fileName);
        OriginalFileBase64 = originalFileBase64;
        if (blockers is null || blockers.Count == 0 || blockers.Any(d => d is null || !d.Blocking))
            throw new InvalidDataException("非序列源文件缺少追迹限制记录。");
        Blockers = Array.AsReadOnly(blockers.ToArray());
        Sha256 = Convert.ToHexString(SHA256.HashData(bytes));
        var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var (name, encoded) in assetContents ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name != Path.GetFileName(name)
                || encoded is null || (total += encoded.Length) > (4L * ZemaxNonSequentialReader.MaximumInputBytes / 3 + 4096)
                || resources.Count >= 1024 || !resources.TryAdd(name, encoded))
                throw new InvalidDataException("无效的内嵌非序列资源。");
            _ = Convert.FromBase64String(encoded);
        }
        AssetContents = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(resources);
        Text = ZemaxZmxReader.Decode(bytes);
        Design = ZemaxNonSequentialReader.ParseCore(Text, FileName, null, bytes, default, recordsOnly: true);
        if (!Design.CanOpenSource)
            throw new InvalidDataException("非序列源文件缺少对象或导入状态。");
    }

    public ZemaxZmxImportResult BuildMixedSystem()
    {
        if (Design.Mode != "SEQ") throw new InvalidOperationException("该文件没有顺序入射与出射端口。");
        var result = ZemaxZmxReader.ImportConfigurationSet(Text, embeddedAssets: AssetContents);
        foreach (var (optic, indices) in result.Configurations.Zip(result.SourceSurfaceNumbers))
        {
            foreach (var group in Design.Objects.GroupBy(o => o.Surface))
            {
                var index = indices.ToList().IndexOf(group.Key);
                if (index < 0 || optic.SurfaceGroup.Items[index].Geometry is not Geometries.MixedGroupGeometry)
                    throw new NotSupportedException(index >= 0 && optic.SurfaceGroup.Items[index].Geometry is Geometries.INonComputableGeometry unsupported
                        ? $"表面 {group.Key}：{unsupported.BlockingReason}"
                        : $"表面 {group.Key} 的非序列组尚不能整机追迹（{string.Join(", ", group.Select(o => o.Type).Distinct())}）。");
            }
        }
        return result;
    }

    public string FileName { get; }
    public string OriginalFileBase64 { get; }
    public IReadOnlyList<ZemaxNscDiagnostic> Blockers { get; }
    public IReadOnlyDictionary<string, string> AssetContents { get; }
    [JsonIgnore] public string Text { get; }
    [JsonIgnore] public string Sha256 { get; }
    [JsonIgnore] public ZemaxNscImportResult Design { get; }
}
