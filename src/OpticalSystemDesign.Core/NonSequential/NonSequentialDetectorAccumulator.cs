using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

// Shared spatial/angular accumulation. Callers supply their established normalized
// direction, or null to retain a spatial hit without an angular sample.
internal sealed partial class NonSequentialDetectorAccumulator
{
    private readonly NonSequentialObjectDefinition _item;
    private readonly DetectorRectangleParameters _parameters;
    private readonly Dictionary<int, double[]> _pixels = new();
    private readonly Dictionary<int, long[]> _hits = new();
    private readonly Dictionary<int, double[]> _angularPixels = new();
    private readonly Dictionary<int, long[]> _angularHits = new();
    private readonly bool _collectMoments;
    private readonly Dictionary<int, NonSequentialMomentAccumulator> _moments = [];
    private readonly NonSequentialPsfWork _psfWork;
    private readonly NonSequentialStokesStorage? _stokesStorage;
    private readonly NonSequentialSparseDetector? _sparse;
    private readonly double[]? _spectrum;
    private double[]? _continuousTristimulus;

    public NonSequentialDetectorAccumulator(NonSequentialObjectDefinition item, bool collectMoments = false, NonSequentialPsfWork? psfWork = null,
        NonSequentialStokesStorage? stokesStorage = null)
    {
        _item = item;
        _parameters = (DetectorRectangleParameters)item.Parameters;
        if (_parameters.SpectralRecording is { } recording) _spectrum = new double[recording.Bins];
        _collectMoments = collectMoments;
        _psfWork = psfWork ?? new();
        _stokesStorage = stokesStorage;
        if (stokesStorage?.SparseScalar == true)
            _sparse = new(_parameters.PixelsX * _parameters.PixelsY, stokesStorage);
    }

    public bool Accepts(Vector3D direction) =>
        !_parameters.FrontOnly || direction.Z > 0;

    public void Add(Vector3D point, Vector3D? normalizedDirection, int wavelength, double power,
        NonSequentialIncidentField? field = null, NonSequentialDocument? document = null, Vector3D? worldDirection = null,
        double wavelengthNanometers = 0, bool coherent = false, NonSequentialScalarPhase? geometricPhase = null)
    {
        if (_parameters.Mirroring == NonSequentialDetectorMirroring.None)
        {
            AddSingle(point, normalizedDirection, wavelength, power, field, document, worldDirection, wavelengthNanometers, coherent, geometricPhase);
            return;
        }
        if (coherent || _parameters.PsfWavelengthNumber > 0)
            throw new NotSupportedException("Detector mirroring cannot infer coherent phase symmetry.");
        var mode = (int)_parameters.Mirroring;
        if (mode is < 1 or > 6) throw new InvalidDataException("Invalid detector mirroring mode.");
        var axes = (mode - 1) % 3 + 1;
        var nx = (axes & 1) != 0 ? 2 : 1; var ny = (axes & 2) != 0 ? 2 : 1;
        var share = mode <= 3 ? power / (nx * ny) : power;
        // Copies are detector samples, never additional propagated rays. Keep
        // coincident copies on symmetry axes and transform angular directions too.
        for (var iy = 0; iy < ny; iy++) for (var ix = 0; ix < nx; ix++)
        {
            var sx = ix == 0 ? 1 : -1; var sy = iy == 0 ? 1 : -1;
            AddSingle(new(sx * point.X, sy * point.Y, point.Z), normalizedDirection is { } k ? new(sx * k.X, sy * k.Y, k.Z) : null,
                wavelength, share, field, document, worldDirection, wavelengthNanometers, transverseParity: sx * sy);
        }
    }

    private void AddSingle(Vector3D point, Vector3D? normalizedDirection, int wavelength, double power,
        NonSequentialIncidentField? field = null, NonSequentialDocument? document = null, Vector3D? worldDirection = null,
        double wavelengthNanometers = 0, bool coherent = false, NonSequentialScalarPhase? geometricPhase = null,
        int transverseParity = 1)
    {
        // A saved component flag selects the transported electric field only
        // while polarized tracing is active. Keep the input flag when inactive;
        // geometric tracing records every incident ray at its full intensity.
        if (_parameters.PolarizationComponent != 0 && document?.TraceSettings.UsePolarization != false)
        {
            if (coherent && _parameters.PolarizationComponent >= 4)
                throw new NotSupportedException("忽略相位的探测器分量筛选尚不支持相干复场累积。");
            if (field is null || document is null) throw new InvalidOperationException("探测器的偏振分量筛选需要启用偏振追迹。");
            var component = _parameters.PolarizationComponent;
            var selected = component switch { 1 or 7 => 1, 2 or 8 => 2, 3 or 9 => 4, 4 => 3, 5 => 5, 6 => 6, _ => throw new InvalidDataException("Invalid detector polarization component.") };
            NonSequentialComplexVector Project(NonSequentialComplexVector e)
            {
                Vector3D Mask(Vector3D v)
                {
                    v = document.ToLocalDirection(_item.Id, v);
                    return document.ToWorldDirection(_item.Id, new((selected & 1) != 0 ? v.X : 0, (selected & 2) != 0 ? v.Y : 0, (selected & 4) != 0 ? v.Z : 0));
                }
                return new(Mask(e.Real), Mask(e.Imaginary));
            }
            var state = field.State with { First = Project(field.State.First), Second = Project(field.State.Second) };
            var fraction = Math.Clamp(state.Power / field.State.Power, 0, 1);
            power *= fraction;
            if (fraction > 0)
            {
                var norm = 1 / Math.Sqrt(state.Power);
                state = state with { First = NonSequentialComplexVector.From(state.First.Field * norm), Second = NonSequentialComplexVector.From(state.Second.Field * norm) };
                field = new(state, field.PowerWatts * fraction, field.RefractiveIndex);
            }
            else field = null;
        }
        if (_parameters.Polar is not null)
        {
            if (normalizedDirection is { } k) AddPolar(k, wavelength, power);
            return;
        }
        if (!NonSequentialDetectorPixels.TrySpatialIndex(point.X, _parameters.WidthMillimeters, _parameters.PixelsX, out var x)
            || !NonSequentialDetectorPixels.TrySpatialIndex(point.Y, _parameters.HeightMillimeters, _parameters.PixelsY, out var y)) return;
        if (_spectrum is not null)
        {
            int bin = _parameters.SpectralRecording!.Bin(wavelengthNanometers);
            if (bin >= 0) _spectrum[bin] += power;
        }
        if (!_pixels.TryGetValue(wavelength, out var values) && _sparse is null)
        {
            values = new double[_parameters.PixelsX * _parameters.PixelsY];
            _pixels[wavelength] = values;
        }
        Span<NonSequentialPixelContribution> contributions = stackalloc NonSequentialPixelContribution[4];
        var contributionCount = _parameters.UsePixelInterpolation && _parameters.PsfWavelengthNumber == 0
            ? NonSequentialDetectorPixels.Interpolate(point.X, point.Y, _parameters, contributions) : 1;
        if (!_parameters.UsePixelInterpolation || _parameters.PsfWavelengthNumber > 0)
            contributions[0] = new(x, y, 1);
        for (var i = 0; i < contributionCount; i++)
        {
            var contribution = contributions[i];
            var share = power * contribution.Weight;
            var index = contribution.Y * _parameters.PixelsX + contribution.X;
            // Slot zero contains the continuous spectrum. Retain XYZ at the real
            // photon wavelength before accumulating the spatial power map.
            if (_parameters.RecordColor && wavelength == 0 && wavelengthNanometers > 0)
            {
                _continuousTristimulus ??= new double[checked(3 * _parameters.PixelsX * _parameters.PixelsY)];
                var response = NonSequentialColorimetry.Response(wavelengthNanometers);
                _continuousTristimulus[3 * index] += share * response.X;
                _continuousTristimulus[3 * index + 1] += share * response.Y;
                _continuousTristimulus[3 * index + 2] += share * response.Z;
            }
            if (_sparse is not null) _sparse.Add(wavelength, index, share, 0);
            else values![index] += share;
            if (field is not null)
                AddField(contribution.X, contribution.Y, point, normalizedDirection, wavelength, share, field,
                    document ?? throw new ArgumentNullException(nameof(document)), wavelengthNanometers, coherent && _parameters.PsfWavelengthNumber == 0, transverseParity);
        }
        if (_collectMoments)
        {
            if (!_moments.TryGetValue(wavelength, out var moments)) _moments.Add(wavelength, moments = new());
            moments.Add(point.X, point.Y, power);
        }
        if (_parameters.PsfWavelengthNumber > 0)
            AddPsf(point, normalizedDirection, wavelength, power, geometricPhase, document, wavelengthNanometers);
        if (!_hits.TryGetValue(wavelength, out var hitValues) && _sparse is null)
        {
            hitValues = new long[_parameters.PixelsX * _parameters.PixelsY];
            _hits[wavelength] = hitValues;
        }
        // Count the physical intersection once. Interpolated contributions are
        // power samples, not additional rays or additional angular hits.
        if (_sparse is not null) _sparse.Add(wavelength, y * _parameters.PixelsX + x, 0, 1);
        else hitValues![y * _parameters.PixelsX + x]++;

        if (normalizedDirection is not Vector3D normalized) return;
        var (angleX, angleY) = NonSequentialDetectorAngles.Project(normalized);
        if (!NonSequentialDetectorPixels.TryIndex(angleX - (_parameters.AngularXMinDegrees + _parameters.AngularXMaxDegrees) / 2,
                _parameters.AngularXMaxDegrees - _parameters.AngularXMinDegrees, _parameters.PixelsX, out var angularX) ||
            !NonSequentialDetectorPixels.TryIndex(angleY - (_parameters.AngularYMinDegrees + _parameters.AngularYMaxDegrees) / 2,
                _parameters.AngularYMaxDegrees - _parameters.AngularYMinDegrees, _parameters.PixelsY, out var angularY)) return;
        if (_sparse is not null)
        {
            _sparse.Add(wavelength, angularY * _parameters.PixelsX + angularX, power, 1, angular: true);
            return;
        }
        if (!_angularPixels.TryGetValue(wavelength, out var angularValues))
        {
            angularValues = new double[_parameters.PixelsX * _parameters.PixelsY];
            _angularPixels[wavelength] = angularValues;
        }
        angularValues[angularY * _parameters.PixelsX + angularX] += power;
        if (!_angularHits.TryGetValue(wavelength, out var angularHitValues))
        {
            angularHitValues = new long[_parameters.PixelsX * _parameters.PixelsY];
            _angularHits[wavelength] = angularHitValues;
        }
        angularHitValues[angularY * _parameters.PixelsX + angularX]++;
    }

    private void AddPolar(Vector3D direction, int wavelength, double power)
    {
        var polar = _parameters.Polar!;
        if (polar.Index(direction, _parameters.PixelsX, _parameters.PixelsY) is not { } at) return;
        if (!_pixels.TryGetValue(wavelength, out var values))
        {
            _pixels.Add(wavelength, values = new double[_parameters.PixelsX * _parameters.PixelsY]);
            _angularPixels.Add(wavelength, values);
            _hits.Add(wavelength, new long[values.Length]);
            _angularHits.Add(wavelength, _hits[wavelength]);
        }
        var radial = at.Radial;
        var azimuth = Math.Clamp((int)Math.Ceiling(at.Azimuth - .5), 0, _parameters.PixelsY) % _parameters.PixelsY;
        _hits[wavelength][azimuth * _parameters.PixelsX + radial]++;
        if (radial == 0 || radial == _parameters.PixelsX - 1 && polar.MaximumAngleDegrees == 180)
        {
            for (var y = 0; y < _parameters.PixelsY; y++) values[y * _parameters.PixelsX + radial] += power / _parameters.PixelsY;
        }
        else if (_parameters.UsePixelInterpolation)
        {
            var left = (int)Math.Floor(at.Azimuth); var f = at.Azimuth - left;
            values[(left % _parameters.PixelsY) * _parameters.PixelsX + radial] += power * (1 - f);
            values[((left + 1) % _parameters.PixelsY) * _parameters.PixelsX + radial] += power * f;
        }
        else values[azimuth * _parameters.PixelsX + radial] += power;
    }

    public NonSequentialDetectorFrame ToFrame()
    {
        var spatial = _sparse?.Snapshot(false);
        var angular = _sparse?.Snapshot(true);
        var values = spatial?.Power ?? Snapshot(_pixels);
        return new NonSequentialDetectorFrame(
            _item.Id,
            _item.Name,
            _parameters.PixelsX,
            _parameters.PixelsY,
            values,
            values.Values.Sum(pixels => pixels.Sum()),
            spatial?.Hits ?? Snapshot(_hits),
            angular?.Power ?? Snapshot(_angularPixels),
            angular?.Hits ?? Snapshot(_angularHits))
        {
            StokesByWavelength = StokesSnapshot(),
            SpectralPowerWatts = _spectrum is null ? null : Array.AsReadOnly(_spectrum.ToArray()),
            ContinuousTristimulus = _continuousTristimulus is null ? null : Array.AsReadOnly(_continuousTristimulus.ToArray()),
            CoherentByWavelength = _parameters.PsfWavelengthNumber > 0 ? PsfSnapshot() : CoherentSnapshot(),
            MomentsByWavelength = _collectMoments ? new System.Collections.ObjectModel.ReadOnlyDictionary<int, NonSequentialDetectorMoments>(
                _moments.ToDictionary(p => p.Key, p => p.Value.Snapshot())) : null
        };
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<double>> Snapshot(Dictionary<int, double[]> source) =>
        new System.Collections.ObjectModel.ReadOnlyDictionary<int, IReadOnlyList<double>>(
            source.ToDictionary(item => item.Key, item => Snapshot(item.Value)));

    private static IReadOnlyDictionary<int, IReadOnlyList<long>> Snapshot(Dictionary<int, long[]> source) =>
        new System.Collections.ObjectModel.ReadOnlyDictionary<int, IReadOnlyList<long>>(
            source.ToDictionary(item => item.Key, item => Snapshot(item.Value)));

    private static IReadOnlyList<double> Snapshot(double[] values) => Array.AsReadOnly(values.ToArray());

    private static IReadOnlyList<long> Snapshot(long[] values) => Array.AsReadOnly(values.ToArray());
}
