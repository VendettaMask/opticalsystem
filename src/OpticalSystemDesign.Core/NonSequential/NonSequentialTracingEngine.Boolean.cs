using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record BooleanBoundary(double Distance, int Parent, SceneHit Hit);

    // A Boolean face keeps its physical object/face identity in ray records, while its
    // optical properties and groove coordinates come from the contributing template.
    private readonly record struct OpticalSurfaceHit(SceneHit Hit, NonSequentialObjectDefinition Owner,
        int FaceNumber, BooleanSolidParameters? Boolean)
    {
        internal Vector3D Point(NonSequentialDocument document) => Boolean is null ? Hit.LocalPoint
            : document.ToLocalPoint(Owner.Id, document.ToWorldPoint(Boolean.FrameId, Hit.LocalPoint));
        internal Vector3D IncidentDirection(NonSequentialDocument document) => Boolean is null ? Hit.LocalDirection
            : Normalize(document.ToLocalDirection(Owner.Id, document.ToWorldDirection(Boolean.FrameId, Hit.LocalDirection)));
        internal Vector3D LocalDirection(NonSequentialDocument document, Vector3D world) => Boolean is null
            ? document.ToLocalDirection(Owner.Id, world)
            : document.ToLocalDirection(Owner.Id, document.ToWorldDirection(Boolean.FrameId,
                document.ToLocalDirection(Hit.Item.Id, world)));
        internal Vector3D WorldDirection(NonSequentialDocument document, Vector3D local) => Boolean is null
            ? document.ToWorldDirection(Owner.Id, local)
            : document.ToWorldDirection(Hit.Item.Id, document.ToLocalDirection(Boolean.FrameId,
                document.ToWorldDirection(Owner.Id, local)));
    }

    private static OpticalSurfaceHit ResolveOpticalSurface(NonSequentialDocument document, SceneHit hit)
    {
        if (hit.Item.Parameters is not BooleanSolidParameters solid) return new(hit, hit.Item, hit.FaceNumber, null);
        var parent = hit.FaceNumber / 1_000_000;
        if ((uint)parent >= solid.ParentIds.Count) throw new InvalidDataException("组合实体面号没有对应的父对象。");
        return new(hit, document.FindObject(solid.ParentIds[parent]), hit.FaceNumber % 1_000_000, solid);
    }

    private static LocalHit? IntersectBoolean(NonSequentialDocument document, Vector3D origin, Vector3D direction, BooleanSolidParameters solid)
    {
        // The result's local frame is the frame of the first expression letter. Parent poses remain live.
        var worldOrigin = document.ToWorldPoint(solid.FrameId, origin);
        var worldDirection = Normalize(document.ToWorldDirection(solid.FrameId, direction));
        var events = new List<BooleanBoundary>();
        var inside = new bool[solid.ParentIds.Count];
        for (var parent = 0; parent < solid.ParentIds.Count; parent++)
        {
            var item = document.FindObject(solid.ParentIds[parent]);
            var probe = new RealRay(worldOrigin, worldDirection, 550); var first = true;
            // Bounded work, with the same surface separation contract as ordinary NSC tracing.
            for (var crossing = 0; ; crossing++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                if (crossing >= 256) throw new InvalidOperationException("组合实体单条光线超过 256 个父对象边界。");
                var hit = Intersect(document, item, probe); if (hit is null) break;
                var distance = Dot(hit.WorldPoint - worldOrigin, worldDirection);
                if (events.Count > 0 && distance <= 0) throw new InvalidOperationException("组合实体边界未向前推进。");
                if (Math.Abs(Dot(hit.WorldNormal, worldDirection)) > 1e-10)
                {
                    if (first) { inside[parent] = !hit.Entering; first = false; }
                    events.Add(new(distance, parent, hit));
                }
                probe = probe with { Origin = hit.WorldPoint + worldDirection * OriginOffset };
            }
        }
        events.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        Span<bool> preceding = stackalloc bool[10];
        for (var i = 0; i < events.Count;)
        {
            var before = solid.Evaluate(inside); var start = i; var distance = events[i].Distance;
            do { inside[events[i].Parent] = events[i].Hit.Entering; i++; }
            while (i < events.Count && Math.Abs(events[i].Distance - distance) <= 1e-9);
            var after = solid.Evaluate(inside);
            if (before == after) continue;
            var boundary = events[start]; var hit = boundary.Hit;
            if (i - start > 1)
            {
                // A coincident result boundary can be attributed to several templates.
                // Geometry alone cannot choose between their distinct optical responses.
                inside.CopyTo(preceding);
                for (var j = start; j < i; j++) preceding[events[j].Parent] = !events[j].Hit.Entering;
                var contributors = 0; var optical = false;
                for (var j = start; j < i; j++)
                {
                    var candidate = events[j]; var previous = preceding[candidate.Parent];
                    preceding[candidate.Parent] = inside[candidate.Parent];
                    var alone = solid.Evaluate(preceding) != before;
                    preceding[candidate.Parent] = previous;
                    var current = inside[candidate.Parent]; inside[candidate.Parent] = previous;
                    var necessary = solid.Evaluate(inside) != after; inside[candidate.Parent] = current;
                    if (!alone && !necessary) continue;
                    contributors++; boundary = candidate;
                    var properties = candidate.Hit.Item.Parameters;
                    optical |= properties.IdealCoatings?.Transmission(candidate.Hit.FaceNumber, document.TraceSettings.UsePolarization) is not null
                        || candidate.Hit.FaceNumber == 1 && properties.Grating is not null
                        || document.TraceSettings.TraceSurfaceScattering && properties.LambertianSettings?.Face(candidate.Hit.FaceNumber) is not null;
                }
                if (contributors > 1 && optical)
                    throw new NotSupportedException("重合的组合边界对应多个父面，不能唯一确定其膜层、光栅或散射属性。");
                // Preserve the established geometry choice when there is no inherited optical response.
                if (contributors == 1 && optical) hit = boundary.Hit;
                else boundary = events[start];
            }
            var normal = Normalize(document.ToLocalDirection(solid.FrameId, hit.WorldNormal));
            if ((Dot(direction, normal) < 0) != after) normal = -1 * normal;
            return new(origin + direction * distance, normal, checked(boundary.Parent * 1_000_000 + hit.FaceNumber), after, true);
        }
        return null;
    }

    internal static bool BooleanContains(NonSequentialDocument document, BooleanSolidParameters solid, Vector3D point)
    {
        var world = document.ToWorldPoint(solid.FrameId, point);
        // A non-axis-aligned probe avoids the common axial edge degeneracies of planar primitives.
        var direction = Normalize(new Vector3D(.3183098861837907, .4142135623730951, 1));
        Span<bool> inside = stackalloc bool[10];
        for (var i = 0; i < solid.ParentIds.Count; i++)
        {
            var hit = Intersect(document, document.FindObject(solid.ParentIds[i]), new(world, direction, 550));
            inside[i] = hit is { Entering: false, IsSolid: true };
        }
        return solid.Evaluate(inside);
    }

    internal static int BooleanFaceContribution(NonSequentialDocument document, BooleanSolidParameters solid, int parent, Vector3D point)
    {
        var world = document.ToWorldPoint(solid.FrameId, point);
        var direction = Normalize(new Vector3D(.3183098861837907, .4142135623730951, 1));
        Span<bool> inside = stackalloc bool[10];
        for (var i = 0; i < solid.ParentIds.Count; i++)
        {
            if (i == parent) continue;
            var hit = Intersect(document, document.FindObject(solid.ParentIds[i]), new(world, direction, 550));
            inside[i] = hit is { Entering: false, IsSolid: true };
        }
        inside[parent] = false; var outside = solid.Evaluate(inside);
        inside[parent] = true; var interior = solid.Evaluate(inside);
        return outside == interior ? 0 : interior ? 1 : -1;
    }
}
