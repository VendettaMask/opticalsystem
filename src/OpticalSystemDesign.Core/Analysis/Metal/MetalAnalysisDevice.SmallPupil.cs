using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    // Called only after the same centered-surface, aperture, medium and SIMD
    // checks as device tracing. Preserve the solver result for every launch.
    // The CPU can reuse an exactly mirrored path too, without a queue round trip.
    private static PupilHit[]? TraceSmallPupil(Optic optic, (double Hx, double Hy) field, Wavelength wave,
        PupilGridSpecification grid, IReadOnlyList<PupilSample> points, IReadOnlyList<RealRay>? prepared)
    {
        var tracer = optic.SequentialRayTracer;
        var rays = prepared ?? tracer.RayGenerator.GenerateNormalizedPupilSamples(field.Hx, field.Hy,
            wave.Micrometers, points, false).Rays;
        int count = rays.Count, width = grid.SampleCount, lanes = count & ~1;
        var origins = new Launch[count];
        var cells = new int[width * width];
        var indices = new int[count];
        var unique = new List<RealRay>(count);
        for (int i = 0; i < lanes; i++)
        {
            if ((i & 255) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            var p = points[i];
            var ray = rays[i];
            if (!InRange(ray.Origin) || !InRange(ray.Direction) || !(ray.Intensity > 0 && double.IsFinite(ray.Intensity)))
                return null;
            int row = grid.RowIndex(p.Y), col = grid.ColumnIndex(p.X);
            if ((uint)row >= width || (uint)col >= width) return null;
            int match = FindMirror(origins, cells, grid, p, row, col, ray.Origin, ray.Direction);
            if (match >= 0 && unique[match >> 2].Intensity == ray.Intensity)
            {
                indices[i] = match;
                continue;
            }
            indices[i] = unique.Count << 2;
            cells[row * width + col] = unique.Count + 1;
            origins[unique.Count] = new(ray.Origin, ray.Direction);
            unique.Add(ray);
        }

        // Preserve the managed backend's vector pairs and its scalar odd tail.
        // Trace independent verification launches in that same CPU batch.
        if ((unique.Count & 1) != 0) unique.Add(unique[^1]);
        const int probes = 16;
        int start = unique.Count;
        for (int j = 0; j < probes; ++j) unique.Add(rays[j * lanes / probes]);
        if (lanes != count)
        {
            indices[lanes] = unique.Count << 2;
            unique.Add(rays[lanes]);
        }
        var samples = tracer.TraceFinalSamples(RealRayBundle.CopyNormalized(unique));
        var result = EmptyPupil(optic, points);
        for (int i = 0; i < count; i++)
        {
            int slot = indices[i] >> 2, mask = indices[i] & 3;
            if (samples[slot] is not { } hit) continue;
            if (!(hit.Intensity > 0)) return null;
            result[i] = new(Reflect(hit.Position, mask), Reflect(hit.Direction, mask),
                hit.PhaseInclusiveOpticalPathLength ?? hit.CumulativeOpticalPathLength,
                hit.Intensity, rays[i].Intensity, rays[i].Origin);
        }
        for (int j = 0; j < probes; ++j)
        {
            var expected = samples[start + j];
            ref readonly var value = ref result[j * lanes / probes];
            if (expected is null ? value.Intensity != 0 : value.Position != expected.Position
                || value.Direction != expected.Direction || value.Intensity != expected.Intensity
                || value.Path != (expected.PhaseInclusiveOpticalPathLength ?? expected.CumulativeOpticalPathLength))
                return null;
        }
        PsfObserver.Value?.Invoke(PsfStep.SmallPupil);
        return result;
    }
}
