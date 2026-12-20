using System.Numerics;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;
using Plane = OpticalSystemDesign.Core.Analysis.MetalAnalysisDevice.SpectrumPlane;

namespace OpticalSystemDesign.Core.Analysis;

public static partial class DiffractionEngine
{
    private static (Wavelength Wavelength, PsfResult Result)[] PsfSpectrumBatch(
        Optic optic, (double Hx, double Hy) field, IReadOnlyList<Wavelength> waves, int shortest,
        Wavelength reference, int width, int size, double imageDelta, bool ignoreOpd, bool? aim, int capacity)
    {
        int remaining = waves.Count;
        int count = MetalAnalysisDevice.SpectrumGroupSize(remaining, capacity, 1);
        var planes = new List<Plane>(count);
        var results = new (Wavelength Wavelength, PsfResult Result)[waves.Count];
        void Prepare(int index, double delta)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var wave = waves[index];
            var metadata = ComputeFftPsfCore(optic, field, wave, width, size, false, true, 0, null, null,
                true, ignoreOpd, aim, reference, delta, true, out _, interpolateScalarPupilAmplitude: true,
                spectrum: planes);
            results[index] = (wave, metadata);
            if (planes.Count != count) return;
            FinishPsfGroup(planes, width, size);
            planes.Clear();
            remaining -= count;
            count = MetalAnalysisDevice.SpectrumGroupSize(remaining, capacity, 1);
        }

        // The common pitch depends on the shortest wavelength's metadata,
        // not its FFT. Retain caller order even when this is the last band.
        Prepare(shortest, imageDelta);
        double pitch = imageDelta == 0 ? results[shortest].Result.SampleSpacingMicrometers : imageDelta;
        for (int i = 0; i < waves.Count; i++)
            if (i != shortest) Prepare(i, pitch);

        return results;
    }

    private static void FinishPsfGroup(List<Plane> planes, int width, int size)
    {
        if (!MetalAnalysisDevice.TrySpectrum(planes, size, axes: false))
        {
            // Overwrite the complete batch after any device or energy rejection.
            // Reuse the exact prepared pupils, without a second device attempt.
            int offset = (size - width) / 2;
            foreach (var plane in planes)
            {
                var data = new Complex[size, size];
                for (int y = 0; y < width; ++y)
                    Array.Copy(plane.Pupil, y * width, data, (y + offset) * size + offset, width);
                Fft2DManaged(data);
                var shifted = FftShift(data);
                for (int y = 0; y < size; ++y)
                {
                    ComputationCancellation.ThrowIfCancellationRequested();
                    for (int x = 0; x < size; ++x)
                    {
                        double magnitude = shifted[y, x].Magnitude;
                        plane.Image[y, x] = magnitude * magnitude / plane.Normalization * 100;
                    }
                }
            }
        }
    }

    internal static (Wavelength, MtfResult)[][]? MtfSpectrumBatch(Optic optic,
        (double Hx, double Hy)[] fields, IReadOnlyList<Wavelength> waves, int width, int size)
    {
        long total = (long)fields.Length * waves.Count;
        if (total is < 2 or > 64 || optic.ImageSpaceAfocal) return null;
        // At small sizes avoid even the metadata-only 2x2 PSF. Keep just
        // one pupil live and finish its two correlations on the host.
        bool host = !MetalAnalysisDevice.PreviousSchedule.Value && width is 32 or 64 && size == 2 * width
            && AnalysisGpuSession.Current is not null && AnalysisGpuSession.IsAppleSilicon;
        int capacity = host ? 1 : MetalAnalysisDevice.SpectrumCapacity(width, size, axes: true);
        if (capacity == 0) return null;
        var reference = waves.FirstOrDefault(w => w.IsPrimary) ?? waves[0];
        var results = new (Wavelength, MtfResult)[fields.Length][];
        var planes = new List<Plane>(capacity);
        var metadata = new PsfResult[capacity];
        int first = 0;
        while (first < total)
        {
            planes.Clear();
            int count = MetalAnalysisDevice.SpectrumGroupSize((int)total - first, capacity, waves.Count);
            for (int i = 0; i < count; ++i)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                int f = (first + i) / waves.Count, w = (first + i) % waves.Count;
                MetalAnalysisDevice.SelectMtfBand(optic, waves, w);
                var data = ComputeFftPsfCore(optic, fields[f], waves[w], width, size, false, true,
                    0, null, null, true, false, null, reference, -1, false, out _,
                    croppedOutputSize: 2, spectrum: planes);
                if (FftPupilSampling.IsRequired) data.PupilPhaseSampling?.RequireResolved("FFT MTF");
                metadata[i] = data with { FrequencySampleCount = width - 1 };
            }
            bool verified = !host && MetalAnalysisDevice.TrySpectrum(planes, size, axes: true);
            using var fallback = verified ? null : new AnalysisGpuSession(false);
            for (int i = 0; i < count; ++i)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                int f = (first + i) / waves.Count, w = (first + i) % waves.Count;
                var plane = planes[i];
                var (t, s) = verified
                    ? (FinishPupilAxis(plane.Axes.Tangential), FinishPupilAxis(plane.Axes.Sagittal))
                    : FourierPupilAutocorrelation(plane.Pupil, size);
                results[f] ??= new (Wavelength, MtfResult)[waves.Count];
                results[f][w] = (waves[w], CreateFftMtfResult(metadata[i], optic, waves[w], t, s));
            }
            first += count;
        }
        return results;
    }
}
