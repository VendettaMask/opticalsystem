using System.Security.Cryptography;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

/// <summary>Immutable source of the native merit function and constraints. Independent of edited scene state.</summary>
public sealed class ZemaxNscOriginalDesign
{
    public string FileName { get; }
    public string OriginalFileBase64 { get; }
    public string Sha256 { get; }
    [JsonIgnore] public bool HasDormantCoatings { get; }
    [JsonIgnore] public IReadOnlyList<ZemaxNscRecord> MeritFunction { get; }
    internal string LensUnit { get; }
    internal string SourceUnit { get; }

    public Task ExportOriginalAsync(string path, CancellationToken cancellationToken = default) =>
        BoundedFile.WriteAllBytesAtomicAsync(path, Convert.FromBase64String(OriginalFileBase64),
            ZemaxNonSequentialReader.MaximumInputBytes, "ZMX", cancellationToken);

    public ZemaxNscOriginalDesign(string fileName, string originalFileBase64, string sha256)
    {
        const int max = ZemaxNonSequentialReader.MaximumInputBytes;
        if (string.IsNullOrWhiteSpace(fileName) || originalFileBase64 is null || originalFileBase64.Length > 4 * ((max + 2) / 3))
            throw new InvalidDataException("非序列设计快照无效。");
        var bytes = Convert.FromBase64String(originalFileBase64);
        if (bytes.Length > max || Convert.ToHexString(SHA256.HashData(bytes)) != sha256)
            throw new InvalidDataException("非序列设计快照校验失败。");
        FileName = Path.GetFileName(fileName);
        OriginalFileBase64 = originalFileBase64;
        Sha256 = sha256;
        var records = ZemaxNonSequentialReader.ParseCore(ZemaxZmxReader.Decode(bytes), FileName, null, bytes,
            default, recordsOnly: true);
        if (records.Mode != "NSC") throw new InvalidDataException("设计快照不是纯非序列文件。");
        MeritFunction = Array.AsReadOnly(ZemaxNonSequentialReader.MeritRows(records.Records));
        var units = records.Records.FirstOrDefault(r => r.Keyword == "UNIT")?.Values;
        LensUnit = units?.FirstOrDefault()?.ToUpperInvariant() ?? "MM";
        SourceUnit = units?.ElementAtOrDefault(2)?.ToUpperInvariant() ?? "W";
        // Derive this guard from the actual source, never from a user-editable cached Boolean.
        HasDormantCoatings = records.Records.Any(r => r.Keyword == "NSCS" && r.Values is ["1", _, "AR"]);
    }

    internal void ValidateTransport(NonSequentialTraceSettings settings, NonSequentialSplittingMode mode = NonSequentialSplittingMode.None)
    {
        if (HasDormantCoatings && (settings.UsePolarization || settings.UseUnpolarizedFresnel || settings.SplitFresnelRays
            || settings.CoherentDetection || settings.TraceSurfaceScattering || mode != NonSequentialSplittingMode.None))
            throw new NotSupportedException("原文件含尚未映射的 AR 膜层，仅允许关闭偏振、分束、散射及菲涅耳损耗的普通几何追迹。");
    }
}

public static partial class ZemaxNonSequentialReader
{
    internal static ZemaxNscRecord[] MeritRows(IReadOnlyList<ZemaxNscRecord> records)
    {
        // Only the contiguous native merit block after the final surface, before tolerances.
        var start = records.LastOrDefault(r => r.Keyword is "SURF" or "POPS");
        if (start?.Keyword != "POPS") return [];
        var tail = records.SkipWhile(r => r.Line <= start.Line).TakeWhile(r => r.Keyword != "TOL").ToArray();
        // Explicit NSC operands may constitute a complete merit block without a default-merit header.
        // Only archive a detector analysis if both the detector query and the NSC trace are present.
        bool detectorTrace = tail.Any(r => r.Keyword == "NSTR") && tail.Any(r => r.Keyword == "NSDD");
        if (!tail.Any(r => r.Keyword == "DMFS") && !detectorTrace) return [];
        foreach (var r in tail)
        {
            if (r.Keyword == "BLNK") continue;
            if (!(detectorTrace && r.Keyword is "NSTR" or "RECI" or "FREZ")
                && r.Keyword is not ("DMFS" or "REAB" or "REAY" or "DIVI" or "MNCA" or "MXCA" or "MNEA"
                or "MNCG" or "MXCG" or "MNEG" or "TRAC" or "NSDD" or "NSLT" or "OPGT")
                || r.Values.Count != 10 || !r.Values.All(v => double.TryParse(v, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))) return [];
        }
        return tail;
    }

    private static ZemaxNscOriginalDesign? ArchiveDesign(string mode, string fileName, byte[] bytes,
        List<ZemaxNscRecord> records, List<ZemaxNscObject> objects, List<ZemaxNscDiagnostic> issues)
    {
        if (mode != "NSC") return null;
        var merit = MeritRows(records).Select(r => r.Line).ToHashSet();
        var execution = records.Where(r => r.Keyword == "NSCD").ToArray();
        var unpolarized = execution.Length == 1 && execution[0].Values is [_, _, _, _, _, _, _, "0", "0", "0", ..];
        var coatings = objects.Where(o => o.Type == "NSC_SLEN").SelectMany(o => o.Records)
            .Where(r => unpolarized && r.Keyword == "NSCS" && r.Values is ["1", "1" or "2", "AR"])
            .Select(r => r.Line).ToHashSet();
        var environment = records.Where(r => r.Keyword == "ENVD").ToArray();
        var reference = environment.Length == 1 && environment[0].Values is ["20", "1", "1"] ? environment[0].Line : -1;
        if (merit.Count == 0 && coatings.Count == 0 && reference < 0) return null;

        var original = new ZemaxNscOriginalDesign(fileName, Convert.ToBase64String(bytes), Convert.ToHexString(SHA256.HashData(bytes)));
        if (coatings.Count != 0 && !original.HasDormantCoatings
            || !records.Where(r => merit.Contains(r.Line)).Select(r => r.Original).SequenceEqual(original.MeritFunction.Select(r => r.Original)))
            throw new InvalidDataException("原件快照与导入的设计记录不一致。");
        issues.RemoveAll(d => d.Code == "UnmappedGlobalRecord" && merit.Contains(d.Line)
            || d.Code == "UnmappedObjectRecord" && coatings.Contains(d.Line)
            || d.Code == "Environment" && d.Line == reference);
        if (merit.Count != 0) issues.Add(new(merit.Min(), null, "ArchivedMeritFunction",
            "评价函数及原生约束已保留在只读原件快照中，编辑不回写这些约束。普通非序列追迹不执行原生优化或 LightningTrace。", false));
        if (coatings.Count != 0) issues.Add(new(coatings.Min(), null, "DormantAntiReflection",
            "原文件的 AR 膜层已归档。仅支持关闭偏振、分束、散射和菲涅耳损耗的普通几何追迹。", false));
        if (reference >= 0) issues.Add(new(reference, null, "ReferenceEnvironment",
            "环境补偿处于目录参考条件（20 °C、1 atm），使用参考折射率。", false));
        return original;
    }
}
