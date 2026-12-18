using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A circular entrance plane in global XY; theta is measured from +Z and phi from +X.</summary>
public sealed record NonSequentialPstOptions(
    int DetectorNumber = 1, double EntranceX = 0, double EntranceY = 0, double EntranceZ = 0,
    double EntranceRadius = 5, double ThetaStart = 0, double ThetaEnd = 60, double ThetaStep = 10,
    double PhiStart = 0, int AzimuthCount = 1, double Irradiance = 1, int Rays = 10000,
    double Cutoff = 1e-9, int Seed = 1, bool RefinePeak = true, bool CheckStability = true,
    string PathFilter = "");

public readonly record struct NonSequentialPstDirection(double Theta, double Phi)
{
    public static NonSequentialPstDirection Create(double theta, double phi) =>
        new(Math.Round(theta, 10) < 90 ? Math.Round(theta, 10) : theta,
            theta == 0 ? 0 : Math.Round((phi % 360 + 360) % 360, 10) % 360);
}

public sealed record NonSequentialPstSample(NonSequentialPstDirection Direction, int Rays, double Cutoff,
    double IncidentIrradiance, double LaunchedPower, double DetectorPower, double SelectedPower,
    long Hits, double Pst, double TruncatedPower, double DeclaredGain, bool Refined);

public sealed record NonSequentialPstOrigin(string Category, int ObjectNumber, int FaceNumber,
    double Power, long Hits, int FullSegmentCount, IReadOnlyList<NonSequentialRaySegment> Representative);

public sealed record NonSequentialPstResult(IReadOnlyList<NonSequentialPstSample> Samples,
    NonSequentialPstSample Peak, IReadOnlyList<NonSequentialPstOrigin> Origins,
    IReadOnlyList<NonSequentialPstSample> Stability, double DetectorAreaSquareMeters,
    Guid DetectorId, string DetectorName);

/// <summary>Radiometric PST over an independent scene snapshot, using the production NSC tracer.</summary>
public static class NonSequentialPstScan
{
    public const int MaximumDirections = 4096;
    public const int MaximumOriginGroups = 64;
    public const int MaximumRepresentativeSegments = 256;

    public static bool IsEligibleDetector(NonSequentialObjectDefinition item) => item.Enabled
        && item.Parameters is DetectorRectangleParameters
        {
            Absorb: true, Polar: null, IncidentSurface: null,
            PsfWavelengthNumber: 0, PolarizationComponent: 0
        };

    public static IReadOnlyList<NonSequentialPstDirection> Directions(NonSequentialPstOptions options)
    {
        if (!double.IsFinite(options.ThetaStart) || !double.IsFinite(options.ThetaEnd)
            || options.ThetaStart < 0 || options.ThetaEnd >= 90 || options.ThetaStart > options.ThetaEnd
            || !double.IsFinite(options.ThetaStep) || options.ThetaStep <= 0
            || !double.IsFinite(options.PhiStart) || options.AzimuthCount is < 1 or > 360)
            throw new ArgumentException("PST 需要 0° ≤ 起始角 ≤ 终止角 < 90°、正角度步长和 1–360 个方位。");
        double span = options.ThetaEnd - options.ThetaStart;
        double intervals = Math.Ceiling(span / options.ThetaStep);
        if (!double.IsFinite(intervals) || (intervals + 1) * options.AzimuthCount > MaximumDirections)
            throw new ArgumentException("PST 扫描方向过多，请增大角度步长或减少方位数（最多 4096）。");
        var result = new HashSet<NonSequentialPstDirection>();
        for (int index = 0; index <= (int)intervals; index++)
        {
            double theta = Math.Min(options.ThetaEnd, options.ThetaStart + index * options.ThetaStep);
            for (int phi = 0; phi < options.AzimuthCount; phi++)
                result.Add(NonSequentialPstDirection.Create(theta, options.PhiStart + phi * 360.0 / options.AzimuthCount));
        }
        return result.OrderBy(p => p.Phi).ThenBy(p => p.Theta).ToArray();
    }

    public static IReadOnlyList<NonSequentialPstDirection> RefinementDirections(NonSequentialPstOptions options,
        NonSequentialPstDirection peak, IEnumerable<NonSequentialPstDirection> existing)
    {
        var known = existing.ToHashSet();
        var result = new HashSet<NonSequentialPstDirection>();
        double deltaTheta = Math.Min(options.ThetaStep, options.ThetaEnd - options.ThetaStart) / 10;
        int phiSteps = options.AzimuthCount > 1 ? 1 : 0;
        for (int i = -9; i <= 9; i++)
            for (int j = -phiSteps; j <= phiSteps; j++)
            {
                double theta = peak.Theta + i * deltaTheta;
                if (theta < options.ThetaStart || theta > options.ThetaEnd) continue;
                var direction = NonSequentialPstDirection.Create(theta, peak.Phi + j * 36.0 / options.AzimuthCount);
                if (!known.Contains(direction)) result.Add(direction);
            }
        return result.OrderBy(p => p.Phi).ThenBy(p => p.Theta).ToArray();
    }

    public static NonSequentialPstResult Run(NonSequentialDocument document, MaterialRegistry materials,
        NonSequentialPstOptions options)
    {
        ArgumentNullException.ThrowIfNull(document);
        var directions = Directions(options);
        if (options.DetectorNumber < 1 || options.DetectorNumber > document.Objects.Count
            || !IsEligibleDetector(document.Objects[options.DetectorNumber - 1]))
            throw new ArgumentException("PST 请选择启用的吸收式平面矩形探测器（实际对象编号）。");
        if (document.TraceSettings.CoherentDetection)
            throw new ArgumentException("PST 是辐射度功率分析；当前场景启用了相干探测，请使用独立的非相干场景。");
        if (!double.IsFinite(options.EntranceX) || !double.IsFinite(options.EntranceY) || !double.IsFinite(options.EntranceZ)
            || !double.IsFinite(options.EntranceRadius) || options.EntranceRadius is <= 0 or > 1e6
            || !double.IsFinite(options.Irradiance) || options.Irradiance is <= 0 or > 1e12
            || !double.IsFinite(options.Cutoff) || options.Cutoff is < 0 or >= 1
            || options.Rays is < 1 or > 1000000)
            throw new ArgumentException("请检查入口全局坐标、正半径、正辐照度、射线数和相对强度截止值。");
        int maximumRays = options.CheckStability ? checked(options.Rays * 2) : options.Rays;
        if (maximumRays > Math.Min(1000000, document.TraceSettings.MaximumTotalSourceRays))
            throw new ArgumentException("PST 采样或加倍复核超过场景源射线预算，请减少每方向射线数。");
        long work = (long)options.Rays * (directions.Count + (options.RefinePeak ? 57 : 0)
            + (options.CheckStability ? (options.Cutoff > 0 ? 4 : 2) : 0));
        if (work > AnalysisResourceLimits.MaximumAnalysisRayWork)
            throw new ArgumentException("PST 扫描与复核超过分析射线工作预算，请减少方向或每方向射线数。");
        var detector = document.Objects[options.DetectorNumber - 1];
        var rectangle = (DetectorRectangleParameters)detector.Parameters;
        double area = rectangle.WidthMillimeters * rectangle.HeightMillimeters * 1e-6;
        if (!(area > 0 && double.IsFinite(area))) throw new ArgumentException("探测器面积必须为有限正值。");
        // Disable, rather than remove, sources: other objects may use their reference frames.
        var scene = document.Clone();
        scene.ReplaceObjects(scene.Objects.Select(o => o.Parameters is SourceParameters ? o with { Enabled = false } : o).ToArray());
        var filter = NonSequentialPathFilter.Parse(options.PathFilter);
        var samples = new List<NonSequentialPstSample>();
        NonSequentialPstSample? peak = null;
        IReadOnlyList<NonSequentialPstOrigin> origins = [];
        void Scan(IReadOnlyList<NonSequentialPstDirection> points, bool refined)
        {
            using var phase = ComputationProgress.BeginPhase(ComputationStage.RayTracing, points.Count);
            foreach (var direction in points)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var trial = Trace(direction, options.Rays, options.Cutoff, refined);
                samples.Add(trial.Sample);
                if (peak is null || trial.Sample.Pst > peak.Pst)
                {
                    peak = trial.Sample;
                    origins = trial.Origins;
                }
                phase.CompleteOne();
            }
        }
        Scan(directions, false);
        if (options.RefinePeak) Scan(RefinementDirections(options, peak!.Direction, samples.Select(s => s.Direction)), true);
        var stability = new List<NonSequentialPstSample>();
        if (options.CheckStability)
        {
            stability.Add(peak!);
            using var phase = ComputationProgress.BeginPhase(ComputationStage.RayTracing, options.Cutoff > 0 ? 2 : 1);
            stability.Add(Trace(peak!.Direction, maximumRays, options.Cutoff, false).Sample);
            phase.CompleteOne();
            if (options.Cutoff > 0)
            {
                stability.Add(Trace(peak.Direction, maximumRays, options.Cutoff / 10, false).Sample);
                phase.CompleteOne();
            }
        }
        ComputationCancellation.ThrowIfCancellationRequested();
        return new(samples.ToArray(), peak!, origins, stability.ToArray(), area, detector.Id, detector.Name);

        (NonSequentialPstSample Sample, IReadOnlyList<NonSequentialPstOrigin> Origins) Trace(
            NonSequentialPstDirection direction, int rays, double cutoff, bool refined)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var beam = scene.Clone();
            var rotation = new CoordinateSystem(Vector3D.Zero, 0, direction.Theta, direction.Phi);
            var propagation = rotation.ToGlobalDirection(new(0, 0, 1));
            double irradiance = options.Irradiance * propagation.Z;
            double power = irradiance * Math.PI * options.EntranceRadius * options.EntranceRadius * 1e-6;
            var center = new Vector3D(options.EntranceX, options.EntranceY, options.EntranceZ);
            double distance = options.EntranceRadius * Math.Sin(direction.Theta * Math.PI / 180) + .01;
            var source = new SourceEllipseParameters(2 * options.EntranceRadius * propagation.Z,
                2 * options.EntranceRadius, 0, power, 0, Math.Min(20, rays), rays,
                NonSequentialSurfaceSourceAngularDistribution.VirtualPoint)
            { Physics = new() { UseSobolSampling = true } };
            beam.Insert(beam.Objects.Count, new(Guid.NewGuid(), "PST external beam", NonSequentialObjectKind.SourceEllipse,
                true, false, rotation with { Origin = center - propagation * distance }, null, null, source));
            var sink = new OriginCollector(scene, detector.Id, filter.Bind(beam));
            var trace = new NonSequentialDocumentTracer().Trace(beam, materials,
                new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly,
                    RandomSeed: options.Seed, MinimumRelativeIntensity: cutoff), sink);
            return (new(direction, rays, cutoff, irradiance, trace.EnergyBalance.SourcePowerWatts,
                trace.Detectors.Single(d => d.DetectorId == detector.Id).TotalPowerWatts,
                sink.Power, sink.Hits, sink.Power / (area * irradiance), trace.EnergyBalance.TruncatedPowerWatts,
                trace.EnergyBalance.DeclaredPowerGainWatts, refined), sink.Results());
        }
    }

    private sealed class OriginCollector(NonSequentialDocument scene, Guid detector, Func<NonSequentialRayBranch, bool> matches)
        : INonSequentialTraceSink
    {
        private readonly Dictionary<(string Category, int Object, int Face), Contribution> _groups = new();
        private readonly Dictionary<Guid, int> _numbers = scene.Objects.Select((o, i) => (o.Id, Number: i + 1))
            .ToDictionary(p => p.Id, p => p.Number);
        private PowerTotal _power;
        public double Power => _power.Value;
        public long Hits { get; private set; }

        public void OnBranch(NonSequentialRayBranch branch)
        {
            if (branch.TerminationReason != NonSequentialTerminationReason.DetectorHit || branch.Segments.Count == 0
                || branch.Segments[^1].ObjectId != detector || !matches(branch)) return;
            double power = branch.FinalIntensity;
            _power.Add(power);
            Hits++;
            NonSequentialRaySegment? scattered = null, reflected = null;
            int reflections = 0;
            foreach (var segment in branch.Segments)
            {
                if (segment.InteractionKind is RayInteractionKind.DiffuseReflection
                    or RayInteractionKind.DiffuseTransmission or RayInteractionKind.VolumeScattered)
                    scattered ??= segment;
                if (segment.InteractionKind is RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection)
                {
                    reflected ??= segment;
                    reflections++;
                }
            }
            string category = scattered is not null ? "散射" : reflections > 1 ? "多次反射"
                : reflections == 1 ? "一次反射" : "无反射或散射";
            var first = scattered ?? reflected;
            var key = (category, first?.ObjectId is Guid id ? _numbers.GetValueOrDefault(id) : 0, first?.FaceNumber ?? 0);
            // Reserve four overflow buckets; every selected terminal watt remains accounted for.
            if (!_groups.ContainsKey(key) && _groups.Count >= MaximumOriginGroups - 4) key = (category, -1, 0);
            if (!_groups.TryGetValue(key, out var group)) _groups[key] = group = new();
            group.Power.Add(power);
            group.Hits++;
            if (group.Path is null || power > group.StrongestPower)
            {
                group.StrongestPower = power;
                group.FullSegmentCount = branch.Segments.Count;
                group.Path = branch.Segments.Take(MaximumRepresentativeSegments).ToArray();
            }
        }

        public IReadOnlyList<NonSequentialPstOrigin> Results() => _groups.OrderByDescending(g => g.Value.Power.Value)
            .Select(g => new NonSequentialPstOrigin(g.Key.Category, g.Key.Object, g.Key.Face, g.Value.Power.Value,
                g.Value.Hits, g.Value.FullSegmentCount, g.Value.Path ?? [])).ToArray();

        private sealed class Contribution
        {
            public PowerTotal Power;
            public double StrongestPower;
            public long Hits;
            public int FullSegmentCount;
            public IReadOnlyList<NonSequentialRaySegment>? Path;
        }
    }

    private struct PowerTotal
    {
        private double _sum, _correction;
        public readonly double Value => _sum + _correction;
        public void Add(double value)
        {
            double next = _sum + value;
            _correction += Math.Abs(_sum) >= Math.Abs(value) ? (_sum - next) + value : (value - next) + _sum;
            _sum = next;
        }
    }
}
