using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public enum DetectorChannel { Position, Angle, Volume, Absorption }
public readonly record struct DetectorDeposit(Guid DetectorId, DetectorChannel Channel, int Wave, int Index, double Watts, bool Hit = false, double FlightFraction = 1);
public enum DetectorRegionShape { Entire, Rectangle, Circle, Polygon }
public readonly record struct DetectorPoint(int X, int Y);

/// <summary>Zero-based pixel centres in the unprocessed detector grid. A Z slice is one-based, zero projects all planes.</summary>
public sealed record DetectorRegion(Guid DetectorId, int Width, int Height, DetectorChannel Channel,
    int WavelengthNumber = 0, int Slice = 0, DetectorRegionShape Shape = DetectorRegionShape.Entire,
    IReadOnlyList<DetectorPoint>? Points = null, bool Polar = false, double? Nanometers = null)
{
    public DetectorRegion Bind(NonSequentialDocument document)
    {
        var item = document.Objects.FirstOrDefault(o => o.Id == DetectorId && o.Enabled);
        var valid = item?.Parameters switch
        {
            DetectorVolumeParameters v => Channel is DetectorChannel.Volume or DetectorChannel.Absorption
                && Width == v.PixelsX && Height == v.PixelsY && Slice >= 0 && Slice <= v.PixelsZ && !Polar,
            DetectorRectangleParameters d => (Channel == DetectorChannel.Angle || Channel == DetectorChannel.Position && !Polar)
                && Width == d.PixelsX && Height == d.PixelsY && Slice == 0 && (d.Polar != null) == Polar,
            _ => false
        };
        if (!valid || WavelengthNumber < 0 || WavelengthNumber > document.Wavelengths.Count ||
            Nanometers is double nm && (WavelengthNumber == 0 || nm != document.Wavelengths[WavelengthNumber - 1].Nanometers))
            throw new InvalidOperationException("探测器、波长或网格已改变，请重新选择监测区域。");
        var points = Points?.ToArray() ?? [];
        if (!Enum.IsDefined(Shape) || (Shape switch
            {
                DetectorRegionShape.Entire => points.Length != 0,
                DetectorRegionShape.Polygon => points.Distinct().Count() < 3,
                _ => points.Length != 2
            }) || points.Any(p => (uint)p.X >= Width || (uint)p.Y >= Height))
            throw new ArgumentException("请在探测器内完成选区。");
        var wave = WavelengthNumber == 0 ? 0 : new NonSequentialWavelengthIndex(document.Wavelengths)
            .FindNearestNumber(document.Wavelengths[WavelengthNumber - 1].Nanometers);
        return this with { Points = points, WavelengthNumber = wave,
            Nanometers = wave == 0 ? null : document.Wavelengths[wave - 1].Nanometers };
    }

    public bool Accepts(DetectorDeposit d) => d.DetectorId == DetectorId && d.Channel == Channel &&
        (WavelengthNumber == 0 || WavelengthNumber == d.Wave) &&
        (Slice == 0 || d.Index / (Width * Height) + 1 == Slice) && Contains(d.Index % Width, d.Index / Width % Height);

    public bool Contains(int x, int y)
    {
        if (Shape == DetectorRegionShape.Entire) return true;
        var a = Points![0]; var b = Points[1];
        if (Shape == DetectorRegionShape.Rectangle)
            return x >= Math.Min(a.X, b.X) && x <= Math.Max(a.X, b.X) &&
                (Polar && a.Y > b.Y ? y >= a.Y || y <= b.Y : y >= Math.Min(a.Y, b.Y) && y <= Math.Max(a.Y, b.Y));
        if (Shape == DetectorRegionShape.Circle)
        {
            double Distance(int u, int v)
            {
                var dy = Math.Abs(v - a.Y);
                if (Polar) dy = Math.Min(dy, Height - dy);
                return (double)(u - a.X) * (u - a.X) + (double)dy * dy;
            }
            return Distance(x, y) <= Distance(b.X, b.Y);
        }
        var inside = false;
        var prev = Points[^1];
        foreach (var p in Points)
        {
            var cross = (long)(x - p.X) * (prev.Y - p.Y) - (long)(y - p.Y) * (prev.X - p.X);
            if (cross == 0 && x >= Math.Min(p.X, prev.X) && x <= Math.Max(p.X, prev.X)
                && y >= Math.Min(p.Y, prev.Y) && y <= Math.Max(p.Y, prev.Y)) return true;
            if ((p.Y > y) != (prev.Y > y) && (cross < 0) == (prev.Y > p.Y)) inside = !inside;
            prev = p;
        }
        return inside;
    }
}

public sealed record RegionPath(string Path, double Watts, double Fraction, long Contributions,
    IReadOnlyList<NonSequentialRayBranch> Examples);
public sealed record RegionTrace(double Watts, long Hits, IReadOnlyList<RegionPath> Paths, string? SavedFilter = null);

public static class NonSequentialRegionAnalyzer
{
    private sealed class Group(string label)
    {
        public readonly string Label = label;
        public readonly List<NonSequentialRayBranch> Examples = [];
        public double Watts;
        public long Count;
        public long LastId = -1;
    }

    public static RegionTrace Analyze(NonSequentialDocument document, DetectorRegion selection,
        IEnumerable<NonSequentialRayBranch> branches, CancellationToken token = default)
    {
        var region = selection.Bind(document);
        var objects = document.Objects.Select((item, i) => (item.Id, Number: i + 1, item.Kind)).ToDictionary(o => o.Id);
        var groups = new Dictionary<string, Group>();
        double total = 0;
        long hits = 0;
        NonSequentialRayBranch? last = null;
        int previousIndex = -1;
        Group? current = null;
        var volume = region.Channel is DetectorChannel.Volume or DetectorChannel.Absorption;
        // Avoid creating a new path string and segment array for every ray in the same family.
        bool SamePrefix(NonSequentialRayBranch branch, int index)
        {
            if (last is null || index != previousIndex || branch.SourceObjectId != last.SourceObjectId) return false;
            for (var i = 0; i <= (volume ? index - 1 : index); ++i)
            {
                var a = branch.Segments[i];
                var b = last.Segments[i];
                if (a.ObjectId != b.ObjectId || a.FaceNumber != b.FaceNumber || a.InteractionKind != b.InteractionKind)
                    return false;
            }
            return true;
        }
        NonSequentialRayBranch Prefix(NonSequentialRayBranch branch, int index, double fraction)
        {
            var end = branch.Segments[index];
            var prefix = new NonSequentialRaySegment[index + 1];
            for (var i = 0; i < prefix.Length; ++i) prefix[i] = branch.Segments[i];
            if (volume)
            {
                // The ray can run past the chosen Z plane to a later optical surface.
                var before = index == 0 ? 0 : prefix[index - 1].CumulativeOpticalPathLength;
                prefix[index] = end = end with
                {
                    ObjectId = region.DetectorId, FaceNumber = 0, InteractionKind = null,
                    End = end.Start + (end.End - end.Start) * fraction,
                    SegmentLength = end.SegmentLength * fraction,
                    CumulativePathLength = end.CumulativePathLength - end.SegmentLength * (1 - fraction),
                    CumulativeOpticalPathLength = before + (end.CumulativeOpticalPathLength - before) * fraction
                };
            }
            return branch with { Segments = prefix, TerminationReason = NonSequentialTerminationReason.DetectorHit,
                FinalOrigin = end.End, FinalDirection = end.OutgoingDirection, FinalIntensity = end.Intensity };
        }
        void Observe(NonSequentialRayBranch branch, int index, DetectorDeposit deposit)
        {
            if (!region.Accepts(deposit)) return;
            if (deposit.Hit) hits++;
            if (!(deposit.Watts > 0)) return;
            if (!ReferenceEquals(last, branch) || previousIndex != index)
            {
                NonSequentialRayBranch? path = null;
                if (current is null || !SamePrefix(branch, index))
                {
                    path = Prefix(branch, index, deposit.FlightFraction);
                    var key = NonSequentialPathAnalyzer.Key(path, objects);
                    if (!groups.TryGetValue(key.Filter, out current))
                        groups.Add(key.Filter, current = new Group(key.Path));
                }
                last = branch;
                previousIndex = index;
                if (current.LastId != branch.Id)
                {
                    current.Count++;
                    current.LastId = branch.Id;
                    if (current.Examples.Count < 8) current.Examples.Add(path ?? Prefix(branch, index, deposit.FlightFraction));
                }
            }
            total += deposit.Watts;
            current!.Watts += deposit.Watts;
        }
        var collector = new NonSequentialDetectorCollector(document, detectorId: region.DetectorId, collectMoments: false, observer: Observe);
        foreach (var branch in branches)
        {
            token.ThrowIfCancellationRequested();
            collector.OnBranch(branch);
        }
        return new(total, hits, groups.Values.OrderByDescending(g => g.Watts)
            .Select(g => new RegionPath(g.Label, g.Watts, g.Watts / total, g.Count, g.Examples)).ToArray());
    }
}
