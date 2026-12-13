using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialSegmentPowerComparison(long BranchId, int SegmentIndex, Guid ObjectId,
    double OpticalLengthMillimeters, double PhysicalPowerWatts, double ComparisonPowerWatts);

public sealed record NonSequentialDetectorPowerComparison(Guid DetectorId,
    double PhysicalPowerWatts, double ComparisonPowerWatts,
    IReadOnlyDictionary<int, IReadOnlyList<double>> PhysicalPixelsByWavelength,
    IReadOnlyDictionary<int, IReadOnlyList<double>> ComparisonPixelsByWavelength);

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
        NonSequentialDocumentTraceResult trace)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(trace);
        if (!document.TraceSettings.UsePolarization || document.TraceSettings.CoherentDetection)
            throw new NotSupportedException("功率对照需要偏振追迹和非相干探测。");
        if (trace.Branches.Count == 0 || trace.Branches.Count != trace.TotalBranchCount
            || trace.MatchedBranchCount != trace.TotalBranchCount || trace.TotalSegmentCount != trace.SegmentCount)
            throw new InvalidDataException("功率对照需要完整保留每条光线与所有光段。");

        var segments = new List<NonSequentialSegmentPowerComparison>();
        var comparison = new NonSequentialDetectorCollector(document, collectMoments: false);
        foreach (var branch in trace.Branches)
        {
            if (branch.Level != 0 || branch.ParentId is not null || branch.Segments.Count == 0
                || branch.TerminationReason != NonSequentialTerminationReason.DetectorHit)
                throw new NotSupportedException("仅支持无分裂且到达吸收型探测器的完整路径。");
            var cumulative = 1d;
            for (var i = 0; i < branch.Segments.Count; i++)
            {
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
        if (frames.Count != trace.Detectors.Count || trace.Detectors.Any(d => !frames.ContainsKey(d.DetectorId)))
            throw new InvalidDataException("探测器与追迹结果不匹配。");
        var detectors = trace.Detectors.Select(frame =>
        {
            var replay = frames[frame.DetectorId];
            return new NonSequentialDetectorPowerComparison(frame.DetectorId, frame.TotalPowerWatts,
                replay.TotalPowerWatts, frame.PowerByWavelength, replay.PowerByWavelength);
        }).ToArray();
        return new(segments.AsReadOnly(), Array.AsReadOnly(detectors));
    }
}
