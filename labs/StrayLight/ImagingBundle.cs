using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

/// <summary>Image-forming sequential rays in first-surface coordinates. The beam for
/// an external-light scan is intentionally independent of the imaging bundle.</summary>
internal sealed class ImagingBundle
{
    internal sealed record Path(Vector3D First, Vector3D Incident, Vector3D[] Points)
    {
        public double RadiusAt(double z)
        {
            if (z <= First.Z) return Radial(First + Incident * ((z - First.Z) / Incident.Z));
            for (int i = 1; i < Points.Length; i++)
            {
                var a = Points[i - 1]; var b = Points[i];
                if (z > b.Z || b.Z <= a.Z) continue;
                return Radial(a + (b - a) * ((z - a.Z) / (b.Z - a.Z)));
            }
            return 0;
        }
    }

    private readonly List<Path> _paths = [];
    private readonly List<Path> _mounted = [];
    internal int MountedCount => _mounted.Count;
    internal void AddMountedPath(Vector3D[] points)
    {
        if (points.Length < 2) return;
        _mounted.Add(new(points[0], new(0, 0, 1), points));
    }

    internal double BaffleRadius(double z)
    {
        double radius = At(z);
        foreach (var path in _mounted)
            if (z >= path.First.Z && z <= path.Points[^1].Z) radius = Math.Max(radius, path.RadiusAt(z));
        return radius;
    }
    private readonly Dictionary<double, double> _stations = [];
    public int Count => _paths.Count;
    public int OutsideStop { get; private set; }
    public int MissingBundles { get; private set; }
    public double? ChiefAngle { get; private set; }
    public double[] SurfaceRadii { get; }
    public string? Diagnostic { get; private set; }

    private static double Radial(Vector3D v) => Math.Sqrt(v.X * v.X + v.Y * v.Y);
    // Share immutable paths while sizing the common hardware. Per-opening
    // statistics and the original bundle's station cache stay independent.
    internal ImagingBundle(IReadOnlyList<ImagingBundle> samples)
    {
        var full = samples[0];
        SurfaceRadii = (double[])full.SurfaceRadii.Clone();
        ChiefAngle = full.ChiefAngle;
        Diagnostic = full.Diagnostic;
        MissingBundles = full.MissingBundles;
        _mounted.AddRange(full._mounted);
        foreach (var sample in samples)
        {
            _paths.AddRange(sample._paths);
            for (int i = 0; i < SurfaceRadii.Length; i++)
                SurfaceRadii[i] = Math.Max(SurfaceRadii[i], sample.SurfaceRadii[i]);
        }
    }

    internal ImagingBundle(Optic lens)
    {
        var surfaces = lens.SurfaceGroup.Items;
        SurfaceRadii = new double[surfaces.Count];
        var frame = surfaces[1].CoordinateSystem;
        var rows = lens.Fields.Select(f => FieldCoordinates.Normalize(lens.Fields, f.X, f.Y))
            .DefaultIfEmpty((0d, 0d)).Distinct().ToArray();
        var wavelengths = lens.Wavelengths.Where(w => w.Weight > 0).ToArray();
        if (wavelengths.Length == 0)
        {
            Diagnostic = "没有可追迹的正权重波长。";
            return;
        }
        double maxAngle = 0;
        bool resolved = true;
        foreach (var (hx, hy) in rows)
            foreach (var wavelength in wavelengths)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                int before = Count;
                try
                {
                    if (lens.FieldDefinition != FieldDefinitionKind.Angle)
                    {
                        var ray = lens.SequentialRayTracer.RayGenerator.GenerateGeneric(hx, hy, 0, 0, wavelength.Micrometers).Rays[0];
                        var d = frame.ToLocalDirection(ray.Direction);
                        var angle = Math.Atan2(Radial(d), d.Z) * 180 / Math.PI;
                        if (!double.IsFinite(angle) || angle >= 90) resolved = false;
                        else maxAngle = Math.Max(maxAngle, angle);
                    }
                    var trace = lens.Trace(hx, hy, wavelength.Micrometers, 61, "hexapolar");
                    foreach (var history in trace.RayHistories)
                    {
                        if (history.Count == 0 || history[^1].SurfaceNumber != surfaces.Count - 1 ||
                            !(history[^1].Intensity > 0) || history.Any(s => s.Vignetted)) continue;
                        var hits = history.Where(s => s.SurfaceNumber >= 1).ToArray();
                        if (hits.Length != surfaces.Count - 1 || hits[0].IncidentDirection is not { } incident) continue;
                        var dir = frame.ToLocalDirection(incident);
                        if (!(dir.Z > 0)) continue;
                        var points = hits.Select(s => frame.ToLocalPoint(s.Position)).ToArray();
                        if (points.Any(p => !double.IsFinite(p.Length)) ||
                            points.Zip(points.Skip(1)).Any(pair => pair.Second.Z < pair.First.Z - 1e-8)) continue;
                        // A stop defines the nominal pupil even when the sequential
                        // editor has no separate clipping mask. Count these separately.
                        if (hits.Select((h, i) => (Face: surfaces[h.SurfaceNumber], Radius: Radial(points[i])))
                            .Any(x => x.Face.IsStop && x.Face.PhysicalAperture == null &&
                                x.Face.SemiDiameter > 0 && x.Radius > x.Face.SemiDiameter + 1e-8))
                        {
                            OutsideStop++;
                            continue;
                        }
                        for (int i = 0; i < hits.Length; i++)
                        {
                            int j = hits[i].SurfaceNumber;
                            SurfaceRadii[j] = Math.Max(SurfaceRadii[j], Radial(points[i]));
                        }
                        _paths.Add(new(points[0], dir, points));
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException or NotSupportedException or ArithmeticException)
                {
                    Diagnostic ??= ex.Message;
                    resolved = false;
                }
                if (before == Count) MissingBundles++;
            }
        if (resolved && Count > 0) ChiefAngle = maxAngle;
    }

    public double At(double z)
    {
        if (_stations.TryGetValue(z, out var r)) return r;
        ComputationCancellation.ThrowIfCancellationRequested();
        return _stations[z] = _paths.Count == 0 ? 0 : _paths.Max(p => p.RadiusAt(z));
    }

    public int Blocked(IReadOnlyList<HousingPart> parts, LensSection section, Dictionary<string, int>? causes = null)
    {
        // On a straight segment the radial norm minus a linear bore is convex.
        // Test both mechanical vertices and optical breakpoints, including annuli.
        var edges = parts.SelectMany(p => p.Profile.Zip(p.Profile.Skip(1)).Select(e => (e.First, e.Second, p.Id))).ToArray();
        var corners = edges.GroupBy(e => e.First.Z).Select(g => g.MinBy(e => e.First.R)).ToArray();
        var lands = section.Interfaces.Where(f => f.Profile is { } p && p.CapRadius < p.Radius)
            .Select(f => (Z: f.Profile!.Z(f.Profile.CapRadius), R: f.Profile.CapRadius, Id: $"S{f.SourceSurfaceNumber}")).ToArray();
        int count = 0;
        foreach (var ray in _paths)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            string? id = corners.FirstOrDefault(v => ray.RadiusAt(v.First.Z) > v.First.R + 1e-8).Id;
            id ??= lands.FirstOrDefault(v => ray.RadiusAt(v.Z) > v.R + 1e-8).Id;
            if (id == null)
                foreach (var p in ray.Points)
                {
                    id = edges.FirstOrDefault(edge =>
                    {
                        var (a, b, _) = edge;
                        if (p.Z <= Math.Min(a.Z, b.Z) || p.Z >= Math.Max(a.Z, b.Z)) return false;
                        return Radial(p) > a.R + (b.R - a.R) * (p.Z - a.Z) / (b.Z - a.Z) + 1e-8;
                    }).Id;
                    if (id != null) break;
                }
            if (id == null) continue;
            count++;
            if (causes != null) causes[id] = causes.GetValueOrDefault(id) + 1;
        }
        return count;
    }
}
