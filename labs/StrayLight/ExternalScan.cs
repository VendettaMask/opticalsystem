using System.Globalization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

public sealed record ScanPlan(double Start = 0, double End = 30, double Step = 5,
    double Azimuth = 0, int AzimuthCount = 1, double Irradiance = 1, int Rays = 512,
    double Cutoff = 1e-5, int Seed = 1, bool Refine = false)
{
    public IReadOnlyList<LightingDirection> Directions()
    {
        if (!(Start >= 0 && End >= Start && End < 90 && Step > 0 && double.IsFinite(Step)
            && Math.Abs(Azimuth) <= 360 && AzimuthCount is >= 1 and <= 360 && Rays is >= 1 and <= 1000000
            && Irradiance is > 0 and <= 1e12 && Cutoff is >= 0 and < 1))
            throw new ArgumentException("请检查角度范围、方位数量、光线数、入射辐照度和截断阈值。");
        var result = new List<LightingDirection>();
        for (int i = 0; ; i++)
        {
            double t = Math.Min(End, Start + i * Step);
            if (End - t < 1e-10) t = End;
            for (int j = 0; j < (t == 0 ? 1 : AzimuthCount); j++)
            {
                if (result.Count >= 4096) throw new ArgumentException("扫描超过 4096 个方向，请增大步长。");
                result.Add(new(t, (Azimuth + j * 360d / AzimuthCount + 360) % 360));
            }
            if (t == End) return result;
        }
    }
}

public sealed record PathSample(string Group, IReadOnlyList<Vector3D> Points, bool Stray)
{
    public IReadOnlyList<int> Events { get; init; } = [];
    public int? ProjectionEvent { get; init; }
}
public enum StrayOrigin { Mechanical, Ghost, OffField, Bypass }
public sealed record StrayContribution(StrayOrigin Origin, string Source, int? PartNumber,
    double Watts, long Hits, double Fraction, double Pst, double RepresentativeWatts,
    double WavelengthNanometers, PathSample Representative);
public sealed record ClearanceCheck(double Angle, double ReferenceWatts, double MountedWatts)
{
    public double? Loss => ReferenceWatts > 0 ? 1 - MountedWatts / ReferenceWatts : null;
}
public sealed record DirectionResult(LightingDirection Direction, double Pst, double TotalWatts,
    double DirectWatts, double GhostWatts, double MechanicalWatts, double BypassWatts,
    double PeakStray, long StrayHits, NonSequentialEnergyBalance Energy,
    double[] StrayIrradiance, double[] TotalIrradiance, IReadOnlyList<PathSample> Paths,
    IReadOnlyDictionary<string, double> Contributions)
{
    public double Theta => Direction.Theta;
    public double Phi => Direction.Phi;
    public double StrayWatts => MechanicalWatts + GhostWatts + BypassWatts;
    public double Truncated => Energy.TruncatedPowerWatts;
    public IReadOnlyList<StrayContribution> Sources { get; init; } = [];
}

public static class ExternalScan
{
    // Compare like-for-like refracted bundles. A missing reference is inconclusive.
    public static ClearanceCheck[] CheckClearance(Housing design, int rays = 512)
        => Compare(design, rays, null);

    // Before adding optional baffles, preserve the direct rays that already
    // pass through the mounted lens. They can extend beyond the pupil grid.
    internal static void SampleMountedRays(Housing design, ImagingBundle bundle)
        => SampleDirectRays(design, bundle.AddMountedPath);

    internal static void SampleDirectRays(Housing design, Action<Vector3D[]> receive)
        => Compare(design, 2048, receive);

    private static ClearanceCheck[] Compare(Housing design, int rays, Action<Vector3D[]>? collect)
    {
        if (design.Parts.Count == 0) return [];
        return new[] { 0, .7 * design.HalfField, design.HalfField }.Distinct().Select(angle =>
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var direction = new LightingDirection(angle, 0);
            var first = design.Assembly.Interfaces[0];
            var z = design.Assembly.RadialZBounds(0, 0).High;
            double radius = first.MechanicalSemiDiameterMillimeters + (z - design.EntryZ) * Math.Tan(angle * Math.PI / 180);
            var mounted = design.Beam(direction, 1, rays, radius);
            // Once a ray touches metal it can never enter the direct-power
            // tally. Terminate that branch on the clearance probe only. A
            // scattered return into absorbing glass is outside this check.
            // Run(), exports and the housing's scene retain the actual BSDF.
            var shells = mounted.Objects.Where(o => design.Surfaces.ContainsKey(o.Id) &&
                o.Parameters is ConeShellParameters shell &&
                (o.SurfaceBsdf != null || shell.Behavior != NonSequentialSurfaceBehavior.Absorbing))
                .Select(o => o with
                {
                    SurfaceBsdf = null,
                    Parameters = ((ConeShellParameters)o.Parameters) with
                    { Behavior = NonSequentialSurfaceBehavior.Absorbing }
                }).ToArray();
            if (shells.Length > 0) mounted.ReplaceObjects(shells);
            double Direct(NonSequentialDocument doc)
            {
                var sink = new Collector(design, direction, collect);
                new NonSequentialDocumentTracer().Trace(doc, design.Lens.Materials,
                    new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly, RandomSeed: 1,
                        SplittingMode: NonSequentialSplittingMode.None), sink);
                return sink.Direct;
            }
            if (collect != null) return new ClearanceCheck(angle, 0, Direct(mounted));
            var reference = mounted.Clone();
            reference.RemoveObjects(design.Surfaces.Keys.ToHashSet());
            return new ClearanceCheck(angle, Direct(reference), Direct(mounted));
        }).ToArray();
    }

    public static IReadOnlyList<DirectionResult> Run(Housing design, ScanPlan plan,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken token = default)
    {
        using var scope = ComputationCancellation.Push(token);
        token.ThrowIfCancellationRequested();
        var dirs = plan.Directions();
        int extra = plan.Refine && plan.Start != plan.End ? 18 : 0;
        if ((long)(dirs.Count + extra) * design.Settings.Pixels * design.Settings.Pixels > 12_000_000)
            throw new ArgumentException("扫描图像超过内存预算，请减小像素数或方向数。");
        var results = new List<DirectionResult>();
        void Measure(LightingDirection point, int total)
        {
            token.ThrowIfCancellationRequested();
            var doc = design.Illuminate(point, plan.Irradiance, plan.Rays);
            var sink = new Collector(design, point, groupLimit: Math.Clamp(32768 / (dirs.Count + extra), 8, 256));
            var trace = new NonSequentialDocumentTracer().Trace(doc, design.Lens.Materials,
                new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly, RandomSeed: plan.Seed,
                    SplittingMode: NonSequentialSplittingMode.FullFresnel, MinimumRelativeIntensity: plan.Cutoff), sink);
            results.Add(sink.Finish(trace, plan.Irradiance));
            progress?.Report((results.Count, total));
        }
        foreach (var p in dirs) Measure(p, dirs.Count + extra);
        if (extra > 0)
        {
            var best = results.MaxBy(r => r.Pst)!;
            var delta = Math.Min(plan.Step, plan.End - plan.Start) / 10;
            var refine = Enumerable.Range(-9, 19).Select(i => best.Theta + i * delta)
                .Where(t => t > plan.Start && t < plan.End && !results.Any(r => r.Phi == best.Phi && Math.Abs(r.Theta - t) < 1e-10))
                .Select(t => new LightingDirection(t, best.Phi)).ToArray();
            foreach (var p in refine) Measure(p, dirs.Count + refine.Length);
        }
        token.ThrowIfCancellationRequested();
        progress?.Report((results.Count, results.Count));
        return results.OrderBy(r => r.Theta).ThenBy(r => r.Phi).ToArray();
    }

    // Only the terminal hit on the absorbing sensor contributes. Each split
    // child carries its ancestors, so never add the same parent segment again.
    private sealed class Collector(Housing model, LightingDirection point, Action<Vector3D[]>? collect = null,
        int groupLimit = 0) : INonSequentialTraceSink
    {
        private readonly int _n = model.Settings.Pixels;
        private readonly double[] _stray = new double[model.Settings.Pixels * model.Settings.Pixels];
        private readonly List<PathSample> _paths = [];
        private readonly Dictionary<string, double> _parts = [];
        private readonly Dictionary<(StrayOrigin Origin, string Source, int? Part), Tally> _sources = [];
        private sealed class Tally
        {
            internal long Hits;
            internal double Watts, Strongest, Wavelength;
            internal PathSample? Sample;
        }

        private string Face(int face)
        {
            var faces = model.Assembly.Interfaces;
            return face <= faces.Count ? $"S{faces[face - 1].SourceSurfaceNumber}" : $"E{faces[face - faces.Count - 1].SourceSurfaceNumber}";
        }

        private void Attribute(NonSequentialRayBranch branch, HousingPart? part, int first, int second, int reflections, bool ordered)
        {
            var origin = part != null ? StrayOrigin.Mechanical : reflections > 0 ? StrayOrigin.Ghost :
                ordered ? StrayOrigin.OffField : StrayOrigin.Bypass;
            string name = part?.Id ?? (reflections == 0 ? origin.ToString() :
                Face(first) + (reflections > 1 ? " -> " + Face(second) : "") + (reflections > 2 ? " -> ..." : ""));
            var key = (origin, name, part?.Number);
            if (!_sources.TryGetValue(key, out var bin))
            {
                // Bound retained paths across a large angular sweep. Overflow stays
                // in the correct energy category, never dropped or counted twice.
                if (_sources.Count >= groupLimit) key = (origin, "Other", null);
                if (!_sources.TryGetValue(key, out bin)) _sources.Add(key, bin = new());
            }
            var last = branch.Segments[^1];
            bin.Hits++;
            bin.Watts += last.Intensity;
            if (bin.Sample != null && last.Intensity <= bin.Strongest) return;
            bin.Strongest = last.Intensity;
            bin.Wavelength = last.WavelengthNanometers;
            var points = new Vector3D[branch.Segments.Count + 1];
            var events = new List<int>();
            int? firstMechanical = null;
            points[0] = model.Frame.ToLocalPoint(branch.Segments[0].Start);
            for (int i = 0; i < branch.Segments.Count; i++)
            {
                var segment = branch.Segments[i];
                points[i + 1] = model.Frame.ToLocalPoint(segment.End);
                bool metal = segment.ObjectId is Guid id && model.Surfaces.ContainsKey(id);
                if (metal) firstMechanical ??= i + 1;
                if (metal || segment.InteractionKind is RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection)
                    events.Add(i + 1);
            }
            bin.Sample = new(name, points, true) { Events = events, ProjectionEvent = firstMechanical ?? (events.Count > 0 ? events[0] : null) };
        }
        private double _direct, _ghost, _mechanical, _bypass;
        public double Direct => _direct;
        private long _hits;

        public void OnBranch(NonSequentialRayBranch branch)
        {
            if (branch.TerminationReason != NonSequentialTerminationReason.DetectorHit || branch.Segments.Count == 0) return;
            var last = branch.Segments[^1]; var sensor = model.Scene.Objects[1];
            if (last.ObjectId != sensor.Id) return;
            var power = last.Intensity;
            HousingPart? firstPart = null;
            int index = 0, reflections = 0, first = 0, second = 0; bool ordered = true;
            foreach (var seg in branch.Segments)
            {
                if (seg.ObjectId is not Guid id || id == sensor.Id) continue;
                if (model.Surfaces.TryGetValue(id, out var part)) firstPart ??= part;
                else
                {
                    if (seg.InteractionKind is RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection)
                    {
                        if (++reflections == 1) first = seg.FaceNumber;
                        else if (reflections == 2) second = seg.FaceNumber;
                    }
                    if (seg.FaceNumber != ++index || seg.InteractionKind != RayInteractionKind.Transmitted) ordered = false;
                }
            }
            string category;
            bool stray = true;
            if (firstPart != null) { _mechanical += power; category = firstPart.Id; }
            else if (reflections > 0) { _ghost += power; category = "Ghost"; }
            else if (!ordered || index != model.Assembly.Interfaces.Count || point.Theta > model.HalfField + 1e-10)
            { _bypass += power; category = "Off-axis / bypass"; }
            else
            {
                _direct += power; category = "Direct"; stray = false;
                if (collect != null && power > 0)
                    collect(branch.Segments.Select(s => model.Frame.ToLocalPoint(s.End)).ToArray());
            }
            if (stray)
            {
                if (groupLimit > 0) Attribute(branch, firstPart, first, second, reflections, ordered && index == model.Assembly.Interfaces.Count);
                var p = sensor.LocalCoordinateSystem.ToLocalPoint(last.End);
                if (!NonSequentialDetectorPixels.TrySpatialIndex(p.X, model.SensorWidth, _n, out int x)
                    || !NonSequentialDetectorPixels.TrySpatialIndex(p.Y, model.SensorWidth, _n, out int y))
                    throw new InvalidDataException("探测器命中坐标超出像面。");
                _stray[y * _n + x] += power;
                _hits++;
                _parts[category] = _parts.GetValueOrDefault(category) + power;
            }
            if (_paths.Count < 16 && _paths.Count(p => p.Group == category) < 4)
                _paths.Add(new(category, branch.Segments.Select(s => model.Frame.ToLocalPoint(s.Start))
                    .Append(model.Frame.ToLocalPoint(last.End)).ToArray(), stray));
        }

        public DirectionResult Finish(NonSequentialDocumentTraceResult trace, double normalIrradiance)
        {
            var sensor = trace.Detectors.Single();
            var area = model.SensorWidth * model.SensorWidth * 1e-6;
            double pixel = area / (_n * _n);
            var total = new double[_stray.Length];
            foreach (var band in sensor.PowerByWavelength.Values)
                for (int i = 0; i < total.Length; i++) total[i] += band[i] / pixel;
            for (int i = 0; i < _stray.Length; i++) _stray[i] /= pixel;
            double stray = _mechanical + _ghost + _bypass;
            if (Math.Abs(sensor.TotalPowerWatts - stray - _direct) > 1e-9 * Math.Max(1e-30, sensor.TotalPowerWatts))
                throw new InvalidDataException("路径功率与探测器收支不符。");
            double incident = normalIrradiance * Math.Cos(point.Theta * Math.PI / 180);
            var sources = _sources.OrderByDescending(pair => pair.Value.Watts).Select(pair =>
            {
                var (key, bin) = pair;
                return new StrayContribution(key.Origin, key.Source, key.Part, bin.Watts, bin.Hits,
                    stray > 0 ? bin.Watts / stray : 0, bin.Watts / area / incident, bin.Strongest, bin.Wavelength, bin.Sample!);
            }).ToArray();
            return new(point, stray / area / incident,
                sensor.TotalPowerWatts, _direct, _ghost, _mechanical, _bypass, _stray.Max(), _hits,
                trace.EnergyBalance, _stray, total, _paths, _parts)
            { Sources = sources };
        }
    }

    public static string SourcesCsv(IEnumerable<DirectionResult> rows) =>
        "theta_deg,phi_deg,origin,source,part_no,power_W,stray_fraction,PST,hits,sample_W,sample_nm" + Environment.NewLine +
        string.Join(Environment.NewLine, rows.SelectMany(r => r.Sources.Select(s => FormattableString.Invariant(
            $"{r.Theta:G17},{r.Phi:G17},{s.Origin},{s.Source},{s.PartNumber},{s.Watts:G17},{s.Fraction:G17},{s.Pst:G17},{s.Hits},{s.RepresentativeWatts:G17},{s.WavelengthNanometers:G17}"))));

    public static string Csv(IEnumerable<DirectionResult> rows) =>
        "theta_deg,phi_deg,PST,total_W,normal_path_W,ghost_W,mechanical_W,off_axis_or_bypass_W,stray_W,peak_stray_W_m2,stray_hits,launched_W,truncated_W" + Environment.NewLine +
        string.Join(Environment.NewLine, rows.Select(r => string.Join(",", new double[]{r.Theta,r.Phi,r.Pst,
            r.TotalWatts,r.DirectWatts,r.GhostWatts,r.MechanicalWatts,r.BypassWatts,r.StrayWatts,
            r.PeakStray,r.StrayHits,r.Energy.SourcePowerWatts,r.Truncated}.Select(x => x.ToString("G17", CultureInfo.InvariantCulture)))));
}
