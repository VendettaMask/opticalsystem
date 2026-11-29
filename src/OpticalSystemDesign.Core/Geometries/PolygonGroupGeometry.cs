using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Geometries;

/// <summary>A bounded, deterministic non-sequential polygon volume between sequential ports.</summary>
public abstract class MixedGroupGeometry : IGeometry
{
    public abstract string Kind { get; }
    public abstract IReadOnlyList<PolygonGroupGeometry.Face> Faces { get; }
    public abstract IReadOnlyList<IMaterial> VolumeMaterials { get; }
    public IMaterial VolumeMaterial => VolumeMaterials[0];
    public double Sag(double x, double y) => 0;
    public Vector3D SurfaceNormal(Vector3D point) => new(0, 0, 1);
    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction) =>
        new PlaneGeometry().DistanceToIntersection(origin, direction);
    public abstract IGeometry Clone();
    internal abstract SurfaceRayTraceStateResult Trace(OpticalSurface port, RayState input, IMaterial ambient,
        double cumulativePath, double cumulativeOpd, bool ignoreAbsorption, bool recordInteractions = false,
        double exitPortSemiDiameter = double.PositiveInfinity);

    protected static bool HitsExit(IntersectionResult hit, double radius) => hit.IsHit && hit.Distance >= 0
        && hit.Point.X * hit.Point.X + hit.Point.Y * hit.Point.Y <= radius * radius;
}

public sealed class PolygonGroupGeometry : MixedGroupGeometry
{
    public sealed record Face(IReadOnlyList<Vector3D> Vertices, bool Absorbing, bool Reflective, int VolumeIndex = 0);
    // Opt-in bounded diagnostics only; async-local so unrelated traces are not observed.
    // No observer means no candidate/event allocation and identical selection arithmetic.
    private static readonly AsyncLocal<Action<object>?> DiagnosticObserverSlot = new();
    internal static Action<object>? DiagnosticObserver
    {
        get => DiagnosticObserverSlot.Value;
        set => DiagnosticObserverSlot.Value = value;
    }
    private readonly IReadOnlyList<Face> _sharedMirrors;
    public override string Kind => "polygon_group";
    public override IReadOnlyList<Face> Faces { get; }
    public override IReadOnlyList<IMaterial> VolumeMaterials { get; }
    public PolygonGroupGeometry(IReadOnlyList<Face> faces, IMaterial volumeMaterial) : this(faces, [volumeMaterial]) { }

    public PolygonGroupGeometry(IReadOnlyList<Face> faces, IReadOnlyList<IMaterial> volumeMaterials)
    {
        if (volumeMaterials.Count == 0 || faces.Any(f => (uint)f.VolumeIndex >= volumeMaterials.Count))
            throw new ArgumentException("Missing polygon volume material.");
        if (faces.Count is < 4 or > 8192 || faces.Any(f => f.Vertices.Count is < 3 or > 4
                || f.Vertices.Any(v => !double.IsFinite(v.X) || !double.IsFinite(v.Y) || !double.IsFinite(v.Z))))
            throw new ArgumentException("Polygon group requires bounded triangular/quadrilateral faces.");
        // POB rectangles are two triangles, including the small crease when
        // decimal vertices are not exactly coplanar. Do not flatten that crease.
        var triangles = faces.SelectMany(f => f.Vertices.Count == 4
            ? new[] { f with { Vertices = [f.Vertices[0], f.Vertices[1], f.Vertices[2]] },
                f with { Vertices = [f.Vertices[0], f.Vertices[2], f.Vertices[3]] } }
            : new[] { f }).ToArray();
        if (triangles.Length > 8192) throw new ArgumentException("Polygon triangle budget exceeded.");
        foreach (var triangle in triangles)
        {
            var a = triangle.Vertices[1] - triangle.Vertices[0]; var b = triangle.Vertices[2] - triangle.Vertices[0];
            var normal = new Vector3D(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
            if (!double.IsFinite(normal.Length) || normal.Length <= 1e-14 * a.Length * b.Length)
                throw new ArgumentException("Polygon volume contains a degenerate triangle.");
        }
        Faces = Array.AsReadOnly(triangles.Select(f => f with { Vertices = Array.AsReadOnly(f.Vertices.ToArray()) }).ToArray());
        _sharedMirrors = Faces.Where(f => f.Reflective).GroupBy(f =>
        {
            var v = f.Vertices.OrderBy(p => p.X).ThenBy(p => p.Y).ThenBy(p => p.Z).ToArray();
            return (f.VolumeIndex, v[0], v[1], v[2]);
        }).Where(g => g.Count() > 1).Select(g => g.First()).ToArray();
        VolumeMaterials = Array.AsReadOnly(volumeMaterials.Select(m => m.Clone()).ToArray());
    }
    public override IGeometry Clone() => new PolygonGroupGeometry(Faces, VolumeMaterials);

    internal override SurfaceRayTraceStateResult Trace(OpticalSurface port, RayState input,
        IMaterial ambient, double cumulativePath, double cumulativeOpd, bool ignoreAbsorption, bool recordInteractions = false, double exitPortSemiDiameter = double.PositiveInfinity)
    {
        if (input.PolarizationMatrix is not null)
            throw new NotSupportedException("Polygon-group coherent polarization transport is not implemented.");
        var frame = port.CoordinateSystem;
        var ray = input with { Origin = frame.ToLocalPoint(input.Origin), Direction = frame.ToLocalDirection(input.Direction) };
        var currentMaterial = ambient;
        var path = cumulativePath;
        var opd = cumulativeOpd;
        var occupied = new bool[VolumeMaterials.Count];
        var inside = false;
        var observer = DiagnosticObserver;
        var interactions = recordInteractions ? new List<CompoundRayInteraction>() : null;
        static double[] Coordinates(Vector3D v) => [v.X, v.Y, v.Z];
        for (var interaction = 0; interaction < 128; interaction++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var portHit = new PlaneGeometry().DistanceToIntersection(ray.Origin, ray.Direction);
            Face? selected = null;
            var selectedNormal = Vector3D.Zero;
            var nearest = double.PositiveInfinity;
            var candidates = observer is null ? null : new List<object>();
            var faceId = 0;
            foreach (var face in Faces)
            {
                var hit = new PolygonFaceGeometry(face.Vertices).DistanceToIntersection(ray.Origin, ray.Direction);
                candidates?.Add(new
                {
                    faceId,
                    status = hit.Status.ToString(),
                    distance = hit.IsHit ? (double?)hit.Distance : null,
                    point = hit.IsHit ? Coordinates(hit.Point) : null,
                    normal = hit.IsHit ? Coordinates(hit.Normal) : null,
                    eligible = hit.IsHit && hit.Distance > 1e-8
                });
                faceId++;
                // Resolve only roundoff-close distances on a shared, nearly
                // coplanar diagonal by record order. Retain the chosen plane's
                // actual normal; a decimal-vertex crease is never flattened.
                var adjacentQuad = selected is not null && selected.Vertices[0] == face.Vertices[0]
                    && selected.Vertices[2] == face.Vertices[1]
                    && selected.Absorbing == face.Absorbing && selected.Reflective == face.Reflective
                    && Math.Abs(selectedNormal.X * hit.Normal.X + selectedNormal.Y * hit.Normal.Y + selectedNormal.Z * hit.Normal.Z)
                        >= 1 - 64 * (Math.BitIncrement(1d) - 1);
                var tie = adjacentQuad && Math.Abs(hit.Distance - nearest) <= 8 * Math.Abs(Math.BitIncrement(nearest) - nearest);
                if (hit.IsHit && hit.Distance > 1e-8 && hit.Distance < nearest && !tie)
                { nearest = hit.Distance; selected = face; selectedNormal = hit.Normal; }
            }
            if (!inside && HitsExit(portHit, exitPortSemiDiameter) && portHit.Distance < nearest)
            {
                observer?.Invoke(new
                {
                    kind = "port",
                    interaction,
                    inside,
                    candidates,
                    origin = Coordinates(ray.Origin),
                    direction = Coordinates(ray.Direction),
                    distance = portHit.Distance,
                    point = Coordinates(portHit.Point)
                });
                var exit = new OpticalSurface { Geometry = new PlaneGeometry(), CoordinateSystem = CoordinateSystem.Global };
                var end = exit.TraceRayState(ray, currentMaterial, ambient, path, opd, ignorePhysicalAperture: true,
                    ignoreMaterialAbsorption: ignoreAbsorption);
                var globalRay = end.Ray with { Origin = frame.ToGlobalPoint(end.Ray.Origin), Direction = frame.ToGlobalDirection(end.Ray.Direction) };
                var sample = end.Sample with
                {
                    SurfaceNumber = port.Number,
                    SurfaceLabel = port.Label,
                    Position = globalRay.Origin,
                    Direction = globalRay.Direction,
                    IncidentDirection = end.Sample.IncidentDirection is { } incoming ? frame.ToGlobalDirection(incoming) : null,
                    SegmentLength = end.CumulativePathLength - cumulativePath,
                    SegmentOpticalPathLength = end.CumulativeOpticalPathLength - cumulativeOpd
                };
                return end with { Ray = globalRay, Sample = sample with { CompoundInteractions = interactions?.AsReadOnly() } };
            }
            if (selected is null)
            {
                observer?.Invoke(new
                {
                    kind = "miss",
                    interaction,
                    inside,
                    candidates,
                    origin = Coordinates(ray.Origin),
                    direction = Coordinates(ray.Direction)
                });
                break;
            }
            // A grazing ray arriving at a shared internal mirror edge has no unique incident volume.
            // Remote coplanar mirrors and ordinary internal quad diagonals do not participate.
            if (_sharedMirrors.Count > 0 && _sharedMirrors.Any(f => f.VolumeIndex == selected.VolumeIndex
                && new PolygonFaceGeometry(f.Vertices).ContainsGrazingPoint(ray.Origin + ray.Direction * nearest, ray.Direction)))
                break;
            var surface = new OpticalSurface
            {
                Geometry = new PolygonFaceGeometry(selected.Vertices),
                CoordinateSystem = CoordinateSystem.Global,
                IsReflective = selected.Reflective
            };
            if (selected.Absorbing)
            {
                interactions?.Add(new(Faces.ToList().IndexOf(selected), frame.ToGlobalPoint(ray.Origin + ray.Direction * nearest),
                    frame.ToGlobalDirection(ray.Direction), null));
                break;
            }
            // At an overlap the later NSC object takes precedence.
            var volume = selected.VolumeIndex;
            occupied[volume] = !occupied[volume];
            var outgoingVolume = Array.LastIndexOf(occupied, true);
            var next = outgoingVolume < 0 ? ambient : VolumeMaterials[outgoingVolume];
            var result = surface.TraceRayState(ray, currentMaterial, next, path, opd,
                ignorePhysicalAperture: true, ignoreMaterialAbsorption: ignoreAbsorption);
            if (interactions is not null)
                interactions.Add(new(Enumerable.Range(0, Faces.Count).First(i => ReferenceEquals(Faces[i], selected)),
                    frame.ToGlobalPoint(result.Ray.Origin), frame.ToGlobalDirection(result.Ray.Direction), result.Sample.InteractionKind));
            observer?.Invoke(new
            {
                kind = "face",
                interaction,
                inside,
                candidates,
                faceId = Enumerable.Range(0, Faces.Count).First(i => ReferenceEquals(Faces[i], selected)),
                distance = nearest,
                origin = Coordinates(ray.Origin),
                direction = Coordinates(ray.Direction),
                point = Coordinates(result.Ray.Origin),
                outgoing = Coordinates(result.Ray.Direction),
                normal = Coordinates(surface.Geometry.SurfaceNormal(result.Ray.Origin)),
                interactionKind = result.Sample.InteractionKind.ToString(),
                refractiveIndexBefore = currentMaterial.RefractiveIndex(ray.WavelengthNanometers),
                refractiveIndexAfter = result.OutgoingMaterial.RefractiveIndex(ray.WavelengthNanometers),
                result.StopTracing,
                result.Sample.Vignetted,
                result.Sample.Intensity
            });
            if (result.StopTracing) break;
            if (result.Sample.InteractionKind == OpticalSystemDesign.Core.Interactions.RayInteractionKind.Transmitted)
                inside = outgoingVolume >= 0;
            else
                occupied[volume] = !occupied[volume];
            ray = result.Ray;
            currentMaterial = result.OutgoingMaterial;
            path = result.CumulativePathLength;
            opd = result.CumulativeOpticalPathLength;
        }
        var missed = input with { Intensity = 0 };
        return new SurfaceRayTraceStateResult(missed,
            new RayTraceSampleValue(port.Number, port.Label, input.Origin, input.Direction, 0, true,
                CumulativePathLength: path, CumulativeOpticalPathLength: opd)
            { CompoundInteractions = interactions?.AsReadOnly() },
            ambient.RefractiveIndex(input.WavelengthNanometers), ambient, null, path, opd, true);
    }
}

internal sealed class PolygonFaceGeometry(IReadOnlyList<Vector3D> vertices) : IGeometry
{
    private const double EdgeDistanceToleranceMillimeters = 1e-8;
    public string Kind => "polygon_face";
    public double Sag(double x, double y) => throw new NotSupportedException();
    public IGeometry Clone() => new PolygonFaceGeometry(vertices.ToArray());
    public Vector3D SurfaceNormal(Vector3D point)
    {
        var a = vertices[1] - vertices[0]; var b = vertices[2] - vertices[0];
        var n = Cross(a, b); return n * (1 / n.Length);
    }
    internal bool ContainsGrazingPoint(Vector3D point, Vector3D direction)
    {
        var normal = SurfaceNormal(vertices[0]);
        var tolerance = 32 * (Math.BitIncrement(1d) - 1);
        var scale = Math.Max(1, Math.Max(point.Length, vertices[0].Length));
        if (Math.Abs(Dot(direction, normal)) > tolerance || Math.Abs(Dot(point - vertices[0], normal)) > tolerance * scale) return false;
        for (var i = 0; i < vertices.Count; i++)
        {
            var edge = vertices[(i + 1) % vertices.Count] - vertices[i];
            if (Dot(Cross(edge, point - vertices[i]), normal) < -tolerance * scale * edge.Length) return false;
        }
        return true;
    }

    public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction)
    {
        var normal = SurfaceNormal(vertices[0]);
        var denominator = Dot(normal, direction);
        if (Math.Abs(denominator) < 1e-15) return IntersectionResult.Failure(IntersectionStatus.NoRoot);
        var distance = Dot(normal, vertices[0] - origin) / denominator;
        if (distance < 0) return IntersectionResult.Failure(IntersectionStatus.NoRoot);
        var point = origin + direction * distance;
        for (var i = 0; i < vertices.Count; i++)
        {
            var edge = vertices[(i + 1) % vertices.Count] - vertices[i];
            var side = Dot(Cross(edge, point - vertices[i]), normal);
            // Cross(edge, displacement) has area units. Scale its tolerance by
            // edge length so the inclusion band is a physical distance.
            if (side < -EdgeDistanceToleranceMillimeters * edge.Length) return IntersectionResult.Failure(IntersectionStatus.NoRoot);
        }
        return new IntersectionResult(IntersectionStatus.Success, distance, point, normal, 0, 0, 1);
    }
    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
