using System.Security.Cryptography;
using System.Text.Json;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Whole-trace energy before path filtering. SegmentCount counts the stored paths.</summary>
public sealed record NonSequentialRayDatabaseSummary(
    int TracePassCount,
    long SegmentCount,
    int BaseRandomSeed,
    TimeSpan Elapsed,
    IReadOnlyList<Guid> SourceObjectIds,
    NonSequentialEnergyBalance Energy,
    NonSequentialBsdfStatistics? BsdfStatistics = null)
{
    public IReadOnlyList<NscPowerRow>? PowerRows { get; init; }
    public ConvergenceReport? Convergence { get; init; }

    // The existing index points directly at chunks, so earlier readers skip this
    // optional record between the last chunk and INDX, including for empty traces.
    private static ReadOnlySpan<byte> Magic => "SUM1"u8;
    private const int PrefixLength = 4 + SHA256.HashSizeInBytes;
    private const int MaximumBytes = 8 * 1024 * 1024;

    private sealed record StoredSummary(string DataIdentity, NonSequentialRayDatabaseSummary Trace);

    internal string Write(Stream stream, long segmentCount, string dataIdentity)
    {
        Validate();
        if (SegmentCount != segmentCount)
            throw new InvalidDataException("光线数据库摘要的分段数与写入记录不符。");
        var data = JsonSerializer.SerializeToUtf8Bytes(new StoredSummary(dataIdentity, this));
        if (data.Length > MaximumBytes) throw new InvalidDataException("光线数据库摘要过大。");
        var checksum = SHA256.HashData(data);
        stream.Write(Magic);
        stream.Write(checksum);
        stream.Write(data);
        return Convert.ToHexString(checksum);
    }

    internal static (NonSequentialRayDatabaseSummary? Summary, string? DataIdentity, string? SummaryIdentity) Read(
        Stream stream, long start, long indexOffset, NonSequentialRayDatabaseHeader header, long branches)
    {
        if (start == indexOffset) return (null, null, null);
        var length = indexOffset - start - PrefixLength;
        if (length is <= 0 or > MaximumBytes) throw new InvalidDataException("光线数据库摘要长度无效。");
        stream.Position = start;
        Span<byte> prefix = stackalloc byte[PrefixLength];
        stream.ReadExactly(prefix);
        var data = new byte[(int)length];
        stream.ReadExactly(data);
        var checksum = SHA256.HashData(data);
        if (!prefix[..4].SequenceEqual(Magic) || !CryptographicOperations.FixedTimeEquals(prefix[4..], checksum))
            throw new InvalidDataException("光线数据库摘要校验失败。");
        StoredSummary stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredSummary>(data)
                ?? throw new InvalidDataException("光线数据库摘要为空。");
        }
        catch (JsonException exception) { throw new InvalidDataException("光线数据库摘要格式无效。", exception); }
        if (stored.DataIdentity is not { Length: 64 } || !stored.DataIdentity.All(Uri.IsHexDigit)
            || stored.Trace is not { } summary)
            throw new InvalidDataException("光线数据库摘要缺少追迹数据或校验标识。");
        summary.Validate();
        if ((long)summary.BaseRandomSeed + (summary.Convergence is null ? summary.TracePassCount - 1 : 0) != header.RandomSeed
            || summary.SegmentCount > branches * NonSequentialDocument.MaximumSegmentsPerRay
            || summary.SourceObjectIds.Except(header.Objects.Select(o => o.Id)).Any())
            throw new InvalidDataException("光线数据库摘要与文件头或索引不一致。");
        return (summary with { SourceObjectIds = Array.AsReadOnly(summary.SourceObjectIds.ToArray()) },
            stored.DataIdentity, Convert.ToHexString(checksum));
    }

    private void Validate()
    {
        static bool IsPower(double value) => double.IsFinite(value) && value >= 0;
        if (Convergence is { } run && (run.History is null || run.Targets is null || run.Targets.Count == 0 ||
            run.History.Count != TracePassCount || run.RaysPerBatch <= 0 || run.MaxRays / run.RaysPerBatch < TracePassCount ||
            run.History.Where((h, i) => h is null || h.Batch != i + 1 || h.Estimates?.Count != run.Targets.Count).Any()))
            throw new InvalidDataException("光线数据库的收敛批次无效。");
        if (TracePassCount < 1 || SegmentCount < 0 || Elapsed < TimeSpan.Zero
            || SourceObjectIds is null || SourceObjectIds.Count > NonSequentialDocument.MaximumObjectCount
            || SourceObjectIds.Distinct().Count() != SourceObjectIds.Count
            || Energy is null || !IsPower(Energy.SourcePowerWatts) || !IsPower(Energy.DetectorPowerWatts)
            || !IsPower(Energy.AbsorbedPowerWatts) || !IsPower(Energy.EscapedPowerWatts)
            || !IsPower(Energy.TruncatedPowerWatts) || !IsPower(Energy.DeclaredPowerGainWatts)
            || !IsPower(Energy.BelowMinimumIntensityWatts)
            || BsdfStatistics is { SampleCount: < 0 })
            throw new InvalidDataException("光线数据库追迹统计无效。");
    }
}
