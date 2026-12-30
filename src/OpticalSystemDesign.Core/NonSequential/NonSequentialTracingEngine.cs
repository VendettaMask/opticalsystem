using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Scattering;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public enum NonSequentialTracePurpose
{
    Layout,
    Analysis
}

public enum NonSequentialTraceOutputMode
{
    LayoutSample,
    InMemory,
    RayDatabase,
    SummaryOnly
}

public enum NonSequentialSplittingMode
{
    None,
    FullFresnel,
    SimpleStochastic
}

public interface INonSequentialTraceSink
{
    void OnBranch(NonSequentialRayBranch branch);
}

public sealed record NonSequentialDocumentTraceRequest(
    NonSequentialTracePurpose Purpose = NonSequentialTracePurpose.Analysis,
    Guid? SourceObjectId = null,
    RealRay? DirectRay = null,
    bool? SplitFresnelRays = null,
    NonSequentialTraceOutputMode OutputMode = NonSequentialTraceOutputMode.InMemory,
    int MaximumRetainedBranches = 2_000,
    string? PathFilterExpression = null,
    NonSequentialSplittingMode? SplittingMode = null,
    int? RandomSeed = null,
    int? MaximumSegmentsPerRay = null,
    int? MaximumActiveBranches = null,
    double? MinimumRelativeIntensity = null,
    int? RayCountOverride = null,
    IReadOnlyList<Guid>? SourceObjectIds = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public NonSequentialPowerLedger? Ledger { get; init; }
    internal NonSequentialTraceWork? Work { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NonSequentialTraceControl? Control { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IProgress<NonSequentialTraceProgress>? Progress { get; init; }
    /// <summary>Upper bound for independent launch geometry. Set to one for sequential execution.</summary>
    public int MaximumLaunchWorkers { get; init; } = Math.Min(Environment.ProcessorCount, 8);
}
internal sealed class NonSequentialTraceWork
{
    internal long LaunchedRays, Branches, Segments;
}

// Optional precision hint for replay. A round trip through world space can
// erase subpixel offsets, especially for a detector far from the origin.
internal sealed record DetectorLocalHit(double X, double Y, double Z);

public sealed record NonSequentialRaySegment(
    long BranchId,
    Guid? ObjectId,
    int FaceNumber,
    Vector3D Start,
    Vector3D End,
    Vector3D OutgoingDirection,
    Vector3D SurfaceNormal,
    double WavelengthNanometers,
    double Intensity,
    double SegmentLength,
    double CumulativePathLength,
    double CumulativeOpticalPathLength,
    RayInteractionKind? InteractionKind)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialIncidentField? IncidentField { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialScalarPhase? GeometricPhase { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal DetectorLocalHit? DetectorHit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? VolumeEntryPowerWatts { get; init; }
    // A slide or scattering surface may store its outgoing power in Intensity.
    // Do not apply that loss to the flight which leads up to the surface.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? VolumeArrivalPowerWatts { get; init; }
}

public sealed record NonSequentialRayBranch(
    long Id,
    long? ParentId,
    int Level,
    Guid? SourceObjectId,
    IReadOnlyList<NonSequentialRaySegment> Segments,
    NonSequentialTerminationReason TerminationReason,
    double FinalIntensity,
    double WavelengthNanometers = 0,
    Vector3D? FinalOrigin = null,
    Vector3D? FinalDirection = null)
{
    // Carried through collectors and manual copies. On disk this belongs to the file header.
    internal NonSequentialSplittingMode? EffectiveSplittingMode { get; set; }
    internal string? SourceSceneHash { get; set; }
}

public sealed record NonSequentialDetectorFrame(
    Guid DetectorId,
    string DetectorName,
    int PixelsX,
    int PixelsY,
    IReadOnlyDictionary<int, IReadOnlyList<double>> PowerByWavelength,
    double TotalPowerWatts,
    IReadOnlyDictionary<int, IReadOnlyList<long>>? HitCountByWavelength = null,
    IReadOnlyDictionary<int, IReadOnlyList<double>>? AngularPowerByWavelength = null,
    IReadOnlyDictionary<int, IReadOnlyList<long>>? AngularHitCountByWavelength = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, NonSequentialStokesFrame>? StokesByWavelength { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, NonSequentialCoherentFrame>? CoherentByWavelength { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, NonSequentialDetectorMoments>? MomentsByWavelength { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int VolumeSlices { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, IReadOnlyList<double>>? VolumeAbsorptionByWavelength { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? SpectralPowerWatts { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? ContinuousTristimulus { get; init; }
}

public sealed record NonSequentialEnergyBalance(
    double SourcePowerWatts,
    double DetectorPowerWatts,
    double AbsorbedPowerWatts,
    double EscapedPowerWatts,
    double TruncatedPowerWatts)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double DeclaredPowerGainWatts { get; init; }
    /// <summary>Part of TruncatedPowerWatts rejected by the configured relative-intensity cutoff.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double BelowMinimumIntensityWatts { get; init; }
    public double AccountedPowerWatts => DetectorPowerWatts + AbsorbedPowerWatts + EscapedPowerWatts + TruncatedPowerWatts;
}

/// <summary>All sampled interactions before path filtering, including repeated bounces. Power sums are per interaction.</summary>
public sealed record NonSequentialBsdfStatistics(long SampleCount, double IncomingPowerWatts, double ReflectedPowerWatts,
    double AbsorbedPowerWatts, double CosineSum, double CosineSquaredSum, double MinimumPdf, double MaximumPdf,
    double TransmittedPowerWatts = 0, long ReflectionSampleCount = 0, long TransmissionSampleCount = 0,
    long MaterialAxisSampleCount = 0, double MaterialDirectionXSum = 0, double MaterialDirectionYSum = 0);

public sealed record NonSequentialDocumentTraceResult(
    IReadOnlyList<NonSequentialRayBranch> Branches,
    IReadOnlyList<NonSequentialDetectorFrame> Detectors,
    NonSequentialEnergyBalance EnergyBalance,
    int TotalBranchCount = 0,
    int MatchedBranchCount = 0,
    long TotalSegmentCount = 0,
    NonSequentialBsdfStatistics? BsdfStatistics = null)
{
    public int SegmentCount => Branches.Sum(branch => branch.Segments.Count);
    internal NonSequentialSplittingMode? EffectiveSplittingMode { get; init; }
    internal string? ReplaySceneHash { get; init; }
}

public sealed partial class NonSequentialDocumentTracer
{
    private const double OriginOffset = 1e-7;

    // Independent compensated ledgers retain small branch contributions even
    // when millions of launches have already accumulated in the same total.
    internal readonly record struct PowerSum(double Sum, double Correction)
    {
        public double Value => Sum + Correction;
        public static PowerSum operator +(PowerSum balance, double power)
        {
            double total = balance.Sum + power;
            double roundoff = Math.Abs(balance.Sum) >= Math.Abs(power)
                ? (balance.Sum - total) + power : (power - total) + balance.Sum;
            return new(total, balance.Correction + roundoff);
        }
    }

    public NonSequentialDocumentTraceResult Trace(
        NonSequentialDocument document,
        MaterialRegistry materials,
        NonSequentialDocumentTraceRequest? request = null,
        INonSequentialTraceSink? sink = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(materials);
        document.RequireTraceableScene();
        document.Validate();
        materials = document.ResolveMaterials(materials);
        request ??= new NonSequentialDocumentTraceRequest();
        if (request.MaximumRetainedBranches <= 0 || request.MaximumRetainedBranches > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "保留光线分支数量必须在 1 到 1000000 之间。");
        }
        if (request.RayCountOverride is <= 0 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "临时覆盖射线数必须在 1 到 1000000 之间。");
        }
        if (request.MaximumSegmentsPerRay is <= 0 or > NonSequentialDocument.MaximumSegmentsPerRay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"每条光线最大段数必须在 1 到 {NonSequentialDocument.MaximumSegmentsPerRay} 之间。");
        }
        if (request.MaximumActiveBranches is <= 0 or > 10_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "最大活动分支数必须在 1 到 10000000 之间。");
        }
        if (request.MinimumRelativeIntensity is < 0 or >= 1 || double.IsNaN(request.MinimumRelativeIntensity ?? 0))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "最小相对能量必须大于等于 0 且小于 1。");
        }
        var pathFilter = NonSequentialPathFilter.Parse(request.PathFilterExpression);
        var matchesPath = pathFilter.Bind(document);
        var settings = document.TraceSettings with
        {
            RandomSeed = request.RandomSeed ?? document.TraceSettings.RandomSeed,
            MaximumSegmentsPerRay = request.MaximumSegmentsPerRay ?? document.TraceSettings.MaximumSegmentsPerRay,
            MaximumActiveBranches = request.MaximumActiveBranches ?? document.TraceSettings.MaximumActiveBranches,
            MinimumRelativeIntensity = request.MinimumRelativeIntensity ?? document.TraceSettings.MinimumRelativeIntensity
        };
        var splittingMode = request.SplittingMode
            ?? ((request.SplitFresnelRays ?? settings.SplitFresnelRays)
                ? NonSequentialSplittingMode.FullFresnel
                : NonSequentialSplittingMode.None);
        if (!Enum.IsDefined(splittingMode)) throw new ArgumentOutOfRangeException(nameof(request.SplittingMode));
        document.OriginalDesign?.ValidateTransport(settings, splittingMode);
        string? replaySceneHash = null;
        if (sink is NonSequentialRayDatabaseWriter
            || request.OutputMode == NonSequentialTraceOutputMode.InMemory && settings.UsePolarization
                && !settings.CoherentDetection && splittingMode != NonSequentialSplittingMode.SimpleStochastic)
        {
            // A custom, non-serializable material may be traced but cannot be verified for replay.
            try { replaySceneHash = NonSequentialSceneHasher.ComputeTrace(document, materials); }
            catch (NotSupportedException) { }
        }
        if (sink is NonSequentialRayDatabaseWriter writer) writer.BindSplittingMode(splittingMode, replaySceneHash);
        var objects = document.Objects.Where(item => item.Enabled && !IsSource(item.Kind) && item.Kind != NonSequentialObjectKind.Null).ToArray();
        var hasWaveplates = objects.Any(item => item.Parameters.Waveplate is not null);
        var splitCrystals = objects.Any(item => item.Parameters.Waveplate is { SplitEigenmodes: true });
        var bsdfs = objects.Where(item => settings.TraceSurfaceScattering && item.SurfaceBsdf is { MirrorScatterRays: 0 })
            .ToDictionary(item => item.Id, item => item.SurfaceBsdf!.Create());
        var tabularMirrors = objects.Where(item => settings.TraceSurfaceScattering && item.SurfaceBsdf is { MirrorScatterRays: > 0 })
            .ToDictionary(item => item.Id, item => item.SurfaceBsdf!.Create());
        var opticalAssemblies = objects.Where(o => o.Parameters is OpticalAssemblyParameters).ToArray();
        var hasOpticalAssemblies = opticalAssemblies.Length > 0;
        var hasBulk = settings.TraceSurfaceScattering && objects.Any(item => item.Parameters.BulkScatter is not null);
        var hasRefractiveSolids = objects.Any(item => Behavior(item) == NonSequentialSurfaceBehavior.Refractive
            && item.Kind is NonSequentialObjectKind.Sphere or NonSequentialObjectKind.Cylinder or NonSequentialObjectKind.Box
                or NonSequentialObjectKind.StandardLens or NonSequentialObjectKind.Mesh or NonSequentialObjectKind.LensArray
                or NonSequentialObjectKind.BooleanSolid or NonSequentialObjectKind.TorusSurface or NonSequentialObjectKind.RectangularLensletArray
                or NonSequentialObjectKind.SweptObject or NonSequentialObjectKind.FreeformZ);
        var bvh = BvhNode.Build(objects.Select(item => BoundedObject.Create(document, item)).ToArray());
        var psfWork = new NonSequentialPsfWork();
        var stokesStorage = new NonSequentialStokesStorage(document);
        var detectors = objects
            .Where(item => item.Kind == NonSequentialObjectKind.DetectorRectangle)
            .ToDictionary(item => item.Id, item => new NonSequentialDetectorAccumulator(item, psfWork: psfWork, stokesStorage: stokesStorage));
        var wavelengths = new NonSequentialWavelengthIndex(document.Wavelengths);
        var volumes = NonSequentialVolumeAccumulator.Create(document);
        var fieldTracing = settings.UsePolarization || settings.CoherentDetection;
        if (!fieldTracing && objects.Any(o => o.Parameters is StandardLensParameters { LayeredCoating: not null }))
            throw new NotSupportedException("逐面多层薄膜需要启用偏振追迹。");
        if (splitCrystals && (!settings.UsePolarization || splittingMode != NonSequentialSplittingMode.FullFresnel))
            throw new NotSupportedException("晶体双折射需要启用偏振和全分裂追迹。");
        var scalarTracing = NonSequentialFieldBudget.HasPsf(document);
        var phaseTracing = fieldTracing || scalarTracing;
        var hasGradients = ValidateGradientTransport(document, settings, scalarTracing);
        foreach (var item in objects)
        {
            if (settings.TraceSurfaceScattering && item.Parameters.ImportanceSampling?.Enabled == true
                && splittingMode != NonSequentialSplittingMode.FullFresnel)
                throw new NotSupportedException("目标球散射需要启用全分裂追迹。");
            item.Parameters.LambertianSettings?.ValidateTransport(settings, scalarTracing, true, splittingMode);
            if (item.Parameters is BooleanSolidParameters boolean)
                foreach (var id in boolean.ParentIds)
                    document.FindObject(id).Parameters.LambertianSettings?.ValidateTransport(settings, scalarTracing, true, splittingMode);
        }
        if (hasWaveplates && fieldTracing && splittingMode == NonSequentialSplittingMode.SimpleStochastic)
            throw new NotSupportedException("波片相位追迹需要确定性分裂，不能使用随机选支。");
        if ((settings.CoherentDetection || scalarTracing) && splittingMode == NonSequentialSplittingMode.SimpleStochastic)
            throw new NotSupportedException("相干路径需要确定性分裂，不能用随机选支的功率权重替代振幅权重。");
        if (phaseTracing && bsdfs.Count > 0)
            throw new NotSupportedException("标量 BSDF 没有 Mueller/Jones 数据，不能推断偏振或散射相位。");
        if ((settings.CoherentDetection || scalarTracing) && tabularMirrors.Count != 0)
            throw new NotSupportedException("镜面表格 BRDF 仅给出散射功率，不提供相干或 PSF 散射相位。");
        if (scalarTracing && settings.TraceSurfaceScattering && objects.Any(o =>
            o.Parameters.GaussianScattering?.Faces.Any(f => f.Fraction > 0) == true))
            throw new NotSupportedException("PSF 追迹不能推断高斯散射的相位；关闭表面散射时可保留参数。");
        var sourceCount = CountSourceRays(document, request);
        if (sourceCount > settings.MaximumTotalSourceRays)
        {
            throw new InvalidOperationException(
                $"非序列追迹需要 {sourceCount} 条源射线，超过 {settings.MaximumTotalSourceRays} 条上限。");
        }

        var branches = new List<NonSequentialRayBranch>();
        var displaySample = request.OutputMode == NonSequentialTraceOutputMode.LayoutSample
            ? new NonSequentialBranchDisplaySample(request.MaximumRetainedBranches, document.Objects.Select(o => o.Id)) : null;
        var totalBranchCount = 0;
        var matchedBranchCount = 0;
        long totalSegmentCount = 0;
        var queue = new Queue<BranchState>();
        var ledger = request.Ledger;
        double WaveBin(double nm) => wavelengths.FindNumber(nm) > 0 ? nm : 0;
        void QueueChild(BranchState child)
        {
            ledger?.Outgoing(child.Segments[^1].InteractionKind, child.Ray.Intensity);
            queue.Enqueue(child);
        }
        long nextBranchId = 1;
        var random = new Random(settings.RandomSeed);
        Dictionary<int, NonSequentialSobolSource>? gratingStreams = null;
        if (request.MaximumLaunchWorkers < 1) throw new ArgumentOutOfRangeException(nameof(request.MaximumLaunchWorkers));
        var launches = GenerateSourceRays(document, request, settings, random);
        if (request.MaximumLaunchWorkers > 1 && sourceCount >= 2048 && hasRefractiveSolids
            && !hasGradients && !hasWaveplates && CanBatchLaunches(document, objects, request, settings, splittingMode))
            launches = PrepareLaunches(launches, document, bvh, request.MaximumLaunchWorkers);
        using var sourceEnumerator = launches.GetEnumerator();
        var hasSource = sourceEnumerator.MoveNext();
        var sourcePower = new PowerSum();
        var detectorPower = new PowerSum();
        var absorbedPower = new PowerSum();
        var declaredPowerGain = new PowerSum();
        var escapedPower = new PowerSum();
        var truncatedPower = new PowerSum();
        var belowMinimum = new PowerSum();
        long bsdfSamples = 0;
        double bsdfIncoming = 0, bsdfReflected = 0, bsdfAbsorbed = 0, cosineSum = 0, cosineSquaredSum = 0;
        double minimumPdf = double.PositiveInfinity, maximumPdf = 0;
        double bsdfTransmitted = 0; long reflectedSamples = 0, transmittedSamples = 0;
        long materialSamples = 0; double materialXSum = 0, materialYSum = 0;
        var progressClock = System.Diagnostics.Stopwatch.StartNew();
        var lastProgress = TimeSpan.FromMilliseconds(-100);
        long launchedRays = 0;
        int launchSegments = 0;
        bool trackProfileCrossings = false;
        while (queue.Count > 0 || hasSource)
        {
            Checkpoint();
            ComputationCancellation.ThrowIfCancellationRequested();
            GeneratedRay? prepared = null;
            if (queue.Count == 0)
            {
                launchSegments = 0;
                var source = sourceEnumerator.Current;
                if (source.InitialInside is not null) prepared = source;
                var initialInside = source.InitialInside ?? (!hasRefractiveSolids
                    ? Array.Empty<SceneHit?>() : InitialIntersections(document, bvh, source.Ray));
                var assemblyMedium = !hasOpticalAssemblies ? null : opticalAssemblies.Select(o =>
                    ((OpticalAssemblyParameters)o.Parameters).MediumAt(document.ToLocalPoint(o.Id, source.Ray.Origin))).FirstOrDefault(m => m is not null);
                if (initialInside.Length == 0 && assemblyMedium is null && opticalAssemblies.Length > 0) assemblyMedium = ((OpticalAssemblyParameters)opticalAssemblies[0].Parameters).Ambient;
                ledger?.Launch(source.SourceObjectId, WaveBin(source.Ray.WavelengthNanometers), source.Ray.Intensity,
                    absorbedPower.Value, detectorPower.Value, escapedPower.Value, truncatedPower.Value, declaredPowerGain.Value);
                sourcePower += source.Ray.Intensity;
                launchedRays++;
                if (request.Work is { } launchedWork) launchedWork.LaunchedRays++;
                NonSequentialFieldState? inputField = null;
                var sourceObject = source.SourceObjectId is { } sourceId && document.TryFindObject(sourceId, out var foundSource) ? foundSource : null;
                var declaredProfiles = DeclaredProfileMembers(document, sourceObject, initialInside);
                trackProfileCrossings = declaredProfiles is not null;
                var sourcePhysics = (sourceObject?.Parameters as SourceParameters)?.Physics;
                if (fieldTracing)
                {
                    inputField = NonSequentialFieldState.Create(source.Ray.Direction, sourcePhysics, source.SourceObjectId?.ToString("N") ?? "direct",
                        sourceObject is null ? null : v => document.ToLocalDirection(sourceObject.Id, v),
                        sourceObject is null ? null : v => document.ToWorldDirection(sourceObject.Id, v))
                        with
                    { PhaseWavelengthNanometers = source.PhaseWavelengthNanometers };
                }
                queue.Enqueue(new BranchState(
                    nextBranchId++,
                    null,
                    0,
                    source.SourceObjectId,
                    source.Ray.Normalize(),
                    !trackProfileCrossings && initialInside.Length > 0
                        ? SolidMaterial(ContainingMedium(document, initialInside)!, document) : source.InitialMaterial,
                    declaredProfiles ?? (initialInside.Length == 0 ? new HashSet<Guid>() : initialInside.Select(hit => hit!.Item.Id).ToHashSet()),
                    new List<NonSequentialRaySegment>(),
                    0,
                    0,
                    source.Ray.Intensity, OpticalMedium: initialInside.Length == 0 ? assemblyMedium : null, Field: inputField,
                    SobolIndex: source.SobolIndex,
                    ScalarSource: scalarTracing ? new NonSequentialScalarPhaseSource(
                        (sourcePhysics?.PositiveTimePhaseConvention == true ? -1 : 1) * Math.IEEERemainder(sourcePhysics?.PhaseDegrees ?? 0, 360) * Math.PI / 180,
                        source.PhaseWavelengthNanometers ?? source.Ray.WavelengthNanometers,
                        sourcePhysics?.CoherenceGroup ?? source.SourceObjectId?.ToString("N") ?? "direct") : null));
                hasSource = sourceEnumerator.MoveNext();
            }

            var state = queue.Dequeue();
            var bulkMode = hasBulk && state.SourceObjectId is Guid emitterId
                && document.TryFindObject(emitterId, out var emitterObject) && emitterObject.Parameters is SourceParameters emitter
                ? emitter.Physics?.BulkScatterMode ?? NonSequentialBulkScatterMode.Many : NonSequentialBulkScatterMode.Many;
            var allowBulk = hasBulk && bulkMode != NonSequentialBulkScatterMode.Never
                && (bulkMode != NonSequentialBulkScatterMode.Once ||
                    !state.Segments.Any(s => s.InteractionKind == RayInteractionKind.VolumeScattered));
            var termination = NonSequentialTerminationReason.MaximumSegments;
            var completed = false;
            // A non-splitting continuation owns its outgoing power. Split children were counted on enqueue.
            void CloseSurface() => ledger?.Leave(!completed, state.Segments, state.Ray.Intensity,
                absorbedPower.Value, detectorPower.Value, truncatedPower.Value, declaredPowerGain.Value);
            for (var segmentIndex = 0; segmentIndex < settings.MaximumSegmentsPerRay; segmentIndex++)
            {
                CloseSurface();
                Checkpoint();
                ComputationCancellation.ThrowIfCancellationRequested();
                if (hasOpticalAssemblies && state.Segments.Count >= settings.MaximumSegmentsPerRay) { termination = NonSequentialTerminationReason.MaximumSegments; truncatedPower += state.Ray.Intensity; completed = true; break; }
                if (!state.Ray.CanTrace)
                {
                    termination = NonSequentialTerminationReason.InvalidRay;
                    truncatedPower += Math.Max(0, state.Ray.Intensity);
                    completed = true;
                    break;
                }

                if (state.Ray.Intensity < settings.MinimumRelativeIntensity * state.InitialIntensity)
                {
                    termination = NonSequentialTerminationReason.MinimumIntensity;
                    truncatedPower += state.Ray.Intensity;
                    belowMinimum += state.Ray.Intensity;
                    completed = true;
                    break;
                }

                var trackedInside = trackProfileCrossings ? state.InsideObjects : null;
                if (hasWaveplates && state.OpticalMedium is null)
                {
                    var containing = (bvh?.Candidates(state.Ray) ?? []).Where(o => Behavior(o.Item) == NonSequentialSurfaceBehavior.Refractive)
                        .Select(o => Intersect(document, o.Item, state.Ray)).Where(h => h is { IsSolid: true, Entering: false }).OrderBy(h => h!.Distance).ToArray();
                    var medium = ContainingMedium(document, containing, trackedInside);
                    var members = new HashSet<Guid>();
                    foreach (var contact in containing)
                        if (trackedInside is null || !IsRefractiveProfile(contact!.Item)) members.Add(contact!.Item.Id);
                    if (trackedInside is not null)
                        members.UnionWith(trackedInside.Where(id => IsRefractiveProfile(document.FindObject(id))));
                    state = state with
                    {
                        InsideObjects = members,
                        MaterialName = medium is not null ? SolidMaterial(medium, document) : document.AmbientMaterial
                    };
                    if (trackProfileCrossings) trackedInside = members;
                }
                var gradientObject = hasGradients && state.InsideObjects.Count == 1
                    ? document.FindObject(state.InsideObjects.First()) : null;
                var gradient = gradientObject is null ? null : GradientElement(document, gradientObject);
                var hit = segmentIndex == 0 && prepared is not null ? prepared.FirstHit
                    : gradient is null ? FindNearestHit(document, bvh, state.Ray, trackedInside,
                    hasOpticalAssemblies && state.Segments.Count > 0 ? state.Segments[^1] : null)
                    : PropagateGradient(document, gradientObject!, gradient, ref state,
                        settings.MaximumSegmentsPerRay, ref launchSegments, Checkpoint);
                if (hasGradients && (gradient is not null && hit is null
                    || hit is not null && (state.Segments.Count >= settings.MaximumSegmentsPerRay || launchSegments >= settings.MaximumSegmentsPerRay)))
                {
                    termination = NonSequentialTerminationReason.MaximumSegments;
                    truncatedPower += state.Ray.Intensity;
                    completed = true;
                    break;
                }
                if (hit is null)
                {
                    termination = NonSequentialTerminationReason.Escaped;
                    escapedPower += state.Ray.Intensity;
                    completed = true;
                    break;
                }

                var volumeScatter = false;
                NonSequentialBulkScatter? bulkModel = null;
                if (allowBulk && state.InsideObjects.Count != 0)
                {
                    // A later non-scattering solid still takes precedence over an enclosing scattering one.
                    NonSequentialObjectDefinition? bulkObject = null;
                    foreach (var id in state.InsideObjects)
                        if (document.TryFindObject(id, out var member) && member is not null
                            && SolidMaterial(member, document) == state.MaterialName
                            && (bulkObject is null || OpticalOrder(document, member) > OpticalOrder(document, bulkObject)))
                            bulkObject = member;
                    bulkModel = bulkObject?.Parameters.BulkScatter;
                    if (bulkModel is not null)
                    {
                        var flight = bulkModel.Photoluminescence is { } luminescent
                            ? -luminescent.MeanFreePath(state.Ray.WavelengthNanometers) * Math.Log(1 - random.NextDouble())
                            : bulkModel.FreeFlight(random);
                        if (flight < hit.Distance)
                        {
                            var point = state.Ray.Origin + flight * state.Ray.Direction;
                            hit = new(bulkObject!, flight, point, Vector3D.Zero, document.ToLocalPoint(bulkObject!.Id, point),
                                document.ToLocalDirection(bulkObject.Id, state.Ray.Direction), 0, false, true, MeshFacetInteraction.Inherit);
                            volumeScatter = true;
                        }
                    }
                }

                if (settings.MaximumIntersectionsPerRay is int limit)
                {
                    var intersections = hasGradients ? state.Segments.Count(s => s.ObjectId.HasValue) : state.Segments.Count;
                    if (intersections >= limit || launchSegments >= settings.MaximumSegmentsPerRay)
                    {
                        truncatedPower += state.Ray.Intensity;
                        termination = NonSequentialTerminationReason.MaximumSegments;
                        completed = true;
                        break;
                    }
                    launchSegments++;
                }
                else if (hasGradients) launchSegments++;
                var incidentMaterial = state.OpticalMedium ?? materials.Resolve(state.MaterialName);
                var distance = hit.Distance + state.PendingDistance;
                var path = state.PathLength + distance;
                var phaseIndex = gradient is not null ? gradient.Sample(Vector3D.Zero, state.Ray.WavelengthNanometers).Index
                    : state.Crystal?.PhaseIndex ?? incidentMaterial.RefractiveIndex(state.Ray.WavelengthNanometers);
                var opticalPath = state.OpticalPathLength + distance * phaseIndex;
                var enteringPower = state.Ray.Intensity;
                if (settings.ApplyBulkAbsorption && (hasOpticalAssemblies || fieldTracing || incidentMaterial.ExtinctionCoefficient(state.Ray.WavelengthNanometers) > 0))
                {
                    var attenuation = Propagation.HomogeneousPowerAttenuation.Evaluate(incidentMaterial.ExtinctionCoefficient(state.Ray.WavelengthNanometers), state.Ray.WavelengthNanometers, distance);
                    var attenuated = state.Ray.Intensity * attenuation;
                    absorbedPower += state.Ray.Intensity - attenuated;
                    state = state with { Ray = state.Ray with { Intensity = attenuated } };
                }
                var incomingIntensity = state.Ray.Intensity;
                ledger?.Enter(hit.ReportObjectId ?? hit.Item.Id, hit.ReportFaceNumber ?? hit.FaceNumber,
                    WaveBin(state.Ray.WavelengthNanometers), incomingIntensity, state.Segments,
                    absorbedPower.Value, detectorPower.Value, truncatedPower.Value, declaredPowerGain.Value);
                if (volumes.Length > 0)
                {
                    if (enteringPower != incomingIntensity) hit = hit with { VolumeEntryPowerWatts = enteringPower };
                    var start = state.Ray.Origin - state.Ray.Direction * state.PendingDistance;
                    var waveNumber = wavelengths.FindNearestNumber(state.Ray.WavelengthNanometers);
                    foreach (var volume in volumes)
                        volume.Add(start, hit.WorldPoint, incomingIntensity, waveNumber, state.Segments.Count == 0,
                            enteringPower, state.Segments.Count == 0 ? null : state.Segments[^1].Start);
                }
                if (phaseTracing) state = state with { FieldRefractiveIndex = phaseIndex };
                if (state.Field is { } propagatingField)
                {
                    var propagated = propagatingField.Propagate(distance * phaseIndex, state.Ray.WavelengthNanometers);
                    if (hasWaveplates && state.Crystal is null && splittingMode == NonSequentialSplittingMode.FullFresnel)
                    {
                        var plateObject = state.InsideObjects.Select(id => document.TryFindObject(id, out var item) ? item : null)
                            .FirstOrDefault(o => o?.Parameters.Waveplate is not null && SolidMaterial(o, document) == state.MaterialName);
                        if (plateObject?.Parameters.Waveplate is { SplitEigenmodes: false } plate)
                        {
                            var axis = document.ToWorldDirection(plateObject.Id, plate.LocalAxis); axis /= axis.Length;
                            var no = incidentMaterial.RefractiveIndex(state.Ray.WavelengthNanometers);
                            var ne = materials.Resolve(plate.ExtraordinaryMaterial).RefractiveIndex(state.Ray.WavelengthNanometers);
                            var ellipsoid = new OpticalIndexEllipsoid(axis, no, ne, true);
                            var effective = ellipsoid.WaveplatePhaseIndex(state.Ray.Direction,
                                state.WaveplateEntryNormal ?? state.Ray.Direction);
                            propagated = propagated.Retard(state.Ray.Direction, axis, distance * (effective - no), state.Ray.WavelengthNanometers);
                        }
                    }
                    state = state with { Field = propagated, FieldRefractiveIndex = phaseIndex };
                }

                if (hit.Item.Parameters is DetectorVolumeParameters)
                {
                    // This boundary samples the path, without inserting an optical interface.
                    var direction = state.Ray.Direction;
                    state.Segments.Add(Segment(state, hit, path, opticalPath, direction, RayInteractionKind.Transmitted));
                    state = state with
                    {
                        Ray = state.Ray with { Origin = hit.WorldPoint + direction * OriginOffset },
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }
                if (hit.Item.Parameters.Slide is { } slide)
                {
                    var plane = (PlaneRectangleParameters)hit.Item.Parameters;
                    var power = incomingIntensity * slide.Transmittance(hit.LocalPoint.X, hit.LocalPoint.Y,
                        plane.WidthMillimeters, plane.HeightMillimeters, state.Ray.WavelengthNanometers);
                    var direction = state.Ray.Direction;
                    var scatter = settings.TraceSurfaceScattering ? plane.GaussianScattering?.Face(hit.FaceNumber) : null;
                    if (scatter is { Fraction: > 0 })
                    {
                        var hemisphere = hit.LocalDirection.Z >= 0 ? new Vector3D(0, 0, 1) : new Vector3D(0, 0, -1);
                        direction = Normalize(document.ToWorldDirection(hit.Item.Id,
                            NonSequentialGaussianScattering.Sample(scatter, Normalize(hit.LocalDirection), hemisphere, random, Checkpoint)));
                        power *= scatter.Survival;
                    }
                    absorbedPower += incomingIntensity - power;
                    state.Segments.Add(Segment(state, hit, path, opticalPath, direction,
                        scatter is { Fraction: > 0 } ? RayInteractionKind.DiffuseTransmission : RayInteractionKind.Transmitted)
                        with
                    { Intensity = power, VolumeArrivalPowerWatts = volumes.Length > 0 ? incomingIntensity : null });
                    if (power == 0) { termination = NonSequentialTerminationReason.Absorbed; completed = true; break; }
                    state = state with
                    {
                        Ray = state.Ray with { Origin = hit.WorldPoint + direction * OriginOffset, Direction = direction, Intensity = power },
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }
                if (volumeScatter)
                {
                    var direction = bulkModel!.Direction(state.Ray.Direction, random);
                    var phase = 2 * Math.PI * random.NextDouble();
                    var field = state.Field;
                    if (field is not null && bulkModel.Photoluminescence is not null)
                        field = NonSequentialFieldState.Create(direction, null, field.CoherenceGroup);
                    else if (field is not null)
                    {
                        var transportNormal = state.Ray.Direction + direction;
                        if (transportNormal.Length < 1e-12) transportNormal = state.Ray.Direction;
                        field = field.Apply(state.Ray.Direction, direction, Normalize(transportNormal), System.Numerics.Complex.One, System.Numerics.Complex.One).State;
                        field = field.Propagate(phase / (2 * Math.PI) * (field.PhaseWavelengthNanometers ?? state.Ray.WavelengthNanometers) * 1e-6,
                            field.PhaseWavelengthNanometers ?? state.Ray.WavelengthNanometers);
                    }
                    state.Segments.Add(Segment(state, hit, path, opticalPath, direction, RayInteractionKind.VolumeScattered));
                    if (bulkMode == NonSequentialBulkScatterMode.Once) allowBulk = false;
                    if (bulkModel.Photoluminescence is { } photo)
                    {
                        var emission = photo.Emit(state.Ray.WavelengthNanometers, random);
                        var power = state.Ray.Intensity * emission.Fraction;
                        absorbedPower += state.Ray.Intensity - power;
                        if (power == 0)
                        {
                            termination = NonSequentialTerminationReason.Absorbed;
                            completed = true;
                            break;
                        }
                        state = state with
                        {
                            Ray = state.Ray with { WavelengthNanometers = emission.Nanometers, Intensity = power },
                            ScalarSource = state.ScalarSource is { } sourcePhase
                                ? sourcePhase with { WavelengthNanometers = emission.Nanometers } : null
                        };
                        if (field is not null) field = field with { PhaseWavelengthNanometers = emission.Nanometers };
                    }
                    else if (bulkModel.WavelengthShift is { } shift && wavelengths.FindNumber(state.Ray.WavelengthNanometers) == shift.From)
                    {
                        // Record the incoming wavelength on this flight. The next flight
                        // carries one longer-wavelength photon per scattered photon.
                        var target = document.Wavelengths[shift.To - 1].Nanometers;
                        var power = state.Ray.Intensity * (state.Ray.WavelengthNanometers / target);
                        absorbedPower += state.Ray.Intensity - power;
                        state = state with
                        {
                            Ray = state.Ray with { WavelengthNanometers = target, Intensity = power },
                            ScalarSource = state.ScalarSource is { } active ? active with { WavelengthNanometers = target } : null
                        };
                        if (field is not null) field = field with { PhaseWavelengthNanometers = target };
                    }
                    state = state with
                    {
                        Ray = state.Ray with { Origin = hit.WorldPoint + OriginOffset * direction, Direction = direction },
                        Field = field,
                        ScalarSource = state.ScalarSource is { } scalar ? scalar with { InitialPhaseRadians = Math.IEEERemainder(scalar.InitialPhaseRadians + phase, 2 * Math.PI) } : null,
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }

                if (hit.Item.Kind == NonSequentialObjectKind.DetectorRectangle)
                {
                    var detector = (DetectorRectangleParameters)hit.Item.Parameters;
                    if (!detector.FrontOnly || hit.LocalDirection.Z > 0)
                    {
                        if (detector.IncidentSurface is { } port && !port.PassesAperture(hit.LocalPoint))
                        {
                            absorbedPower += incomingIntensity; state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                            termination = NonSequentialTerminationReason.Absorbed; completed = true; break;
                        }
                        if (!detector.Absorb) ledger?.Observe(incomingIntensity);
                        detectors[hit.Item.Id].Add(
                            hit.LocalPoint,
                            Normalize(hit.LocalDirection),
                            wavelengths.FindNumber(state.Ray.WavelengthNanometers),
                            incomingIntensity,
                            state.Field is null ? null : new NonSequentialIncidentField(state.Field, incomingIntensity, state.FieldRefractiveIndex),
                            document, state.Ray.Direction, state.Ray.WavelengthNanometers, settings.CoherentDetection,
                            state.ScalarSource?.At(opticalPath, state.FieldRefractiveIndex));
                        if (detector.Polar?.Reflective != true)
                            state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                        if (detector.Absorb)
                        {
                            detectorPower += incomingIntensity;
                            termination = NonSequentialTerminationReason.DetectorHit;
                            completed = true;
                            break;
                        }

                        if (detector.Polar?.Reflective != true)
                        {
                            state = state with
                            {
                                Ray = state.Ray with { Origin = hit.WorldPoint + state.Ray.Direction * OriginOffset },
                                PendingDistance = OriginOffset,
                                PathLength = path,
                                OpticalPathLength = opticalPath
                            };
                            continue;
                        }
                    }
                }

                if (hit.UndefinedNormal)
                {
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                    truncatedPower += state.Ray.Intensity;
                    termination = NonSequentialTerminationReason.InvalidRay;
                    completed = true;
                    break;
                }
                if (hit.SharedMediumInterior)
                {
                    // The flight already accumulated phase, absorption and OPL.
                    // Keep the internal hit without a second interface loss.
                    // Track the crossed volume, without changing the medium
                    // or sharing mutable membership between split branches.
                    if (hit.Item.Parameters is FreeformZParameters)
                        state = state with { InsideObjects = TransmittedMembers(state, hit) };
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, RayInteractionKind.Transmitted));
                    state = state with
                    {
                        Ray = state.Ray with { Origin = hit.WorldPoint + state.Ray.Direction * OriginOffset },
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }
                if (hit.Item.Parameters is OpticalAssemblyParameters assembly)
                {
                    var boundary = ResolveAssemblyBoundary(assembly, hit);
                    var wave = state.Ray.WavelengthNanometers;
                    if (Math.Abs(incidentMaterial.RefractiveIndex(wave) - boundary.Incident.RefractiveIndex(wave)) > 1e-11)
                        throw new InvalidDataException($"复合镜组入射介质与当前光线介质不一致；不能跳过介质边界。face={hit.FaceNumber}, distance={hit.Distance:G17}, current={incidentMaterial.Name}, expected={boundary.Incident.Name}");
                    if (boundary.Clipped)
                    {
                        absorbedPower += incomingIntensity; state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                        termination = NonSequentialTerminationReason.Absorbed; completed = true; break;
                    }
                    var response = AssemblyOptics(state.Ray, hit.WorldNormal, boundary);
                    if (!settings.UseUnpolarizedFresnel && !fieldTracing)
                        response = (response.Reflection, response.Transmission, response.Tir ? 1 : 0, response.Tir ? 0 : 1, response.Tir);
                    NonSequentialFieldState? assemblyR = null, assemblyT = null;
                    if (state.Field is not null)
                    {
                        var fields = InterfaceFields(state, hit.WorldNormal, response.Reflection, response.Transmission,
                            boundary.Incident, boundary.Destination, response.Tir, boundary.Coating, boundary.Reverse,
                            assembly.IdealCoatings?.Transmission(hit.FaceNumber, settings.UsePolarization));
                        assemblyR = fields.R; assemblyT = fields.T;
                        response = (response.Reflection, response.Transmission, fields.Reflection, fields.Transmission, response.Tir);
                    }
                    var surviving = response.R + response.T;
                    absorbedPower += incomingIntensity * Math.Max(0, 1 - surviving);
                    if (surviving == 0) { state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null)); termination = NonSequentialTerminationReason.Absorbed; completed = true; break; }
                    var reflectionKind = response.Tir ? RayInteractionKind.TotalInternalReflection : RayInteractionKind.Reflected;
                    if (splittingMode == NonSequentialSplittingMode.FullFresnel && response.R > 0 && response.T > 0)
                    {
                        var prefix = state.Segments.ToArray(); state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                        Emit(Complete(state, NonSequentialTerminationReason.Split));
                        Enqueue(response.Reflection, incomingIntensity * response.R, boundary.Incident, reflectionKind, assemblyR);
                        Enqueue(response.Transmission, incomingIntensity * response.T, boundary.Destination, RayInteractionKind.Transmitted, assemblyT);
                        termination = NonSequentialTerminationReason.Split; completed = true; break;
                        void Enqueue(Vector3D direction, double power, IMaterial medium, RayInteractionKind kind, NonSequentialFieldState? field)
                        {
                            if (DiscardChild(power, state.InitialIntensity)) return;
                            var id = nextBranchId++; var list = prefix.ToList(); list.Add(Segment(state, hit, path, opticalPath, direction, kind) with { BranchId = id, Intensity = power });
                            QueueChild(Advance(state with { Id = id, ParentId = state.Id, Level = state.Level + 1, Segments = list }, direction, power, medium, field));
                        }
                    }
                    bool reflect = response.T == 0 || (splittingMode == NonSequentialSplittingMode.SimpleStochastic && random.NextDouble() < response.R / surviving);
                    var direction = reflect ? response.Reflection : response.Transmission; var medium = reflect ? boundary.Incident : boundary.Destination;
                    var power = incomingIntensity * (splittingMode == NonSequentialSplittingMode.SimpleStochastic ? surviving : reflect ? response.R : response.T);
                    if (splittingMode == NonSequentialSplittingMode.None && !reflect) truncatedPower += incomingIntensity * response.R;
                    state.Segments.Add(Segment(state, hit, path, opticalPath, direction, reflect ? reflectionKind : RayInteractionKind.Transmitted));
                    state = Advance(state, direction, power, medium, reflect ? assemblyR : assemblyT); continue;
                    BranchState Advance(BranchState previous, Vector3D direction, double power, IMaterial medium, NonSequentialFieldState? field)
                    {
                        var epsilon = AssemblyOffset(hit);
                        return previous with
                        {
                            Ray = previous.Ray with { Origin = hit.WorldPoint + direction * epsilon, Direction = direction, Intensity = power },
                            Field = field,
                            MaterialName = medium.Name,
                            OpticalMedium = medium,
                            PendingDistance = epsilon,
                            PathLength = path,
                            OpticalPathLength = opticalPath
                        };
                    }
                }

                var behavior = hit.MeshInteraction switch
                {
                    MeshFacetInteraction.Reflect => NonSequentialSurfaceBehavior.Reflective,
                    MeshFacetInteraction.Absorb => NonSequentialSurfaceBehavior.Absorbing,
                    _ => Behavior(hit.Item)
                };
                if (bsdfs.TryGetValue(hit.Item.Id, out var bsdf))
                {
                    var bsdfNormal = hit.WorldNormal;
                    if (Dot(state.Ray.Direction, bsdfNormal) > 0) bsdfNormal = -bsdfNormal;
                    Vector3D? materialTangent = null;
                    if (hit.Item.SurfaceBsdf?.MeasuredData?.Coordinates == BsdfCoordinates.FixedMaterialAxes)
                    {
                        var axes = hit.Item.SurfaceBsdf.WorldAxes(document, hit.Item.Id);
                        var projected = axes.X - bsdfNormal * Dot(axes.X, bsdfNormal);
                        if (projected.Length < 1e-12)
                        {
                            // The second chart axis is object-local too, so poles never depend on world orientation.
                            projected = axes.Y - bsdfNormal * Dot(axes.Y, bsdfNormal);
                        }
                        materialTangent = projected;
                    }
                    double bsdfN1 = 1, bsdfN2 = 1;
                    if (hit.Item.SurfaceBsdf?.MeasuredData?.ZemaxDefinition?.Transmission == true || hit.Item.SurfaceBsdf?.MeasuredData?.SpeosPeak is not null && hit.Item.SurfaceBsdf.MeasuredData.HasTransmission)
                    {
                        var destination = TransmissionMaterial(document, bvh, state, hit, trackedInside, probeBeyond: false);
                        bsdfN1 = incidentMaterial.RefractiveIndex(state.Ray.WavelengthNanometers);
                        bsdfN2 = materials.Resolve(destination).RefractiveIndex(state.Ray.WavelengthNanometers);
                    }
                    var context = new BsdfContext(-state.Ray.Direction, bsdfNormal, state.Ray.WavelengthNanometers,
                        Dot(state.Ray.Direction, hit.WorldNormal) > 0 ? BsdfSide.Back : BsdfSide.Front, materialTangent, bsdfN1, bsdfN2);
                    var sample = bsdf.Sample(context, random.NextDouble(), random.NextDouble());
                    if (context.MaterialTangent is { } tangent)
                    {
                        materialSamples++; materialXSum += Dot(sample.Direction, tangent);
                        materialYSum += Dot(sample.Direction, BsdfContext.Cross(context.SurfaceNormal, tangent));
                    }
                    // Match the normalized direction used by Evaluate/Pdf, especially at grazing angles.
                    var signedCosine = Dot(BsdfContext.Unit(sample.Direction), context.SurfaceNormal); var cosine = Math.Abs(signedCosine);
                    var transmitted = sample.Lobe == BsdfLobe.DiffuseTransmission;
                    if (!double.IsFinite(sample.Pdf) || sample.Pdf <= 0 || !double.IsFinite(sample.Value) || sample.Value < 0
                        || !Enum.IsDefined(sample.Lobe) || (transmitted ? signedCosine >= 0 : signedCosine <= 0))
                        throw new InvalidOperationException("BSDF returned an invalid reflection sample.");
                    var weight = sample.Value * cosine / sample.Pdf;
                    if (!double.IsFinite(weight) || weight < 0 || weight > 1 + 32 * 2.2204460492503131e-16)
                        throw new InvalidOperationException("BSDF sampling produced invalid or non-passive power.");
                    var scatteredPower = incomingIntensity * Math.Min(1, weight);
                    absorbedPower += incomingIntensity - scatteredPower;
                    bsdfSamples++; bsdfIncoming += incomingIntensity;
                    if (transmitted) bsdfTransmitted += scatteredPower; else bsdfReflected += scatteredPower;
                    bsdfAbsorbed += incomingIntensity - scatteredPower;
                    cosineSum += cosine; cosineSquaredSum += cosine * cosine;
                    minimumPdf = Math.Min(minimumPdf, sample.Pdf); maximumPdf = Math.Max(maximumPdf, sample.Pdf);
                    if (scatteredPower == 0)
                    {
                        state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                        termination = NonSequentialTerminationReason.Absorbed; completed = true; break;
                    }
                    if (transmitted) transmittedSamples++; else reflectedSamples++;
                    var scatteredMaterial = state.MaterialName; var scatteredInside = state.InsideObjects;
                    if (transmitted)
                    {
                        scatteredMaterial = TransmissionMaterial(document, bvh, state, hit, trackedInside, probeBeyond: false);
                        _ = materials.Resolve(scatteredMaterial);
                        scatteredInside = TransmittedMembers(state, hit);
                    }
                    state.Segments.Add(Segment(state, hit, path, opticalPath, sample.Direction, transmitted ? RayInteractionKind.DiffuseTransmission : RayInteractionKind.DiffuseReflection)
                        with
                    { Intensity = scatteredPower, VolumeArrivalPowerWatts = volumes.Length > 0 ? incomingIntensity : null });
                    state = state with
                    {
                        Ray = state.Ray with { Origin = hit.WorldPoint + sample.Direction * OriginOffset, Direction = sample.Direction, Intensity = scatteredPower },
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath,
                        MaterialName = scatteredMaterial,
                        InsideObjects = scatteredInside,
                        OpticalMedium = hasOpticalAssemblies ? (transmitted ? materials.Resolve(scatteredMaterial) : state.OpticalMedium) : null
                    };
                    continue;
                }
                if (behavior == NonSequentialSurfaceBehavior.Absorbing)
                {
                    absorbedPower += incomingIntensity;
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                    termination = NonSequentialTerminationReason.Absorbed;
                    completed = true;
                    break;
                }

                var normal = hit.WorldNormal;
                if (Dot(state.Ray.Direction, normal) > 0) normal = -normal;
                var surface = ResolveOpticalSurface(document, hit);
                var grating = surface.FaceNumber == 1 ? surface.Owner.Parameters.Grating : null;
                if (grating is not null && surface.Owner.Parameters.LambertianSettings?.ReflectiveGrating == true)
                    behavior = NonSequentialSurfaceBehavior.Reflective;
                var lambertian = settings.TraceSurfaceScattering ? surface.Owner.Parameters.LambertianSettings?.Face(surface.FaceNumber) : null;
                var abg = settings.TraceSurfaceScattering ? surface.Owner.Parameters.AbgScattering : null;
                tabularMirrors.TryGetValue(hit.Item.Id, out var tabularMirror);
                if (behavior == NonSequentialSurfaceBehavior.Reflective && grating is null && lambertian is null && abg is null && tabularMirror is null)
                {
                    var reflected = Normalize(Reflect(state.Ray.Direction, normal));
                    var mirrorParameters = hit.Item.Parameters;
                    var mirrorIncident = incidentMaterial;
                    if (mirrorParameters is MeshObjectParameters { Gradient: not null })
                    {
                        // POB reflective facets use the MIRROR substrate, even when
                        // the object's other facets bound a transparent GRIN medium.
                        mirrorParameters = mirrorParameters with { MirrorSubstrate = new(.7, 7) };
                        if (gradient is not null)
                            mirrorIncident = new ConstantIndexMaterial("GRIN", GradientBoundaryIndex(hit, gradient, state.Ray.WavelengthNanometers));
                    }
                    var mirror = MirrorResponse(mirrorParameters, state, reflected, normal, mirrorIncident, settings.UseUnpolarizedFresnel);
                    var gaussian = settings.TraceSurfaceScattering ? hit.Item.Parameters.GaussianScattering?.Face(hit.FaceNumber) : null;
                    if (gaussian is { Fraction: > 0 })
                    {
                        reflected = Normalize(document.ToWorldDirection(hit.Item.Id,
                            NonSequentialGaussianScattering.Sample(gaussian,
                                document.ToLocalDirection(hit.Item.Id, reflected), document.ToLocalDirection(hit.Item.Id, normal),
                                random, Checkpoint)));
                        var scatteredPower = incomingIntensity * mirror.Fraction * gaussian.Survival;
                        absorbedPower += incomingIntensity - scatteredPower;
                        state.Segments.Add(Segment(state, hit, path, opticalPath, reflected, RayInteractionKind.DiffuseReflection)
                            with
                        { Intensity = scatteredPower, VolumeArrivalPowerWatts = volumes.Length > 0 ? incomingIntensity : null });
                        state = state with
                        {
                            Ray = state.Ray with { Origin = hit.WorldPoint + reflected * OriginOffset, Direction = reflected, Intensity = scatteredPower },
                            PendingDistance = OriginOffset,
                            PathLength = path,
                            OpticalPathLength = opticalPath
                        };
                        if (scatteredPower == 0) { termination = NonSequentialTerminationReason.Absorbed; completed = true; break; }
                        continue;
                    }
                    var mirrorPower = incomingIntensity * mirror.Fraction;
                    absorbedPower += incomingIntensity - mirrorPower;
                    var mirrorSegment = Segment(state, hit, path, opticalPath, reflected, RayInteractionKind.Reflected);
                    state.Segments.Add(hit.Item.Parameters is MeshObjectParameters { Gradient: not null }
                        ? mirrorSegment with { Intensity = mirrorPower, VolumeArrivalPowerWatts = volumes.Length > 0 ? incomingIntensity : null } : mirrorSegment);
                    state = state with
                    {
                        Ray = state.Ray with { Origin = hit.WorldPoint + reflected * OriginOffset, Direction = reflected, Intensity = mirrorPower },
                        Field = mirror.Field,
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }

                if (splitCrystals && (state.Crystal is not null || hit.Item.Parameters.Waveplate is { SplitEigenmodes: true }))
                {
                    if (!hit.IsSolid || behavior != NonSequentialSurfaceBehavior.Refractive || grating is not null
                        || lambertian is not null || abg is not null || tabularMirror is not null)
                        throw new NotSupportedException("分离双折射模式要求闭合、无散射的折射界面。");
                    var children = CrystalBoundary(document, bvh, state, hit, materials, incidentMaterial, trackedInside);
                    var prefix = state.Segments.ToArray();
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                    termination = NonSequentialTerminationReason.Split;
                    Emit(Complete(state, termination));
                    foreach (var child in children)
                    {
                        var power = child.Ray.Intensity;
                        if (child.Suppressed) { truncatedPower += power; continue; }
                        if (DiscardChild(power, state.InitialIntensity)) continue;
                        var id = nextBranchId++;
                        var segments = prefix.ToList();
                        segments.Add(Segment(state, hit, path, opticalPath, child.Ray.Direction,
                            child.Reflected ? RayInteractionKind.Reflected : RayInteractionKind.Transmitted)
                            with
                        { BranchId = id, Intensity = power });
                        QueueChild(new BranchState(id, state.Id, state.Level + 1, state.SourceObjectId,
                            child.Ray, child.Material, child.Inside, segments, path, opticalPath, state.InitialIntensity,
                            PendingDistance: OriginOffset, Field: child.Field, WaveplateEntryNormal: hit.WorldNormal,
                            ScalarSource: state.ScalarSource, SobolIndex: state.SobolIndex, Crystal: child.Crystal));
                    }
                    completed = true;
                    break;
                }
                var nextMaterialName = behavior == NonSequentialSurfaceBehavior.Reflective ? state.MaterialName
                    : TransmissionMaterial(document, bvh, state, hit, trackedInside, hasWaveplates || hit.Item.Parameters is FreeformZParameters);
                var nextMaterial = materials.Resolve(nextMaterialName);
                var n1 = incidentMaterial.RefractiveIndex(state.Ray.WavelengthNanometers);
                var n2 = nextMaterial.RefractiveIndex(state.Ray.WavelengthNanometers);
                if (hasGradients && GradientElement(document, hit.Item) is { } boundaryLens)
                {
                    if (hit.Entering) n2 = GradientBoundaryIndex(hit, boundaryLens, state.Ray.WavelengthNanometers);
                    else n1 = GradientBoundaryIndex(hit, boundaryLens, state.Ray.WavelengthNanometers);
                }
                var optical = RefractAndFresnel(state.Ray.Direction, normal, n1, n2);
                var idealTransmission = surface.Owner.Parameters.IdealCoatings?.Transmission(surface.FaceNumber, settings.UsePolarization);
                var spectralTable = settings.UsePolarization && surface.Owner.Parameters is BoxParameters { SpectralCoating: { } table }
                    && table.FaceNumber == surface.FaceNumber ? table : null;
                if (spectralTable is not null)
                    idealTransmission = spectralTable.Transmission(state.Ray.WavelengthNanometers);
                if (idealTransmission is { } transmittance && !optical.TotalInternalReflection)
                    optical = optical with { Reflectance = 1 - transmittance };
                if (!settings.UseUnpolarizedFresnel && !fieldTracing && idealTransmission is null)
                    optical = optical with { Reflectance = optical.TotalInternalReflection ? 1 : 0 };
                var suppressReflection = fieldTracing && splittingMode == NonSequentialSplittingMode.FullFresnel
                    && (hit.Item.Parameters.Waveplate?.TraceReflections == false || state.InsideObjects.Any(id =>
                        document.TryFindObject(id, out var insideItem) && insideItem.Parameters.Waveplate?.TraceReflections == false));
                var transmissionFraction = 1 - optical.Reflectance;
                NonSequentialFieldState? reflectedField = null, transmittedField = null;
                if (behavior == NonSequentialSurfaceBehavior.Reflective)
                {
                    // An incident-power order table already contains the reflective
                    // interface efficiency; applying the substrate again double counts it.
                    var tabulated = grating is { SplitByTable: true, EfficienciesIncludeInterfaceLoss: true }
                        && splittingMode != NonSequentialSplittingMode.None;
                    var mirror = MirrorResponse(tabulated ? hit.Item.Parameters with { MirrorSubstrate = null } : hit.Item.Parameters,
                        state, optical.Reflected, normal, incidentMaterial, settings.UseUnpolarizedFresnel);
                    optical = optical with { Reflectance = mirror.Fraction };
                    transmissionFraction = 0;
                    reflectedField = mirror.Field;
                    absorbedPower += incomingIntensity * (1 - mirror.Fraction);
                }
                else if (state.Field is not null)
                {
                    var film = (surface.Owner.Parameters as StandardLensParameters)?.LayeredCoating;
                    var layer = film?.FaceNumber == surface.FaceNumber ? film.Build(state.Ray.WavelengthNanometers) : null;
                    var incoming = gradient is null ? incidentMaterial : new ConstantIndexMaterial("GRIN", n1);
                    var after = hasGradients && hit.Entering && GradientElement(document, hit.Item) is not null
                        ? new ConstantIndexMaterial("GRIN", n2) : nextMaterial;
                    var fields = InterfaceFields(state, normal, optical.Reflected, optical.Transmitted, incoming,
                        after, optical.TotalInternalReflection, coating: layer, reverse: !hit.Entering, idealTransmission: idealTransmission,
                        realFilmPorts: layer is not null, zeroPhaseTable: spectralTable is not null);
                    reflectedField = fields.R; transmittedField = fields.T;
                    optical = optical with { Reflectance = fields.Reflection };
                    transmissionFraction = fields.Transmission;
                    absorbedPower += incomingIntensity * Math.Max(0, 1 - fields.Reflection - fields.Transmission);
                    // In common-path waveplate mode the Jones vector retains its
                    // transverse amplitudes. At entry from an isotropic medium,
                    // the ray flux is weighted by its ordinary/extraordinary components.
                    if (hit.Entering && hit.Item.Parameters.Waveplate is { } enteringPlate
                        && splittingMode == NonSequentialSplittingMode.FullFresnel
                        && !state.InsideObjects.Any(id => document.TryFindObject(id, out var inside) && inside.Parameters.Waveplate is not null))
                    {
                        var axis = document.ToWorldDirection(hit.Item.Id, enteringPlate.LocalAxis);
                        axis -= state.Ray.Direction * Dot(axis, state.Ray.Direction);
                        if (axis.Length > 1e-14)
                        {
                            axis /= axis.Length;
                            var e1 = state.Field.First.Field; var e2 = state.Field.Second.Field;
                            var along1 = e1.X * axis.X + e1.Y * axis.Y + e1.Z * axis.Z;
                            var along2 = e2.X * axis.X + e2.Y * axis.Y + e2.Z * axis.Z;
                            var fraction = (along1.Magnitude * along1.Magnitude + along2.Magnitude * along2.Magnitude) / state.Field.Power;
                            var extra = materials.Resolve(enteringPlate.ExtraordinaryMaterial);
                            var extraOptical = RefractAndFresnel(state.Ray.Direction, normal, n1, extra.RefractiveIndex(state.Ray.WavelengthNanometers));
                            var extraFields = InterfaceFields(state, normal, extraOptical.Reflected, extraOptical.Transmitted,
                                incidentMaterial, extra, extraOptical.TotalInternalReflection);
                            optical = optical with { Reflectance = fields.Reflection * (1 - fraction) + extraFields.Reflection * fraction };
                            transmissionFraction = fields.Transmission * (1 - fraction) + extraFields.Transmission * fraction;
                        }
                    }
                }
                if (grating is null && (lambertian is not null || abg is not null || tabularMirror is not null))
                {
                    var distribution = abg?.At(-Dot(state.Ray.Direction, normal), state.Ray.WavelengthNanometers, document.Wavelengths);
                    SurfaceScatterPathSet paths;
                    var targets = surface.Owner.Parameters.ImportanceSampling is { Enabled: true } sampling ? sampling : null;
                    if (tabularMirror is not null)
                    {
                        var context = new BsdfContext(-state.Ray.Direction, normal, state.Ray.WavelengthNanometers,
                            Dot(state.Ray.Direction, hit.WorldNormal) > 0 ? BsdfSide.Back : BsdfSide.Front);
                        var survival = tabularMirror.Integrate(context).Total;
                        absorbedPower += incomingIntensity * optical.Reflectance * (1 - survival);
                        var selected = targets is null ? null : TargetedReflections(document, targets, hit.WorldPoint,
                            normal, tabularMirror, context, optical.Reflectance, survival, random);
                        paths = selected ?? TabularReflectionPaths(tabularMirror, context, hit.Item.SurfaceBsdf!.MirrorScatterRays,
                            optical.Reflectance * survival, splittingMode, random);
                    }
                    else if (targets is not null && lambertian is { Fraction: 1 }
                        && TargetedReflections(document, targets, hit.WorldPoint, normal, null, null,
                            optical.Reflectance, 1, random) is { } targeted) paths = targeted;
                    else paths = SurfaceScatterPaths(distribution?.Total ?? lambertian!.Fraction,
                        abg?.ScatterRayCount ?? lambertian!.ScatterRayCount, normal, optical.Reflected, optical.Transmitted,
                        optical.Reflectance, transmissionFraction, splittingMode, random, distribution);
                    truncatedPower += incomingIntensity * paths.OmittedFraction;
                    var prefix = state.Segments.ToArray();
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                    termination = NonSequentialTerminationReason.Split;
                    Emit(Complete(state, termination));
                    foreach (var scattered in paths.Rays)
                    {
                        Checkpoint();
                        var power = incomingIntensity * scattered.Fraction;
                        if (power <= 0) continue;
                        if (DiscardChild(power, state.InitialIntensity)) continue;
                        var childId = nextBranchId++;
                        var inside = scattered.Reflected ? new HashSet<Guid>(state.InsideObjects) : TransmittedMembers(state, hit);
                        var interaction = scattered.Diffuse
                            ? scattered.Reflected ? RayInteractionKind.DiffuseReflection : RayInteractionKind.DiffuseTransmission
                            : scattered.Reflected ? optical.TotalInternalReflection ? RayInteractionKind.TotalInternalReflection : RayInteractionKind.Reflected
                                : RayInteractionKind.Transmitted;
                        var segments = prefix.ToList();
                        segments.Add(Segment(state, hit, path, opticalPath, scattered.Direction, interaction)
                            with
                        { BranchId = childId, Intensity = power });
                        var field = scattered.Reflected ? reflectedField : transmittedField;
                        if (scattered.Diffuse && field is not null) field = field.ProjectTransverse(scattered.Direction);
                        QueueChild(new BranchState(childId, state.Id, state.Level + 1, state.SourceObjectId,
                            state.Ray with
                            {
                                Origin = hit.WorldPoint + OriginOffset * scattered.Direction,
                                Direction = scattered.Direction,
                                Intensity = power
                            },
                            scattered.Reflected ? state.MaterialName : nextMaterialName, inside, segments, path, opticalPath,
                            state.InitialIntensity, PendingDistance: OriginOffset, Field: field, FieldRefractiveIndex: scattered.Reflected ? n1 : n2, OpticalMedium: hasOpticalAssemblies
                                ? scattered.Reflected ? state.OpticalMedium : nextMaterial : null));
                    }
                    completed = true; break;
                }
                if (grating is not null)
                {
                    var paths = DiffractedPaths(document, surface, state, grating, normal, n1, n2,
                        optical.Reflected, optical.Transmitted, optical.Reflectance, transmissionFraction,
                        reflectedField, transmittedField, splittingMode, random,
                        behavior == NonSequentialSurfaceBehavior.Reflective, lambertian,
                        lambertian is { ForceReflection: true } && state.SobolIndex >= 0 && state.Segments.Count == 0
                            ? (gratingStreams ??= new()) : null, settings.RandomSeed);
                    absorbedPower += incomingIntensity * paths.AbsorbedFraction;
                    declaredPowerGain += incomingIntensity * paths.DeclaredGainFraction;
                    truncatedPower += incomingIntensity * paths.OmittedFraction;
                    var prefix = state.Segments.ToArray();
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                    termination = NonSequentialTerminationReason.Split;
                    Emit(Complete(state, termination));
                    foreach (var diffracted in paths.Rays)
                    {
                        var power = incomingIntensity * diffracted.Fraction;
                        if (power <= 0) continue;
                        if (DiscardChild(power, state.InitialIntensity)) continue;
                        var childId = nextBranchId++;
                        var inside = diffracted.Reflected ? new HashSet<Guid>(state.InsideObjects) : TransmittedMembers(state, hit);
                        // Keep geometric OPL separate from the phase jump. A grating
                        // can add negative phase without creating negative travel.
                        var opd = opticalPath;
                        var scalar = state.ScalarSource;
                        if (scalar is not null) scalar = scalar with
                        {
                            InitialPhaseRadians = Math.IEEERemainder(scalar.InitialPhaseRadians
                            + 2 * Math.PI * Math.IEEERemainder(diffracted.Path / (state.Ray.WavelengthNanometers * 1e-6), 1), 2 * Math.PI)
                        };
                        var segments = prefix.ToList();
                        segments.Add(Segment(state, hit, path, opd, diffracted.Direction,
                            diffracted.Diffuse ? RayInteractionKind.DiffuseReflection :
                                diffracted.Reflected ? RayInteractionKind.Reflected : RayInteractionKind.Transmitted)
                            with
                        { BranchId = childId, Intensity = power });
                        QueueChild(new BranchState(childId, state.Id, state.Level + 1, state.SourceObjectId,
                            state.Ray with { Origin = hit.WorldPoint + OriginOffset * diffracted.Direction, Direction = diffracted.Direction, Intensity = power },
                            diffracted.Reflected ? state.MaterialName : nextMaterialName, inside, segments, path, opd,
                            state.InitialIntensity, PendingDistance: OriginOffset,
                            OpticalMedium: hasOpticalAssemblies ? (diffracted.Reflected ? state.OpticalMedium : nextMaterial) : null,
                            Field: diffracted.Field, WaveplateEntryNormal: hit.WorldNormal, ScalarSource: scalar));
                    }
                    completed = true; break;
                }

                var gradientScatter = settings.TraceSurfaceScattering && surface.Owner.Parameters is StandardLensParameters { Gradient: not null }
                    ? surface.Owner.Parameters.GaussianScattering?.Face(surface.FaceNumber) : null;
                var scatterGradient = gradientScatter is { Fraction: > 0 };
                if (scatterGradient && (splittingMode != NonSequentialSplittingMode.FullFresnel || !settings.UsePolarization || suppressReflection))
                    throw new NotSupportedException("梯度圆柱高斯散射需要偏振和全分裂追迹。");
                if ((optical.TotalInternalReflection || spectralTable is not null && idealTransmission == 0) && !scatterGradient)
                {
                    var kind = optical.TotalInternalReflection ? RayInteractionKind.TotalInternalReflection : RayInteractionKind.Reflected;
                    if (suppressReflection)
                    {
                        truncatedPower += incomingIntensity;
                        state.Segments.Add(Segment(state, hit, path, opticalPath, optical.Reflected, kind));
                        termination = NonSequentialTerminationReason.SuppressedBranch; completed = true; break;
                    }
                    state.Segments.Add(Segment(state, hit, path, opticalPath, optical.Reflected, kind));
                    state = state with
                    {
                        Ray = state.Ray with
                        {
                            Origin = hit.WorldPoint + optical.Reflected * OriginOffset,
                            Direction = optical.Reflected,
                            Intensity = state.Field is null ? incomingIntensity : incomingIntensity * optical.Reflectance
                        },
                        Field = reflectedField,
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }

                if (splittingMode == NonSequentialSplittingMode.SimpleStochastic
                    && optical.Reflectance > 0 && optical.Reflectance < 1)
                {
                    var survivingFraction = optical.Reflectance + transmissionFraction;
                    var reflect = random.NextDouble() < (state.Field is null ? optical.Reflectance : optical.Reflectance / survivingFraction);
                    var direction = reflect ? optical.Reflected : optical.Transmitted;
                    var interaction = reflect ? RayInteractionKind.Reflected : RayInteractionKind.Transmitted;
                    var simpleInside = reflect ? state.InsideObjects : TransmittedMembers(state, hit);
                    var simpleMaterial = reflect ? state.MaterialName : nextMaterialName;
                    state.Segments.Add(Segment(state, hit, path, opticalPath, direction, interaction));
                    state = state with
                    {
                        Ray = state.Ray with
                        {
                            Origin = hit.WorldPoint + direction * OriginOffset,
                            Direction = direction,
                            Intensity = state.Field is null ? incomingIntensity : incomingIntensity * survivingFraction
                        },
                        MaterialName = simpleMaterial,
                        OpticalMedium = hasOpticalAssemblies ? (reflect ? state.OpticalMedium : nextMaterial) : null,
                        InsideObjects = simpleInside,
                        Field = reflect ? reflectedField : transmittedField,
                        PendingDistance = OriginOffset,
                        PathLength = path,
                        OpticalPathLength = opticalPath
                    };
                    continue;
                }

                if (splittingMode == NonSequentialSplittingMode.FullFresnel && !suppressReflection
                    && (scatterGradient || optical.Reflectance > 0 && optical.Reflectance < 1))
                {
                    var pathPrefix = state.Segments.ToArray();
                    state.Segments.Add(Segment(state, hit, path, opticalPath, state.Ray.Direction, null));
                    termination = NonSequentialTerminationReason.Split;
                    Emit(Complete(state, NonSequentialTerminationReason.Split));
                    var reflectedPower = incomingIntensity * optical.Reflectance;
                    var transmittedPower = state.Field is null ? incomingIntensity - reflectedPower : incomingIntensity * transmissionFraction;
                    TryEnqueueChild(optical.Reflected, reflectedPower, state.MaterialName, state.InsideObjects, RayInteractionKind.Reflected);
                    var transmittedInside = TransmittedMembers(state, hit);
                    TryEnqueueChild(optical.Transmitted, transmittedPower, nextMaterialName, transmittedInside, RayInteractionKind.Transmitted);
                    completed = true;
                    break;

                    void TryEnqueueChild(
                        Vector3D direction,
                        double intensity,
                        string materialName,
                        HashSet<Guid> inside,
                        RayInteractionKind interaction)
                    {
                        var reflecting = interaction == RayInteractionKind.Reflected;
                        var field = reflecting ? reflectedField : transmittedField;
                        if (!scatterGradient || gradientScatter is null)
                        {
                            AddBranch(direction, intensity, materialName, inside, interaction, field);
                            return;
                        }
                        if (intensity <= 0) return;
                        // Scatter independently within each outgoing optical hemisphere.
                        if (gradientScatter.Fraction < 1)
                            AddBranch(direction, intensity * (1 - gradientScatter.Fraction), materialName, inside,
                                optical.TotalInternalReflection ? RayInteractionKind.TotalInternalReflection : interaction, field);
                        var scattered = intensity * gradientScatter.Fraction;
                        absorbedPower += scattered * (1 - gradientScatter.Survival);
                        var sampled = Normalize(document.ToWorldDirection(hit.Item.Id, NonSequentialGaussianScattering.Sample(
                            gradientScatter, document.ToLocalDirection(hit.Item.Id, direction),
                            document.ToLocalDirection(hit.Item.Id, reflecting ? normal : -normal), random, Checkpoint)));
                        AddBranch(sampled, scattered * gradientScatter.Survival, materialName, inside,
                            reflecting ? RayInteractionKind.DiffuseReflection : RayInteractionKind.DiffuseTransmission,
                            field?.ProjectTransverse(sampled));
                    }

                    void AddBranch(Vector3D direction, double intensity, string materialName,
                        HashSet<Guid> inside, RayInteractionKind interaction, NonSequentialFieldState? field)
                    {
                        if (DiscardChild(intensity, state.InitialIntensity)) return;

                        var childId = nextBranchId++;
                        var childSegments = pathPrefix.ToList();
                        childSegments.Add(Segment(
                            state,
                            hit,
                            path,
                            opticalPath,
                            direction,
                            interaction) with
                        {
                            BranchId = childId,
                            Intensity = intensity
                        });
                        QueueChild(new BranchState(
                            childId,
                            state.Id,
                            state.Level + 1,
                            state.SourceObjectId,
                            state.Ray with
                            {
                                Origin = hit.WorldPoint + direction * OriginOffset,
                                Direction = direction,
                                Intensity = intensity
                            },
                            materialName,
                            new HashSet<Guid>(inside),
                            childSegments,
                            path,
                            opticalPath,
                            state.InitialIntensity, PendingDistance: OriginOffset,
                            OpticalMedium: hasOpticalAssemblies ? (materialName == state.MaterialName ? state.OpticalMedium : nextMaterial) : null,
                            Field: field,
                            WaveplateEntryNormal: hit.WorldNormal, ScalarSource: state.ScalarSource));
                    }
                }

                var lostReflection = incomingIntensity * optical.Reflectance;
                truncatedPower += lostReflection;
                var transmittedIntensity = state.Field is null ? incomingIntensity - lostReflection : incomingIntensity * transmissionFraction;
                var insideObjects = TransmittedMembers(state, hit);
                state.Segments.Add(Segment(state, hit, path, opticalPath, optical.Transmitted, RayInteractionKind.Transmitted));
                state = state with
                {
                    Ray = state.Ray with
                    {
                        Origin = hit.WorldPoint + optical.Transmitted * OriginOffset,
                        Direction = optical.Transmitted,
                        Intensity = transmittedIntensity
                    },
                    MaterialName = nextMaterialName,
                    OpticalMedium = hasOpticalAssemblies ? nextMaterial : null,
                    InsideObjects = insideObjects,
                    Field = transmittedField,
                    WaveplateEntryNormal = hit.WorldNormal,
                    PendingDistance = OriginOffset,
                    PathLength = path,
                    OpticalPathLength = opticalPath
                };
            }

            CloseSurface();
            if (!completed)
            {
                truncatedPower += state.Ray.Intensity;
            }
            if (termination != NonSequentialTerminationReason.Split)
            {
                Emit(Complete(state, termination));
            }
        }

        ledger?.Finish(absorbedPower.Value, detectorPower.Value, escapedPower.Value, truncatedPower.Value, declaredPowerGain.Value);
        var frames = detectors.Values.Select(item => item.ToFrame()).Concat(volumes.Select(v => v.ToFrame())).ToArray();
        ReportProgress(completed: true);
        return new NonSequentialDocumentTraceResult(
            displaySample?.Branches() ?? branches,
            frames,
            new NonSequentialEnergyBalance(sourcePower.Value, detectorPower.Value, absorbedPower.Value, escapedPower.Value, truncatedPower.Value)
            { DeclaredPowerGainWatts = declaredPowerGain.Value, BelowMinimumIntensityWatts = belowMinimum.Value },
            totalBranchCount,
            matchedBranchCount,
            totalSegmentCount,
            bsdfSamples == 0 ? null : new(bsdfSamples, bsdfIncoming, bsdfReflected, bsdfAbsorbed,
                cosineSum, cosineSquaredSum, minimumPdf, maximumPdf, bsdfTransmitted, reflectedSamples, transmittedSamples,
                materialSamples, materialXSum, materialYSum))
        { EffectiveSplittingMode = splittingMode, ReplaySceneHash = replaySceneHash };

        bool DiscardChild(double intensity, double initial)
        {
            if (intensity < settings.MinimumRelativeIntensity * initial) belowMinimum += intensity;
            else if (queue.Count < settings.MaximumActiveBranches) return false;
            truncatedPower += intensity;
            return true;
        }

        void Checkpoint()
        {
            if (request.Control is { IsPaused: true } control)
            {
                ReportProgress();
                control.Wait(ComputationCancellation.Current);
                ReportProgress();
            }
            if (request.Progress is not null && progressClock.Elapsed - lastProgress >= TimeSpan.FromMilliseconds(100))
                ReportProgress();
        }

        void ReportProgress(bool completed = false)
        {
            lastProgress = progressClock.Elapsed;
            request.Progress?.Report(new(launchedRays, sourceCount, totalBranchCount, totalSegmentCount,
                progressClock.Elapsed, request.Control?.IsPaused == true, completed));
        }

        void Emit(NonSequentialRayBranch branch)
        {
            totalBranchCount++;
            totalSegmentCount += branch.Segments.Count;
            if (request.Work is { } emittedWork) { emittedWork.Branches++; emittedWork.Segments += branch.Segments.Count; }
            if (!matchesPath(branch)) return;
            matchedBranchCount++;
            branch.EffectiveSplittingMode = splittingMode;
            branch.SourceSceneHash = replaySceneHash;
            sink?.OnBranch(branch);
            displaySample?.Add(branch);
            var retain = request.OutputMode switch
            {
                NonSequentialTraceOutputMode.InMemory => branches.Count < request.MaximumRetainedBranches,
                _ => false
            };
            if (retain) branches.Add(branch);
        }
    }

    public static int SourceRayCount(NonSequentialDocument document, NonSequentialDocumentTraceRequest? request = null)
    { ArgumentNullException.ThrowIfNull(document); return CountSourceRays(document, request ?? new()); }

    private static int CountSourceRays(
        NonSequentialDocument document,
        NonSequentialDocumentTraceRequest request)
    {
        if (request.DirectRay is not null) return 1;
        long count = 0;
        foreach (var item in document.Objects.Where(item => item.Enabled && IsSource(item.Kind)))
        {
            if (!IncludesSource(request, item.Id)) continue;
            var source = (SourceParameters)item.Parameters;
            var elements = source is SourceFileParameters file ? (long)file.Rows * file.Columns
                : (source as SourceEllipseParameters)?.HexagonalArray?.Count ?? 1;
            count += elements * (request.RayCountOverride is int overrideCount
                    ? overrideCount
                : request.Purpose == NonSequentialTracePurpose.Layout
                    ? source.LayoutRayCount
                    : source.AnalysisRayCount);
            if (count > int.MaxValue) throw new InvalidOperationException("非序列源射线总数超过支持范围。");
        }
        return (int)count;
    }

    private static SceneHit?[] InitialIntersections(NonSequentialDocument document, BvhNode? bvh, RealRay ray)
    {
        if (bvh is null) return [];
        List<SceneHit?>? hits = null;
        foreach (var candidate in bvh.Candidates(ray))
        {
            if (Behavior(candidate.Item) != NonSequentialSurfaceBehavior.Refractive) continue;
            if (Intersect(document, candidate.Item, ray) is { IsSolid: true, Entering: false } hit)
                (hits ??= []).Add(hit);
        }
        return hits is null ? [] : hits.Count == 1 ? [hits[0]] : hits.OrderBy(hit => hit!.Distance).ToArray();
    }

    // The launch enumerator normally shares its PRNG with scattering and branch selection.
    // Only read ahead if emission has independent streams or transport consumes no draws.
    private static bool CanBatchLaunches(NonSequentialDocument document, NonSequentialObjectDefinition[] objects,
        NonSequentialDocumentTraceRequest request, NonSequentialTraceSettings settings, NonSequentialSplittingMode splitting)
    {
        if (!objects.All(o => o.Parameters is PlaneRectangleParameters or BoxParameters or SphereParameters
            or CylinderParameters or MeshObjectParameters { StepDisplay: null } or DetectorRectangleParameters { Polar: null }
            or StandardLensParameters { Fresnel: null, Toroid: null })) return false;
        if (document.Objects.Where(o => o.Enabled && IsSource(o.Kind) && IncludesSource(request, o.Id))
            .All(o => o.Parameters is SourceParameters { Physics.UseSobolSampling: true })) return true;
        return splitting != NonSequentialSplittingMode.SimpleStochastic && objects.All(o =>
            o.Parameters.Grating is null && (!settings.TraceSurfaceScattering ||
                o.SurfaceBsdf is null && o.Parameters is
                {
                    BulkScatter: null, GaussianScattering: null,
                    LambertianSettings: null, AbgScattering: null, ImportanceSampling: null
                }));
    }

    private static IEnumerable<GeneratedRay> PrepareLaunches(IEnumerable<GeneratedRay> source,
        NonSequentialDocument document, BvhNode? bvh, int workers)
    {
        var batch = new GeneratedRay[512];
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = ComputationCancellation.Current };
        using var rays = source.GetEnumerator();
        while (true)
        {
            var count = 0;
            while (count < batch.Length && rays.MoveNext()) batch[count++] = rays.Current;
            if (count == 0) yield break;
            Parallel.For(0, count, options, i =>
            {
                var launch = batch[i];
                var ray = launch.Ray.Normalize();
                if (!ray.CanTrace) return;
                launch.InitialInside = InitialIntersections(document, bvh, launch.Ray);
                launch.FirstHit = FindNearestHit(document, bvh, ray);
            });
            // All power, phase, branch IDs, roulette and detector updates stay in source order.
            for (var i = 0; i < count; i++) yield return batch[i];
        }
    }

    private static IEnumerable<GeneratedRay> GenerateSourceRays(
        NonSequentialDocument document,
        NonSequentialDocumentTraceRequest request,
        NonSequentialTraceSettings settings,
        Random random)
    {
        var phaseTracing = settings.UsePolarization || settings.CoherentDetection || NonSequentialFieldBudget.HasPsf(document);
        if (request.DirectRay is not null)
        {
            yield return new GeneratedRay(null, request.DirectRay, document.AmbientMaterial);
            yield break;
        }

        var sourceOrdinal = 0;
        foreach (var item in document.Objects.Where(item => item.Enabled && IsSource(item.Kind)))
        {
            sourceOrdinal++;
            if (!IncludesSource(request, item.Id)) continue;
            var source = (SourceParameters)item.Parameters;
            var diodeSampler = item.Parameters is SourceDiodeParameters diode ? new DiodeSampler(diode) : null;
            var radialSampler = item.Parameters is SourceRadialParameters radialSource
                ? new RadialDirectionSampler(radialSource)
                : null;
            var sobol = source.Physics?.UseSobolSampling == true ? new NonSequentialSobolSource(settings.RandomSeed) : null;
            var sobolEllipse = NonSequentialSobolSource.UsesEllipseTransform(source);
            var emissionRandom = (Random?)sobol ?? random;
            // Keep coherence draws independent of geometry, Sobol dimensions and branch roulette.
            var coherenceLength = source.Physics?.CoherenceLengthMillimeters ?? 0;
            var phaseRandom = coherenceLength > 0 && phaseTracing
                ? new Random(unchecked(settings.RandomSeed * 16777619 ^ sourceOrdinal * 486187739)) : null;
            var count = request.RayCountOverride is int overrideCount
                    ? overrideCount
                : request.Purpose == NonSequentialTracePurpose.Layout
                    ? source.LayoutRayCount
                    : source.AnalysisRayCount;
            if (count == 0) continue;
            var monochromaticWavelength = source.WavelengthNumber > 0 ? document.Wavelengths[source.WavelengthNumber - 1].Nanometers : 0;
            var spectrum = source.Physics?.Spectrum;
            var maximumWeight = spectrum is { Count: > 0 } ? spectrum.Max(w => w.RelativePower) : document.Wavelengths.Max(w => w.Weight);
            var relativeWeights = source.WavelengthNumber == 0 ? spectrum is { Count: > 0 }
                ? spectrum.Select(w => w.RelativePower / maximumWeight).ToArray() : document.Wavelengths.Select(w => w.Weight / maximumWeight).ToArray() : [];
            var weightSum = relativeWeights.Sum();
            var file = source as SourceFileParameters;
            var order = file?.Order(count, settings.RandomSeed);
            var centers = (source as SourceEllipseParameters)?.HexagonalArray?.Centers().ToArray();
            int elements = file is null ? centers?.Length ?? 1 : file.Rows * file.Columns;
            var power = source.PowerWatts / count;
            for (var cell = 0; cell < elements; cell++)
                for (var index = 0; index < count; index++)
                {
                    sobol?.BeginRay(index);
                    var wavelength = monochromaticWavelength;
                    if (source.WavelengthNumber == 0)
                    {
                        var draw = emissionRandom.NextDouble() * weightSum; var waveIndex = 0;
                        while (waveIndex < relativeWeights.Length - 1 && draw >= relativeWeights[waveIndex]) { draw -= relativeWeights[waveIndex]; waveIndex++; }
                        wavelength = spectrum is { Count: > 0 } ? spectrum[waveIndex].Nanometers : document.Wavelengths[waveIndex].Nanometers;
                    }
                    var entry = file is null ? default : file.Data[order?[index] ?? index];
                    var (origin, direction) = item.Parameters switch
                    {
                        SourceFileParameters f => (entry.Position + f.PrePropagation * entry.Direction + f.Offset(cell), entry.Direction),
                        SourceRayParameters ray => (ray.Origin, Normalize(ray.Direction)),
                        SourcePointParameters point => (Vector3D.Zero, point.Photometry?.Next(emissionRandom)
                            ?? ConeDirection(emissionRandom, point.ConeHalfAngleDegrees, sobol?.PointCoordinates())),
                        SourceRectangleParameters rectangle => SurfaceSourceRay(emissionRandom, rectangle),
                        SourceGaussianParameters gaussian => (
                            new Vector3D(
                                NextGaussian(emissionRandom) * gaussian.WaistXMillimeters / 2,
                                NextGaussian(emissionRandom) * gaussian.WaistYMillimeters / 2,
                                0),
                            GaussianDirection(emissionRandom, gaussian.DivergenceHalfAngleDegrees)),
                        SourceEllipseParameters ellipse => SurfaceSourceRay(emissionRandom, ellipse),
                        SourceDiodeParameters => diodeSampler!.Next(emissionRandom),
                        SourceFilamentParameters filament => (filament.Position(emissionRandom.NextDouble()), ConeDirection(emissionRandom, 180)),
                        SourceTwoAngleParameters twoAngle => (
                            twoAngle.Shape == NonSequentialSourceApertureShape.Ellipse
                                ? EllipsePoint(emissionRandom, twoAngle.WidthMillimeters / 2, twoAngle.HeightMillimeters / 2)
                                : BoxPoint(emissionRandom, twoAngle.WidthMillimeters, twoAngle.HeightMillimeters, 0),
                            AnisotropicDirection(
                                emissionRandom,
                                twoAngle.AngularHalfAngleXDegrees,
                                twoAngle.AngularHalfAngleYDegrees)),
                        SourceRadialParameters radial => (
                            RadialOrigin(emissionRandom, radial),
                            radialSampler!.Next(emissionRandom)),
                        SourceVolumeRectangleParameters volumeRectangle => (
                            BoxPoint(
                                emissionRandom,
                                volumeRectangle.WidthMillimeters,
                                volumeRectangle.HeightMillimeters,
                                volumeRectangle.DepthMillimeters),
                            VolumeDirection(
                                emissionRandom,
                                volumeRectangle.AngularDistribution,
                                volumeRectangle.AngularHalfAngleDegrees)),
                        SourceVolumeEllipseParameters volumeEllipse => (
                            EllipsoidPoint(
                                emissionRandom,
                                volumeEllipse.SemiAxisXMillimeters,
                                volumeEllipse.SemiAxisYMillimeters,
                                volumeEllipse.SemiAxisZMillimeters),
                            VolumeDirection(
                                emissionRandom,
                                volumeEllipse.AngularDistribution,
                                volumeEllipse.AngularHalfAngleDegrees)),
                        SourceVolumeCylinderParameters volumeCylinder => (
                            CylinderSourcePoint(emissionRandom, volumeCylinder),
                            VolumeDirection(
                                emissionRandom,
                                volumeCylinder.AngularDistribution,
                                volumeCylinder.AngularHalfAngleDegrees)),
                        _ => throw new InvalidOperationException("Unknown source object.")
                    };
                    yield return new GeneratedRay(
                        item.Id,
                        new RealRay(
                            document.ToWorldPoint(item.Id, centers == null ? origin : origin + centers[cell]),
                            Normalize(document.ToWorldDirection(item.Id, direction)),
                            wavelength,
                            file is null ? power : power * (entry.Flux / file.Data.MeanFlux)),
                        item.ContainingObjectId is Guid containerId
                            ? document.TryFindObject(containerId, out var container)
                                ? SolidMaterial(container, document)
                                : document.AmbientMaterial
                            : document.AmbientMaterial,
                        phaseRandom is null ? null : NonSequentialTemporalCoherence.PhaseWavelength(coherenceLength, wavelength, phaseRandom),
                        SobolIndex: sobolEllipse ? index : -1);
                }
        }
    }

    private static bool IncludesSource(NonSequentialDocumentTraceRequest request, Guid sourceId)
    {
        if (request.SourceObjectIds is { Count: > 0 }) return request.SourceObjectIds.Contains(sourceId);
        return request.SourceObjectId is not Guid selected || selected == sourceId;
    }

    private static double ContactTolerance(double distance) => 64 * (Math.BitIncrement(distance) - distance);

    private static SceneHit? FindNearestHit(NonSequentialDocument document, BvhNode? bvh, RealRay ray,
        HashSet<Guid>? trackedInside = null, NonSequentialRaySegment? previous = null)
    {
        SceneHit? nearest = null;
        SceneHit? activeProfile = null;
        List<SceneHit>? profiles = null;
        foreach (var bounded in bvh?.Candidates(ray) ?? Array.Empty<BoundedObject>())
        {
            var hit = Intersect(document, bounded.Item, ray, previous?.ObjectId == bounded.Item.Id ? previous : null);
            if (hit is null || hit.Distance <= (hit.Item.Parameters is OpticalAssemblyParameters ? 0 : OriginOffset)) continue;
            if (IsRefractiveProfile(hit.Item))
            {
                if (trackedInside is not null) (profiles ??= []).Add(hit);
                else if (!hit.Entering && (activeProfile is null || OpticalOrder(document, hit.Item) > OpticalOrder(document, activeProfile.Item)))
                    activeProfile = hit;
            }
            if (nearest is null) { nearest = hit; continue; }
            if (nearest.Item.Parameters is DetectorVolumeParameters && SharesMonitorPlane(document, nearest, hit))
            {
                nearest = hit;
                continue;
            }
            if (hit.Item.Parameters is DetectorVolumeParameters && SharesMonitorPlane(document, hit, nearest)) continue;
            // Coincident boundaries use editor order. Only absorb floating-point intersection roundoff here.
            var tolerance = ContactTolerance(nearest.Distance);
            if (hit.Distance < nearest.Distance - tolerance ||
                Math.Abs(hit.Distance - nearest.Distance) <= tolerance && OpticalOrder(document, hit.Item) > OpticalOrder(document, nearest.Item))
                nearest = hit;
        }
        // A lower-priority interface inside a later medium is a real geometric
        // crossing, but does not refract. Jumping to the active profile's exit
        // would also skip any intervening detector or higher-priority boundary.
        if (nearest is not null && IsRefractiveProfile(nearest.Item))
        {
            if (trackedInside is not null) return CrossProfiles(document, trackedInside, nearest, profiles!);
            if (activeProfile is not null && OpticalOrder(document, activeProfile.Item) > OpticalOrder(document, nearest.Item))
                return nearest with { SharedMediumInterior = true };
        }
        return nearest;
    }

    private static SceneHit? Intersect(NonSequentialDocument document, NonSequentialObjectDefinition item, RealRay ray, NonSequentialRaySegment? previous = null)
    {
        var origin = document.ToLocalPoint(item.Id, ray.Origin);
        var direction = Normalize(document.ToLocalDirection(item.Id, ray.Direction));
        LocalHit? local = item.Parameters switch
        {
            BooleanSolidParameters boolean => IntersectBoolean(document, origin, direction, boolean),
            MemsMirrorParameters mems => IntersectMems(origin, direction, mems),
            LensArrayParameters array => IntersectArray(document, origin, direction, array),
            TorusSurfaceParameters torus => IntersectTorus(origin, direction, torus),
            FreeformZParameters profile => IntersectFreeformZ(origin, direction, profile),
            SweptObjectParameters sweep => IntersectSweep(origin, direction, sweep.Section(document)),
            ConeShellParameters shell => IntersectConeShell(origin, direction, shell),
            ConicSurfaceParameters sheet => IntersectSheet(origin, direction, sheet),
            CylindricalSurfaceParameters sheet => IntersectCylindricalSurface(origin, direction, sheet),
            DetectorVolumeParameters v => IntersectBox(origin, direction, 2 * v.HalfWidthX, 2 * v.HalfWidthY, 2 * v.HalfWidthZ),
            RectangularLensletArrayParameters lenslets => IntersectRectangularLenslets(origin, direction, lenslets),
            PlaneRectangleParameters plane => IntersectPlane(origin, direction, plane.WidthMillimeters, plane.HeightMillimeters),
            DetectorRectangleParameters { Polar: { } polar } => IntersectPolarDetector(origin, direction, polar),
            DetectorRectangleParameters detector when !detector.FrontOnly || direction.Z > 0 =>
                IntersectPlane(origin, direction, detector.WidthMillimeters, detector.HeightMillimeters),
            SphereParameters sphere => IntersectSphere(origin, direction, sphere.RadiusMillimeters),
            CylinderParameters cylinder => IntersectCylinder(origin, direction, cylinder),
            BoxParameters { FrontReferenced: true } prism => IntersectGradientBox(origin, direction, prism),
            BoxParameters box => IntersectBox(origin, direction, box.WidthMillimeters, box.HeightMillimeters, box.LengthMillimeters),
            StandardLensParameters { Fresnel: { } profile } => IntersectFresnel(origin, direction, profile),
            StandardLensParameters { Toroid: not null } lens => IntersectToroidalLens(origin, direction, lens),
            StandardLensParameters lens => IntersectLens(origin, direction, lens),
            OpticalAssemblyParameters group => IntersectOpticalAssembly(origin, direction, group,
                previous?.FaceNumber ?? 0, previous is null ? 0 : (ray.Origin - previous.End).Length),
            MeshObjectParameters mesh => IntersectMesh(document.FindMeshAsset(mesh.MeshAssetId), origin, direction, mesh),
            _ => null
        };
        if (local is null) return null;
        var worldPoint = document.ToWorldPoint(item.Id, local.Point);
        var worldNormal = Normalize(document.ToWorldDirection(item.Id, local.Normal));
        var worldDistance = (worldPoint - ray.Origin).Length;
        return new SceneHit(item, worldDistance, worldPoint, worldNormal, local.Point, direction, local.FaceNumber, local.Entering, local.IsSolid, local.MeshInteraction, local.UndefinedNormal,
            item.Parameters is LensArrayParameters reportedArray ? reportedArray.TemplateId : null, local.SharedMediumInterior,
            // Polygon triangle IDs identify facets, not optical face groups.
            ReportFaceNumber: item.Parameters is MeshObjectParameters { StepDisplay: { } step } ? step.ReportFace(local.FaceNumber)
                : item.Parameters is MeshObjectParameters { Gradient: not null } ? 0
                : item.Parameters is DetectorRectangleParameters { NativeDetectorFaceZero: true, Polar: null }
                or DetectorVolumeParameters or CylindricalSurfaceParameters { CurvedAlongX: true }
                ? 0 : local.FaceNumber == 3 && (item.Parameters is LensArrayParameters arrayOwner
                ? arrayOwner.Template(document).Parameters : item.Parameters) is StandardLensParameters { CylinderBlockFaceNumbers: true } or BoxParameters { Gradient: not null }
                ? 0 : null);
    }

    private static LocalHit? IntersectMems(Vector3D origin, Vector3D direction, MemsMirrorParameters mems)
    {
        LocalHit? nearest = null; var best = double.PositiveInfinity;
        for (var row = 0; row < mems.Rows; row++) for (var col = 0; col < mems.Columns; col++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var p = mems.Pixel(col, row); var denominator = Dot(direction, p.Normal);
            if (Math.Abs(denominator) < 1e-15) continue;
            var distance = Dot(p.Center - origin, p.Normal) / denominator;
            if (distance <= OriginOffset || distance >= best) continue;
            var point = origin + direction * distance; var delta = point - p.Center;
            if (Math.Abs(Dot(delta, p.X)) > mems.Width / (2 * mems.Columns) || Math.Abs(Dot(delta, p.Y)) > mems.Height / (2 * mems.Rows)) continue;
            nearest = new(point, p.Normal, 1, denominator < 0, false); best = distance;
        }
        return nearest;
    }

    private static LocalHit? IntersectPlane(Vector3D origin, Vector3D direction, double width, double height)
    {
        if (Math.Abs(direction.Z) < 1e-15) return null;
        var distance = -origin.Z / direction.Z;
        if (distance <= OriginOffset) return null;
        var point = origin + direction * distance;
        return Math.Abs(point.X) <= width / 2 && Math.Abs(point.Y) <= height / 2
            ? new LocalHit(point, new Vector3D(0, 0, 1), 1, direction.Z > 0, false)
            : null;
    }

    private static LocalHit? IntersectConeShell(Vector3D origin, Vector3D direction, ConeShellParameters shell)
    {
        var dz = shell.Z2 - shell.Z1;
        if (dz == 0)
        {
            if (Math.Abs(direction.Z) < 1e-15) return null;
            var distance = (shell.Z1 - origin.Z) / direction.Z;
            if (distance <= OriginOffset) return null;
            var p = origin + direction * distance;
            var radial = Math.Sqrt(p.X * p.X + p.Y * p.Y);
            return radial >= Math.Min(shell.R1, shell.R2) && radial <= Math.Max(shell.R1, shell.R2)
                ? new LocalHit(p, new Vector3D(0, 0, 1), 1, direction.Z < 0, false) : null;
        }
        var slope = (shell.R2 - shell.R1) / dz;
        var r = Math.FusedMultiplyAdd(slope, origin.Z - shell.Z1, shell.R1);
        var dr = slope * direction.Z;
        foreach (var distance in Quadratic(direction.X * direction.X + direction.Y * direction.Y - dr * dr,
            2 * (origin.X * direction.X + origin.Y * direction.Y - r * dr),
            origin.X * origin.X + origin.Y * origin.Y - r * r))
        {
            if (distance <= OriginOffset) continue;
            var p = origin + direction * distance;
            var fraction = (p.Z - shell.Z1) / dz;
            if (fraction < 0 || fraction > 1) continue;
            var normal = new Vector3D(p.X, p.Y, -slope * (shell.R1 + fraction * (shell.R2 - shell.R1)));
            if (normal.Length == 0) continue;
            return new LocalHit(p, Normalize(normal), 1, Dot(direction, normal) < 0, false);
        }
        return null;
    }

    private static LocalHit? IntersectSheet(Vector3D origin, Vector3D direction, ConicSurfaceParameters sheet)
    {
        if (sheet.FarRim)
        {
            double k = 1 + sheet.Conic, radius = sheet.Radius;
            var a = direction.X * direction.X + direction.Y * direction.Y + k * direction.Z * direction.Z;
            var b = 2 * (origin.X * direction.X + origin.Y * direction.Y + (k * origin.Z - radius) * direction.Z);
            var c = origin.X * origin.X + origin.Y * origin.Y + origin.Z * (k * origin.Z - 2 * radius);
            double minimum = sheet.Geometry.Sag(sheet.InnerX, 0) * Math.Sign(radius);
            foreach (var t in Quadratic(a, b, c))
            {
                if (t <= OriginOffset) continue;
                var h = origin + t * direction;
                var depth = h.Z * Math.Sign(radius);
                if (depth < minimum - 1e-10 || depth > Math.Abs(sheet.EdgeSag) + 1e-10) continue;
                var normal = Normalize(new(h.X, h.Y, k * h.Z - radius));
                return new(h, normal, 0, Dot(direction, normal) < 0, false);
            }
            return null;
        }
        var surface = sheet.Geometry;
        var hit = surface.Intersect(origin, direction);
        if (!hit.IsHit || hit.Distance <= OriginOffset) return null;
        var p = origin + direction * hit.Distance;
        if (!sheet.Includes(p.X, p.Y) || Math.Abs(surface.Sag(p.X, p.Y) - p.Z) > 1e-7) return null;
        return new LocalHit(p, hit.Normal, 1, Dot(direction, hit.Normal) < 0, false);
    }

    private static LocalHit? IntersectSphere(Vector3D origin, Vector3D direction, double radius)
    {
        // Solve around closest approach, avoiding subtraction of two squared
        // source distances when the source is far away compared with the radius.
        var a = Dot(direction, direction);
        var closestDistance = -Dot(origin, direction) / a;
        var closest = new Vector3D(Math.FusedMultiplyAdd(direction.X, closestDistance, origin.X),
            Math.FusedMultiplyAdd(direction.Y, closestDistance, origin.Y),
            Math.FusedMultiplyAdd(direction.Z, closestDistance, origin.Z));
        var remaining = radius * radius - Dot(closest, closest);
        if (remaining < 0) return null;
        var halfChord = Math.Sqrt(remaining / a);
        Vector3D point;
        if (closestDistance - halfChord > OriginOffset) point = closest - direction * halfChord;
        else if (closestDistance + halfChord > OriginOffset) point = closest + direction * halfChord;
        else return null;
        var normal = Normalize(point);
        return new LocalHit(point, normal, 1, Dot(direction, normal) < 0, true);
    }

    private static LocalHit? IntersectCylinder(Vector3D origin, Vector3D direction, CylinderParameters cylinder)
    {
        var radius = cylinder.RadiusMillimeters; var length = cylinder.LengthMillimeters;
        var start = cylinder.EndPlanes is null ? -length / 2 : 0;
        var front = cylinder.EndPlanes?.FrontSlope ?? Vector3D.Zero;
        var back = cylinder.EndPlanes?.BackSlope ?? Vector3D.Zero;
        var hits = new List<(double Distance, Vector3D Normal, int Face)>();
        foreach (var distance in Quadratic(
            direction.X * direction.X + direction.Y * direction.Y,
            2 * (origin.X * direction.X + origin.Y * direction.Y),
            origin.X * origin.X + origin.Y * origin.Y - radius * radius))
        {
            var point = origin + direction * distance;
            if (distance > OriginOffset && point.Z >= start + Dot(front, point) && point.Z <= start + length + Dot(back, point))
            {
                hits.Add((distance, Normalize(new Vector3D(point.X, point.Y, 0)), 1));
            }
        }
        foreach (var (z, slope, normal, face) in new[]
        {
            (start, front, Normalize(new Vector3D(front.X, front.Y, -1)), 2),
            (start + length, back, Normalize(new Vector3D(-back.X, -back.Y, 1)), 3)
        })
        {
            var denominator = direction.Z - Dot(slope, direction);
            if (Math.Abs(denominator) <= 1e-15) continue;
            var distance = (z - origin.Z + Dot(slope, origin)) / denominator;
            var point = origin + direction * distance;
            if (distance > OriginOffset && point.X * point.X + point.Y * point.Y <= radius * radius)
                hits.Add((distance, normal, face));
        }
        if (hits.Count == 0) return null;
        var nearest = hits.MinBy(item => item.Distance);
        var hitPoint = origin + direction * nearest.Distance;
        return new LocalHit(hitPoint, nearest.Normal, nearest.Face, Dot(direction, nearest.Normal) < 0, true);
    }

    private static LocalHit? IntersectGradientBox(Vector3D origin, Vector3D direction, BoxParameters box)
    {
        var center = new Vector3D(0, 0, box.LengthMillimeters / 2);
        var hit = IntersectBox(origin - center, direction, box.WidthMillimeters, box.HeightMillimeters, box.LengthMillimeters);
        return hit is null ? null : hit with
        {
            Point = hit.Point + center,
            FaceNumber = hit.FaceNumber switch { 5 => 1, 6 => 2, _ => 3 }
        };
    }

    private static LocalHit? IntersectBox(Vector3D origin, Vector3D direction, double width, double height, double length)
    {
        var half = new Vector3D(width / 2, height / 2, length / 2);
        var best = double.PositiveInfinity;
        var normal = Vector3D.Zero;
        var face = 0;
        TestAxis(origin.X, direction.X, half.X, new Vector3D(-1, 0, 0), new Vector3D(1, 0, 0), 1, 2);
        TestAxis(origin.Y, direction.Y, half.Y, new Vector3D(0, -1, 0), new Vector3D(0, 1, 0), 3, 4);
        TestAxis(origin.Z, direction.Z, half.Z, new Vector3D(0, 0, -1), new Vector3D(0, 0, 1), 5, 6);
        if (!double.IsFinite(best)) return null;
        var point = origin + direction * best;
        return new LocalHit(point, normal, face, Dot(direction, normal) < 0, true);

        void TestAxis(double o, double d, double h, Vector3D negative, Vector3D positive, int negativeFace, int positiveFace)
        {
            if (Math.Abs(d) < 1e-15) return;
            Test((-h - o) / d, negative, negativeFace);
            Test((h - o) / d, positive, positiveFace);
        }
        void Test(double distance, Vector3D candidateNormal, int candidateFace)
        {
            if (distance <= OriginOffset || distance >= best) return;
            var p = origin + direction * distance;
            if (Math.Abs(p.X) <= half.X + 1e-9 && Math.Abs(p.Y) <= half.Y + 1e-9 && Math.Abs(p.Z) <= half.Z + 1e-9)
            {
                best = distance; normal = candidateNormal; face = candidateFace;
            }
        }
    }

    private static LocalHit? IntersectLens(Vector3D origin, Vector3D direction, StandardLensParameters lens)
    {
        var hits = new List<(double Distance, Vector3D Normal, int Face)>();
        AddSurface(new StandardGeometry(lens.FrontRadiusMillimeters, lens.FrontConic), 0, front: true, 1);
        AddSurface(new StandardGeometry(lens.BackRadiusMillimeters, lens.BackConic), lens.CenterThicknessMillimeters, front: false, 2);
        var frontClear = lens.FrontClearRadius ?? lens.SemiDiameterMillimeters;
        var backRadius = lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters;
        var backClear = lens.BackClearRadius ?? backRadius;
        var frontEdge = StandardLensBoundary.SagAtRadius(lens.FrontRadiusMillimeters, lens.FrontConic, frontClear);
        var backEdge = lens.CenterThicknessMillimeters
            + StandardLensBoundary.SagAtRadius(lens.BackRadiusMillimeters, lens.BackConic, backClear);
        AddAnnulus(frontEdge, frontClear, lens.SemiDiameterMillimeters, -1, 4);
        AddAnnulus(backEdge, backClear, backRadius, 1, 5);
        var inner = lens.InnerRadiusMillimeters;
        if (inner > 0)
        {
            var z0 = new StandardGeometry(lens.FrontRadiusMillimeters, lens.FrontConic).Sag(inner, 0);
            var z1 = lens.CenterThicknessMillimeters + new StandardGeometry(lens.BackRadiusMillimeters, lens.BackConic).Sag(inner, 0);
            foreach (var t in Quadratic(direction.X * direction.X + direction.Y * direction.Y,
                2 * (origin.X * direction.X + origin.Y * direction.Y), origin.X * origin.X + origin.Y * origin.Y - inner * inner))
            {
                var p = origin + t * direction;
                // A tangential contact does not cross the cylindrical hole boundary.
                if (t > OriginOffset && p.Z >= z0 && p.Z <= z1 && p.X * direction.X + p.Y * direction.Y != 0)
                    hits.Add((t, Normalize(new(-p.X, -p.Y, 0)), 6));
            }
        }
        var slope = backRadius == lens.SemiDiameterMillimeters ? 0 : (backRadius - lens.SemiDiameterMillimeters) / (backEdge - frontEdge);
        var rim = lens.SemiDiameterMillimeters + slope * (origin.Z - frontEdge);
        var dr = slope * direction.Z;
        foreach (var distance in Quadratic(
            direction.X * direction.X + direction.Y * direction.Y - dr * dr,
            2 * (origin.X * direction.X + origin.Y * direction.Y - rim * dr),
            origin.X * origin.X + origin.Y * origin.Y - rim * rim))
        {
            var sidePoint = origin + direction * distance;
            if (distance > OriginOffset
                && sidePoint.Z >= Math.Min(frontEdge, backEdge) - 1e-9
                && sidePoint.Z <= Math.Max(frontEdge, backEdge) + 1e-9)
            {
                // The rim's endpoint tolerance may overlap a verified cap.
                // When both round to the same flight, prefer the physical
                // surface to a point strictly beyond the end of the rim.
                if (sidePoint.Z < Math.Min(frontEdge, backEdge) || sidePoint.Z > Math.Max(frontEdge, backEdge))
                {
                    var end = (sidePoint.Z < frontEdge) == (frontEdge < backEdge) ? 1 : 2;
                    var coincident = 64 * (Math.BitIncrement(distance) - distance);
                    if (hits.Exists(hit => hit.Face == end && Math.Abs(hit.Distance - distance) <= coincident)) continue;
                }
                var sideRadius = lens.SemiDiameterMillimeters + slope * (sidePoint.Z - frontEdge);
                hits.Add((distance, Normalize(new Vector3D(sidePoint.X, sidePoint.Y, -slope * sideRadius)), 3));
            }
        }
        if (hits.Count == 0) return null;
        var nearest = hits.Where(item => item.Distance > OriginOffset).MinBy(item => item.Distance);
        if (nearest == default) return null;
        var point = origin + direction * nearest.Distance;
        return new LocalHit(point, nearest.Normal, nearest.Face, Dot(direction, nearest.Normal) < 0, true);

        void AddAnnulus(double z, double inner, double outer, int normalZ, int face)
        {
            if (inner == outer || direction.Z == 0) return;
            var distance = (z - origin.Z) / direction.Z;
            if (distance <= OriginOffset) return;
            var point = origin + direction * distance;
            var r2 = point.X * point.X + point.Y * point.Y;
            if (r2 > inner * inner && r2 <= outer * outer)
                hits.Add((distance, new Vector3D(0, 0, normalZ), face));
        }

        void AddSurface(StandardGeometry geometry, double vertexZ, bool front, int face)
        {
            var shiftedOrigin = origin - new Vector3D(0, 0, vertexZ);
            var intersection = geometry.DistanceToIntersection(shiftedOrigin, direction);
            var clear = front ? lens.FrontClearRadius ?? lens.SemiDiameterMillimeters
                : lens.BackClearRadius ?? lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters;
            var shape = 1 + geometry.Conic;
            var radius = geometry.Radius;
            if (!intersection.IsHit && geometry.IsInsideClosedConic(shiftedOrigin))
            {
                // Near the equator, recomputing sag from rounded X,Y loses precision.
                // From inside a closed conic there is exactly one forward root. Accept
                // only the vertex sheet and verify the implicit equation at roundoff.
                var exit = geometry.IntersectFromObjectCone(shiftedOrigin, direction);
                if (!exit.IsHit) return;
                var p = exit.Point;
                var kz = (1 + geometry.Conic) * p.Z;
                if ((geometry.Radius > 0 ? kz > geometry.Radius : kz < geometry.Radius)) return;
                var scale = p.X * p.X + p.Y * p.Y + Math.Abs(p.Z) * (Math.Abs(kz) + 2 * Math.Abs(geometry.Radius));
                if (!double.IsFinite(scale) || !(exit.Residual <= 16 * 2.2204460492503131e-16 * scale)) return;
                intersection = exit;
            }
            // At a full convex cap's equator the sag check can reject an
            // otherwise accurate entry. Recover the first crossing of the
            // closed conic. Its far root can be on the opposite sheet.
            if (!intersection.IsHit && (front ? radius > 0 : radius < 0)
                && StandardLensBoundary.IsFullConicAperture(radius, shape, clear) && TryFullCapEntry()) return;
            if (!intersection.IsHit) return;
            var point = origin + direction * intersection.Distance;
            if (intersection.Distance <= OriginOffset || !WithinAperture(point))
            {
                // Both roots may lie on the vertex sheet of a concave cap. A ray
                // missing the clear aperture at the first hit can enter at the
                // second. Expand the implicit conic about the verified first hit
                // to avoid subtracting large launch-distance terms.
                if (!double.IsFinite(geometry.Radius) || Math.Abs(geometry.Radius) < 1e-12) return;
                var k = 1 + geometry.Conic;
                var a = direction.X * direction.X + direction.Y * direction.Y + k * direction.Z * direction.Z;
                if (Math.Abs(a) < 1e-15) return;
                var h = intersection.Point;
                var derivative = 2 * (h.X * direction.X + h.Y * direction.Y + (k * h.Z - geometry.Radius) * direction.Z);
                var other = intersection.Distance - derivative / a;
                if (!double.IsFinite(other) || other <= OriginOffset) return;
                point = origin + direction * other;
                if (!WithinAperture(point)) return;
                intersection = GeometryIntersectionSolver.CreateVerifiedResult(shiftedOrigin, direction, other,
                    new RotationalSurfaceEquation { Kind = 1, Radius = geometry.Radius, Conic = geometry.Conic }, 0);
                if (!intersection.IsHit) return;
            }
            var localOnGeometry = point - new Vector3D(0, 0, vertexZ);
            var sag = geometry.Sag(localOnGeometry.X, localOnGeometry.Y);
            Vector3D normal;
            if (double.IsFinite(sag) && Math.Abs(localOnGeometry.Z - sag) <= 1e-7)
            {
                normal = intersection.Normal;
                // The sag solver orients normals by signed curvature.
                // A solid needs its front normal facing -Z and its rear normal facing +Z.
                if (front == (normal.Z > 0)) normal = -normal;
            }
            else
            {
                var radialSquared = localOnGeometry.X * localOnGeometry.X + localOnGeometry.Y * localOnGeometry.Y;
                if (!StandardLensBoundary.IsFullConicAperture(radius, shape, clear)
                    || !OnVerifiedCap(radialSquared, localOnGeometry.Z)) return;
                // A verified cap crossing is not invalid merely because converting its
                // rounded radius back to sag loses height precision near the equator.
                normal = Normalize(new Vector3D(localOnGeometry.X, localOnGeometry.Y, shape * localOnGeometry.Z - radius));
                if (front != (radius > 0)) normal = -normal;
            }
            hits.Add((intersection.Distance, normal, face));

            bool TryFullCapEntry()
            {
                var relative = shiftedOrigin - new Vector3D(0, 0, radius / shape);
                var metricDirection = new Vector3D(direction.X, direction.Y, shape * direction.Z);
                var metricSpeedSquared = Dot(direction, metricDirection);
                var closestDistance = -Dot(relative, metricDirection) / metricSpeedSquared;
                if (!(closestDistance > OriginOffset) || !double.IsFinite(closestDistance)) return false;
                var closest = relative + closestDistance * direction;
                var halfChordSquared = (radius * radius / shape
                    - (closest.X * closest.X + closest.Y * closest.Y + shape * closest.Z * closest.Z)) / metricSpeedSquared;
                if (!(halfChordSquared > 0) || !double.IsFinite(halfChordSquared)) return false;
                var distance = closestDistance - Math.Sqrt(halfChordSquared);
                if (distance <= OriginOffset) return false;
                var point = origin + distance * direction;
                var radialSquared = point.X * point.X + point.Y * point.Y;
                var z = point.Z - vertexZ;
                if (radialSquared < lens.InnerRadiusMillimeters * lens.InnerRadiusMillimeters
                    || !OnVerifiedCap(radialSquared, z)) return false;
                var outward = Normalize(new Vector3D(point.X, point.Y, shape * z - radius));
                if (!(Dot(direction, outward) < 0)) return false;
                hits.Add((distance, outward, face));
                return true;
            }

            bool WithinAperture(Vector3D p)
            {
                var r2 = p.X * p.X + p.Y * p.Y;
                if (r2 < lens.InnerRadiusMillimeters * lens.InnerRadiusMillimeters) return false;
                if (r2 <= clear * clear) return true;

                // For a full ellipsoidal cap, r² <= R² / (1+K) everywhere.
                // A radial test on the rounded X,Y can reject a verified root
                // at the equator. Require the original implicit residual and
                // vertex sheet, and never extend a clipped clear aperture.
                return StandardLensBoundary.IsFullConicAperture(radius, shape, clear) && OnVerifiedCap(r2, p.Z - vertexZ);
            }

            bool OnVerifiedCap(double r2, double z)
            {
                var kz = shape * z;
                if (radius > 0 ? kz > radius : kz < radius) return false;
                var scale = r2 + Math.Abs(z) * (Math.Abs(kz) + 2 * Math.Abs(radius));
                var residual = r2 + z * (kz - 2 * radius);
                return double.IsFinite(scale) && Math.Abs(residual) <= 16 * 2.2204460492503131e-16 * scale;
            }
        }
    }

    internal static bool UsesFullConicBoundary(NonSequentialDocument document)
    {
        foreach (var item in document.Objects)
        {
            if (!item.Enabled) continue;
            var parameters = item.Parameters is LensArrayParameters array
                && document.TryFindObject(array.TemplateId, out var template) ? template.Parameters : item.Parameters;
            if (parameters is not StandardLensParameters { Fresnel: null, Toroid: null } lens) continue;
            var frontClear = lens.FrontClearRadius ?? lens.SemiDiameterMillimeters;
            var backClear = lens.BackClearRadius ?? lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters;
            if (StandardLensBoundary.IsFullConicAperture(lens.FrontRadiusMillimeters, 1 + lens.FrontConic, frontClear)
                || StandardLensBoundary.IsFullConicAperture(lens.BackRadiusMillimeters, 1 + lens.BackConic, backClear))
                return true;
        }
        return false;
    }

    private static LocalHit? IntersectPolarDetector(Vector3D origin, Vector3D direction, NonSequentialPolarDetector polar)
    {
        var hit = polar.Geometry.Intersect(origin, direction, true);
        return hit is null ? null : new(hit.Point, hit.Normal, 1, hit.Entering, false);
    }

    private static LocalHit? IntersectMesh(
        NonSequentialMeshAsset asset,
        Vector3D origin,
        Vector3D direction,
        MeshObjectParameters parameters)
    {
        if (parameters.StepDisplay is { AnalyticCylinder: { } cylinder } cad)
        {
            var center = cad.Scale * cylinder.Center;
            var local = IntersectCylinder(cylinder.Local(origin - center), cylinder.Local(direction),
                new CylinderParameters(cad.Scale * cylinder.Radius, cad.Scale * cylinder.Length));
            if (local is null) return null;
            return local with
            {
                Point = center + cylinder.World(local.Point),
                Normal = cylinder.World(local.Normal),
                FaceNumber = local.FaceNumber switch { 2 => cylinder.Front, 3 => cylinder.Back, _ => cylinder.WallAt(local.Point) }
            };
        }
        var hit = parameters.StepDisplay is { } step ? step.OpticalGeometry().Intersect(origin, direction, true)
            : parameters.Gradient is null ? asset.GetGeometry().Intersect(origin, direction, parameters.TwoSided)
            : NonSequentialGradientPolyhedra.Get(asset).Intersect(origin, direction, fromInside: false);
        return hit is null
            ? null
            : new LocalHit(
                hit.Point,
                hit.Normal,
                hit.FaceNumber,
                hit.Entering,
                parameters.Behavior == NonSequentialSurfaceBehavior.Refractive, hit.Interaction);
    }

    internal static NonSequentialSurfaceBehavior Behavior(NonSequentialObjectDefinition item) => item.Parameters switch
    {
        MemsMirrorParameters => NonSequentialSurfaceBehavior.Reflective,
        LensArrayParameters => NonSequentialSurfaceBehavior.Refractive,
        RectangularLensletArrayParameters => NonSequentialSurfaceBehavior.Refractive,
        BooleanSolidParameters boolean => boolean.Behavior,
        TorusSurfaceParameters torus => torus.Behavior,
        FreeformZParameters profile => profile.Behavior,
        SweptObjectParameters sweep => sweep.Behavior,
        ConeShellParameters shell => shell.Behavior,
        ConicSurfaceParameters sheet => sheet.Behavior,
        CylindricalSurfaceParameters sheet => sheet.Behavior,
        PlaneRectangleParameters value => value.Behavior,
        SphereParameters value => value.Behavior,
        CylinderParameters value => value.Behavior,
        BoxParameters value => value.Behavior,
        StandardLensParameters value => value.Behavior,
        MeshObjectParameters value => value.Behavior,
        DetectorRectangleParameters { Polar.Reflective: true } => NonSequentialSurfaceBehavior.Reflective,
        DetectorRectangleParameters => NonSequentialSurfaceBehavior.Absorbing,
        _ => NonSequentialSurfaceBehavior.Absorbing
    };

    internal static string SolidMaterial(NonSequentialObjectDefinition item, NonSequentialDocument? document = null) => item.Parameters switch
    {
        DetectorVolumeParameters => document?.AmbientMaterial ?? "Air",
        BooleanSolidParameters boolean => boolean.Material,
        RectangularLensletArrayParameters lenslets => lenslets.Material,
        LensArrayParameters array => document is null ? throw new InvalidOperationException("Array material requires its template document.") : array.Material(document),
        TorusSurfaceParameters { Solid: true } value => value.Material,
        FreeformZParameters profile => profile.Material,
        SweptObjectParameters sweep => sweep.Material,
        SphereParameters value => value.Material,
        CylinderParameters value => value.Material,
        BoxParameters value => value.Material,
        StandardLensParameters value => document is null ? value.MaterialSourceId is null ? value.Material : throw new InvalidOperationException("Linked lens material requires its document.") : document.ResolveLensMaterial(value),
        MeshObjectParameters value => value.Material,
        _ => "Air"
    };

    private static string OutsideMaterial(NonSequentialDocument document, NonSequentialObjectDefinition item)
    {
        if (item.ContainingObjectId is not Guid containerId) return document.AmbientMaterial;
        return document.TryFindObject(containerId, out var container) && container.Parameters is not DetectorVolumeParameters
            ? SolidMaterial(container, document)
            : document.AmbientMaterial;
    }

    // Overlapping revolved volumes are ordered by the editor, independently
    // of which one ends first along the current direction. Keep ordinary
    // enclosing solids on their existing nearest-exit convention.
    private static NonSequentialObjectDefinition? ContainingMedium(NonSequentialDocument document, IEnumerable<SceneHit?> hits,
        HashSet<Guid>? trackedInside = null)
    {
        var profile = trackedInside is null ? null : ActiveProfile(document, trackedInside);
        var profileDistance = double.PositiveInfinity;
        SceneHit? other = null;
        foreach (var hit in hits)
        {
            if (hit is null) continue;
            if (IsRefractiveProfile(hit.Item))
            {
                if (trackedInside is null && (profile is null || OpticalOrder(document, hit.Item) > OpticalOrder(document, profile)))
                    profile = hit.Item;
                if (hit.Item.Id == profile?.Id) profileDistance = hit.Distance;
            }
            else if (other is null || hit.Distance < other.Distance)
                other = hit;
        }
        return profile is null || other is not null && other.Distance < profileDistance ? other?.Item : profile;
    }

    private static HashSet<Guid> TransmittedMembers(BranchState state, SceneHit hit)
    {
        if (hit.ProfileTransition is { } transition) return new(transition.Members);
        var members = new HashSet<Guid>(state.InsideObjects);
        if (!hit.IsSolid) return members;
        if (hit.Entering) members.Add(hit.Item.Id);
        else members.Remove(hit.Item.Id);
        return members;
    }

    private static string TransmissionMaterial(NonSequentialDocument document, BvhNode? bvh, BranchState state,
        SceneHit hit, HashSet<Guid>? trackedInside, bool probeBeyond)
    {
        if (hit.ProfileTransition is { } transition) return transition.Material;
        if (!hit.IsSolid) return SheetDestination(hit.Item.Parameters, hit.LocalDirection, state.MaterialName);
        if (hit.Entering) return SolidMaterial(hit.Item, document);
        var next = probeBeyond ? SolidBeyond(document, bvh, state.Ray, hit, trackedInside)
            : ContainingMedium(document, state.InsideObjects.Where(id => id != hit.Item.Id)
                .Select(id => Intersect(document, document.FindObject(id), state.Ray)), trackedInside);
        return next is null ? OutsideMaterial(document, hit.Item) : SolidMaterial(next, document);
    }

    private static NonSequentialObjectDefinition? SolidBeyond(NonSequentialDocument document, BvhNode? bvh, RealRay ray,
        SceneHit boundary, HashSet<Guid>? trackedInside)
    {
        var probe = ray with { Origin = boundary.WorldPoint + ray.Direction * (2 * OriginOffset) };
        return ContainingMedium(document, (bvh?.Candidates(probe) ?? [])
            .Where(o => o.Item.Id != boundary.Item.Id && Behavior(o.Item) == NonSequentialSurfaceBehavior.Refractive)
            .Select(o => Intersect(document, o.Item, probe)).Where(h => h is { IsSolid: true, Entering: false }), trackedInside);
    }

    private static string SheetDestination(NonSequentialObjectParameters parameters, Vector3D direction, string incidentMaterial) =>
        parameters is PlaneRectangleParameters plane ? direction.Z > 0 ? plane.MaterialAfter : plane.MaterialBefore : incidentMaterial;

    private static NonSequentialRaySegment Segment(
        BranchState state,
        SceneHit hit,
        double path,
        double opticalPath,
        Vector3D outgoing,
        RayInteractionKind? interaction) => new(
            state.Id,
            hit.ReportObjectId ?? hit.Item.Id,
            hit.ReportFaceNumber ?? hit.FaceNumber,
            state.Ray.Origin - state.Ray.Direction * state.PendingDistance,
            hit.WorldPoint,
            outgoing,
            hit.WorldNormal,
            state.Ray.WavelengthNanometers,
            state.Ray.Intensity,
            hit.Distance + state.PendingDistance,
            path,
            opticalPath,
            interaction)
        {
            IncidentField = state.Field is null ? null : new(state.Field, state.Ray.Intensity, state.FieldRefractiveIndex),
            VolumeEntryPowerWatts = hit.VolumeEntryPowerWatts,
            DetectorHit = hit.Item.Parameters is DetectorRectangleParameters { UsePixelInterpolation: true, Polar: null, PsfWavelengthNumber: 0 }
                ? new(hit.LocalPoint.X, hit.LocalPoint.Y, hit.LocalPoint.Z) : null,
            GeometricPhase = state.ScalarSource?.At(opticalPath, state.FieldRefractiveIndex)
        };

    private static NonSequentialRayBranch Complete(BranchState state, NonSequentialTerminationReason reason) => new(
        state.Id,
        state.ParentId,
        state.Level,
        state.SourceObjectId,
        state.Segments.ToArray(),
        reason,
        state.Ray.Intensity,
        state.Ray.WavelengthNanometers,
        state.Ray.Origin,
        state.Ray.Direction);

    private static OpticalResult RefractAndFresnel(Vector3D direction, Vector3D normal, double n1, double n2)
    {
        var eta = n1 / Math.Max(1e-12, n2);
        var cosI = Math.Clamp(-Dot(normal, direction), 0, 1);
        var sinT2 = eta * eta * (1 - cosI * cosI);
        var reflected = Normalize(Reflect(direction, normal));
        if (sinT2 >= 1) return new OpticalResult(reflected, reflected, 1, true);
        var cosT = Math.Sqrt(Math.Max(0, 1 - sinT2));
        var transmitted = Normalize(eta * direction + (eta * cosI - cosT) * normal);
        var rsDenominator = n1 * cosI + n2 * cosT;
        var rpDenominator = n1 * cosT + n2 * cosI;
        var rs = Math.Abs(rsDenominator) < 1e-15 ? 1 : Math.Pow((n1 * cosI - n2 * cosT) / rsDenominator, 2);
        var rp = Math.Abs(rpDenominator) < 1e-15 ? 1 : Math.Pow((n1 * cosT - n2 * cosI) / rpDenominator, 2);
        return new OpticalResult(reflected, transmitted, Math.Clamp((rs + rp) / 2, 0, 1), false);
    }

    private static double[] Quadratic(double a, double b, double c)
    {
        if (Math.Abs(a) < 1e-15) return Math.Abs(b) < 1e-15 ? Array.Empty<double>() : new[] { -c / b };
        var discriminant = b * b - 4 * a * c;
        if (discriminant < 0) return Array.Empty<double>();
        var root = Math.Sqrt(discriminant);
        return new[] { (-b - root) / (2 * a), (-b + root) / (2 * a) }.OrderBy(value => value).ToArray();
    }

    private static double? PositiveRoot(IEnumerable<double> roots) => roots.Where(value => value > OriginOffset).Cast<double?>().FirstOrDefault();
    private static Vector3D Reflect(Vector3D direction, Vector3D normal) => direction - 2 * Dot(direction, normal) * normal;
    private static double Dot(Vector3D left, Vector3D right) => left.X * right.X + left.Y * right.Y + left.Z * right.Z;
    private static Vector3D Normalize(Vector3D value) => value.Length <= 1e-15 ? new Vector3D(0, 0, 1) : value / value.Length;
    private static bool IsSource(NonSequentialObjectKind kind) => kind is NonSequentialObjectKind.SourceRay
        or NonSequentialObjectKind.SourcePoint or NonSequentialObjectKind.SourceRectangle or NonSequentialObjectKind.SourceGaussian
        or NonSequentialObjectKind.SourceEllipse or NonSequentialObjectKind.SourceDiode or NonSequentialObjectKind.SourceFilament or NonSequentialObjectKind.SourceFile or NonSequentialObjectKind.SourceTwoAngle or NonSequentialObjectKind.SourceRadial
        or NonSequentialObjectKind.SourceVolumeRectangle or NonSequentialObjectKind.SourceVolumeEllipse
        or NonSequentialObjectKind.SourceVolumeCylinder;

    private static (Vector3D Origin, Vector3D Direction) SurfaceSourceRay(
        Random random,
        SourceRectangleParameters source)
    {
        var origin = random is NonSequentialSobolSource sobol && NonSequentialSobolSource.UsesRectangleTransform(source)
            ? sobol.Rectangle(source.WidthMillimeters, source.HeightMillimeters)
            : RectangleSourcePoint(random, source.WidthMillimeters, source.HeightMillimeters,
                source.MinimumXHalfWidthMillimeters, source.MinimumYHalfWidthMillimeters);
        return (origin, SurfaceSourceDirection(
            random,
            origin,
            source.AngularDistribution,
            source.AngularHalfAngleDegrees,
            source.SourceDistanceMillimeters,
            source.CosineExponent,
            source.GaussianX,
            source.GaussianY,
            source.SourceX,
            source.SourceY));
    }

    private static (Vector3D Origin, Vector3D Direction) SurfaceSourceRay(
        Random random,
        SourceEllipseParameters source)
    {
        var origin = random is NonSequentialSobolSource sobol && NonSequentialSobolSource.UsesEllipseTransform(source)
            ? sobol.Ellipse(source.WidthMillimeters, source.HeightMillimeters)
            : EllipseSourcePoint(
            random,
            source.WidthMillimeters / 2,
            source.HeightMillimeters / 2,
            source.MinimumXHalfWidthMillimeters,
            source.MinimumYHalfWidthMillimeters);
        return (origin, SurfaceSourceDirection(
            random,
            origin,
            source.AngularDistribution,
            source.AngularHalfAngleDegrees,
            source.SourceDistanceMillimeters,
            source.CosineExponent,
            source.GaussianX,
            source.GaussianY,
            source.SourceX,
            source.SourceY));
    }

    private static Vector3D SurfaceSourceDirection(
        Random random,
        Vector3D origin,
        NonSequentialSurfaceSourceAngularDistribution distribution,
        double legacyConeHalfAngleDegrees,
        double sourceDistance,
        double cosineExponent,
        double gaussianX,
        double gaussianY,
        double sourceX,
        double sourceY) => distribution switch
        {
            NonSequentialSurfaceSourceAngularDistribution.LegacyUniformCone =>
                ConeDirection(random, legacyConeHalfAngleDegrees),
            NonSequentialSurfaceSourceAngularDistribution.VirtualPoint =>
                VirtualPointDirection(origin, sourceDistance, sourceX, sourceY),
            NonSequentialSurfaceSourceAngularDistribution.Cosine =>
                CosineDirection(random, cosineExponent),
            NonSequentialSurfaceSourceAngularDistribution.Gaussian =>
                GaussianDirectionCosines(random, gaussianX, gaussianY),
            _ => throw new InvalidOperationException("Unknown surface-source angular distribution.")
        };

    private static Vector3D VirtualPointDirection(
        Vector3D origin,
        double sourceDistance,
        double sourceX,
        double sourceY)
    {
        if (Math.Abs(sourceDistance) <= 1e-15)
        {
            var z = Math.Sqrt(Math.Max(0, 1 - sourceX * sourceX - sourceY * sourceY));
            return Normalize(new Vector3D(sourceX, sourceY, z));
        }

        // A downstream apparent point gives a converging bundle, still emitted along local +Z.
        var offset = origin - new Vector3D(sourceX, sourceY, -sourceDistance);
        return Normalize(sourceDistance > 0 ? offset : -offset);
    }

    private static Vector3D CosineDirection(Random random, double exponent)
    {
        var cosTheta = Math.Pow(random.NextDouble(), 1 / (exponent + 1));
        var sinTheta = Math.Sqrt(Math.Max(0, 1 - cosTheta * cosTheta));
        var phi = random.NextDouble() * Math.PI * 2;
        return new Vector3D(sinTheta * Math.Cos(phi), sinTheta * Math.Sin(phi), cosTheta);
    }

    private static Vector3D GaussianDirectionCosines(Random random, double gaussianX, double gaussianY)
    {
        for (var attempt = 0; attempt < 4_096; attempt++)
        {
            if ((attempt & 63) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            var gaussianProposalX = gaussianX >= 1;
            var gaussianProposalY = gaussianY >= 1;
            var l = gaussianProposalX
                ? NextGaussian(random) / Math.Sqrt(2 * gaussianX)
                : random.NextDouble() * 2 - 1;
            var m = gaussianProposalY
                ? NextGaussian(random) / Math.Sqrt(2 * gaussianY)
                : random.NextDouble() * 2 - 1;
            var radiusSquared = l * l + m * m;
            if (radiusSquared >= 1)
            {
                continue;
            }

            var relative = Math.Exp(
                -(gaussianProposalX ? 0 : gaussianX * l * l)
                - (gaussianProposalY ? 0 : gaussianY * m * m));
            if (random.NextDouble() <= relative)
            {
                return new Vector3D(l, m, Math.Sqrt(1 - radiusSquared));
            }
        }

        return new Vector3D(0, 0, 1);
    }

    private static Vector3D VolumeDirection(
        Random random,
        NonSequentialVolumeSourceAngularDistribution distribution,
        double legacyConeHalfAngleDegrees) => distribution switch
        {
            NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone =>
                ConeDirection(random, legacyConeHalfAngleDegrees),
            NonSequentialVolumeSourceAngularDistribution.UniformSphere =>
                UniformSphereDirection(random),
            _ => throw new InvalidOperationException("Unknown volume-source angular distribution.")
        };

    private static Vector3D UniformSphereDirection(Random random)
    {
        var z = random.NextDouble() * 2 - 1;
        var radius = Math.Sqrt(Math.Max(0, 1 - z * z));
        var phi = random.NextDouble() * Math.PI * 2;
        return new Vector3D(radius * Math.Cos(phi), radius * Math.Sin(phi), z);
    }

    private static Vector3D ConeDirection(Random random, double halfAngleDegrees, (double U, double V)? pointSample = null)
    {
        var max = halfAngleDegrees * Math.PI / 180;
        var uniform = pointSample?.U ?? random.NextDouble();
        double cosTheta, sinTheta;
        if (NonSequentialConeSampling.RequiresHalfAngle(max))
        {
            var halfSine = Math.Sqrt(uniform) * Math.Sin(max / 2);
            cosTheta = 1 - 2 * halfSine * halfSine;
            sinTheta = 2 * halfSine * Math.Sqrt(1 - halfSine * halfSine);
        }
        else
        {
            cosTheta = 1 - uniform * (1 - Math.Cos(max));
            sinTheta = Math.Sqrt(Math.Max(0, 1 - cosTheta * cosTheta));
        }
        var phi = (pointSample?.V ?? random.NextDouble()) * Math.PI * 2;
        return new Vector3D(sinTheta * Math.Cos(phi), sinTheta * Math.Sin(phi), cosTheta);
    }

    private static Vector3D GaussianDirection(Random random, double halfAngleDegrees)
    {
        var sigma = halfAngleDegrees * Math.PI / 180 / 2;
        return Normalize(new Vector3D(NextGaussian(random) * sigma, NextGaussian(random) * sigma, 1));
    }

    private static Vector3D AnisotropicDirection(Random random, double halfAngleXDegrees, double halfAngleYDegrees)
    {
        var radius = Math.Sqrt(random.NextDouble());
        var azimuth = random.NextDouble() * Math.PI * 2;
        var x = radius * Math.Cos(azimuth) * Math.Tan(halfAngleXDegrees * Math.PI / 180);
        var y = radius * Math.Sin(azimuth) * Math.Tan(halfAngleYDegrees * Math.PI / 180);
        return Normalize(new Vector3D(x, y, 1));
    }

    private static Vector3D RadialOrigin(Random random, SourceRadialParameters source)
    {
        if (source.XHalfWidth == 0 && source.YHalfWidth == 0) return Vector3D.Zero;
        return source.XHalfWidth < 0 || source.YHalfWidth < 0
            ? EllipsePoint(random, Math.Abs(source.XHalfWidth), Math.Abs(source.YHalfWidth))
            : BoxPoint(random, 2 * source.XHalfWidth, 2 * source.YHalfWidth, 0);
    }

    private sealed class RadialDirectionSampler
    {
        const int binCount = 2_048;
        private readonly double[] _cumulative = new double[binCount];
        private readonly double _minimumAngle;
        private readonly double _angleRange;
        private readonly double _total;

        public RadialDirectionSampler(SourceRadialParameters source)
        {
            var samples = source.Distribution;
            _minimumAngle = samples[0].AngleDegrees * Math.PI / 180;
            _angleRange = samples[^1].AngleDegrees * Math.PI / 180 - _minimumAngle;
            var spline = source.CubicAngularProfile ? new OpticalSystemDesign.Core.Phase.NotAKnotCubicSpline(
                samples.Select(s => s.AngleDegrees).ToArray(), samples.Select(s => s.RelativeIntensity).ToArray()) : null;
            for (var index = 0; index < binCount; index++)
            {
                var theta = _minimumAngle + _angleRange * (index + 0.5) / binCount;
                var intensity = spline?.Evaluate(theta * 180 / Math.PI) ?? RadialIntensity(samples, theta * 180 / Math.PI);
                _total += Math.Max(0, intensity * Math.Sin(theta));
                _cumulative[index] = _total;
            }
        }

        public Vector3D Next(Random random)
        {
            if (_angleRange <= 1e-15 || _total <= 1e-30) return new Vector3D(0, 0, 1);
            var target = random.NextDouble() * _total;
            var bin = Array.BinarySearch(_cumulative, target);
            if (bin < 0) bin = ~bin;
            bin = Math.Clamp(bin, 0, binCount - 1);
            var theta = _minimumAngle + _angleRange * (bin + random.NextDouble()) / binCount;
            var azimuth = random.NextDouble() * Math.PI * 2;
            var sinTheta = Math.Sin(theta);
            return new Vector3D(sinTheta * Math.Cos(azimuth), sinTheta * Math.Sin(azimuth), Math.Cos(theta));
        }
    }

    private static double RadialIntensity(IReadOnlyList<SourceRadialSample> samples, double angleDegrees)
    {
        if (angleDegrees <= samples[0].AngleDegrees) return samples[0].RelativeIntensity;
        for (var index = 1; index < samples.Count; index++)
        {
            if (angleDegrees > samples[index].AngleDegrees) continue;
            var left = samples[index - 1];
            var right = samples[index];
            var fraction = (angleDegrees - left.AngleDegrees) / (right.AngleDegrees - left.AngleDegrees);
            return left.RelativeIntensity + fraction * (right.RelativeIntensity - left.RelativeIntensity);
        }
        return samples[^1].RelativeIntensity;
    }

    private static Vector3D EllipsePoint(Random random, double radiusX, double radiusY)
    {
        var radius = Math.Sqrt(random.NextDouble());
        var angle = random.NextDouble() * Math.PI * 2;
        return new Vector3D(radiusX * radius * Math.Cos(angle), radiusY * radius * Math.Sin(angle), 0);
    }

    private static Vector3D EllipseSourcePoint(
        Random random,
        double radiusX,
        double radiusY,
        double minimumRadiusX,
        double minimumRadiusY)
    {
        if (minimumRadiusX <= 0 || minimumRadiusY <= 0)
        {
            return EllipsePoint(random, radiusX, radiusY);
        }

        var ratioX = minimumRadiusX / radiusX;
        var ratioY = minimumRadiusY / radiusY;
        if (Math.Abs(ratioX - ratioY) <= 1e-12)
        {
            var radius = Math.Sqrt((ratioX * ratioX) + random.NextDouble() * (1 - ratioX * ratioX));
            var angle = random.NextDouble() * Math.PI * 2;
            return new Vector3D(radiusX * radius * Math.Cos(angle), radiusY * radius * Math.Sin(angle), 0);
        }

        for (var attempt = 0; attempt < 4_096; attempt++)
        {
            if ((attempt & 63) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            var point = EllipsePoint(random, radiusX, radiusY);
            if (point.X * point.X / (minimumRadiusX * minimumRadiusX)
                    + point.Y * point.Y / (minimumRadiusY * minimumRadiusY) >= 1)
            {
                return point;
            }
        }

        var fallbackAngle = random.NextDouble() * Math.PI * 2;
        return new Vector3D(
            radiusX * Math.Cos(fallbackAngle),
            radiusY * Math.Sin(fallbackAngle),
            0);
    }

    private static Vector3D RectangleSourcePoint(
        Random random,
        double width,
        double height,
        double minimumXHalfWidth,
        double minimumYHalfWidth)
    {
        var outerX = width / 2;
        var outerY = height / 2;
        if (minimumXHalfWidth <= 0 || minimumYHalfWidth <= 0)
        {
            return new Vector3D(
                (random.NextDouble() - 0.5) * width,
                (random.NextDouble() - 0.5) * height,
                0);
        }

        var sideArea = (outerX - minimumXHalfWidth) * outerY;
        var capArea = minimumXHalfWidth * (outerY - minimumYHalfWidth);
        if (random.NextDouble() * (sideArea + capArea) < sideArea)
        {
            var x = minimumXHalfWidth + random.NextDouble() * (outerX - minimumXHalfWidth);
            return new Vector3D(random.Next(2) == 0 ? -x : x, (random.NextDouble() * 2 - 1) * outerY, 0);
        }

        var y = minimumYHalfWidth + random.NextDouble() * (outerY - minimumYHalfWidth);
        return new Vector3D((random.NextDouble() * 2 - 1) * minimumXHalfWidth, random.Next(2) == 0 ? -y : y, 0);
    }

    private static Vector3D BoxPoint(Random random, double width, double height, double depth) => new(
        (random.NextDouble() - 0.5) * width,
        (random.NextDouble() - 0.5) * height,
        (random.NextDouble() - 0.5) * depth);

    private static Vector3D CylinderSourcePoint(Random random, SourceVolumeCylinderParameters source)
    {
        Vector3D point;
        if (!source.SurfaceOnly) point = CylinderPoint(random, source.RadiusXMillimeters, source.RadiusYMillimeters, source.LengthMillimeters);
        else
        {
            // Uniform lateral area: an elliptical cross-section needs arc-length weighting.
            var a = source.RadiusXMillimeters; var b = source.RadiusYMillimeters;
            var maximum = Math.Max(a, b); var u = a / maximum; var v = b / maximum;
            double angle; var attempts = 0;
            do
            {
                if (++attempts > 1024) throw new InvalidOperationException("管状光源采样未收敛。");
                angle = random.NextDouble() * 2 * Math.PI;
            } while (a != b && random.NextDouble() >
                Math.Sqrt(u * u * Math.Sin(angle) * Math.Sin(angle) + v * v * Math.Cos(angle) * Math.Cos(angle)));
            point = new(a * Math.Cos(angle), b * Math.Sin(angle), (random.NextDouble() - .5) * source.LengthMillimeters);
        }
        return point with { Z = point.Z + (source.FrontOrigin ? source.LengthMillimeters / 2 : 0) };
    }

    private static Vector3D CylinderPoint(Random random, double radiusX, double radiusY, double length)
    {
        var point = EllipsePoint(random, radiusX, radiusY);
        return point with { Z = (random.NextDouble() - 0.5) * length };
    }

    private static Vector3D EllipsoidPoint(Random random, double radiusX, double radiusY, double radiusZ)
    {
        var z = random.NextDouble() * 2 - 1;
        var azimuth = random.NextDouble() * Math.PI * 2;
        var transverse = Math.Sqrt(Math.Max(0, 1 - z * z));
        var radius = Math.Cbrt(random.NextDouble());
        return new Vector3D(
            radiusX * radius * transverse * Math.Cos(azimuth),
            radiusY * radius * transverse * Math.Sin(azimuth),
            radiusZ * radius * z);
    }

    private static double NextGaussian(Random random)
    {
        var u1 = Math.Max(double.Epsilon, random.NextDouble());
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * random.NextDouble());
    }

    private sealed record GeneratedRay(Guid? SourceObjectId, RealRay Ray, string InitialMaterial,
        double? PhaseWavelengthNanometers = null, int SobolIndex = -1)
    {
        public SceneHit?[]? InitialInside { get; set; }
        public SceneHit? FirstHit { get; set; }
    }
    private sealed record LocalHit(Vector3D Point, Vector3D Normal, int FaceNumber, bool Entering, bool IsSolid,
        MeshFacetInteraction MeshInteraction = MeshFacetInteraction.Inherit, bool UndefinedNormal = false, bool SharedMediumInterior = false);
    private sealed record SceneHit(
        NonSequentialObjectDefinition Item,
        double Distance,
        Vector3D WorldPoint,
        Vector3D WorldNormal,
        Vector3D LocalPoint,
        Vector3D LocalDirection,
        int FaceNumber,
        bool Entering,
        bool IsSolid,
        MeshFacetInteraction MeshInteraction, bool UndefinedNormal = false, Guid? ReportObjectId = null, bool SharedMediumInterior = false,
        int? ReportFaceNumber = null, double? VolumeEntryPowerWatts = null, ProfileCrossing? ProfileTransition = null);
    private sealed record OpticalResult(Vector3D Reflected, Vector3D Transmitted, double Reflectance, bool TotalInternalReflection);
    private readonly record struct BranchState(
        long Id,
        long? ParentId,
        int Level,
        Guid? SourceObjectId,
        RealRay Ray,
        string MaterialName,
        HashSet<Guid> InsideObjects,
        List<NonSequentialRaySegment> Segments,
        double PathLength,
        double OpticalPathLength,
        double InitialIntensity,
        double PendingDistance = 0,
        IMaterial? OpticalMedium = null,
        NonSequentialFieldState? Field = null,
        double FieldRefractiveIndex = 1,
        Vector3D? WaveplateEntryNormal = null,
        NonSequentialScalarPhaseSource? ScalarSource = null, int SobolIndex = -1, CrystalVolume? Crystal = null);

    private sealed record Aabb(Vector3D Minimum, Vector3D Maximum)
    {
        public bool Hits(RealRay ray)
        {
            var minimum = 0.0;
            var maximum = double.PositiveInfinity;
            return Axis(ray.Origin.X, ray.Direction.X, Minimum.X, Maximum.X)
                && Axis(ray.Origin.Y, ray.Direction.Y, Minimum.Y, Maximum.Y)
                && Axis(ray.Origin.Z, ray.Direction.Z, Minimum.Z, Maximum.Z);

            bool Axis(double origin, double direction, double low, double high)
            {
                if (Math.Abs(direction) < 1e-15) return origin >= low && origin <= high;
                var first = (low - origin) / direction;
                var second = (high - origin) / direction;
                if (first > second) (first, second) = (second, first);
                minimum = Math.Max(minimum, first);
                maximum = Math.Min(maximum, second);
                return maximum >= minimum;
            }
        }
    }

    private sealed record BoundedObject(NonSequentialObjectDefinition Item, Aabb Bounds)
    {
        public static BoundedObject Create(NonSequentialDocument document, NonSequentialObjectDefinition item)
        {
            if (item.Parameters is BooleanSolidParameters boolean)
            {
                var corners = new List<Vector3D>();
                foreach (var id in boolean.ParentIds)
                {
                    var bounds = Create(document, document.FindObject(id)).Bounds;
                    foreach (var x in new[] { bounds.Minimum.X, bounds.Maximum.X })
                        foreach (var y in new[] { bounds.Minimum.Y, bounds.Maximum.Y })
                            foreach (var z in new[] { bounds.Minimum.Z, bounds.Maximum.Z })
                                corners.Add(document.ToWorldPoint(item.Id, document.ToLocalPoint(boolean.FrameId, new(x, y, z))));
                }
                return new(item, new(new(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z)),
                    new(corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z))));
            }
            if (item.Parameters is FreeformZParameters freeform)
                return FromLocalBounds(document, item, new(-freeform.MaxRadius, -freeform.MaxRadius, 0),
                    new(freeform.MaxRadius, freeform.MaxRadius, freeform.Points[^1].Z));
            if (item.Parameters is SweptObjectParameters sweep)
            {
                var section = sweep.Section(document);
                var outer = section.Radius + section.HalfWidth;
                var center = section.Center;
                return FromLocalBounds(document, item,
                    new(center.X - outer, center.Y - outer, section.MinZ),
                    new(center.X + outer, center.Y + outer, section.MaxZ));
            }
            if (item.Parameters is LensArrayParameters array)
            {
                var bounds = ArrayGeometry(document, array).Bounds;
                return FromLocalBounds(document, item, bounds.Minimum, bounds.Maximum);
            }
            if (item.Parameters is OpticalAssemblyParameters { HasExtendedSurfaces: true } assembly)
                return FromLocalBounds(document, item, assembly.BoundsMinimum - new Vector3D(1e-10, 1e-10, 1e-10), assembly.BoundsMaximum + new Vector3D(1e-10, 1e-10, 1e-10));
            if (item.Parameters is MeshObjectParameters mesh)
            {
                var asset = document.FindMeshAsset(mesh.MeshAssetId);
                var scale = mesh.StepDisplay?.Scale ?? 1;
                if (mesh.StepDisplay?.AnalyticCylinder is { } cylinder)
                    return FromLocalBounds(document, item, scale * (cylinder.Center - cylinder.Extent),
                        scale * (cylinder.Center + cylinder.Extent));
                return FromLocalBounds(document, item, scale * asset.BoundsMinimum, scale * asset.BoundsMaximum);
            }

            var (halfX, halfY, minimumZ, maximumZ) = item.Parameters switch
            {
                MemsMirrorParameters mems => (mems.Width / 2 + mems.Height / (2 * mems.Rows), mems.Height / 2 + mems.Width / (2 * mems.Columns),
                    -Math.Sqrt(Math.Pow(mems.Width / mems.Columns, 2) + Math.Pow(mems.Height / mems.Rows, 2)) / 2,
                    Math.Sqrt(Math.Pow(mems.Width / mems.Columns, 2) + Math.Pow(mems.Height / mems.Rows, 2)) / 2),
                TorusSurfaceParameters torus => (torus.MajorRadius + torus.MinorRadius, torus.MinorRadius, -torus.MajorRadius - torus.MinorRadius, torus.MajorRadius + torus.MinorRadius),
                ConeShellParameters shell => (Math.Max(shell.R1, shell.R2), Math.Max(shell.R1, shell.R2),
                    Math.Min(shell.Z1, shell.Z2) - OriginOffset, Math.Max(shell.Z1, shell.Z2) + OriginOffset),
                CylindricalSurfaceParameters sheet => (sheet.HalfWidthX, sheet.HalfWidthY, Math.Min(0, sheet.EdgeSag) - OriginOffset, Math.Max(0, sheet.EdgeSag) + OriginOffset),
                DetectorVolumeParameters v => (v.HalfWidthX, v.HalfWidthY, -v.HalfWidthZ, v.HalfWidthZ),
                RectangularLensletArrayParameters lenslets => lenslets.Bounds(),
                ConicSurfaceParameters sheet => (sheet.FarRim ? sheet.Equator : sheet.OuterX, sheet.FarRim ? sheet.Equator : sheet.OuterY, Math.Min(0, sheet.EdgeSag) - OriginOffset, Math.Max(0, sheet.EdgeSag) + OriginOffset),
                PlaneRectangleParameters value => (value.WidthMillimeters / 2, value.HeightMillimeters / 2, -OriginOffset, OriginOffset),
                DetectorRectangleParameters { Polar: { } polar } => (polar.RadiusMillimeters, polar.RadiusMillimeters, -polar.RadiusMillimeters, polar.RadiusMillimeters),
                DetectorRectangleParameters value => (value.WidthMillimeters / 2, value.HeightMillimeters / 2, -OriginOffset, OriginOffset),
                SphereParameters value => (value.RadiusMillimeters, value.RadiusMillimeters, -value.RadiusMillimeters, value.RadiusMillimeters),
                CylinderParameters { EndPlanes: { } caps } value => (value.RadiusMillimeters, value.RadiusMillimeters,
                    -value.RadiusMillimeters * caps.FrontSlope.Length, value.LengthMillimeters + value.RadiusMillimeters * caps.BackSlope.Length),
                CylinderParameters value => (value.RadiusMillimeters, value.RadiusMillimeters, -value.LengthMillimeters / 2, value.LengthMillimeters / 2),
                BoxParameters { FrontReferenced: true } box => (box.WidthMillimeters / 2, box.HeightMillimeters / 2, 0d, box.LengthMillimeters),
                BoxParameters value => (value.WidthMillimeters / 2, value.HeightMillimeters / 2, -value.LengthMillimeters / 2, value.LengthMillimeters / 2),
                StandardLensParameters { Fresnel: { } profile } => profile.Bounds(),
                StandardLensParameters { Toroid: not null } torus => ToroidalLensBoundary.Bounds(torus),
                StandardLensParameters value => StandardLensBoundary.Bounds(value),
                OpticalAssemblyParameters value => (value.MaximumRadius, value.MaximumRadius, value.MinimumZ - 1e-10, value.MaximumZ + 1e-10),
                _ => (0.0, 0.0, 0.0, 0.0)
            };
            return FromLocalBounds(
                document,
                item,
                new Vector3D(-halfX, -halfY, minimumZ),
                new Vector3D(halfX, halfY, maximumZ));
        }

        private static BoundedObject FromLocalBounds(
            NonSequentialDocument document,
            NonSequentialObjectDefinition item,
            Vector3D minimum,
            Vector3D maximum)
        {
            var corners = new List<Vector3D>(8);
            foreach (var x in new[] { minimum.X, maximum.X })
                foreach (var y in new[] { minimum.Y, maximum.Y })
                    foreach (var z in new[] { minimum.Z, maximum.Z })
                        corners.Add(document.ToWorldPoint(item.Id, new Vector3D(x, y, z)));
            return new BoundedObject(item, new Aabb(
                new Vector3D(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z)),
                new Vector3D(corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z))));
        }
    }

    private sealed class BvhNode
    {
        private BvhNode(Aabb bounds, BvhNode? left, BvhNode? right, BoundedObject[]? items)
        {
            Bounds = bounds; Left = left; Right = right; Items = items;
        }
        private Aabb Bounds { get; }
        private BvhNode? Left { get; }
        private BvhNode? Right { get; }
        private BoundedObject[]? Items { get; }

        public static BvhNode? Build(BoundedObject[] items)
        {
            if (items.Length == 0) return null;
            var bounds = Union(items.Select(item => item.Bounds));
            if (items.Length <= 4) return new BvhNode(bounds, null, null, items);
            var extents = bounds.Maximum - bounds.Minimum;
            var axis = extents.X >= extents.Y && extents.X >= extents.Z ? 0 : extents.Y >= extents.Z ? 1 : 2;
            var ordered = items.OrderBy(item => axis switch
            {
                0 => item.Bounds.Minimum.X + item.Bounds.Maximum.X,
                1 => item.Bounds.Minimum.Y + item.Bounds.Maximum.Y,
                _ => item.Bounds.Minimum.Z + item.Bounds.Maximum.Z
            }).ToArray();
            var middle = ordered.Length / 2;
            return new BvhNode(bounds, Build(ordered[..middle]), Build(ordered[middle..]), null);
        }

        public IEnumerable<BoundedObject> Candidates(RealRay ray)
        {
            if (!Bounds.Hits(ray)) yield break;
            if (Items is not null)
            {
                foreach (var item in Items) if (item.Bounds.Hits(ray)) yield return item;
                yield break;
            }
            if (Left is not null) foreach (var item in Left.Candidates(ray)) yield return item;
            if (Right is not null) foreach (var item in Right.Candidates(ray)) yield return item;
        }

        private static Aabb Union(IEnumerable<Aabb> boxes)
        {
            var values = boxes.ToArray();
            return new Aabb(
                new Vector3D(values.Min(v => v.Minimum.X), values.Min(v => v.Minimum.Y), values.Min(v => v.Minimum.Z)),
                new Vector3D(values.Max(v => v.Maximum.X), values.Max(v => v.Maximum.Y), values.Max(v => v.Maximum.Z)));
        }
    }
}
