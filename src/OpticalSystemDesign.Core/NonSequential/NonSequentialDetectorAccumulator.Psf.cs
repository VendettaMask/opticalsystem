using System.Collections.ObjectModel;
using System.Numerics;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

internal sealed class NonSequentialPsfWork
{
    private long _operations;
    internal void Add(int pixels)
    {
        _operations = checked(_operations + pixels);
        if (_operations > AnalysisResourceLimits.MaximumDirectPsfOperations)
            throw new InvalidOperationException($"PSF wavelet accumulation exceeds the {AnalysisResourceLimits.MaximumDirectPsfOperations:N0}-operation scene budget.");
    }
}

internal sealed partial class NonSequentialDetectorAccumulator
{
    private sealed class ScalarBins(int count)
    {
        internal readonly Complex[] Field = new Complex[count], Correction = new Complex[count];
        internal double Power, Amplitudes;
        internal long Hits;
    }
    private readonly Dictionary<(int Wave, string Group), ScalarBins> _psf = [];

    private void AddPsf(Vector3D point, Vector3D? direction, int wave, double power,
        NonSequentialScalarPhase? phase, NonSequentialDocument? document, double wavelength)
    {
        if (phase is null || document is null || direction is not { } k)
            throw new InvalidDataException("PSF wavelets require stored geometric phase, local direction and the original document.");
        phase.Validate();
        if (document.Wavelengths[_parameters.PsfWavelengthNumber - 1].Nanometers != wavelength)
            throw new NotSupportedException("PSF currently requires the selected single emitted wavelength.");
        if (!double.IsFinite(power) || power < 0) throw new InvalidDataException("Invalid PSF wavelet power.");
        if (power == 0) return;
        var count = checked(_parameters.PixelsX * _parameters.PixelsY);
        _psfWork.Add(count);
        if (!_psf.TryGetValue((wave, phase.CoherenceGroup), out var bins))
            _psf.Add((wave, phase.CoherenceGroup), bins = new(count));
        var amplitude = Math.Sqrt(power);
        bins.Power += power; bins.Amplitudes += amplitude; bins.Hits++;
        var carrier = phase.WavelengthNanometers * 1e-6;
        if (carrier <= 0 || !double.IsFinite(carrier)) throw new InvalidDataException("Invalid PSF phase wavelength.");
        var dx = _parameters.WidthMillimeters / _parameters.PixelsX;
        var dy = _parameters.HeightMillimeters / _parameters.PixelsY;
        var firstX = -.5 * _parameters.WidthMillimeters + .5 * dx;
        var firstY = -.5 * _parameters.HeightMillimeters + .5 * dy;
        var offset = phase.RefractiveIndex * (k.X * (firstX - point.X) + k.Y * (firstY - point.Y) - k.Z * point.Z);
        var initial = phase.PhaseRadians + 2 * Math.PI * Math.IEEERemainder(offset, carrier) / carrier;
        var stepX = 2 * Math.PI * phase.RefractiveIndex * k.X * dx / carrier;
        var stepY = 2 * Math.PI * phase.RefractiveIndex * k.Y * dy / carrier;
        for (var y = 0; y < _parameters.PixelsY; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < _parameters.PixelsX; x++)
            {
                var value = Complex.FromPolarCoordinates(amplitude, Math.IEEERemainder(initial + x * stepX + y * stepY, 2 * Math.PI));
                var i = y * _parameters.PixelsX + x;
                // Compensated complex summation; no ray/hit/pupil resampling or image interpolation.
                var adjusted = value - bins.Correction[i]; var next = bins.Field[i] + adjusted;
                bins.Correction[i] = (next - bins.Field[i]) - adjusted; bins.Field[i] = next;
            }
        }
    }

    private IReadOnlyDictionary<int, NonSequentialCoherentFrame>? PsfSnapshot()
    {
        if (_psf.Count == 0) return null;
        var result = new Dictionary<int, NonSequentialCoherentFrame>();
        foreach (var wave in _psf.GroupBy(p => p.Key.Wave))
        {
            var count = _parameters.PixelsX * _parameters.PixelsY;
            var raw = new double[count]; var power = new double[count];
            var modes = new List<NonSequentialScalarCoherentModeFrame>();
            foreach (var pair in wave)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var bins = pair.Value;
                var values = bins.Field.Select(f => f.Real * f.Real + f.Imaginary * f.Imaginary).ToArray();
                var total = values.Sum();
                if (!double.IsFinite(total) || !double.IsFinite(bins.Power) || !double.IsFinite(bins.Amplitudes))
                    throw new ArithmeticException("Non-finite PSF field or power sum.");
                modes.Add(new(pair.Key.Group, Array.AsReadOnly(bins.Field.Select(NonSequentialComplexScalar.From).ToArray()), bins.Amplitudes, bins.Hits));
                var gamma = (bins.Hits + 8d) * 2.2204460492503131e-16;
                var error = gamma < 1 ? gamma / (1 - gamma) * bins.Amplitudes : double.PositiveInfinity;
                for (var i = 0; i < count; i++)
                {
                    raw[i] += values[i];
                    if (total > count * error * error) power[i] += values[i] / total * bins.Power;
                }
            }
            result.Add(wave.Key, new(Array.AsReadOnly(raw), Array.AsReadOnly(power), true,
                "NscScalarHuygensPsf/1; all-pixel plane-wave sums; geometric phase; per-group total-power normalization")
                { ScalarModes = Array.AsReadOnly(modes.ToArray()) });
        }
        return new ReadOnlyDictionary<int, NonSequentialCoherentFrame>(result);
    }
}
