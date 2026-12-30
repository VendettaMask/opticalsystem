using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    // A transparent monitor must not mask a real optical boundary on exactly
    // the same plane. Compare the prescribed planes before solving the ray:
    // subtracting a remote vertex can lose many ULPs of a short flight.
    private static bool SharesMonitorPlane(NonSequentialDocument doc, SceneHit monitor, SceneHit optical)
    {
        if (optical.Item.ContainingObjectId != monitor.Item.Id
            || optical.Item.Parameters is not StandardLensParameters lens
            || optical.FaceNumber is not (1 or 2)
            || (optical.FaceNumber == 1 ? lens.FrontRadiusMillimeters : lens.BackRadiusMillimeters) != 0
            || lens.Fresnel is not null || lens.Toroid is not null) return false;
        var volume = (DetectorVolumeParameters)monitor.Item.Parameters;
        var point = doc.ToLocalPoint(monitor.Item.Id, doc.ToWorldPoint(optical.Item.Id,
            new(0, 0, optical.FaceNumber == 1 ? 0 : lens.CenterThicknessMillimeters)));
        var axis = doc.ToLocalDirection(monitor.Item.Id, doc.ToWorldDirection(optical.Item.Id, new(0, 0, 1)));
        return monitor.FaceNumber switch
        {
            1 or 2 => axis.Y == 0 && axis.Z == 0 && point.X == (monitor.FaceNumber == 1 ? -volume.HalfWidthX : volume.HalfWidthX),
            3 or 4 => axis.X == 0 && axis.Z == 0 && point.Y == (monitor.FaceNumber == 3 ? -volume.HalfWidthY : volume.HalfWidthY),
            5 or 6 => axis.X == 0 && axis.Y == 0 && point.Z == (monitor.FaceNumber == 5 ? -volume.HalfWidthZ : volume.HalfWidthZ),
            _ => false
        };
    }
}

/// <summary>A transparent, centred rectangular monitor recording incident flux in each crossed voxel.</summary>
public sealed record DetectorVolumeParameters(double HalfWidthX = 5, double HalfWidthY = 5,
    double HalfWidthZ = 5, int PixelsX = 32, int PixelsY = 32, int PixelsZ = 32) : NonSequentialObjectParameters
{
    internal int Count => checked(PixelsX * PixelsY * PixelsZ);
    /// <summary>One-based Z plane. Zero sums the readout over all Z planes.</summary>
    public NonSequentialDetectorFrame Project(NonSequentialDetectorFrame frame, int slice, bool absorbedPower = false)
    {
        if (frame.VolumeSlices != PixelsZ || frame.PixelsX != PixelsX || frame.PixelsY != PixelsY * PixelsZ
            || slice < 0 || slice > PixelsZ) throw new ArgumentOutOfRangeException(nameof(slice));
        IReadOnlyList<T> Layer<T>(IReadOnlyList<T> cells) where T : System.Numerics.INumber<T>
        {
            var size = PixelsX * PixelsY;
            var result = new T[size];
            for (var z = slice == 0 ? 0 : slice - 1; z < (slice == 0 ? PixelsZ : slice); z++)
                for (var i = 0; i < size; i++) result[i] += cells[z * size + i];
            return Array.AsReadOnly(result);
        }
        var absorption = frame.VolumeAbsorptionByWavelength?.ToDictionary(x => x.Key, x => Layer(x.Value));
        var powers = absorbedPower
            ? absorption ?? throw new InvalidDataException(nameof(frame.VolumeAbsorptionByWavelength))
            : frame.PowerByWavelength.ToDictionary(x => x.Key, x => Layer(x.Value));
        var hits = frame.HitCountByWavelength?.ToDictionary(x => x.Key, x => Layer(x.Value));
        return new(frame.DetectorId, frame.DetectorName, PixelsX, PixelsY, powers, powers.Values.Sum(w => w.Sum()), hits)
        { VolumeAbsorptionByWavelength = absorption };
    }
    internal void Validate()
    {
        if (!(HalfWidthX > 0 && HalfWidthY > 0 && HalfWidthZ > 0)
            || !double.IsFinite(2 * (HalfWidthX + HalfWidthY + HalfWidthZ))
            || PixelsX < 1 || PixelsY < 1 || PixelsZ < 1
            || (long)PixelsX * PixelsY > NonSequentialDocument.MaximumDetectorPixels / PixelsZ)
            throw new InvalidDataException("体素探测器需要有效的三轴半宽和网格数。");
    }
}

/// <summary>Half-open 3D grid traversal. A change of medium within a cell is not a second cell entrance.</summary>
internal sealed class NonSequentialVolumeAccumulator
{
    private readonly NonSequentialObjectDefinition _item;
    internal Action<DetectorDeposit>? Observe { get; set; }
    private readonly DetectorVolumeParameters _p;
    private readonly Vector3D _origin, _x, _y, _z;
    private readonly Dictionary<int, double[]> _watts = [];
    private readonly Dictionary<int, double[]> _absorption = [];
    private readonly Dictionary<int, long[]> _hits = [];
    private NonSequentialVolumeAccumulator(NonSequentialDocument document, NonSequentialObjectDefinition item)
    {
        _item = item;
        _p = (DetectorVolumeParameters)item.Parameters;
        _origin = document.ToWorldPoint(item.Id, Vector3D.Zero);
        _x = document.ToWorldDirection(item.Id, new(1, 0, 0));
        _y = document.ToWorldDirection(item.Id, new(0, 1, 0));
        _z = document.ToWorldDirection(item.Id, new(0, 0, 1));
    }

    internal static NonSequentialVolumeAccumulator[] Create(NonSequentialDocument document, Guid? detectorId = null)
        => document.Objects.Where(o => o.Enabled && o.Parameters is DetectorVolumeParameters && (detectorId == null || o.Id == detectorId))
            .Select(o => new NonSequentialVolumeAccumulator(document, o)).ToArray();

    private static double Project(Vector3D v, Vector3D axis) => v.X * axis.X + v.Y * axis.Y + v.Z * axis.Z;

    private struct Axis
    {
        internal int Cell, Step;
        internal double Next;
        private readonly double _first, _delta;
        internal readonly bool StartsAtEdge;
        internal readonly bool InBounds;
        internal Axis(double from, double to, double half, int count)
        {
            // Endpoints are physical surface intersections. Snap only roundoff at the box faces.
            const double epsilon = 64 * 2.2204460492503131e-16;
            var limit = half * (1 + epsilon);
            InBounds = Math.Abs(from) <= limit && Math.Abs(to) <= limit;
            StartsAtEdge = Math.Abs(from) >= half * (1 - epsilon);
            _first = (from / half + 1) * (.5 * count);
            _delta = ((to - from) / half) * (.5 * count);
            Step = Math.Sign(_delta);
            var cell = Step < 0 ? Math.Ceiling(_first) - 1 : Math.Floor(_first);
            Cell = (int)Math.Clamp(cell, 0, count - 1);
            Next = Step == 0 ? double.PositiveInfinity : ((Step > 0 ? Cell + 1 : Cell) - _first) / _delta;
        }
        internal void Advance()
        {
            Cell += Step;
            Next = ((Step > 0 ? Cell + 1 : Cell) - _first) / _delta;
        }
        internal readonly bool CrossesAtStart(double incoming) =>
            _first == Math.Floor(_first) && (Step < 0 ? incoming < 0 : incoming > 0);
    }

    internal void Add(Vector3D start, Vector3D end, double intensity, int wavelength, bool launch,
        double? inputPower = null, Vector3D? previousStart = null)
    {
        var a = start - _origin; var b = end - _origin;
        var x = new Axis(Project(a, _x), Project(b, _x), _p.HalfWidthX, _p.PixelsX);
        if (!x.InBounds) return;
        var y = new Axis(Project(a, _y), Project(b, _y), _p.HalfWidthY, _p.PixelsY);
        if (!y.InBounds) return;
        var z = new Axis(Project(a, _z), Project(b, _z), _p.HalfWidthZ, _p.PixelsZ);
        if (!z.InBounds || start == end) return;
        if (!_watts.TryGetValue(wavelength, out var watts))
        {
            _watts.Add(wavelength, watts = new double[_p.Count]);
            _absorption.Add(wavelength, new double[_p.Count]);
            _hits.Add(wavelength, new long[_p.Count]);
        }
        var hits = _hits[wavelength];
        var absorbed = _absorption[wavelength];
        var incident = inputPower ?? intensity;
        var power = incident;
        var depth = incident > intensity && intensity > 0 ? Math.Log(incident / intensity) : 0;
        var record = launch || x.StartsAtEdge || y.StartsAtEdge || z.StartsAtEdge;
        // The previous flight is half-open at its end. When a physical interface
        // lies on an internal grid plane, only a crossing enters the adjacent cell.
        if (!record && previousStart is { } previous)
        {
            var incoming = start - previous;
            record = x.CrossesAtStart(Project(incoming, _x)) || y.CrossesAtStart(Project(incoming, _y))
                || z.CrossesAtStart(Project(incoming, _z));
        }
        var entry = 0d;
        while ((uint)x.Cell < (uint)_p.PixelsX && (uint)y.Cell < (uint)_p.PixelsY && (uint)z.Cell < (uint)_p.PixelsZ)
        {
            var offset = x.Cell + _p.PixelsX * (y.Cell + _p.PixelsY * z.Cell);
            var next = Math.Min(x.Next, Math.Min(y.Next, z.Next));
            var sample = (entry + Math.Min(1d, next)) * .5;
            if (record)
            {
                watts[offset] += power;
                hits[offset]++;
                Observe?.Invoke(new(_item.Id, DetectorChannel.Volume, wavelength, offset, power, true, sample));
            }
            if (incident > intensity)
            {
                var exit = next >= 1 || intensity == 0 ? intensity : incident * Math.Exp(-depth * next);
                absorbed[offset] += power - exit;
                Observe?.Invoke(new(_item.Id, DetectorChannel.Absorption, wavelength, offset, power - exit, record, sample));
                power = exit;
            }
            if (!(next < 1)) break;
            entry = next;
            if (x.Next == next) x.Advance();
            if (y.Next == next) y.Advance();
            if (z.Next == next) z.Advance();
            record = true;
        }
    }

    // Frames stack the XY planes in ascending Z order. Summed crossings are a
    // readout, never an absorbed-energy term in NonSequentialEnergyBalance.
    internal NonSequentialDetectorFrame ToFrame() => new(_item.Id, _item.Name, _p.PixelsX, _p.PixelsY * _p.PixelsZ,
        _watts.ToDictionary(w => w.Key, w => (IReadOnlyList<double>)Array.AsReadOnly(w.Value)),
        _watts.Values.Sum(v => v.Sum()), _hits.ToDictionary(w => w.Key, w => (IReadOnlyList<long>)Array.AsReadOnly(w.Value)))
    { VolumeSlices = _p.PixelsZ, VolumeAbsorptionByWavelength = _absorption.ToDictionary(w => w.Key, w => (IReadOnlyList<double>)Array.AsReadOnly(w.Value)) };
}
