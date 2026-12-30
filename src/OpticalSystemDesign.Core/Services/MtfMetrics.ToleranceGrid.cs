using System.Numerics;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Services;

public static partial class MtfMetrics
{
    // Sparse MTFA shares the fallback grid for both directions. MTFT and MTFS
    // can switch independently when evaluated as separate operands.
    private static DirectionalMtf EvaluateToleranceGrid(Optic optic, (double X, double Y) field,
        Wavelength primary, WavefrontReferenceSphere sphere, IReadOnlyList<Wavelength> colors, int wave,
        double frequency, int size, bool refined = false)
    {
        var grid = new PupilGridSpecification(size, true, true, 1);
        var coordinates = new List<(double X, double Y)>();
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            if (grid.ContainsSample(x, y)) coordinates.Add((grid.Coordinate(x), grid.YCoordinate(y)));

        var total = 0.0;
        var tangential = Complex.Zero;
        var sagittal = Complex.Zero;
        var pupil = new Complex[size * size];
        foreach (var color in colors)
        {
            var weight = wave == 0 ? color.Weight : 1;
            if (weight <= 0) continue;
            ComputationCancellation.ThrowIfCancellationRequested();
            var bundle = WavefrontEngine.GenerateChiefRaySamples(optic, field, color, coordinates,
                aimAtStop: optic.RayAimingEnabled, referenceSphere: sphere, referenceWavelength: primary);
            var samples = DiffractionEngine.InterpolateFftPupilPhase(bundle, grid).Samples;
            Array.Clear(pupil);
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            var mass = 0;
            foreach (var sample in samples)
            {
                if (sample.Intensity <= 0 || !double.IsFinite(sample.OpdWaves)) continue;
                var x = grid.ColumnIndex(sample.NormalizedPupilX);
                var y = grid.RowIndex(sample.NormalizedPupilY);
                pupil[y * size + x] = Complex.FromPolarCoordinates(1, 2 * Math.PI * sample.OpdWaves);
                min = Math.Min(min, sample.OpdWaves);
                max = Math.Max(max, sample.OpdWaves);
                mass++;
            }
            if (mass == 0) throw new InvalidOperationException("MTF 没有有效瞳孔光线。");
            // A defocus sweep in OpticStudio 26.1 changes grids at 10.72 and
            // 22.15 waves for 32 and 64 points. The pupil diameter spans N-2 intervals.
            if (2.8 * (max - min) > size - 2)
                return refined ? new(0, 0) : EvaluateToleranceGrid(optic, field, primary, sphere, colors, wave,
                    frequency, size * 2, true);
            var (ft, fs) = ProjectedWorkingFNumbers(optic, field, color);
            var scale = (size - 1) * frequency * color.Micrometers / 1000;
            tangential += weight * GridCorrelation(pupil, size, mass, scale * ft, true);
            sagittal += weight * GridCorrelation(pupil, size, mass, scale * fs, false);
            total += weight;
        }
        if (!(total > 0)) throw new InvalidOperationException("MTF 没有正权重波长。");
        return new(tangential.Magnitude / total, sagittal.Magnitude / total);
    }

    // Integer-lag cuts of the zero-padded pupil autocorrelation, equivalent to
    // Fourier transforming the intensity PSF. Interpolate complex components
    // on each wavelength's own frequency axis before polychromatic summation.
    private static Complex GridCorrelation(Complex[] pupil, int size, int mass, double shift, bool vertical)
    {
        if (shift >= size - 1) return Complex.Zero;
        if (shift <= 0) return Complex.One;
        // Natural cubic second derivatives decay by 2-sqrt(3) per knot.
        // Keep a full double-precision neighborhood on very large grids.
        var start = Math.Max(0, (int)shift - 30);
        var end = Math.Min(size - 1, (int)shift + 31);
        var knots = new double[end - start + 1];
        var real = new double[knots.Length];
        var imaginary = new double[knots.Length];
        for (var lag = start; lag <= end; ++lag)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var offset = vertical ? lag * size : lag;
            var columns = vertical ? size : size - lag;
            var rows = vertical ? size - lag : size;
            var sum = Complex.Zero;
            for (var y = 0; y < rows; ++y)
            for (var x = 0; x < columns; ++x)
            {
                var index = y * size + x;
                sum += Complex.Conjugate(pupil[index]) * pupil[index + offset];
            }
            knots[lag - start] = lag;
            real[lag - start] = sum.Real / mass;
            imaginary[lag - start] = sum.Imaginary / mass;
        }
        return new(MtfThroughFocusAnalysis.CubicSplineInterpolate(knots, real, [shift])[0],
            MtfThroughFocusAnalysis.CubicSplineInterpolate(knots, imaginary, [shift])[0]);
    }
}
