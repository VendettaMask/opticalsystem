using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Geometries;

/// <summary>Sequential exit port into a bounded scene expressed in the entrance port frame.</summary>
public sealed class NonSequentialGroupGeometry : MixedGroupGeometry
{
    private readonly NonSequentialDocument _document;
    private readonly NonSequentialDocumentTracer.IntersectionScene _scene;
    private readonly Lazy<IReadOnlyList<PolygonGroupGeometry.Face>> _display;

    internal IReadOnlyDictionary<Guid, IInteractionModel> FrontDiffractions { get; }
    internal IGeometry Entrance { get; }
    internal double BackPropagation { get; }
    internal double Glue { get; }
    public bool ReverseRays { get; }

    // The sequential LMN convention changes sign at each reversing NSC exit.
    // Transport and layout always retain the true direction of propagation.
    public static Vector3D SequentialDirection(IReadOnlyList<OpticalSurface> surfaces, int through, Vector3D physical)
    {
        foreach (var surface in surfaces)
        {
            if (surface.Number > through) break;
            if (surface.Geometry is NonSequentialGroupGeometry { ReverseRays: true }) physical = -physical;
        }
        return physical;
    }
    public CoordinateSystem Exit { get; }
    internal bool HasUniformPlaneInterfaces => Entrance is PlaneGeometry
        && _document.Objects is [{ Parameters: StandardLensParameters { FrontRadiusMillimeters: 0, BackRadiusMillimeters: 0, Fresnel: null, Toroid: null } }]
        && FrontDiffractions.Values.All(d => d is RuledGratingInteractionModel);
    public override string Kind => "nsc_group";
    public override IReadOnlyList<IMaterial> VolumeMaterials { get; }
    public override IReadOnlyList<PolygonGroupGeometry.Face> Faces => _display.Value;
    internal NonSequentialDocument CopyScene() => _document.Clone();

    public NonSequentialGroupGeometry(NonSequentialDocument document, CoordinateSystem exit, IReadOnlyList<IMaterial> materials,
        IGeometry? entrance = null, double backPropagation = 0, double glue = 1e-6, IReadOnlyDictionary<Guid, IInteractionModel>? frontDiffractions = null, bool reverseRays = false)
    {
        if (document.Objects.Any(o => o.Parameters.IdealCoatings is not null || o.Parameters.Grating is not null || o.Parameters is MemsMirrorParameters or LensArrayParameters or BooleanSolidParameters
            || o.Parameters is StandardLensParameters l && (l.InnerRadiusMillimeters > 0 || l.Behavior != NonSequentialSurfaceBehavior.Refractive || l.MaterialSourceId.HasValue)))
            throw new NotSupportedException("逐面理想膜目前通过纯非序列追迹执行；混合端口传播尚未支持该交互。");
        FrontDiffractions = frontDiffractions?.ToDictionary(p => p.Key, p => p.Value.Clone()) ?? [];
        Entrance = entrance?.Clone() ?? new PlaneGeometry();
        if (!double.IsFinite(backPropagation) || backPropagation < 0 || !double.IsFinite(glue) || glue <= 0)
            throw new InvalidDataException("Invalid entrance back propagation or glue distance.");
        BackPropagation = backPropagation;
        Glue = glue;
        ReverseRays = reverseRays;
        _document = document.Clone();
        Exit = exit;
        if (document.Objects.Count == 0 || materials.Count != document.Objects.Count)
            throw new InvalidDataException("The port scene requires a material for every object.");
        VolumeMaterials = Array.AsReadOnly(materials.Select(m => m.Clone()).ToArray());
        _scene = NonSequentialDocumentTracer.CompileIntersections(_document);
        _display = new(() => _document.Objects.SelectMany((o, i) =>
            NonSequentialDisplayGeometry.LocalFaces(_document, o).Select(vertices => new PolygonGroupGeometry.Face(
                vertices.Select(v => Exit.ToLocalPoint(_document.ToWorldPoint(o.Id, v))).ToArray(), false, false, i))).ToArray());
    }

    public override IGeometry Clone() => new NonSequentialGroupGeometry(_document, Exit, VolumeMaterials, Entrance, BackPropagation, Glue, FrontDiffractions, ReverseRays);

    internal override SurfaceRayTraceStateResult Trace(OpticalSurface port, RayState input, IMaterial ambient,
        double cumulativePath, double cumulativeOpd, bool ignoreAbsorption, bool recordInteractions = false, double exitPortSemiDiameter = double.PositiveInfinity)
    {
        if (input.PolarizationMatrix.HasValue)
            throw new NotSupportedException("Coherent polarized mixed-mode tracing is unavailable.");
        var frame = port.CoordinateSystem;
        Vector3D World(Vector3D p) => frame.ToGlobalPoint(Exit.ToLocalPoint(p));
        Vector3D Direction(Vector3D p) => frame.ToGlobalDirection(Exit.ToLocalDirection(p));
        var ray = input with
        {
            Origin = Exit.ToGlobalPoint(frame.ToLocalPoint(input.Origin)),
            Direction = Exit.ToGlobalDirection(frame.ToLocalDirection(input.Direction))
        };
        // The sequential gap to the entrance may be virtual (negative thickness).
        // Only propagation after crossing the entrance is a forward nearest-hit search.
        var background = port.MaterialAfter;
        var entry = new OpticalSurface { Geometry = Entrance }.TraceRayState(ray, ambient, background,
            cumulativePath, cumulativeOpd, ignorePhysicalAperture: true, useObjectConeIntersection: true,
            allowVirtualIntersection: true, ignoreMaterialAbsorption: ignoreAbsorption);
        if (entry.StopTracing) throw new InvalidOperationException("The incoming ray is parallel to the NSC entrance port.");
        ray = entry.Ray;
        var path = entry.CumulativePathLength;
        var opd = entry.CumulativeOpticalPathLength;
        var medium = entry.OutgoingMaterial;
        // Search immediately upstream on the first step to resolve a solid whose
        // face coincides with the entry. The numerical search offset adds no OPL.
        if (BackPropagation > 0)
        {
            ray = ray with { Origin = ray.Origin - ray.Direction * BackPropagation };
            path -= BackPropagation;
            opd -= BackPropagation * medium.RefractiveIndex(ray.WavelengthNanometers);
        }
        var inside = new SortedSet<int>();
        var events = recordInteractions ? new List<CompoundRayInteraction>() : null;
        events?.Add(new(-1, World(ray.Origin), Direction(ray.Direction), null));
        var limit = Math.Min(_document.TraceSettings.MaximumSegmentsPerRay, _document.TraceSettings.MaximumIntersectionsPerRay ?? int.MaxValue);
        for (var i = 0; i <= limit; i++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var probe = ray.ToRealRay();
            if (i == 0) probe = probe with { Origin = ray.Origin - ray.Direction * (2 * Math.Max(Glue, 1e-7)) };
            var contacts = _scene.NextBoundaries(probe, Glue);
            var hit = contacts.FirstOrDefault();
            if (hit is not null && i == 0)
                hit = hit with { DistanceMillimeters = Math.Max(0, hit.DistanceMillimeters - 2 * Math.Max(Glue, 1e-7)) };
            var toExit = new PlaneGeometry().DistanceToIntersection(Exit.ToLocalPoint(ray.Origin), Exit.ToLocalDirection(ray.Direction));
            if (inside.Count == 0 && HitsExit(toExit, exitPortSemiDiameter) && (hit is null || toExit.Distance < hit.DistanceMillimeters))
            {
                var plane = new OpticalSurface { CoordinateSystem = Exit, Geometry = new PlaneGeometry() };
                var end = plane.TraceRayState(ray, medium, background, path, opd, ignorePhysicalAperture: true, ignoreMaterialAbsorption: ignoreAbsorption);
                // OPTH references the two glue-distance search offsets on opposite
                // sides of a reversing exit. Geometric length and intercepts stay physical.
                var referencePath = ReverseRays ? 4 * Glue * background.RefractiveIndex(ray.WavelengthNanometers) : 0;
                var global = end.Ray with
                {
                    Origin = World(end.Ray.Origin),
                    Direction = Direction(end.Ray.Direction),
                    OpticalPathDifference = end.Ray.OpticalPathDifference + referencePath
                };
                return end with
                {
                    Ray = global,
                    Sample = end.Sample with
                    {
                        SurfaceNumber = port.Number,
                        SurfaceLabel = port.Label,
                        Position = global.Origin,
                        Direction = global.Direction,
                        IncidentDirection = Direction(ray.Direction),
                        PhaseInclusiveOpticalPathLength = global.OpticalPathDifference,
                        CompoundInteractions = events?.AsReadOnly(),
                        SegmentLength = end.CumulativePathLength - cumulativePath,
                        SegmentOpticalPathLength = end.CumulativeOpticalPathLength - cumulativeOpd
                    }
                };
            }
            if (hit is null || i == limit) break;
            var index = _document.IndexOf(hit.ObjectId);
            var item = _document.Objects[index];
            if (hit.UndefinedNormal)
            {
                events?.Add(new(index, World(hit.Position), Direction(ray.Direction), null));
                break;
            }
            var behavior = hit.FacetInteraction switch
            {
                MeshFacetInteraction.Absorb => NonSequentialSurfaceBehavior.Absorbing,
                MeshFacetInteraction.Reflect => NonSequentialSurfaceBehavior.Reflective,
                _ => NonSequentialDocumentTracer.Behavior(item)
            };
            if (behavior == NonSequentialSurfaceBehavior.Absorbing)
            {
                events?.Add(new(index, World(hit.Position), Direction(ray.Direction), null));
                break;
            }
            var nextInside = new SortedSet<int>(inside);
            foreach (var contact in contacts)
            {
                var slot = _document.IndexOf(contact.ObjectId);
                if (!contact.IsSolid || NonSequentialDocumentTracer.Behavior(_document.Objects[slot]) != NonSequentialSurfaceBehavior.Refractive) continue;
                if (contact.Entering) nextInside.Add(slot);
                else nextInside.Remove(slot);
            }
            var destination = nextInside.Count > 0 ? VolumeMaterials[nextInside.Max] : background;
            var surface = new OpticalSurface { Geometry = new Boundary(hit), IsReflective = behavior == NonSequentialSurfaceBehavior.Reflective };
            SurfaceRayTraceStateResult result;
            // A lower-priority boundary wholly covered by another solid changes
            // the occupancy stack but exposes no optical interface.
            bool exposed = inside.Count == 0 || nextInside.Count == 0 || Math.Min(inside.Max, nextInside.Max) <= index;
            if (exposed && hit.FaceNumber == 1 && FrontDiffractions.TryGetValue(item.Id, out var diffraction)
                && item.Parameters is StandardLensParameters lens)
            {
                var local = ray with { Origin = _document.ToLocalPoint(item.Id, ray.Origin), Direction = _document.ToLocalDirection(item.Id, ray.Direction) };
                surface.Geometry = lens.FrontRadiusMillimeters == 0 ? new PlaneGeometry() : new StandardGeometry(lens.FrontRadiusMillimeters, lens.FrontConic);
                surface.InteractionModel = diffraction;
                result = surface.TraceRayState(local, medium, destination, path, opd, ignorePhysicalAperture: true, ignoreMaterialAbsorption: ignoreAbsorption);
                result = result with
                {
                    Ray = result.Ray with
                    {
                        Origin = _document.ToWorldPoint(item.Id, result.Ray.Origin),
                        Direction = _document.ToWorldDirection(item.Id, result.Ray.Direction)
                    }
                };
            }
            else result = surface.TraceRayState(ray, medium, destination, path, opd, ignorePhysicalAperture: true, ignoreMaterialAbsorption: ignoreAbsorption);
            events?.Add(new(index, World(result.Ray.Origin), Direction(result.Ray.Direction), result.Sample.InteractionKind));
            path = result.CumulativePathLength;
            opd = result.CumulativeOpticalPathLength;
            if (result.StopTracing) break;
            if (result.Sample.InteractionKind == RayInteractionKind.Transmitted) inside = nextInside;
            ray = result.Ray;
            medium = result.OutgoingMaterial;
        }
        return new(input with { Intensity = 0 }, new RayTraceSampleValue(port.Number, port.Label, input.Origin, input.Direction, 0, true,
            CumulativePathLength: path, CumulativeOpticalPathLength: opd)
        { CompoundInteractions = events?.AsReadOnly() },
            ambient.RefractiveIndex(input.WavelengthNanometers), ambient, null, path, opd, true);
    }

    // The NSC intersection engine has already solved the physical boundary and its normal.
    private sealed class Boundary(NonSequentialSceneIntersection hit) : IGeometry
    {
        public string Kind => "nsc_intersection";
        public double Sag(double x, double y) => hit.Position.Z;
        public Vector3D SurfaceNormal(Vector3D point) => hit.Normal;
        public IntersectionResult DistanceToIntersection(Vector3D origin, Vector3D direction) =>
            new(IntersectionStatus.Success, hit.DistanceMillimeters, hit.Position, hit.Normal, 0, 0, 1);
        public IGeometry Clone() => new Boundary(hit);
    }
}
