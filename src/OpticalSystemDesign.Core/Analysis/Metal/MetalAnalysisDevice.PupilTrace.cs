using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Differentiation;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    // Request-local hardware validation only. Counts exclude the independent
    // verification probes in both the aiming and final propagation passes.
    internal static readonly AsyncLocal<Action<int, int, int>?> PupilWorkObserver = new();
    private nint _trace;
    private bool _traceUnavailable;
    private readonly record struct Face(double Z, double Radius, double Curvature, double ApertureSquared,
        double IndexBefore, double IndexRatio, double RadicandFactor, int Kind, int Count, long IdenticalMedia, double Conic);
    private readonly record struct Launch(Vector3D Origin, Vector3D Direction);
    private readonly record struct Hit(Vector3D Point, Vector3D Direction, double Path, long Status);

    // Deliberately separate from FFT detection. An older shader compiler or
    // device can lack the integer kernel and still run Fourier transforms.
    private nint TracePipeline()
    {
        if (_trace != 0) return _trace;
        if (_traceUnavailable) throw new RetryOnCpu("Pupil tracing unavailable.");
        try
        {
            using var stream = typeof(MetalAnalysisDevice).Assembly.GetManifestResourceStream("OpticalSystemDesign.Core.PupilTrace.metal")!;
            using var reader = new StreamReader(stream);
            using var library = new Owned(Required(Compile(_device, Sel("newLibraryWithSource:options:error:"),
                String(reader.ReadToEnd()), 0, out var error), "Pupil compilation", error));
            using var function = new Owned(Required(Get(library.Handle, Sel("newFunctionWithName:"), String("tracePupil")), "tracePupil"));
            var state = new Owned(Required(Pipeline(_device, Sel("newComputePipelineStateWithFunction:error:"),
                function.Handle, out var reason), "Pupil pipeline", reason));
            _resources.Push(state);
            if (Get(state.Handle, Sel("maxTotalThreadsPerThreadgroup")) < 64)
                throw new MetalException("Insufficient trace threadgroup size.");
            return _trace = state.Handle;
        }
        catch (MetalException e)
        {
            _traceUnavailable = true;
            throw new RetryOnCpu(e.Message);
        }
    }

    internal readonly record struct PupilHit(Vector3D Position, Vector3D Direction, double Path, double Intensity, double Launch, Vector3D Origin);

    // This result is private to the focal pupil calculation. It intentionally
    // bypasses the shared CPU trace cache, including on snapshot mutations.
    internal static PupilHit[]? TryTracePupil(Optic optic, (double Hx, double Hy) field, Wavelength wave,
        PupilGridSpecification grid, IReadOnlyList<PupilSample> points, bool aimAtStop)
    {
        int count = points.Count;
        // Automatic PSF spacing stretches the pupil grid. A 256-wide raster
        // contains only about 6300 physical nodes, versus 50617 for MTF.
        if (AnalysisGpuSession.Current is not { } session || !AnalysisGpuSession.IsAppleSilicon
            || count is < 128 or > SequentialTraceLimits.MaximumRayCount || grid.SampleCount > 1024
            || optic.Backend.CurrentBatched is not ManagedCpuBackend || Vector<double>.Count != 2
            || SequentialTraceMeasurement.HasCpuBudget || SequentialGpuSession.Current is { Enabled: true }
            || optic.SurfaceGroup.Items.Count is < 3 or > 33) return null;
        var start = Stopwatch.GetTimestamp();
        var wavelength = RayGenerator.MicrometersToNanometers(wave.Micrometers);
        var surfaces = TraceSurfaces(optic, wavelength);
        if (surfaces is null) return null;
        int accepted = 0;
        PupilHit[]? result = null;
        int firstSurface = ObjectConjugate.IsInfinite(optic.SurfaceGroup.Items[0]) ? 1 : 0;
        if (firstSurface == 0 && surfaces[0].Equation.Kind != 0) return null;
        var shared = SharedLaunches(optic, points, aimAtStop);
        // Complete() waited for every row. Validate the next one before asking
        // whether another request is using the GPU. Never submit from readback.
        bool completed = UseCurrentSchedule && shared?.Pending is not null;
        if (completed && !AdvanceBand(shared!, field, wavelength, surfaces, firstSurface))
        {
            shared!.Discard();
            completed = false;
        }
        bool host = grid.SampleCount is 32 or 64 || grid.SampleCount == 128 && (count < 2048 || !completed && !session.CanStartSmallBatch);
        if (!host && (grid.SampleCount < 128 || count < 2048 || !session.SupportsPupilTransforms)) return null;
        int steps = surfaces.Length - firstSurface;
        // Below 4K active nodes the iterative stop probes cost more in
        // synchronizations than the managed solver. Finish the same two-axis
        // solve before acquiring the device and still propagate on Metal.
        IReadOnlyList<RealRay>? prepared = null;
        if (aimAtStop && (host || count < 4096))
        {
            if (grid.SampleCount <= 128)
                prepared = AimSmallPupil(optic, field, wave, wavelength, points, surfaces, firstSurface);
            if (prepared is null)
            {
                var generator = optic.SequentialRayTracer.RayGenerator;
                var targets = generator.MetalStopTargets(field.Hx, field.Hy, points);
                if (targets is null || optic.ObjectSpaceTelecentric || optic.FieldGroupTelecentric) return null;
                prepared = generator.GenerateNormalizedPupilSamples(field.Hx, field.Hy, wave.Micrometers,
                    points, true, stopTargets: targets).Rays;
            }
        }
        if (host)
            return TraceSmallPupil(optic, field, wave, grid, points, prepared);

        // One Jacobian needs two probes per active launch. Keep the pair
        // together in a single dispatch, up to the existing command limit.
        int slots = aimAtStop && prepared is null && count < 65536 ? Math.Min(2 * count, 65536) : count;
        var bytes = (long)slots * (Unsafe.SizeOf<Launch>() + Unsafe.SizeOf<Hit>())
            + (long)count * sizeof(double) * steps + steps * (Unsafe.SizeOf<Face>() + 20 * sizeof(double));
        int capacity = 1;
        if (shared?.Bands is { } bands && !PreviousSchedule.Value && count <= 65536)
        {
            // Reserve before acquiring the device. The exact number of
            // launches after reflection matching is known only inside it.
            capacity = Math.Min(bands.Count - shared.Band, Math.Min(12, (int)((64L << 20) / bytes)));
        }
        void TraceBatch(IAnalysisDevice device) => result = ((MetalAnalysisDevice)device)
            .TraceRays(optic, field, wave, wavelength, grid, points, surfaces, firstSurface, slots, aimAtStop, prepared, shared, capacity, out accepted);
        if (completed)
        {
            if (!session.TryReadCompleted(TraceBatch))
            {
                shared!.Discard();
                return null;
            }
            PsfObserver.Value?.Invoke(PsfStep.CompletedBand);
        }
        else if (grid.SampleCount == 128)
        {
            // A competing request may have acquired the gate during aiming.
            // Keep the already solved launches in that case.
            bool started = false;
            if (!session.TrySmallPupilWork(bytes * capacity, device => { started = true; TraceBatch(device); }))
            {
                shared?.Discard();
                return started || (prepared is null && aimAtStop) ? null
                    : TraceSmallPupil(optic, field, wave, grid, points, prepared);
            }
        }
        else if (!session.TryExecute(bytes * capacity, TraceBatch))
        {
            shared?.Discard();
            return null;
        }
        AnalysisGpuSession.PupilTraceObserver.Value?.Invoke(accepted, Stopwatch.GetElapsedTime(start));
        return result;
    }

    private static bool InRange(double x) => x == 0 || Math.Abs(x) is >= 1e-100 and <= 1e8;
    private static bool InRange(Vector3D v) => InRange(v.X) && InRange(v.Y) && InRange(v.Z);

    private static bool AdvanceBand(MtfGrid shared, (double Hx, double Hy) field, double wave,
        SequentialGpuSurface[] surfaces, int firstSurface) =>
        shared.Field == field && shared.Launches is not null
        && shared.Pending!.Advance(shared.Band, wave, surfaces, firstSurface);

    private PupilHit[] TraceRays(Optic optic, (double Hx, double Hy) field, Wavelength band, double wave, PupilGridSpecification grid,
        IReadOnlyList<PupilSample> points, SequentialGpuSurface[] surfaces, int firstSurface, int slots, bool aimAtStop,
        IReadOnlyList<RealRay>? prepared, MtfGrid? shared, int capacity, out int accepted)
    {
        int count = points.Count, steps = surfaces.Length - firstSurface;
        if (!UseCurrentSchedule && shared?.Pending is not null && !AdvanceBand(shared, field, wave, surfaces, firstSurface))
            shared.Discard();
        var pipeline = shared?.Pending is null ? TracePipeline() : 0;

        using var launches = shared?.Pending is null ? new Buffer<Launch>(_device, slots) : null;
        using var stop = aimAtStop && prepared is null ? TraceBuffers.Create(_device, optic, band, wave,
            surfaces, firstSurface, count, slots, null, 1) : null;
        var generator = optic.SequentialRayTracer.RayGenerator;
        var generate = !aimAtStop ? generator.PrepareUnaimedGrid(field.Hx, field.Hy, wave) : null;
        int probes = 0, retries = 0;
        var aimed = aimAtStop ? prepared ?? AimPupil(optic, field, band, wave, points, firstSurface,
            launches!, stop!.Faces, stop.Hits, stop.Distances, stop.Coefficients, out probes, out retries) : null;
        (Vector3D Origin, Vector3D Direction, double Power) LaunchAt(int i) =>
            aimed is null ? generate!(points[i]) : (aimed[i].Origin, aimed[i].Direction, aimed[i].Intensity);
        RealRay ScalarLaunch(int i)
        {
            var ray = LaunchAt(i);
            return new(ray.Origin, ray.Direction, wave, ray.Power);
        }
        var input = launches is null ? shared!.Launches.AsSpan() : launches.Values;
        int lanes = count & ~1;
        int[] indices;
        double[] powers;
        int distinct;
        if (shared?.Launches is { } saved && shared.Field == field)
        {
            if (launches is not null) saved.AsSpan().CopyTo(input);
            indices = shared.Indices;
            powers = shared.Powers;
            distinct = saved.Length;
            PsfObserver.Value?.Invoke(PsfStep.ReusedLaunches);
        }
        else
        {
            indices = new int[count];
            powers = new double[count];
            int width = grid.SampleCount;
            var cells = new int[width * width];
            distinct = 0;
            // A centered prescription with circular apertures is invariant under
            // either reflection. Verify the actual launch values first, including
            // the normalized direction. Preserve each source's own power and tilt.
            for (int i = 0; i < lanes; i++)
            {
                if ((i & 4095) == 0) ComputationCancellation.ThrowIfCancellationRequested();
                var point = points[i];
                var ray = LaunchAt(i);
                var direction = ray.Direction * (1 / ray.Direction.Length);
                if (!InRange(ray.Origin) || !InRange(direction) || !(ray.Power > 0 && double.IsFinite(ray.Power)))
                    throw new RetryOnCpu("Unsupported launch state.");
                powers[i] = ray.Power;
                int row = grid.RowIndex(point.Y), col = grid.ColumnIndex(point.X);
                if ((uint)row >= width || (uint)col >= width) throw new RetryOnCpu("Invalid pupil address.");
                int match = FindMirror(input, cells, grid, point, row, col, ray.Origin, direction);
                if (match >= 0)
                {
                    indices[i] = match;
                    continue;
                }
                cells[row * width + col] = distinct + 1;
                indices[i] = distinct << 2;
                input[distinct++] = new(ray.Origin, direction);
            }
            if (shared is not null)
            {
                shared.Field = field;
                shared.Launches = input[..distinct].ToArray();
                shared.Indices = indices;
                shared.Powers = powers;
            }
        }

        // Compact the outputs only after validating the exact launch map.
        // A dispatch covers at most 65,536 actual rays across all bands.
        int stride = shared?.Bands is not null && !PreviousSchedule.Value ? distinct : count;
        if (capacity > 1 && shared?.Bands is { } waves)
            capacity = SpectrumGroupSize(waves.Count - shared.Band, Math.Min(capacity, 65536 / distinct), 1);
        var trace = stop ?? shared?.Pending ?? TraceBuffers.Create(_device, optic, band, wave, surfaces,
            firstSurface, stride, stride, shared, capacity);
        bool finalBand = trace.Index + 1 == trace.Bands.Count;
        if (shared is not null) shared.Pending = finalBand ? null : trace;
        // An unconsumed group is owned by the enclosing MTF scope even if
        // chief-ray evaluation or phase validation aborts between two bands.
        using var release = finalBand && stop is null ? trace : null;
        var absorbing = trace.Bands[trace.Index].Absorbing;
        if (launches is not null)
        {
            int bands = trace.Bands.Count;
            for (int first = 0; first < distinct; first += 65536)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var length = Math.Min(65536, distinct - first);
                SequentialTraceMeasurement.Record(length * bands);
                using var pool = new Pool();
                var command = StartCommand(_queue);
                EncodeGrid(command, pipeline, new(steps, stride, First: first, Count: length),
                    (length + 63) / 64, bands, 64, 0, launches.Handle, trace.Faces.Handle, trace.Hits.Handle,
                    trace.Distances.Handle, trace.Coefficients.Handle);
                Complete(command);
                PsfObserver.Value?.Invoke(PsfStep.TraceCommand);
            }
        }
        var output = trace.Hits.Values[(trace.Index * stride)..];
        var lengths = trace.Distances.Values[(trace.Index * steps * stride)..];
        var replay = new List<int>();
        var result = EmptyPupil(optic, points);
        for (int i = 0; i < lanes; ++i)
        {
            if ((i & 4095) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            int slot = indices[i] >> 2, mask = indices[i] & 3;
            var hit = output[slot];
            if (hit.Status == 0) continue;
            if (hit.Status != 1 || !InRange(hit.Point) || !InRange(hit.Direction) || !InRange(hit.Path)
                || Math.Abs(hit.Direction.Length - 1) > 1e-12)
            {
                replay.Add(i);
                if (replay.Count > lanes / 8) throw new RetryOnCpu("Too many ambiguous pupil intersections.");
                continue;
            }
            double intensity = powers[i];
            foreach (var j in absorbing)
                intensity *= HomogeneousPowerAttenuation.Evaluate(surfaces[j + firstSurface - 1].ExtinctionAfter, wave, lengths[j * stride + slot]);
            if (!(intensity > 0)) throw new RetryOnCpu("Absorbed pupil ray.");
            result[i] = new(Reflect(hit.Point, mask), Reflect(hit.Direction, mask), hit.Path, intensity, powers[i], Reflect(input[slot].Origin, mask));
        }

        void Replay(int index, RealRay launch, RayTraceSample? sample)
        {
            if (sample is null) return;
            if (sample.Intensity <= 0) throw new RetryOnCpu("Blocked image-plane ray.");
            result[index] = new(sample.Position, sample.Direction,
                sample.PhaseInclusiveOpticalPathLength ?? sample.CumulativeOpticalPathLength, sample.Intensity, launch.Intensity, launch.Origin);
        }
        if (replay.Count > 0)
        {
            var rays = replay.Select(ScalarLaunch).ToList();
            if (rays.Count % 2 != 0) rays.Add(rays[^1]);
            var samples = optic.SequentialRayTracer.TraceFinalSamples(RealRayBundle.CopyNormalized(rays));
            for (int i = 0; i < replay.Count; i++) Replay(replay[i], rays[i], samples[i]);
        }
        // The managed backend processes its odd tail with the scalar adapter.
        if (lanes < count)
        {
            var last = ScalarLaunch(lanes);
            Replay(lanes, last, optic.SequentialRayTracer.TraceFinalSamples(RealRayBundle.CopyNormalized([last]))[0]);
        }
        // Check a spread of actual launches against the managed SIMD backend
        // before publishing a batch. Use even-sized probes to avoid a scalar
        // tail. Device-specific discrepancies must not reach the phase test.
        var probe = new RealRay[16];
        for (int i = 0; i < probe.Length; i++) probe[i] = ScalarLaunch(i * lanes / probe.Length);
        var reference = optic.SequentialRayTracer.TraceFinalSamples(RealRayBundle.CopyNormalized(probe));
        for (int i = 0; i < probe.Length; i++)
        {
            ref readonly var value = ref result[i * lanes / probe.Length];
            var expected = reference[i];
            if (expected is null ? value.Intensity != 0 : value.Position != expected.Position
                || value.Direction != expected.Direction || value.Intensity != expected.Intensity
                || value.Path != (expected.PhaseInclusiveOpticalPathLength ?? expected.CumulativeOpticalPathLength))
                throw new RetryOnCpu($"Pupil verification disagrees with the managed trace at probe {i}. Expected {expected?.Position} got {value.Position}, path {value.Path:R}.");
        }
        PupilWorkObserver.Value?.Invoke(replay.Count + count - lanes, probes, retries);
        accepted = distinct;
        ComputationCancellation.ThrowIfCancellationRequested();
        return result;
    }

    private static int FindMirror(ReadOnlySpan<Launch> input, int[] cells, PupilGridSpecification grid,
        PupilSample point, int row, int col, Vector3D origin, Vector3D direction)
    {
        int width = grid.SampleCount;
        int y = point.Y > 0 ? grid.RowIndex(-point.Y) : row;
        int x = point.X > 0 ? grid.ColumnIndex(-point.X) : col;
        // Off axis a single mirror may remain valid when both would not.
        int match = -1;
        if (x != col && y != row) match = Match(input, cells, width, x, y, 3, origin, direction);
        if (match < 0 && x != col) match = Match(input, cells, width, x, row, 1, origin, direction);
        if (match < 0 && y != row) match = Match(input, cells, width, col, y, 2, origin, direction);
        return match;
    }

    private static int Match(ReadOnlySpan<Launch> input, int[] cells, int width, int x, int y, int mask,
        Vector3D origin, Vector3D direction)
    {
        if ((uint)x >= width || (uint)y >= width) return -1;
        int slot = cells[y * width + x] - 1;
        if (slot < 0) return -1;
        ref readonly var other = ref input[slot];
        return Reflect(other.Origin, mask) == origin && Reflect(other.Direction, mask) == direction
            ? (slot << 2) | mask : -1;
    }

    private static Vector3D Reflect(Vector3D p, int mask) =>
        new((mask & 1) == 0 ? p.X : -p.X, (mask & 2) == 0 ? p.Y : -p.Y, p.Z);
}
