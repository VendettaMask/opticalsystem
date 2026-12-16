using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialSegmentPowerComparison(long BranchId, int SegmentIndex, Guid ObjectId,
    double OpticalLengthMillimeters, double PhysicalPowerWatts, double ComparisonPowerWatts);

public sealed record NonSequentialDetectorPowerComparison(Guid DetectorId,
    double PhysicalPowerWatts, double ComparisonPowerWatts,
    IReadOnlyDictionary<int, IReadOnlyList<double>> PhysicalPixelsByWavelength,
    IReadOnlyDictionary<int, IReadOnlyList<double>> ComparisonPixelsByWavelength);

public sealed record NonSequentialPixelPowerComparison(int WavelengthNumber, int PixelNumber,
    double PhysicalPowerWatts, double ComparisonPowerWatts);

public sealed record NonSequentialBranchPowerComparison(long BranchId, double WavelengthNanometers,
    IReadOnlyList<NonSequentialSegmentPowerComparison> Segments, Guid DetectorId,
    double PhysicalPowerWatts, double ComparisonPowerWatts, IReadOnlyList<NonSequentialPixelPowerComparison> Pixels);

/// <summary>
/// Diagnostic replay only. Physical values are the original scalar flux. Comparison values
/// reproduce a separated sine-quadrature evaluation and can violate lossless power conservation.
/// Never use the comparison values for energy accounting, design or optimization.
/// </summary>
public sealed record NonSequentialPowerComparison(
    IReadOnlyList<NonSequentialSegmentPowerComparison> Segments,
    IReadOnlyList<NonSequentialDetectorPowerComparison> Detectors)
{
    /// <summary>
    /// Requires a complete in-memory, polarized, incoherent trace of the same document.
    /// Only deterministic, unsplit paths through ordinary dielectric or mirror boundaries
    /// ending on absorbing detectors are supported. No measured data enters this calculation.
    /// </summary>
    public static NonSequentialPowerComparison Replay(NonSequentialDocument document,
        NonSequentialDocumentTraceResult trace) => Replay(document, trace, null);

    /// <summary>Supply the current registry when the scene uses application-specific materials.</summary>
    public static NonSequentialPowerComparison Replay(NonSequentialDocument document,
        NonSequentialDocumentTraceResult trace, MaterialRegistry? materials)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(trace);
        ValidateMode(document, trace.EffectiveSplittingMode);
        if (trace.Branches.Count == 0 || trace.Branches.Count != trace.TotalBranchCount
            || trace.MatchedBranchCount != trace.TotalBranchCount || trace.TotalSegmentCount != trace.SegmentCount)
            throw new InvalidDataException("功率对照需要完整保留每条光线与所有光段。");
        if (trace.ReplaySceneHash is null || trace.ReplaySceneHash != NonSequentialSceneHasher.ComputeTrace(document, materials))
            throw new InvalidOperationException("追迹结果与当前场景或材料不一致，请重新追迹后再对照。");

        return Compare(document, trace.Branches, trace.Detectors, null);
    }

    private static void ValidateMode(NonSequentialDocument document, NonSequentialSplittingMode? mode)
    {
        if (!document.TraceSettings.UsePolarization || document.TraceSettings.CoherentDetection)
            throw new NotSupportedException("功率对照需要偏振追迹和非相干探测。");
        if (mode is not (NonSequentialSplittingMode.None or NonSequentialSplittingMode.FullFresnel))
            throw new NotSupportedException("功率对照不支持随机选支或未知的分光模式。");
    }

    public static NonSequentialBranchPowerComparison ReadBranch(NonSequentialDocument document,
        MaterialRegistry materials, NonSequentialRayDatabaseReader reader, NonSequentialBranchIndex index,
        long branchId, CancellationToken cancellationToken = default)
    {
        using var scope = ComputationCancellation.Push(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (reader.IsStale(document, materials))
            throw new InvalidOperationException("光线数据库与当前场景不一致，请重新追迹后再对照。");
        ValidateMode(document, reader.Header.SplittingMode);
        var branch = reader.ReadBranchById(branchId, index, cancellationToken)
            ?? throw new KeyNotFoundException("光线数据库中没有该分支。");
        if (branch.Segments.LastOrDefault()?.ObjectId is not { } detectorId ||
            !document.TryFindObject(detectorId, out var detector) || !detector.Enabled ||
            detector.Parameters is not DetectorRectangleParameters { Absorb: true, PsfWavelengthNumber: 0 })
            throw new NotSupportedException("末段必须到达非 PSF 的吸收型探测器。");
        var frames = NonSequentialDetectorReconstruction.Reconstruct(document, [branch],
            cancellationToken: cancellationToken, detectorId: detectorId);
        var report = Compare(document, [branch], frames, detectorId);
        var frame = report.Detectors.Single();
        var pixels = new List<NonSequentialPixelPowerComparison>();
        foreach (var (wave, values) in frame.PhysicalPixelsByWavelength.OrderBy(p => p.Key))
        {
            var comparison = frame.ComparisonPixelsByWavelength[wave];
            foreach (var i in NonSequentialSparseDetector.OccupiedIndices(values))
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                if (values[i] != 0 || comparison[i] != 0) pixels.Add(new(wave, i + 1, values[i], comparison[i]));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(branch.Id, branch.WavelengthNanometers, report.Segments, detectorId, frame.PhysicalPowerWatts,
            frame.ComparisonPowerWatts, pixels.AsReadOnly());
    }

    private static NonSequentialPowerComparison Compare(NonSequentialDocument document,
        IReadOnlyList<NonSequentialRayBranch> branches, IReadOnlyList<NonSequentialDetectorFrame> physical, Guid? detectorId)
    {
        var segments = new List<NonSequentialSegmentPowerComparison>();
        var comparison = new NonSequentialDetectorCollector(document, detectorId: detectorId, collectMoments: false);
        foreach (var branch in branches)
        {
            if (branch.Level != 0 || branch.ParentId is not null || branch.Segments.Count == 0
                || branch.TerminationReason != NonSequentialTerminationReason.DetectorHit)
                throw new NotSupportedException("仅支持无分裂且到达吸收型探测器的完整路径。");
            var cumulative = 1d;
            for (var i = 0; i < branch.Segments.Count; i++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var segment = branch.Segments[i];
                if (segment.BranchId != branch.Id || segment.ObjectId is not { } id
                    || !document.TryFindObject(id, out var item) || segment.IncidentField is not { } field
                    || !double.IsFinite(segment.SegmentLength) || segment.SegmentLength < 0
                    || !double.IsFinite(segment.WavelengthNanometers) || segment.WavelengthNanometers <= 0
                    || segment.Intensity != field.PowerWatts)
                    throw new InvalidDataException("光段缺少有效的入射场、物距、波长或功率。");
                NonSequentialFieldValidation.Validate(field);
                var opl = segment.SegmentLength * field.RefractiveIndex;
                var wavelength = (field.State.PhaseWavelengthNanometers ?? segment.WavelengthNanometers) * 1e-6;
                var phase = 2 * Math.PI * opl / wavelength;
                if (!double.IsFinite(phase)) throw new InvalidDataException("传播相位无效。");
                // Deliberately retain the double-precision quarter-turn rounding in this
                // comparison channel. The normalized Jones state and scalar ray stay untouched.
                var u = Math.Sin(phase);
                var v = Math.Sin(phase + Math.PI / 2);
                var gain = u * u + v * v;
                var incident = segment.Intensity * cumulative;
                segments.Add(new(branch.Id, i, id, opl, segment.Intensity, incident));
                if (i == branch.Segments.Count - 1)
                {
                    if (item.Parameters is not DetectorRectangleParameters { Absorb: true, PsfWavelengthNumber: 0 } detector
                        || segment.InteractionKind is not null)
                        throw new NotSupportedException("末段必须到达非 PSF 的吸收型探测器。");
                    // A full-flux detector measures the incident scalar. Component selections
                    // sample the arriving field, including this last flight's quadrature norm.
                    var reading = detector.PolarizationComponent == 0 ? incident : incident * gain;
                    var sample = segment with { Intensity = reading, IncidentField = field with { PowerWatts = reading } };
                    comparison.OnBranch(branch with { Segments = [sample] });
                    continue;
                }
                if (segment.InteractionKind is not (RayInteractionKind.Reflected or RayInteractionKind.Transmitted)
                    || item.Parameters is DetectorRectangleParameters or OpticalAssemblyParameters
                    || item.Parameters.Grating is not null || item.Parameters.Waveplate is not null
                    || item.Parameters.IdealCoatings is not null || item.Parameters.Slide is not null
                    || item.SurfaceBsdf is not null)
                    throw new NotSupportedException("功率对照仅支持普通折射与镜面反射，不支持散射、分光元件或复合界面。");
                cumulative *= gain;
            }
        }
        var frames = comparison.Snapshot().ToDictionary(f => f.DetectorId);
        if (frames.Count != physical.Count || physical.Any(d => !frames.ContainsKey(d.DetectorId)))
            throw new InvalidDataException("探测器与追迹结果不匹配。");
        var detectors = physical.Select(frame =>
        {
            var replay = frames[frame.DetectorId];
            return new NonSequentialDetectorPowerComparison(frame.DetectorId, frame.TotalPowerWatts,
                replay.TotalPowerWatts, frame.PowerByWavelength, replay.PowerByWavelength);
        }).ToArray();
        return new(segments.AsReadOnly(), Array.AsReadOnly(detectors));
    }
}
