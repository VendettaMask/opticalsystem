using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Raytrace;

public sealed record SequentialTrace(
    IReadOnlyList<IReadOnlyList<RayTraceSample>> RayHistories,
    SurfaceTraceData SurfaceTraceData);

public sealed partial class SequentialRayTracer
{
    private readonly Optic _optic;
    private RayTraceCache? _traceCache;
    private long _cacheOpticRevision;
    private string? _cacheOpticIdentity;

    public SequentialRayTracer(Optic optic)
    {
        _optic = optic;
        RayGenerator = new RayGenerator(optic);
    }

    public RayGenerator RayGenerator { get; }

    internal void ConfigureCache(RayTraceCache? cache, long opticRevision, string? opticIdentity = null)
    {
        _traceCache = cache;
        _cacheOpticRevision = opticRevision;
        _cacheOpticIdentity = opticIdentity;
    }

    internal (RayTraceCache Cache, PupilLaunchCacheKey Key)? PupilLaunchCache(double hx, double hy, double wavelength,
        bool vignetting, (double X, double Y)? imageLaunch, IReadOnlyList<PupilSample> pupils) =>
        _traceCache is { } cache && _cacheOpticIdentity is { } identity && cache.CanCache(pupils.Count)
            ? (cache, new(_cacheOpticRevision, identity,
                _optic.Backend.Current.Name + (SequentialGpuSession.Current is { Enabled: true } ? "/cuda-propagation-v1" : ""),
                hx, hy, wavelength, vignetting, imageLaunch, pupils)) : null;

    public SequentialTrace Trace()
    {
        var bundle = RayGenerator.Generate();
        return Trace(bundle);
    }

    public SequentialTrace TraceNormalized(
        double normalizedFieldX,
        double normalizedFieldY,
        double wavelengthMicrometers,
        int sampleCount = 100,
        string distribution = "hexapolar")
    {
        var bundle = RayGenerator.GenerateNormalized(
            normalizedFieldX,
            normalizedFieldY,
            wavelengthMicrometers,
            sampleCount,
            distribution);
        return Trace(bundle);
    }

    public SequentialTrace TraceGeneric(
        double normalizedFieldX,
        double normalizedFieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthMicrometers)
    {
        var bundle = RayGenerator.GenerateGeneric(
            normalizedFieldX,
            normalizedFieldY,
            normalizedPupilX,
            normalizedPupilY,
            wavelengthMicrometers);
        return Trace(bundle);
    }
    public RayTraceSample? TraceGenericFinalSample(
        double normalizedFieldX,
        double normalizedFieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthMicrometers,
        bool aimAtStop = false)
    {
        var bundle = RayGenerator.GenerateGeneric(
            normalizedFieldX,
            normalizedFieldY,
            normalizedPupilX,
            normalizedPupilY,
            wavelengthMicrometers,
            aimAtStop: aimAtStop);
        if (_optic.SurfaceGroup.Items.Count == 0)
        {
            return null;
        }

        var surfaceIndex = _optic.SurfaceGroup.Items.Count - 1;
        using var trace = Trace(bundle, TraceRequest.FinalOnly(false));
        return trace.TryGetSample(0, surfaceIndex, out var sample) ? sample.ToRayTraceSample() : null;
    }

    public RayTraceSample? TraceGenericSurfaceSample(
        double normalizedFieldX,
        double normalizedFieldY,
        double normalizedPupilX,
        double normalizedPupilY,
        double wavelengthMicrometers,
        int surfaceIndex,
        bool aimAtStop = false)
    {
        if (surfaceIndex < 0 || surfaceIndex >= _optic.SurfaceGroup.Items.Count)
        {
            return null;
        }

        var bundle = RayGenerator.GenerateGeneric(
            normalizedFieldX,
            normalizedFieldY,
            normalizedPupilX,
            normalizedPupilY,
            wavelengthMicrometers,
            aimAtStop);
        using var trace = Trace(bundle, TraceRequest.Selected(new[] { surfaceIndex }));
        return trace.TryGetSample(0, surfaceIndex, out var sample)
            ? sample.ToRayTraceSample()
            : null;
    }


    public IReadOnlyList<RayTraceSample?> TraceFinalSamples(RealRayBundle bundle)
    {
        if (_optic.SurfaceGroup.Items.Count == 0)
        {
            return new RayTraceSample?[bundle.Rays.Count];
        }

        var finalSurfaceIndex = _optic.SurfaceGroup.Items.Count - 1;
        using var trace = Trace(bundle, TraceRequest.FinalOnly(false));
        var values = trace.GetSurfaceSamples(finalSurfaceIndex);
        var samples = new RayTraceSample?[trace.RayCount];
        for (var index = 0; index < samples.Length; index++)
        {
            if (values[index] is { } value)
            {
                samples[index] = value.ToRayTraceSample();
            }
        }

        return samples;
    }
    internal RayTraceSample? TraceToSurface(RealRay sourceRay, int surfaceIndex, bool capabilityPreflightCompleted = false)
    {
        if (!capabilityPreflightCompleted) OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        if (surfaceIndex < 0 || surfaceIndex >= _optic.SurfaceGroup.Items.Count)
        {
            return null;
        }

        return TraceSurfaceProbe(RayState.FromRealRay(sourceRay.Normalize()), surfaceIndex,
            ResolveMaterial("Air"))?.ToRayTraceSample();
    }

    // A stop solver evaluates many launches against one unchanged optic and
    // wavelength. Resolve its ambient material once and keep trial rays/results
    // as values; the physical surface transport remains the ordinary tracer.
    // This probe belongs to that evaluation, never to a mutable-optic cache.
    internal SurfaceProbe PrepareSurfaceProbe(int surfaceIndex, double wavelengthNanometers)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        if (surfaceIndex < 0 || surfaceIndex >= _optic.SurfaceGroup.Items.Count)
            throw new ArgumentOutOfRangeException(nameof(surfaceIndex));
        var backtrack = new bool[surfaceIndex + 1];
        for (var index = 0; index < backtrack.Length; index++)
            backtrack[index] = AllowsReferenceBacktrack(_optic.SurfaceGroup.Items, index);
        return new(this, surfaceIndex, wavelengthNanometers, ResolveMaterial("Air"), backtrack);
    }

    internal readonly record struct SurfaceProbe(SequentialRayTracer Tracer, int SurfaceIndex,
        double WavelengthNanometers, IMaterial AmbientMaterial, bool[] AllowReferenceBacktrack)
    {
        internal RayTraceSampleValue? Trace(Vector3D origin, Vector3D direction) =>
            Tracer.TraceSurfaceProbe(new RayState(origin, direction, WavelengthNanometers,
                1, 0, null, IsNormalized: false).Normalize(), SurfaceIndex, AmbientMaterial, AllowReferenceBacktrack);
    }

    private RayTraceSampleValue? TraceSurfaceProbe(RayState ray, int surfaceIndex, IMaterial currentMaterial,
        bool[]? allowReferenceBacktrack = null)
    {
        SequentialTraceMeasurement.Record(1);
        var cumulativePathLength = 0.0;
        var cumulativeOpticalPathLength = 0.0;

        for (var index = 0; index <= surfaceIndex; index++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var surface = _optic.SurfaceGroup.Items[index];
            var result = TraceSequentialSurface(
                surface,
                index,
                ray,
                currentMaterial,
                cumulativePathLength,
                cumulativeOpticalPathLength,
                ignorePhysicalAperture: true,
                allowVirtualIntersection: allowReferenceBacktrack?[index] ?? AllowsReferenceBacktrack(_optic.SurfaceGroup.Items, index),
                geometryOnly: true, capabilityPreflightCompleted: true);
            if (index == surfaceIndex)
            {
                return result.Sample;
            }

            if (result.StopTracing)
            {
                return null;
            }

            ray = result.Ray;
            currentMaterial = result.OutgoingMaterial;
            cumulativePathLength = result.CumulativePathLength;
            cumulativeOpticalPathLength = result.CumulativeOpticalPathLength;
        }

        return null;
    }

    private bool AllowsReferenceBacktrack(IList<OpticalSurface> surfaces, int index)
    {
        // An ordered plane has a unique signed intercept. This includes virtual
        // image/reference planes and a plane face slightly overlapped by the
        // preceding sag. Its actual aperture and interaction remain in force.
        if (index > 0 && surfaces[index].Geometry is PlaneGeometry or TiltedPlaneGeometry) return true;
        if (index == 1 && ObjectConjugate.IsInfinite(surfaces[0])) return true;
        if (index <= 1) return false;
        // A neutral curved reference can lie behind the preceding sag, even for
        // positive vertex spacing. Only the signed distance to its vertex branch
        // changes. The physical stop and both signed OPL segments remain active.
        var current = surfaces[index];
        if (index < surfaces.Count - 1 && current.Geometry is StandardGeometry && _optic.Wavelengths.Count > 0
            && _optic.Wavelengths.All(w => current.IsNeutralVirtualReference(current.MaterialBefore, w.Nanometers)))
            return true;
        var previous = surfaces[index - 1];
        if (previous.IsReflective
            || previous.InteractionModel is not (RefractiveReflectiveInteractionModel { IsReflective: false } or CoordinateReferenceInteractionModel)
            || previous.CoatingModel is not NoneCoatingModel || previous.ScatteringModel is not null
            || previous.MaterialBefore.PropagationModel is not HomogeneousPropagationModel
            || previous.MaterialAfter.PropagationModel is not HomogeneousPropagationModel) return false;
        for (var wave = 0; wave < _optic.Wavelengths.Count; wave++)
        {
            var wavelength = _optic.Wavelengths[wave].Micrometers * 1000;
            if (previous.MaterialBefore.RefractiveIndex(wavelength) != previous.MaterialAfter.RefractiveIndex(wavelength)
                || previous.MaterialBefore.ExtinctionCoefficient(wavelength) != 0
                || previous.MaterialAfter.ExtinctionCoefficient(wavelength) != 0) return false;
        }
        return true;
    }

    private SurfaceRayTraceStateResult TraceSequentialSurface(
        OpticalSurface surface,
        int surfaceIndex,
        RayState ray,
        IMaterial materialBefore,
        double cumulativePathLength,
        double cumulativeOpticalPathLength,
        bool ignorePhysicalAperture = false,
        bool stopBeforeInteraction = false,
        bool bypassCoating = false,
        bool allowVirtualIntersection = false,
        bool ignoreMaterialAbsorption = false,
        RealRay? sourceRay = null,
        bool geometryOnly = false,
        ParaxialPhaseTrace? phaseTrace = null,
        FloatingConicEdge? floatingConicEdge = null, bool recordCompoundInteractions = false,
        bool capabilityPreflightCompleted = false)
    {
        var objectCone = _optic.Aperture.Kind == ApertureKind.ObjectConeAngle;
        if (surfaceIndex == 0 && (ObjectConjugate.IsInfinite(surface)
            || objectCone && Math.Abs(surface.CoordinateSystem.ToLocalPoint(ray.Origin).Z) <= 1e-12))
        {
            if (surface.MaterialAfter is GradientIndexMaterial)
                throw new NotSupportedException("无限远物方的 GRIN 体坐标和传播边界尚未定义。");
            // Keep the launch point for infinite objects and cone rays emitted
            // on the object plane, including rays tangent to that plane.
            return new SurfaceRayTraceStateResult(
                ray,
                new RayTraceSampleValue(surface.Number, surface.Label, ray.Origin,
                    ray.Direction, ray.Intensity, false,
                    CumulativePathLength: cumulativePathLength,
                    CumulativeOpticalPathLength: cumulativeOpticalPathLength,
                    IncidentDirection: ray.Direction,
                    PhaseInclusiveOpticalPathLength: ray.OpticalPathDifference),
                surface.MaterialAfter.RefractiveIndex(ray.WavelengthNanometers),
                surface.MaterialAfter,
                null,
                cumulativePathLength,
                cumulativeOpticalPathLength,
                !ray.CanTrace);
        }

        return surface.TraceRayState(ray, materialBefore, surface.MaterialAfter,
            cumulativePathLength, cumulativeOpticalPathLength, ignorePhysicalAperture, stopBeforeInteraction, bypassCoating,
            allowVirtualIntersection: allowVirtualIntersection, ignoreMaterialAbsorption: ignoreMaterialAbsorption,
            interiorReferenceCandidate: surfaceIndex > 1 && surfaceIndex < _optic.SurfaceGroup.Items.Count - 1,
            useObjectConeIntersection: objectCone, recordCompoundInteractions: recordCompoundInteractions,
            capabilityPreflightCompleted: capabilityPreflightCompleted, geometryOnly: geometryOnly,
            floatingConicEdge: ignorePhysicalAperture ? null : floatingConicEdge ?? ResolveFloatingConicEdge(surface, surfaceIndex),
            surfacePhaseOpticalPath: PhaseEvaluator(surface, geometryOnly, sourceRay, surfaceIndex, phaseTrace),
            exitPortSemiDiameter: surface.Geometry is Geometries.MixedGroupGeometry && surfaceIndex + 1 < _optic.SurfaceGroup.Items.Count
                ? _optic.SurfaceGroup.Items[surfaceIndex + 1].SemiDiameter : double.PositiveInfinity);
    }

    private Func<RealRay, SurfaceInteractionContext, double>? PhaseEvaluator(OpticalSurface surface,
        bool geometryOnly, RealRay? sourceRay, int surfaceIndex, ParaxialPhaseTrace? phaseTrace)
    {
        if (surface.InteractionModel is not ParaxialLensInteractionModel || sourceRay is null && !geometryOnly) return null;
        return geometryOnly ? static (_, _) => 0 : CreatePhaseEvaluator(sourceRay!, surfaceIndex, phaseTrace);
    }

    // Keep the closure in a separate method so ordinary geometry probes do not
    // allocate a captured owner/source context at every surface encounter.
    private Func<RealRay, SurfaceInteractionContext, double> CreatePhaseEvaluator(RealRay sourceRay,
        int surfaceIndex, ParaxialPhaseTrace? phaseTrace) =>
        (localRay, context) => (phaseTrace ?? new ParaxialPhaseTrace(this)).Evaluate(sourceRay, surfaceIndex, localRay, context);

    public SequentialTrace Trace(RealRayBundle bundle)
    {
        using var requested = Trace(bundle, TraceRequest.FullHistory(recordSurfaceData: false));
        var histories = MaterializeHistories(requested);
        var surfaceTraceData = BuildSurfaceTraceData(_optic.SurfaceGroup.Items, histories);
        _optic.SurfaceGroup.RecordTrace(surfaceTraceData);
        return new SequentialTrace(histories, surfaceTraceData);
    }

    public RequestedTrace Trace(RealRayBundle bundle, TraceRequest request)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(request);
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);

        if (!request.ComputeOpticalPhase && (request.NormalizeOpticalPathDifference || request.RecordSurfaceData))
            throw new ArgumentException("OPD normalization and surface-data recording require optical phase.", nameof(request));

        if (request.MaxDegreeOfParallelism is 0 or < -1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                "MaxDegreeOfParallelism must be -1 or a positive value.");
        }
        request = request with
        {
            MaxDegreeOfParallelism = ComputationParallelism.ResolveMaxDegreeOfParallelism(request.MaxDegreeOfParallelism)
        };
        var surfaces = _optic.SurfaceGroup.Items
            .Select(surface => surface.Clone())
            .ToArray();
        var retainedSurfaceIndices = request.ResolveSurfaceIndices(surfaces.Length);
        if (request.StopAtIncidentSurfaceIndex is { } incident)
        {
            incident = incident < 0 ? surfaces.Length + incident : incident;
            if (incident < 0 || incident >= surfaces.Length
                || retainedSurfaceIndices.Any(index => index > incident)
                || request.NormalizeOpticalPathDifference || request.RecordSurfaceData)
                throw new ArgumentException("Incident-surface traces require a valid terminal surface, no later retention, no final-image OPD normalization and no surface-data recording.", nameof(request));
            request = request with { StopAtIncidentSurfaceIndex = incident };
        }
        if (request.RecordSurfaceData && request.Retention != TraceRetention.FullHistory)
        {
            throw new ArgumentException(
                "Surface trace recording requires FullHistory retention.",
                nameof(request));
        }

        var rayCount = bundle.Rays.Count;
        var retainedCount = retainedSurfaceIndices.Length;
        if (rayCount > SequentialTraceLimits.MaximumRayCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bundle),
                $"A sequential trace cannot contain more than {SequentialTraceLimits.MaximumRayCount:N0} rays.");
        }

        var requestedSampleCount = checked((long)rayCount * retainedCount);
        if (requestedSampleCount > SequentialTraceLimits.MaximumRetainedSamples)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                $"A sequential trace cannot retain more than {SequentialTraceLimits.MaximumRetainedSamples:N0} ray/surface samples.");
        }

        if (request.RecordCompoundInteractions && requestedSampleCount + (long)rayCount
            * retainedSurfaceIndices.Count(index => surfaces[index].Geometry is OpticalSystemDesign.Core.Geometries.MixedGroupGeometry) * 128
            > SequentialTraceLimits.MaximumRetainedSamples)
            throw new ArgumentOutOfRangeException(nameof(request), "Compound interaction paths exceed the retained sample budget.");
        var sampleCount = checked((int)requestedSampleCount);
        var samples = System.Buffers.ArrayPool<RayTraceSampleValue>.Shared.Rent(Math.Max(1, sampleCount));
        var hasSamples = System.Buffers.ArrayPool<bool>.Shared.Rent(Math.Max(1, sampleCount));
        Array.Clear(hasSamples, 0, Math.Max(1, sampleCount));
        var requestedTrace = new RequestedTrace(rayCount, retainedSurfaceIndices, samples, hasSamples);

        if (rayCount == 0 || surfaces.Length == 0 || retainedCount == 0)
        {
            return requestedTrace;
        }

        RayTraceCacheKey? cacheKey = null;
        if (!request.RecordSurfaceData && !request.RecordCompoundInteractions
            && _traceCache is not null
            && _traceCache.CanCache(sampleCount))
        {
            cacheKey = RayTraceCacheKey.Create(
                _cacheOpticRevision,
                _cacheOpticIdentity!,
                _optic.Backend.Current.Name + (SequentialGpuSession.Current is { Enabled: true } ? "/cuda-propagation-v1" : ""),
                request,
                retainedSurfaceIndices,
                bundle.Rays);
            if (_traceCache.TryCopyTo(cacheKey, samples, hasSamples))
            {
                return requestedTrace;
            }
        }

        try { SequentialTraceMeasurement.Record(rayCount); }
        catch { requestedTrace.Dispose(); throw; }
        var surfaceSlots = new int[surfaces.Length];
        Array.Fill(surfaceSlots, -1);
        for (var slot = 0; slot < retainedCount; slot++)
        {
            surfaceSlots[retainedSurfaceIndices[slot]] = slot;
        }

        var finalOpticalPaths = request.NormalizeOpticalPathDifference
            ? System.Buffers.ArrayPool<double>.Shared.Rent(rayCount)
            : null;
        var hasFinalOpticalPath = request.NormalizeOpticalPathDifference
            ? System.Buffers.ArrayPool<bool>.Shared.Rent(rayCount)
            : null;
        if (hasFinalOpticalPath is not null)
        {
            Array.Clear(hasFinalOpticalPath, 0, rayCount);
        }

        var ambientMaterial = ResolveMaterial("Air");
        var maximumRequiredSurface = request.StopAtIncidentSurfaceIndex
            ?? (request.NormalizeOpticalPathDifference ? surfaces.Length - 1 : retainedSurfaceIndices[^1]);

        using var initialDirections = PooledDirectionBatch.Create(
            bundle,
            _optic.Backend.CurrentBatched,
            request.UseBatchedBackend);


        try
        {
            var usedGpu = TryTraceGpu(bundle, request, surfaceSlots, maximumRequiredSurface, samples, hasSamples, finalOpticalPaths, hasFinalOpticalPath);
            if (!usedGpu)
                TraceSurfaceMajor(
                bundle,
                request,
                surfaces,
                surfaceSlots,
                maximumRequiredSurface,
                samples,
                hasSamples,
                finalOpticalPaths,
                hasFinalOpticalPath,
                initialDirections,
                ambientMaterial);

            if (request.NormalizeOpticalPathDifference)
            {
                NormalizeOpticalPathDifference(
                    samples,
                    hasSamples,
                    sampleCount,
                    finalOpticalPaths!,
                    hasFinalOpticalPath!,
                    rayCount);
            }

            if (request.RecordSurfaceData)
            {
                var histories = MaterializeHistories(requestedTrace);
                _optic.SurfaceGroup.RecordTrace(BuildSurfaceTraceData(surfaces, histories));
            }

            if (cacheKey is not null && (SequentialGpuSession.Current is not { Enabled: true } || usedGpu))
            {
                _traceCache?.Store(cacheKey, samples, hasSamples, sampleCount);
            }

            return requestedTrace;
        }
        catch
        {
            requestedTrace.Dispose();
            throw;
        }
        finally
        {
            if (finalOpticalPaths is not null)
            {
                System.Buffers.ArrayPool<double>.Shared.Return(finalOpticalPaths, clearArray: true);
            }

            if (hasFinalOpticalPath is not null)
            {
                System.Buffers.ArrayPool<bool>.Shared.Return(hasFinalOpticalPath, clearArray: true);
            }
        }
    }

    private static IReadOnlyList<IReadOnlyList<RayTraceSample>> MaterializeHistories(RequestedTrace trace)
    {
        var histories = new IReadOnlyList<RayTraceSample>[trace.RayCount];
        for (var rayIndex = 0; rayIndex < trace.RayCount; rayIndex++)
        {
            var history = new List<RayTraceSample>(trace.RetainedSurfaceIndices.Count);
            foreach (var surfaceIndex in trace.RetainedSurfaceIndices)
            {
                if (trace.TryGetSample(rayIndex, surfaceIndex, out var sample))
                {
                    history.Add(sample.ToRayTraceSample());
                }
            }

            histories[rayIndex] = history.ToArray();
        }

        return histories;
    }

    private static void NormalizeOpticalPathDifference(
        RayTraceSampleValue[] samples,
        bool[] hasSamples,
        int sampleCount,
        double[] finalOpticalPaths,
        bool[] hasFinalOpticalPath,
        int rayCount)
    {
        var sum = 0.0;
        var count = 0;
        for (var rayIndex = 0; rayIndex < rayCount; rayIndex++)
        {
            if (hasFinalOpticalPath[rayIndex])
            {
                sum += finalOpticalPaths[rayIndex];
                count++;
            }
        }

        if (count == 0)
        {
            return;
        }

        var reference = sum / count;
        for (var index = 0; index < sampleCount; index++)
        {
            if (hasSamples[index])
            {
                samples[index] = samples[index] with
                {
                    OpticalPathDifference = (samples[index].PhaseInclusiveOpticalPathLength ?? samples[index].CumulativeOpticalPathLength) - reference
                };
            }
        }
    }

    private IMaterial ResolveMaterial(string material)
    {
        return _optic.Materials.Resolve(material);
    }

    private static SurfaceTraceData BuildSurfaceTraceData(
        IReadOnlyList<OpticalSurface> surfaces,
        IReadOnlyList<IReadOnlyList<RayTraceSample>> histories)
    {
        if (surfaces.Count == 0)
        {
            return SurfaceTraceData.Empty;
        }

        var records = surfaces
            .Select(surface =>
            {
                var samples = histories
                    .Select(history => history.FirstOrDefault(sample => sample.SurfaceNumber == surface.Number))
                    .ToArray();

                return new SurfaceTraceRecord(
                    surface.Number,
                    surface.Label,
                    samples.Select(sample => sample?.Position.X ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.Position.Y ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.Position.Z ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.Direction.X ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.Direction.Y ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.Direction.Z ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.Intensity ?? 0.0).ToArray(),
                    samples.Select(sample => sample?.OpticalPathDifference ?? double.NaN).ToArray(),
                    samples.Select(sample => sample?.CumulativeOpticalPathLength ?? double.NaN).ToArray());
            })
            .ToArray();

        return new SurfaceTraceData(records);
    }
}
