using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectOpticalAssembly(Vector3D origin, Vector3D direction, OpticalAssemblyParameters group, int departedFace, double launchOffset)
    {
        if (group.BoundaryModel is { } model)
        {
            var hit = model.Intersect(origin, direction, group);
            return hit is { } h ? new(h.Point, h.Normal, h.FaceNumber, Dot(direction, h.Normal) < 0, true) : null;
        }
        var faces = group.Interfaces; double best = double.PositiveInfinity; LocalHit? result = null;
        for (int i = 0; i < faces.Count; i++)
        {
            if ((i & 31) == 0) Services.ComputationCancellation.ThrowIfCancellationRequested();
            var f = faces[i]; var localOrigin = origin - new Vector3D(0, 0, f.VertexZMillimeters);
            var capRadius = f.CapRadius;
            if (f.FlatLandStartMillimeters.HasValue && direction.Z != 0)
            {
                // The ground annulus is a real, opaque boundary on either side.
                // Compare both roots: an oblique ray can cross the cap as well.
                var t = (f.EdgeZ - origin.Z) / direction.Z;
                if (t > 0 && t < best)
                {
                    var p = origin + direction * t;
                    var r2 = p.X * p.X + p.Y * p.Y;
                    if (r2 > capRadius * capRadius && r2 <= f.MechanicalSemiDiameterMillimeters * f.MechanicalSemiDiameterMillimeters)
                    {
                        var n = new Vector3D(0, 0, i == 0 ? -1 : 1);
                        best = t;
                        result = new(p, n, i + 1, Dot(direction, n) < 0, true);
                    }
                }
            }
            Geometries.IntersectionResult hit;
            if (group.Mounted is { } mounted && f.Geometry is Geometries.EvenAsphereGeometry or Geometries.OddAsphereGeometry)
                hit = mounted.Profiles[i].Domain.Intersect(localOrigin, direction);
            else if (departedFace == i + 1)
            {
                // The preceding endpoint is a known root on this exact conic.
                // Factor it out before subtracting the launch offset. A second
                // physical intersection is still possible at grazing incidence.
                if (f.Geometry is not Geometries.StandardGeometry cap || !double.IsFinite(cap.Radius) || Math.Abs(cap.Radius) < 1e-12) continue;
                var k = 1 + cap.Conic;
                var a = direction.X * direction.X + direction.Y * direction.Y + k * direction.Z * direction.Z;
                var b = 2 * (localOrigin.X * direction.X + localOrigin.Y * direction.Y + (k * localOrigin.Z - cap.Radius) * direction.Z);
                // b at the displaced origin differs by 2*a*launchOffset.
                var distance = -b / a + launchOffset;
                if (Math.Abs(a) < 1e-15 || !(distance > 0 && distance < best)) continue;
                hit = Geometries.GeometryIntersectionSolver.CreateVerifiedResult(localOrigin, direction, distance,
                    new Geometries.RotationalSurfaceEquation { Kind = 1, Radius = cap.Radius, Conic = cap.Conic }, 0);
            }
            else hit = f.Geometry.DistanceToIntersection(localOrigin, direction);
            // An oblique line can cross the vertex branch twice. The first
            // root may be on the continuation outside the finite glass, or
            // be the launch point rounded to zero after a reflection.
            if (departedFace != i + 1 && hit.IsHit && (hit.Distance <= 0 || hit.Point.X * hit.Point.X + hit.Point.Y * hit.Point.Y >
                capRadius * capRadius)
                && f.Geometry is Geometries.StandardGeometry g && double.IsFinite(g.Radius) && Math.Abs(g.Radius) >= 1e-12)
            {
                var k = 1 + g.Conic;
                var a = direction.X * direction.X + direction.Y * direction.Y + k * direction.Z * direction.Z;
                var b = 2 * (localOrigin.X * direction.X + localOrigin.Y * direction.Y + (k * localOrigin.Z - g.Radius) * direction.Z);
                var c = localOrigin.X * localOrigin.X + localOrigin.Y * localOrigin.Y + localOrigin.Z * (k * localOrigin.Z - 2 * g.Radius);
                var disc = b * b - 4 * a * c;
                if (disc > 0 && Math.Abs(a) >= 1e-15)
                {
                    var roots = StandardIntersectionValidation.StableQuadraticRoots(a, b, c, Math.Sqrt(disc));
                    var far = Math.Max(roots.First, roots.Second);
                    if (far > hit.Distance && far < best && far > 0)
                        hit = Geometries.GeometryIntersectionSolver.CreateVerifiedResult(localOrigin, direction, far,
                            new Geometries.RotationalSurfaceEquation { Kind = 1, Radius = g.Radius, Conic = g.Conic }, 0);
                }
            }
            if (!hit.IsHit || hit.Distance <= 0 || hit.Distance >= best) continue;
            var point = origin + direction * hit.Distance;
            if (point.X * point.X + point.Y * point.Y > capRadius * capRadius) continue;
            best = hit.Distance; var oriented = hit.Normal.Z < 0 ? -hit.Normal : hit.Normal; var normal = i == 0 ? -oriented : oriented;
            result = new(point, normal, i + 1, Dot(direction, normal) < 0, true);
        }
        for (int i = 0; i < faces.Count - 1; i++)
        {
            if (group.IsAmbientRegion(i)) continue;
            var a = faces[i]; var b = faces[i + 1]; var z0 = a.EdgeZ; var z1 = b.EdgeZ;
            var slope = (b.MechanicalSemiDiameterMillimeters - a.MechanicalSemiDiameterMillimeters) / (z1 - z0);
            var radius = a.MechanicalSemiDiameterMillimeters + slope * (origin.Z - z0);
            var rimA = direction.X * direction.X + direction.Y * direction.Y - slope * slope * direction.Z * direction.Z;
            var rimB = 2 * (origin.X * direction.X + origin.Y * direction.Y - radius * slope * direction.Z);
            var roots = departedFace == faces.Count + i + 1
                ? Math.Abs(rimA) < 1e-15 ? Array.Empty<double>() : new[] { -rimB / rimA + launchOffset }
                : Quadratic(rimA, rimB, origin.X * origin.X + origin.Y * origin.Y - radius * radius);
            foreach (var t in roots)
            {
                if (t <= 0 || t >= best) continue; var p = origin + direction * t; if (p.Z < z0 || p.Z > z1) continue;
                var r = Math.Sqrt(p.X * p.X + p.Y * p.Y); if (r == 0) continue;
                var normal = Normalize(new(p.X / r, p.Y / r, -slope)); best = t; result = new(p, normal, faces.Count + i + 1, Dot(direction, normal) < 0, true);
            }
        }
        return result;
    }

    private sealed record AssemblyBoundary(IMaterial Incident, IMaterial Destination, ICoatingModel Coating, bool Reverse, bool Clipped);
    private static AssemblyBoundary ResolveAssemblyBoundary(OpticalAssemblyParameters group, SceneHit hit)
    {
        var index = hit.FaceNumber - 1;
        if (index < group.Interfaces.Count)
        {
            var face = group.Interfaces[index]; var p = face.Frame?.ToSurfacePoint(hit.LocalPoint) ?? hit.LocalPoint - new Vector3D(0, 0, face.VertexZMillimeters);
            bool land = face.FlatLandStartMillimeters is double cap &&
                hit.LocalPoint.X * hit.LocalPoint.X + hit.LocalPoint.Y * hit.LocalPoint.Y > cap * cap;
            var oriented = land ? new Vector3D(0, 0, 1) : face.Geometry.SurfaceNormal(p);
            if (oriented.Z < 0) oriented = -oriented;
            var direction = face.Frame?.ToSurfaceDirection(hit.LocalDirection) ?? hit.LocalDirection;
            var forward = Dot(direction, oriented) > 0;
            return new(forward ? face.Before : face.After, forward ? face.After : face.Before, face.Film, !forward,
                land || !face.PassesAperture(p));
        }
        var material = group.Interfaces[index - group.Interfaces.Count].After;
        return hit.Entering ? new(group.Ambient, material, new NoneCoatingModel(), false, false) : new(material, group.Ambient, new NoneCoatingModel(), false, false);
    }

    private static (Vector3D Reflection, Vector3D Transmission, double R, double T, bool Tir) AssemblyOptics(
        RealRay ray, Vector3D normal, AssemblyBoundary boundary)
    {
        var wave = ray.WavelengthNanometers; var n1 = boundary.Incident.RefractiveIndex(wave); var n2 = boundary.Destination.RefractiveIndex(wave);
        var k1 = boundary.Incident.ExtinctionCoefficient(wave); var k2 = boundary.Destination.ExtinctionCoefficient(wave);
        if (!double.IsFinite(n1) || !double.IsFinite(n2) || n1 <= 0 || n2 <= 0 || !double.IsFinite(k1) || !double.IsFinite(k2) || k1 < 0 || k2 < 0) throw new InvalidDataException("复合镜组材料 n/k 无效。");
        if (k1 / n1 > 1e-6 || k2 / n2 > 1e-6) throw new NotSupportedException("复合镜组实光线方向仅支持透明/弱吸收体介质（k/n≤1e-6）。");
        var context = new SurfaceInteractionContext(normal, n1, n2, wave, false, IncidentDirection: ray.Direction, ExtinctionCoefficientBefore: k1, ExtinctionCoefficientAfter: k2);
        var transmitted = new RefractiveReflectiveInteractionModel().Interact(ray, context);
        var reflected = new RefractiveReflectiveInteractionModel(true).Interact(ray, context with { IsReflective = true });
        var tir = transmitted.Kind == RayInteractionKind.TotalInternalReflection;
        double r, t;
        if (boundary.Coating is NoneCoatingModel)
        {
            var cosine = Math.Clamp(Math.Abs(Dot(ray.Direction, normal)), 1e-15, 1);
            var coefficients = FresnelPower.EvaluateHomogeneousPower(new(n1, k1), new(n2, k2), cosine);
            r = (coefficients.ReflectionS.Magnitude * coefficients.ReflectionS.Magnitude + coefficients.ReflectionP.Magnitude * coefficients.ReflectionP.Magnitude) / 2;
            t = tir ? 0 : (coefficients.TransmissionS.Magnitude * coefficients.TransmissionS.Magnitude + coefficients.TransmissionP.Magnitude * coefficients.TransmissionP.Magnitude) / 2;
        }
        else
        {
            var coating = boundary.Reverse && boundary.Coating is CoherentMultilayerCoating multilayer ? new CoherentMultilayerCoating(multilayer.Layers.Reverse()) : boundary.Coating;
            var unit = ray with { Intensity = 1 }; r = coating.Apply(unit, context with { IsReflective = true }).Intensity;
            t = tir ? 0 : coating.Apply(unit, context).Intensity;
        }
        if (!double.IsFinite(r) || !double.IsFinite(t) || r < 0 || t < 0 || r + t > 1 + 1e-12) throw new InvalidDataException("逐面镀膜产生无效或非被动 R/T。");
        return (Normalize(reflected.Ray.Direction), Normalize(transmitted.Ray.Direction), r, t, tir);
    }

    private static double AssemblyOffset(SceneHit hit) => 64 * 2.2204460492503131e-16 * Math.Max(1, Math.Max(hit.WorldPoint.Length, ((OpticalAssemblyParameters)hit.Item.Parameters).MaximumRadius));
}
