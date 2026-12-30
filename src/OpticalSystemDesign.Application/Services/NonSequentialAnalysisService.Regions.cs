using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class NonSequentialAnalysisService
{
    private static NonSequentialEnergyBalance AddEnergy(NonSequentialEnergyBalance a, NonSequentialEnergyBalance b,
        int count = 1) => new((a.SourcePowerWatts + b.SourcePowerWatts) / count,
            (a.DetectorPowerWatts + b.DetectorPowerWatts) / count,
            (a.AbsorbedPowerWatts + b.AbsorbedPowerWatts) / count,
            (a.EscapedPowerWatts + b.EscapedPowerWatts) / count,
            (a.TruncatedPowerWatts + b.TruncatedPowerWatts) / count)
        {
            DeclaredPowerGainWatts = (a.DeclaredPowerGainWatts + b.DeclaredPowerGainWatts) / count,
            BelowMinimumIntensityWatts = (a.BelowMinimumIntensityWatts + b.BelowMinimumIntensityWatts) / count
        };

    public RegionTrace TraceRegion(NonSequentialDetectorViewRequestDto request, DetectorRegion region,
        CancellationToken cancellationToken = default)
    {
        NonSequentialDocument document;
        Core.Materials.MaterialRegistry materials;
        NonSequentialTraceSessionDto? session;
        long generation;
        lock (Gate)
        {
            document = Runtime.CurrentNonSequentialDocument.Clone();
            materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
            generation = Workspace.DocumentGeneration;
            session = _analysisSession.Snapshot(document, Workspace.Revision, materials);
        }
        var path = string.IsNullOrWhiteSpace(request.RayDatabasePath) ? session?.RayDatabasePath : request.RayDatabasePath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new InvalidOperationException("缺少光路记录，请打开匹配的数据库或勾选保存光线数据库后重新追迹。");
        var channel = document.FindObject(request.DetectorId).Parameters switch
        {
            Core.NonSequential.DetectorVolumeParameters => request.DataType == NonSequentialDetectorDataType.VolumeAbsorption
                ? DetectorChannel.Absorption : DetectorChannel.Volume,
            Core.NonSequential.DetectorRectangleParameters { Polar: not null } => DetectorChannel.Angle,
            _ => request.Space == NonSequentialDetectorSpace.Position ? DetectorChannel.Position : DetectorChannel.Angle
        };
        if (region.DetectorId != request.DetectorId || region.Channel != channel ||
            region.WavelengthNumber != request.WavelengthNumber || region.Slice != request.VolumeSlice)
            throw new InvalidOperationException("选区与查看器不匹配。");
        using var scope = Core.Services.ComputationCancellation.Push(cancellationToken);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        if (reader.IsStale(document, materials)) throw new InvalidOperationException("场景已改变，请选择匹配的光线数据库。");
        // The same file name can now contain a different run of the same scene.
        if (request.DatabaseStamp is { } expected && expected != new DetectorDatabaseStamp(
                reader.Header.CreatedUtc.UtcTicks, File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks,
                stream.Length, reader.BranchCount, reader.SummaryIdentity))
            throw new InvalidOperationException("光线数据库已更换，请刷新探测器结果或打开原光线库。");
        var filter = NonSequentialPathFilter.Parse(request.PathFilterExpression ?? session?.FilterExpression);
        var trace = NonSequentialRegionAnalyzer.Analyze(document, region, reader.ReadBranches(filter), cancellationToken);
        lock (Gate)
            if (generation != Workspace.DocumentGeneration || reader.IsStale(Runtime.CurrentNonSequentialDocument, Runtime.CurrentOptic.Materials))
                throw new OperationCanceledException("场景已改变，已停止光路溯源。");
        return trace with { SavedFilter = reader.Header.PathFilterExpression };
    }
}
