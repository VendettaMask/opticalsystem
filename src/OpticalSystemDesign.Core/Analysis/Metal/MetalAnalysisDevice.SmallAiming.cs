using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Differentiation;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    // Geometry probes only. Reuse the original local intersection, refraction
    // and stop solver without producing path lengths and sample records for
    // every rejected Newton step. The final propagation still evaluates power,
    // clipping, absorption and optical path on the complete prescription.
    private readonly record struct ProbeFace(OpticalSurface Surface, double Before, double After);

    private struct SmallStopMap(ProbeFace[] faces, AimState seed, bool infinite) : IStopMap
    {
        internal bool NeedsReplay { get; private set; }

        public bool Sample(double x, double y, out Vector3D point)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            point = default;
            if (NeedsReplay) return false;
            // A rejected forward probe could admit a signed reference hit.
            // Restart this ray even if a reverse difference could converge.
            NeedsReplay = true;
            if (!double.IsFinite(x) || !double.IsFinite(y)) return false;
            SequentialTraceMeasurement.Record(1);
            var (origin, direction) = seed.At(infinite, x, y);
            foreach (ref readonly var face in faces.AsSpan())
            {
                var surface = face.Surface;
                var frame = surface.CoordinateSystem;
                var d = frame.ToLocalDirection(direction);
                var hit = surface.Geometry.DistanceToIntersection(surface.LocalTraceOrigin(origin, d), d);
                if (!hit.IsHit) return false;
                var normal = surface.SequentialTraceNormal(hit.Point);
                var interaction = ((RefractiveReflectiveInteractionModel)surface.InteractionModel)
                    .InteractDirection(d, normal, face.Before, face.After, surface.Geometry, false, hit.IncidenceCosineSquared);
                if (interaction.Kind != RayInteractionKind.Transmitted) return false;
                origin = frame.ToGlobalPoint(hit.Point);
                direction = frame.ToGlobalDirection(interaction.Direction);
            }
            point = faces[^1].Surface.CoordinateSystem.ToLocalPoint(origin);
            NeedsReplay = !InRange(point);
            return !NeedsReplay;
        }
    }

    private static IReadOnlyList<RealRay>? AimSmallPupil(Optic optic, (double Hx, double Hy) field,
        Wavelength band, double wave, IReadOnlyList<PupilSample> points, SequentialGpuSurface[] surfaces, int first)
    {
        var generator = optic.SequentialRayTracer.RayGenerator;
        var items = optic.SurfaceGroup.Items;
        int stop = items.ToList().FindIndex(s => s.IsStop);
        if (stop <= 0 || optic.ObjectSpaceTelecentric || optic.FieldGroupTelecentric) return null;
        var targets = generator.MetalStopTargets(field.Hx, field.Hy, points);
        if (targets is null) return null;
        var faces = new ProbeFace[stop - first + 1];
        for (int i = first; i <= stop; i++)
        {
            var before = i == 0 ? optic.Materials.Resolve("Air").RefractiveIndex(wave) : surfaces[i - 1].IndexAfter;
            faces[i - first] = new(items[i], before, surfaces[i].IndexAfter);
        }
        bool infinite = first == 1;
        var launch = generator.PrepareUnaimedGrid(field.Hx, field.Hy, wave, aimingSeed: true);
        var aimed = new RealRay[points.Count];
        var token = ComputationCancellation.Current;
        var semiDiameter = items[stop].SemiDiameter;
        Parallel.For(0, points.Count, new ParallelOptions { CancellationToken = token }, i =>
        {
            var (origin, direction, power) = launch(points[i]);
            if (direction.Z < .5 || !InRange(origin) || !InRange(direction)) return;
            var seed = new AimState { Seed = new(origin, direction) };
            var map = new SmallStopMap(faces, seed, infinite);
            var (tx, ty) = targets[i];
            double x = infinite ? origin.X : direction.X / direction.Z;
            double y = infinite ? origin.Y : direction.Y / direction.Z;
            var tolerance = CircularAperture.BoundaryTolerance(Math.Max(semiDiameter, double.Hypot(tx, ty))) / 4;
            if (!StopAimingSolver.Solve(ref map, tx, ty, tolerance, ref x, ref y, out _) || map.NeedsReplay) return;
            var final = seed.At(infinite, x, y);
            aimed[i] = new(final.Origin, final.Direction, wave, power);
        });

        // A failed step may require a virtual intersection or continuation.
        // Return to the complete solver for those launches. Reject the entire
        // optimization on even one unequal independently checked launch.
        var retry = Enumerable.Range(0, points.Count).Where(i => aimed[i] is null).ToList();
        if (retry.Count > points.Count / 8) return null;
        var checks = retry.Concat(Enumerable.Range(0, 16).Select(i => i * points.Count / 16)).ToArray();
        var reference = generator.GenerateNormalizedPupilSamples(field.Hx, field.Hy, band.Micrometers,
            checks.Select(i => points[i]), true, stopTargets: checks.Select(i => targets[i]).ToArray()).Rays;
        for (int i = 0; i < retry.Count; ++i) aimed[checks[i]] = reference[i];
        for (int i = retry.Count; i < checks.Length; ++i)
            if (aimed[checks[i]] != reference[i]) return null;
        PsfObserver.Value?.Invoke(PsfStep.SmallAim);
        return aimed;
    }
}
