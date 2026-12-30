using OpticalSystemDesign.Core.Interactions;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Null object denotes a whole-source balance. Surface readings are not additive system losses.</summary>
public sealed record NscPowerRow(Guid? Source, double WavelengthNm, Guid? ObjectId, int Face,
    long Incidences, double Incident, double Reflected, double Transmitted, double Absorbed,
    double Detected, double Observed, double Escaped, double Truncated, double Repeated, double Gain);

/// <summary>Account for physical events before output filtering. Child histories are never replayed here.</summary>
public sealed class NonSequentialPowerLedger
{
    private readonly record struct Key(Guid? Source, double Wave, Guid? ObjectId, int Face);
    private sealed class Totals
    {
        public long Count;
        public double Incident, Reflected, Transmitted, Absorbed, Detected, Observed, Escaped, Truncated, Repeated, Gain;
    }
    private readonly Dictionary<Key, Totals> _rows = [];
    private Totals? _source, _surface;
    private Guid? _sourceId;
    private double _a, _d, _e, _t, _g, _surfaceA, _surfaceD, _surfaceT, _surfaceG;
    private Totals Row(Key key)
    {
        if (!_rows.TryGetValue(key, out var row)) _rows.Add(key, row = new());
        return row;
    }

    internal void Launch(Guid? source, double wave, double watts, double a, double d, double e, double t, double g)
    {
        Finish(a, d, e, t, g);
        _sourceId = source;
        _source = Row(new(source, wave, null, 0));
        _source.Count++;
        _source.Incident += watts;
    }

    internal void Finish(double a, double d, double e, double t, double g)
    {
        if (_source is { } r)
        {
            r.Absorbed += a - _a; r.Detected += d - _d; r.Escaped += e - _e;
            r.Truncated += t - _t; r.Gain += g - _g;
        }
        (_a, _d, _e, _t, _g) = (a, d, e, t, g);
        _source = null;
    }

    internal void Enter(Guid id, int face, double wave, double power, List<NonSequentialRaySegment> history,
        double a, double d, double t, double g)
    {
        _surface = Row(new(_sourceId, wave, id, face));
        _surface.Count++;
        _surface.Incident += power;
        foreach (var prior in history)
            if (prior.ObjectId == id && prior.FaceNumber == face)
            {
                _surface.Repeated += power;
                break;
            }
        (_surfaceA, _surfaceD, _surfaceT, _surfaceG) = (a, d, t, g);
    }

    internal void Observe(double watts)
    {
        if (_surface is not null) _surface.Observed += watts;
    }

    internal void Outgoing(RayInteractionKind? kind, double watts)
    {
        if (_surface is not { } row) return;
        if (kind is RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection or RayInteractionKind.DiffuseReflection)
            row.Reflected += watts;
        else row.Transmitted += watts;
    }

    internal void Leave(bool continued, List<NonSequentialRaySegment> history, double watts,
        double a, double d, double t, double g)
    {
        if (_surface is not { } row) return;
        if (continued) Outgoing(history.Count == 0 ? null : history[^1].InteractionKind, watts);
        row.Absorbed += a - _surfaceA;
        row.Detected += d - _surfaceD;
        row.Truncated += t - _surfaceT;
        row.Gain += g - _surfaceG;
        _surface = null;
    }

    public void Include(IEnumerable<NscPowerRow> rows)
    {
        foreach (var r in rows)
        {
            var item = Row(new(r.Source, r.WavelengthNm, r.ObjectId, r.Face));
            item.Count += r.Incidences; item.Incident += r.Incident; item.Reflected += r.Reflected;
            item.Transmitted += r.Transmitted; item.Absorbed += r.Absorbed; item.Detected += r.Detected;
            item.Observed += r.Observed; item.Escaped += r.Escaped; item.Truncated += r.Truncated;
            item.Repeated += r.Repeated; item.Gain += r.Gain;
        }
    }

    public IReadOnlyList<NscPowerRow> Snapshot(int divisor = 1) => _rows.Select(pair =>
    {
        var (key, r) = pair;
        return new NscPowerRow(key.Source, key.Wave, key.ObjectId, key.Face, r.Count, r.Incident / divisor,
            r.Reflected / divisor, r.Transmitted / divisor, r.Absorbed / divisor, r.Detected / divisor,
            r.Observed / divisor, r.Escaped / divisor, r.Truncated / divisor, r.Repeated / divisor, r.Gain / divisor);
    }).ToArray();
}
