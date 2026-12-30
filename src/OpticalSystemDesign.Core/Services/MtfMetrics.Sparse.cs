using System.Numerics;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Services;

public static partial class MtfMetrics
{
    // Single-frequency GMTA/GMTS/GMTT: integrate the complex ray transfer directly.
    // The sparse pupil order is unrelated to the pixel count in the FFT viewer.
    public static DirectionalMtf EvaluateSparseGeometric(Optic optic, int sampling, int wave, int fieldNumber,
        double frequency, bool scaleGeometric = true)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        if (sampling is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(sampling));
        if (wave < 0 || wave > optic.Wavelengths.Count) throw new ArgumentOutOfRangeException(nameof(wave));
        if (fieldNumber < 1 || fieldNumber > optic.Fields.Count) throw new ArgumentOutOfRangeException(nameof(fieldNumber));
        if (!double.IsFinite(frequency) || frequency < 0) throw new ArgumentOutOfRangeException(nameof(frequency));
        var point = optic.Fields[fieldNumber - 1];
        var field = FieldCoordinates.Normalize(optic.Fields, point.X, point.Y);
        var pupil = ApertureSampler.GenerateGaussianQuadrature(sampling + 2, 4 * (sampling + 1), useChebyshevAzimuths: true);
        var wavelengths = MetricWavelengthSelection.Select(optic, wave);
        var total = 0.0;
        var tangential = Complex.Zero;
        var sagittal = Complex.Zero;
        foreach (var w in wavelengths)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var weight = wave == 0 ? w.Weight : 1;
            if (weight <= 0) continue;
            var rays = SpotAnalysisEngine.Generate(optic, [field], [w], sampling, "gaussian_quad",
                reference: "absolute", aimAtStop: optic.RayAimingEnabled, includeSurfaceTransmission: false,
                explicitPupilSamples: pupil, gaussianPupilIntegral: true).Fields.Single().Wavelengths.Single().Rays;
            if (rays.Count == 0) throw new InvalidOperationException("MTF 没有有效的成像光线。");
            var t = MtfMethodEvaluator.GeometricOtfAtFrequency(rays, frequency, tangential: true);
            var s = MtfMethodEvaluator.GeometricOtfAtFrequency(rays, frequency, tangential: false);
            if (scaleGeometric)
            {
                var (ft, fs) = ProjectedWorkingFNumbers(optic, field, w);
                t *= MtfMethodEvaluator.DiffractionScale(frequency, 1000 / (ft * w.Micrometers));
                s *= MtfMethodEvaluator.DiffractionScale(frequency, 1000 / (fs * w.Micrometers));
            }
            tangential += weight * t;
            sagittal += weight * s;
            total += weight;
        }
        if (!(total > 0)) throw new InvalidOperationException("MTF 没有正权重波长。");
        return new(tangential.Magnitude / total, sagittal.Magnitude / total);
    }

    public static DirectionalMtf EvaluateSparseDiffraction(Optic optic, int sampling, int wave, int fieldNumber,
        double frequency, bool average = false)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        if (sampling is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(sampling));
        if (wave < 0 || wave > optic.Wavelengths.Count) throw new ArgumentOutOfRangeException(nameof(wave));
        if (fieldNumber < 1 || fieldNumber > optic.Fields.Count) throw new ArgumentOutOfRangeException(nameof(fieldNumber));
        if (!double.IsFinite(frequency) || frequency < 0) throw new ArgumentOutOfRangeException(nameof(frequency));
        var point = optic.Fields[fieldNumber - 1];
        var field = FieldCoordinates.Normalize(optic.Fields, point.X, point.Y);
        var primary = optic.Wavelengths.FirstOrDefault(w => w.IsPrimary) ?? optic.Wavelengths.First();
        var wavelengths = MetricWavelengthSelection.Select(optic, wave);
        var sphere = WavefrontEngine.CreateChiefRayReferenceSphere(optic, field, primary, optic.RayAimingEnabled);
        var symmetric = optic.Fields.All(f => f.X == 0) && Optimization.MeritFunctionCatalog.IsRotationallySymmetric(optic);
        var axial = average && symmetric && point.Y == 0;
        bool gridT = false, gridS = false;
        var total = 0.0;
        var tangential = Complex.Zero;
        var sagittal = Complex.Zero;
        foreach (var color in wavelengths)
        {
            var weight = wave == 0 ? color.Weight : 1;
            if (weight <= 0) continue;
            var (ft, fs) = ProjectedWorkingFNumbers(optic, field, color);
            var t = IntegrateOverlap(optic, field, color, primary, sphere, frequency * color.Micrometers * ft / 1000,
                sampling, true, symmetric, ref gridT);
            var s = axial ? t : IntegrateOverlap(optic, field, color, primary, sphere, frequency * color.Micrometers * fs / 1000,
                sampling, false, false, ref gridS);
            tangential += weight * t;
            sagittal += weight * s;
            total += weight;
        }
        if (!(total > 0)) throw new InvalidOperationException("MTF 没有正权重波长。");
        if (gridT || gridS)
        {
            var grid = EvaluateToleranceGrid(optic, field, primary, sphere, wavelengths, wave, frequency, 16 << sampling);
            if (average) return grid;
            return new(gridT ? grid.Tangential : tangential.Magnitude / total,
                gridS ? grid.Sagittal : sagittal.Magnitude / total);
        }
        return new(tangential.Magnitude / total, sagittal.Magnitude / total);
    }

    // Autocorrelate two unit pupils at a single spatial frequency. Integrate along
    // the shear and across each chord with composite Boole quadrature. Normalize
    // with the same stencil on the unsheared pupil, before combining colours.
    private static Complex IntegrateOverlap(Optic optic, (double X, double Y) field, Wavelength color,
        Wavelength primary, WavefrontReferenceSphere sphere, double shear, int sampling, bool tangential, bool symmetric, ref bool useGrid)
    {
        if (shear >= 1) return Complex.Zero;
        static int Weight(int i, int count) => i == 0 || i == count ? 7 : i % 4 == 0 ? 14 : i % 2 == 0 ? 12 : 32;
        var slices = 4 << sampling;
        // A meridional system integrates one half chord and mirrors it. Keep all
        // samples on a full chord when a perturbation breaks that symmetry.
        var across = Math.Max(16, slices);
        var length = (slices - 1) * (across + 1);
        var pupil = new (double X, double Y)[2 * length];
        var weights = new double[length];
        var mass = 0.0;
        var index = 0;
        for (var i = 1; i < slices; ++i)
        {
            var u = 2.0 * i / slices - 1;
            var x = u * (1 - shear);
            var edge = Math.Abs(x) + shear;
            var height = Math.Sqrt(Math.Max(0, 1 - edge * edge));
            var unshifted = Math.Sqrt(1 - u * u);
            for (var j = 0; j <= across; ++j)
            {
                var y = (symmetric ? (double)j / across : 2.0 * j / across - 1) * height;
                pupil[2 * index] = tangential ? (y, x - shear) : (x - shear, y);
                pupil[2 * index + 1] = tangential ? (y, x + shear) : (x + shear, y);
                var weight = Weight(i, slices) * Weight(j, across);
                weights[index++] = weight * (1 - shear) * height;
                mass += weight * unshifted;
            }
        }
        var samples = WavefrontEngine.GenerateChiefRaySamples(optic, field, color, pupil,
            aimAtStop: optic.RayAimingEnabled, referenceSphere: sphere, referenceWavelength: primary).Samples;
        var sum = Complex.Zero;
        var valid = false;
        for (var i = 0; i < length; ++i)
        {
            var low = samples[2 * i];
            var high = samples[2 * i + 1];
            if (low.Intensity <= 0 || high.Intensity <= 0) continue;
            // The fast single-frequency calculation switches to the FFT grid when an
            // illuminated sample exceeds the phase span supported by this order.
            if (Math.Abs(low.OpdWaves) > slices || Math.Abs(high.OpdWaves) > slices) useGrid = true;
            valid = true;
            sum += Complex.FromPolarCoordinates(weights[i], 2 * Math.PI * (high.OpdWaves - low.OpdWaves));
        }
        return valid ? sum / mass : throw new InvalidOperationException("MTF 没有有效的瞳孔光线对。");
    }

    private static (double Tangential, double Sagittal) ProjectedWorkingFNumbers(Optic optic,
        (double X, double Y) field, Wavelength wavelength)
    {
        var (t, s) = DiffractionEngine.WorkingFNumbers(optic, field, wavelength, optic.RayAimingEnabled,
            zemaxDirectionalAverage: true);
        var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(field.X, field.Y,
            0, 0, wavelength.Micrometers, optic.RayAimingEnabled);
        var chief = optic.SequentialRayTracer.TraceFinalSamples(bundle).Single()
            ?? throw new InvalidOperationException("MTF 主光线未到达像面。");
        var local = optic.SurfaceGroup.Items[^1].CoordinateSystem.ToLocalDirection(chief.Direction);
        var z = Math.Max(1e-10, Math.Abs(local.Z));
        return (t * double.Hypot(local.Y, z) / z, s * double.Hypot(local.X, z) / z);
    }
}
