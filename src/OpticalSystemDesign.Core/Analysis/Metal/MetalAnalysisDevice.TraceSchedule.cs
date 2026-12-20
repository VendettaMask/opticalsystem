using System.Runtime.InteropServices;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Differentiation;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    private static SequentialGpuSurface[]? TraceSurfaces(Optic optic, double wavelength)
    {
        SequentialGpuSurface[] surfaces;
        try { surfaces = optic.SequentialRayTracer.GpuSurfaces(wavelength); }
        catch (NotSupportedException) { return null; }
        foreach (var surface in optic.SurfaceGroup.Items)
        {
            var frame = surface.CoordinateSystem;
            if (frame.RotationXDegrees != 0 || frame.RotationYDegrees != 0 || frame.RotationZDegrees != 0
                || frame.Origin.X != 0 || frame.Origin.Y != 0 || !InRange(frame.Origin.Z)) return null;
        }
        for (int i = 0; i < surfaces.Length; i++)
        {
            var eq = surfaces[i].Equation;
            for (int k = 0; k < eq.Count; k++)
                if (!InRange(eq.Coefficient(k))) return null;
            if (eq.Kind > 2 || !InRange(eq.Conic) || !InRange(eq.Radius)
                || eq.Kind == 1 && StandardIntersectionValidation.RequiresPreciseVertexPoint(eq.Radius, eq.Conic)
                || eq.Radius != 0 && Math.Abs(eq.Radius) is < .01 or > 1e6
                || surfaces[i].IndexAfter is < .1 or > 10
                || !(surfaces[i].ApertureBoundary > 0)) return null;
        }
        return surfaces;
    }

    // Each row in the dispatch owns a full optical prescription, hits and
    // distances. Only the exact same grid of unaimed launches is broadcast.
    private sealed record TraceBand(double Wave, SequentialGpuSurface[] Surfaces)
    {
        internal readonly List<int> Absorbing = [];
    }

    private sealed class TraceBuffers(int first, int start) : IDisposable
    {
        internal Buffer<Face> Faces = null!;
        internal Buffer<double> Coefficients = null!;
        internal Buffer<Hit> Hits = null!;
        internal Buffer<double> Distances = null!;
        internal readonly List<TraceBand> Bands = [];
        internal int Index;

        internal bool Advance(int index, double wave, SequentialGpuSurface[] surfaces, int firstSurface)
        {
            if (firstSurface != first || index != start + Index + 1 || Index + 1 >= Bands.Count) return false;
            var next = Bands[Index + 1];
            if (next.Wave != wave || !MemoryMarshal.AsBytes(next.Surfaces.AsSpan())
                .SequenceEqual(MemoryMarshal.AsBytes(surfaces.AsSpan()))) return false;
            Index++;
            return true;
        }

        internal static TraceBuffers Create(nint device, Optic optic, Wavelength band, double wave,
            SequentialGpuSurface[] surfaces, int firstSurface, int count, int slots, MtfGrid? shared, int capacity)
        {
            var result = new TraceBuffers(firstSurface, shared?.Band ?? 0);
            result.Bands.Add(new(wave, surfaces));
            if (capacity > 1 && shared?.Bands is { } bands && ReferenceEquals(bands[shared.Band], band))
            {
                for (int w = shared.Band + 1; w < shared.Band + capacity; w++)
                {
                    ComputationCancellation.ThrowIfCancellationRequested();
                    double nm = RayGenerator.MicrometersToNanometers(bands[w].Micrometers);
                    var next = TraceSurfaces(optic, nm);
                    if (next is null || next.Length != surfaces.Length
                        || firstSurface == 0 && next[0].Equation.Kind != 0) break;
                    result.Bands.Add(new(nm, next));
                }
            }
            try
            {
                int steps = surfaces.Length - firstSurface;
                int n = result.Bands.Count;
                result.Coefficients = new(device, n * steps * 20);
                result.Faces = new(device, n * steps);
                result.Hits = new(device, n * slots);
                result.Distances = new(device, n * steps * count);
                for (int b = 0; b < n; ++b)
                    result.WriteBand(optic, b, steps);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private void WriteBand(Optic optic, int b, int steps)
        {
            var band = Bands[b];
            var surfaces = band.Surfaces;
            var faces = Faces.Values[(b * steps)..];
            var coefficients = Coefficients.Values[(b * steps * 20)..];
            for (int j = 0; j < steps; ++j)
            {
                int index = j + first;
                var face = surfaces[index];
                var eq = face.Equation;
                var curvature = eq.Radius == 0 ? 0 : 1 / eq.Radius;
                var before = index > 0 ? surfaces[index - 1].IndexAfter : optic.Materials.Resolve("Air").RefractiveIndex(band.Wave);
                if (index > 0 && surfaces[index - 1].ExtinctionAfter > 0) band.Absorbing.Add(j);
                faces[j] = new(face.Origin.Z, eq.Radius, curvature,
                    face.ApertureBoundary * face.ApertureBoundary, before, before / face.IndexAfter,
                    (1 + eq.Conic) * curvature * curvature, eq.Kind, eq.Count, before == face.IndexAfter ? 1 : 0, eq.Conic);
                for (int k = 0; k < eq.Count; ++k)
                {
                    coefficients[20 * j + k] = eq.Coefficient(k);
                    coefficients[20 * j + 10 + k] = 2 * (k + 1) * eq.Coefficient(k);
                }
            }
        }

        public void Dispose()
        {
            Distances?.Dispose();
            Hits?.Dispose();
            Faces?.Dispose();
            Coefficients?.Dispose();
        }
    }
}
