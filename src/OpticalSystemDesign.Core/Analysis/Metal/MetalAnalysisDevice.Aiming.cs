using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    private struct AimState
    {
        internal Launch Seed;
        internal double X, Y, Power, Tolerance, Residual;
        internal Vector3D Point;

        // The finite solver normalizes the slope vector and the probe
        // normalizes its input again. Preserve both rounding steps.
        internal readonly Launch At(bool infinite, double x, double y)
        {
            if (infinite) return new(new(x, y, Seed.Origin.Z), Seed.Direction / Seed.Direction.Length);
            var d = new Vector3D(x, y, 1);
            d /= d.Length;
            return new(Seed.Origin, d / d.Length);
        }

        internal readonly double Hx => 1e-6 * Math.Max(1, Math.Abs(X));
        internal readonly double Hy => 1e-6 * Math.Max(1, Math.Abs(Y));
    }

    // Evaluate the real stop map on Metal. Keep the coupled Newton updates
    // and the stopping test in managed binary64, in StopAimingSolver order.
    // A failed step restarts that launch from its original seed on the CPU,
    // preserving reverse differences, backtracking, continuation and recovery.
    private RealRay[] AimPupil(Optic optic, (double Hx, double Hy) field, Wavelength band, double wave,
        IReadOnlyList<PupilSample> points, int firstSurface, Buffer<Launch> launches, Buffer<Face> faces,
        Buffer<Hit> hits, Buffer<double> distances, Buffer<double> coefficients, out int probes, out int retries)
    {
        var generator = optic.SequentialRayTracer.RayGenerator;
        var surfaces = optic.SurfaceGroup.Items;
        int stop = surfaces.ToList().FindIndex(s => s.IsStop);
        if (stop <= 0 || optic.ObjectSpaceTelecentric || optic.FieldGroupTelecentric)
            throw new RetryOnCpu("No ordinary forward stop map.");
        bool infinite = firstSurface == 1;
        var targets = generator.MetalStopTargets(field.Hx, field.Hy, points)
            ?? throw new RetryOnCpu("No stop target.");
        var seed = generator.PrepareUnaimedGrid(field.Hx, field.Hy, wave, aimingSeed: true);
        var state = new AimState[points.Count];
        var active = new int[points.Count];
        var aimed = new RealRay[points.Count];
        var retry = new List<int>();
        int remaining = points.Count;
        for (int i = 0; i < remaining; i++)
        {
            if ((i & 4095) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            var (o, d, power) = seed(points[i]);
            if (!InRange(o) || !InRange(d) || d.Z < .5) throw new RetryOnCpu("Unsupported aiming direction.");
            var (tx, ty) = targets[i];
            state[i] = new()
            {
                Seed = new(o, d), Power = power,
                X = infinite ? o.X : d.X / d.Z,
                Y = infinite ? o.Y : d.Y / d.Z,
                Residual = double.PositiveInfinity,
                Tolerance = CircularAperture.BoundaryTolerance(Math.Max(surfaces[stop].SemiDiameter, double.Hypot(tx, ty))) / 4
            };
            active[i] = i;
        }

        var input = launches.Values;
        var result = hits.Values;
        int submitted = 0;
        void Probe(int count)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            SequentialTraceMeasurement.Record(count);
            submitted += count;
            Run(_queue, _trace, new(stop + 1 - firstSurface, 0, KernelWidth: 1, Count: count),
                (count + 63) / 64, 64, 0, launches.Handle, faces.Handle, hits.Handle, distances.Handle, coefficients.Handle);
        }

        for (int iteration = 0; iteration < 8 && remaining > 0; ++iteration)
        {
            int next = 0;
            for (int start = 0; start < remaining;)
            {
                int count = Math.Min(65536, Math.Min(input.Length, remaining - start));
                for (int j = 0; j < count; ++j)
                {
                    ref var s = ref state[active[start + j]];
                    input[j] = s.At(infinite, s.X, s.Y);
                }
                Probe(count);
                for (int j = 0; j < count; ++j)
                {
                    int i = active[start + j];
                    ref var s = ref state[i];
                    var p = result[j].Point;
                    var residual = StopAimingSolver.Hypot(targets[i].X - p.X, targets[i].Y - p.Y);
                    if (result[j].Status != 1 || !(residual < s.Residual))
                        retry.Add(i);
                    else if (residual <= s.Tolerance)
                        aimed[i] = new(input[j].Origin, input[j].Direction, wave, s.Power);
                    else
                    {
                        s.Point = p;
                        s.Residual = residual;
                        active[next++] = i;
                    }
                }
                start += count;
            }

            remaining = next;
            next = 0;
            for (int start = 0; start < remaining;)
            {
                int count = Math.Min(32768, Math.Min(input.Length / 2, remaining - start));
                for (int j = 0; j < count; ++j)
                {
                    ref var s = ref state[active[start + j]];
                    input[j * 2] = s.At(infinite, s.X + s.Hx, s.Y);
                    input[j * 2 + 1] = s.At(infinite, s.X, s.Y + s.Hy);
                }
                Probe(2 * count);
                for (int j = 0; j < count; ++j)
                {
                    int i = active[start + j];
                    ref var s = ref state[i];
                    var px = result[2 * j];
                    var py = result[2 * j + 1];
                    double a = (px.Point.X - s.Point.X) / s.Hx, b = (py.Point.X - s.Point.X) / s.Hy;
                    double c = (px.Point.Y - s.Point.Y) / s.Hx, d = (py.Point.Y - s.Point.Y) / s.Hy;
                    double determinant = a * d - b * c;
                    if (px.Status != 1 || py.Status != 1 || !double.IsFinite(determinant) || Math.Abs(determinant) <= 1e-24)
                    {
                        retry.Add(i);
                        continue;
                    }
                    double ex = targets[i].X - s.Point.X, ey = targets[i].Y - s.Point.Y;
                    s.X += (d * ex - b * ey) / determinant;
                    s.Y += (a * ey - c * ex) / determinant;
                    if (InRange(s.X) && InRange(s.Y)) active[next++] = i;
                    else retry.Add(i);
                }
                start += count;
            }
            remaining = next;
        }

        for (int i = 0; i < remaining; i++) retry.Add(active[i]);
        probes = submitted;
        retries = retry.Count;
        if (retries > points.Count / 8) throw new RetryOnCpu("Too many indirect stop solutions.");
        var checks = Enumerable.Range(0, 16).Select(k => k * points.Count / 16).ToArray();
        var indices = retry.Concat(checks).ToArray();
        var reference = generator.GenerateNormalizedPupilSamples(field.Hx, field.Hy, band.Micrometers,
            indices.Select(i => points[i]), true, stopTargets: indices.Select(i => targets[i]).ToArray()).Rays;
        for (int i = 0; i < retries; i++) aimed[indices[i]] = reference[i];
        for (int i = retries; i < indices.Length; i++)
            if (aimed[indices[i]] != reference[i])
                throw new RetryOnCpu($"Stop solution disagrees with managed launch {indices[i]}.");
        return aimed;
    }
}
