using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Bounded streaming accumulation shared by database reconstruction and design objectives.</summary>
public sealed class NonSequentialDetectorCollector : INonSequentialTraceSink
{
    private readonly NonSequentialDocument _document;
    private readonly Guid? _source;
    private readonly Func<NonSequentialRayBranch, bool> _matches;
    private readonly Dictionary<Guid, NonSequentialDetectorAccumulator> _detectors;
    private readonly NonSequentialWavelengthIndex _wavelengths;
    private readonly NonSequentialVolumeAccumulator[] _volumes;
    private NonSequentialRayBranch? _current;
    private int _index;

    public NonSequentialDetectorCollector(NonSequentialDocument document, Guid? sourceObjectId = null, Guid? detectorId = null,
        string? pathFilter = null, bool collectMoments = true,
        Action<NonSequentialRayBranch, int, DetectorDeposit>? observer = null)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document)); _source = sourceObjectId;
        _matches = NonSequentialPathFilter.Parse(pathFilter).Bind(document);
        var psfWork = new NonSequentialPsfWork();
        var stokesStorage = new NonSequentialStokesStorage(document, detectorId);
        _detectors = document.Objects.Where(o => o.Enabled && o.Kind == NonSequentialObjectKind.DetectorRectangle
            && (detectorId is null || detectorId == o.Id)).ToDictionary(o => o.Id, o => new NonSequentialDetectorAccumulator(o, collectMoments, psfWork, stokesStorage));
        _wavelengths = new(document.Wavelengths);
        _volumes = NonSequentialVolumeAccumulator.Create(document, detectorId);
        if (observer is not null)
        {
            void Deposit(DetectorDeposit d) => observer(_current!, _index, d);
            foreach (var detector in _detectors.Values) detector.Observe = Deposit;
            foreach (var volume in _volumes) volume.Observe = Deposit;
        }
    }
    public void OnBranch(NonSequentialRayBranch branch)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        if (_source is { } source && branch.SourceObjectId != source || !_matches(branch)) return;
        _current = branch;
        HashSet<(Guid Object, int Face, long Path)>? recorded = null;
        for (var i = 0; i < branch.Segments.Count; i++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            _index = i;
            var segment = branch.Segments[i];
            // The first owned segment of a child is a copy of its parent's last
            // incident flight with a new outgoing direction and power.
            if (_volumes.Length != 0 && segment.BranchId == branch.Id
                && (branch.ParentId is null || i > 0 && branch.Segments[i - 1].BranchId == branch.Id))
                foreach (var volume in _volumes)
                    volume.Add(segment.Start, segment.End, segment.VolumeArrivalPowerWatts ?? segment.Intensity,
                        _wavelengths.FindNearestNumber(segment.WavelengthNanometers), i == 0, segment.VolumeEntryPowerWatts,
                        i == 0 ? null : branch.Segments[i - 1].Start);
            if (segment.BranchId != branch.Id || segment.ObjectId is not { } id || !_detectors.TryGetValue(id, out var detector)) continue;
            var parameters = (DetectorRectangleParameters)_document.FindObject(id).Parameters;
            // Use the original intersection only when it still maps to this
            // segment. Older databases and changed frames keep world replay.
            var point = segment.DetectorHit is { } local && parameters.UsePixelInterpolation
                && _document.ToWorldPoint(id, new(local.X, local.Y, local.Z)) == segment.End
                ? new(local.X, local.Y, local.Z)
                : _document.ToLocalPoint(id, segment.End);
            if (parameters.IncidentSurface is { } port
                && !port.PassesAperture(point)) continue;
            // Like live tracing, a reflective cap measures the incoming ray before the bounce.
            // Keep the recorded outgoing direction for the next physical segment.
            var incident = segment.OutgoingDirection;
            if (parameters.Polar is { Reflective: true })
            {
                var flight = i > 0 ? branch.Segments[i - 1].OutgoingDirection : segment.End - segment.Start;
                var distance = flight.Length;
                if (!double.IsFinite(distance) || distance == 0)
                    throw new InvalidDataException("反射式极坐标探测器缺少有效的入射光线方向。");
                incident = flight / distance;
            }
            var direction = _document.ToLocalDirection(id, incident);
            if (!detector.Accepts(direction)) continue;
            if (!(recorded ??= []).Add((id, segment.FaceNumber, BitConverter.DoubleToInt64Bits(segment.CumulativePathLength)))) continue;
            var wave = segment.WavelengthNanometers > 0 ? segment.WavelengthNanometers : branch.WavelengthNanometers;
            var length = direction.Length;
            detector.Add(point, length > 1e-15 && double.IsFinite(length) ? direction / length : null,
                _wavelengths.FindNearestNumber(wave), segment.Intensity, segment.IncidentField, _document, incident,
                wave, _document.TraceSettings.CoherentDetection, segment.GeometricPhase);
        }
    }
    public IReadOnlyList<NonSequentialDetectorFrame> Snapshot() => Array.AsReadOnly(_detectors.Values.Select(d => d.ToFrame())
        .Concat(_volumes.Select(v => v.ToFrame())).ToArray());
}
