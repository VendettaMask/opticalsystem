using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record GradientVolume(NonSequentialRadialGradient? Gradient, double CenterThicknessMillimeters,
        double SemiDiameterMillimeters, bool CylinderBlockFaceNumbers, double HalfX = 0, double HalfY = 0, StandardLensParameters? AxialLens = null,
        NonSequentialGradientPolyhedra? Polyhedra = null)
    {
        public bool IsBox => HalfX > 0;
        public double MaximumStep => Gradient?.MaximumStep ?? AxialLens!.Gradium!.MaximumStep;
        public (double Index, Vector3D Force) Sample(Vector3D point, double wavelength) =>
            Gradient?.Sample(point) ?? AxialLens!.Gradium!.Sample(point, wavelength);
    }

    private static GradientVolume? GradientElement(NonSequentialDocument document,
        NonSequentialObjectDefinition item) =>
        (item.Parameters is LensArrayParameters array ? array.Template(document).Parameters : item.Parameters)
        switch
        {
            StandardLensParameters { Gradium: not null } axial => new(null, axial.CenterThicknessMillimeters,
                axial.SemiDiameterMillimeters, false, AxialLens: axial),
            StandardLensParameters { Gradient: { } g } lens => new(g, lens.CenterThicknessMillimeters,
                lens.SemiDiameterMillimeters, lens.CylinderBlockFaceNumbers),
            BoxParameters { Gradient: { } g } box => new(g, box.LengthMillimeters, 0, false,
                box.WidthMillimeters / 2, box.HeightMillimeters / 2),
            MeshObjectParameters { Gradient: { } g } mesh when document.FindMeshAsset(mesh.MeshAssetId) is { HasGeometry: true } asset =>
                new(g, 0, 0, false, Polyhedra: NonSequentialGradientPolyhedra.Get(asset)),
            _ => null
        };

    internal static bool ValidateGradientTransport(NonSequentialDocument document, NonSequentialTraceSettings settings,
        bool scalarTracing)
    {
        var hasGradients = false;
        foreach (var item in document.Objects)
        {
            if (!item.Enabled || GradientElement(document, item) is not { } gradient) continue;
            hasGradients = true;
            if (scalarTracing || settings.CoherentDetection)
                throw new NotSupportedException("梯度介质暂不支持相干或 PSF 相位传播。");
            if (settings.UsePolarization && !gradient.IsBox && gradient.Polyhedra is null
                && item.Parameters is not StandardLensParameters { CylinderBlockFaceNumbers: true, Gradient: not null })
                throw new NotSupportedException("梯度介质仅在独立矩形体、圆柱块与多面体上支持偏振追迹。");
        }
        return hasGradients;
    }

    internal static void ValidateGradientScene(NonSequentialDocument document)
    {
        if (!document.Objects.Any(o => o.Parameters is StandardLensParameters { Gradient: not null } or StandardLensParameters { Gradium: not null }
            or BoxParameters { Gradient: not null } or MeshObjectParameters { Gradient: not null })) return;
        var solids = document.Objects.Where(o => o.Enabled && !IsSource(o.Kind) && o.Kind != NonSequentialObjectKind.Null)
            .Select(o => BoundedObject.Create(document, o)).ToArray();
        foreach (var solid in solids)
        {
            if (GradientElement(document, solid.Item) is null) continue;
            if (solid.Item.Parameters.BulkScatter is not null && document.TraceSettings.TraceSurfaceScattering)
                throw new NotSupportedException("梯度介质内暂不支持启用体散射。");
            // Tangent BVH queries alone cannot exclude a crossing along a curved path.
            // Admit only isolated volumes. Array.Validate already checks instances against each other.
            var a = solid.Bounds;
            foreach (var other in solids)
            {
                if (solid.Item.Id == other.Item.Id) continue;
                var b = other.Bounds;
                if (a.Minimum.X <= b.Maximum.X && b.Minimum.X <= a.Maximum.X
                    && a.Minimum.Y <= b.Maximum.Y && b.Minimum.Y <= a.Maximum.Y
                    && a.Minimum.Z <= b.Maximum.Z && b.Minimum.Z <= a.Maximum.Z)
                    throw new NotSupportedException("梯度介质与其他对象的包围盒相交，暂不支持嵌套或接触边界。");
            }
        }
    }

    private static CoordinateSystem GradientFrame(NonSequentialObjectDefinition item, GradientVolume lens, Vector3D local)
    {
        if (item.Parameters is not LensArrayParameters array) return CoordinateSystem.Global;
        foreach (var frame in array.Placements)
        {
            var p = frame.ToLocalPoint(local);
            if (p.Z >= -OriginOffset && p.Z <= lens.CenterThicknessMillimeters + OriginOffset
                && double.Hypot(p.X, p.Y) <= lens.SemiDiameterMillimeters + OriginOffset)
                return frame;
        }
        throw new InvalidOperationException("未找到光线所在的梯度透镜阵列单元。");
    }

    private static double GradientBoundaryIndex(SceneHit hit, GradientVolume lens, double wavelength)
    {
        var frame = GradientFrame(hit.Item, lens, hit.LocalPoint);
        return lens.Sample(frame.ToLocalPoint(hit.LocalPoint), wavelength).Index;
    }

    // Straight tangent distance is exact on either end plane and on the circular rim.
    private static (double Distance, int Face) GradientBoundary(Vector3D point, Vector3D direction, GradientVolume lens)
    {
        var end = direction.Z == 0 ? double.PositiveInfinity :
            ((direction.Z > 0 ? lens.CenterThicknessMillimeters : 0) - point.Z) / direction.Z;
        if (lens.IsBox)
        {
            static double Exit(double x, double v, double half) =>
                v == 0 ? double.PositiveInfinity : (Math.CopySign(half, v) - x) / v;
            var x = Exit(point.X, direction.X, lens.HalfX);
            var y = Exit(point.Y, direction.Y, lens.HalfY);
            if (Math.Min(x, y) < end) return x < y ? (x, 3) : (y, 4);
            return (end, direction.Z > 0 ? 2 : 1);
        }
        var a = direction.X * direction.X + direction.Y * direction.Y;
        var b = point.X * direction.X + point.Y * direction.Y;
        var c = point.X * point.X + point.Y * point.Y - lens.SemiDiameterMillimeters * lens.SemiDiameterMillimeters;
        var root = Math.Sqrt(Math.Max(0, b * b - a * c));
        var rim = a == 0 ? double.PositiveInfinity : b > 0 ? -c / (root + b) : (root - b) / a;
        return rim < end ? (rim, 3) : (end, direction.Z > 0 ? 2 : 1);
    }

    private static SceneHit? PropagateGradient(NonSequentialDocument document, NonSequentialObjectDefinition item,
        GradientVolume lens, ref BranchState state, int segmentLimit, ref int launchSegments, Action checkpoint)
    {
        var profile = lens;
        var wave = state.Ray.WavelengthNanometers;
        var front = lens.AxialLens is { } axial ? new StandardGeometry(axial.FrontRadiusMillimeters, axial.FrontConic) : null;
        var start = state.Ray.Origin - state.PendingDistance * state.Ray.Direction;
        var local = document.ToLocalPoint(item.Id, start);
        var frame = GradientFrame(item, lens, local);
        var position = frame.ToLocalPoint(local);
        var direction = frame.ToLocalDirection(document.ToLocalDirection(item.Id, state.Ray.Direction));
        var (index, force) = profile.Sample(position, wave);
        var momentum = index * direction;
        var global = start;
        var field = state.Field;
        var path = state.PathLength;
        var optical = state.OpticalPathLength;
        while (state.Segments.Count < segmentLimit && launchSegments < segmentLimit)
        {
            checkpoint();
            ComputationCancellation.ThrowIfCancellationRequested();
            var polygonExit = lens.Polyhedra?.Intersect(position, direction, fromInside: true);
            var (distance, face) = lens.Polyhedra is null ? GradientBoundary(position, direction, lens)
                : polygonExit is null ? (double.NaN, 0) : (polygonExit.Distance, polygonExit.FaceNumber);
            LocalHit? curvedExit = null;
            if (lens.AxialLens is { FrontRadiusMillimeters: > 0 } shape)
            {
                var hit = IntersectLens(position, direction, shape);
                if (hit is null || hit.Entering)
                    throw new InvalidOperationException("轴向梯度材料无有效出射边界。");
                distance = Dot(hit.Point - position, direction) / Dot(direction, direction);
                face = hit.FaceNumber;
                curvedExit = hit;
            }
            if (!(distance > 0) || !double.IsFinite(distance))
                throw new InvalidOperationException("梯度光线无法确定下一处有效边界。");

            // Finish the last short tangent on the analytic surface. Keep the last RKN
            // direction until Snell refraction, where the transmitted vector is normalized.
            if (distance <= 1e-5)
            {
                var end = position + distance * direction;
                var outward = polygonExit?.Normal ?? curvedExit?.Normal ?? face switch
                {
                    3 when lens.IsBox => new Vector3D(Math.Sign(end.X), 0, 0),
                    4 => new Vector3D(0, Math.Sign(end.Y), 0),
                    3 => Normalize(new(end.X, end.Y, 0)),
                    _ => new Vector3D(0, 0, face == 2 ? 1 : -1)
                };
                if (lens.IsBox && face == 4) face = 3;
                var localPoint = frame.ToGlobalPoint(end);
                var localDirection = frame.ToGlobalDirection(direction);
                state = state with
                {
                    Ray = state.Ray with { Origin = global, Direction = document.ToWorldDirection(item.Id, localDirection) },
                    PendingDistance = 0,
                    PathLength = path,
                    OpticalPathLength = optical,
                    Field = field,
                    FieldRefractiveIndex = index
                };
                return new(item, distance, document.ToWorldPoint(item.Id, localPoint),
                    document.ToWorldDirection(item.Id, frame.ToGlobalDirection(outward)), localPoint,
                    localDirection, face, false, true, polygonExit?.Interaction ?? MeshFacetInteraction.Inherit,
                    ReportObjectId: (item.Parameters as LensArrayParameters)?.TemplateId,
                    ReportFaceNumber: polygonExit is not null || face == 3 && (lens.IsBox || lens.CylinderBlockFaceNumbers) ? 0 : null);
            }

            var step = distance < 3 * profile.MaximumStep ? 0.9 * Math.Min(distance, profile.MaximumStep) : profile.MaximumStep;
            var h = step / index;
            Vector3D next, nextMomentum, finalForce;
            double finalIndex;
            while (true)
            {
                // Fourth-order Runge-Kutta-Nyström integration of r'' = n grad(n).
                var middle = position + (0.5 * h) * momentum + (0.125 * h * h) * force;
                var mid = profile.Sample(middle, wave);
                var trial = position + h * momentum + (0.5 * h * h) * mid.Force;
                var predicted = profile.Sample(trial, wave);
                next = position + h * momentum + (h * h / 6) * (force + 2 * mid.Force);
                nextMomentum = momentum + (h / 6) * (force + 4 * mid.Force + predicted.Force);
                (finalIndex, finalForce) = profile.Sample(next, wave);
                if (next == position || !double.IsFinite(nextMomentum.Length) || !double.IsFinite(finalIndex))
                    throw new InvalidOperationException("梯度介质步长或动量无效，无法继续传播。");
                if (Inside(middle) && Inside(trial) && Inside(next)) break;
                // Positive gradients can bend a ray into the rim before its tangent
                // intersects. Re-evaluate a smaller step without crossing the boundary.
                h *= 0.5;
            }
            // Endpoint Hermite quadrature. d(n²)/dt = 2 p · F. Retain geometric
            // length and optical length separately, including through archive replay.
            var d0 = Dot(momentum, force);
            var d1 = Dot(nextMomentum, finalForce);
            var length = h * 0.5 * (index + finalIndex) + h * h / 12 * (d0 / index - d1 / finalIndex);
            path += length;
            var delta = h * 0.5 * (index * index + finalIndex * finalIndex) + h * h / 6 * (d0 - d1);
            if (!(length > 0 && delta > 0 && double.IsFinite(length) && double.IsFinite(delta)))
                throw new InvalidOperationException("梯度介质步进长度或光程无效。");
            optical += delta;
            direction = nextMomentum / finalIndex;
            var world = document.ToWorldPoint(item.Id, frame.ToGlobalPoint(next));
            var nextTangent = document.ToWorldDirection(item.Id, frame.ToGlobalDirection(direction));
            if (field is not null)
                // The NSC field is transverse to each sampled tangent. Reproject both
                // Jones modes together without modifying the propagated scalar flux.
                field = field.ProjectTransverse(nextTangent).Propagate(delta, state.Ray.WavelengthNanometers);
            state.Segments.Add(new NonSequentialRaySegment(state.Id, null, 0, global, world, nextTangent, Vector3D.Zero,
                state.Ray.WavelengthNanometers, state.Ray.Intensity, length, path, optical, null)
            { IncidentField = field is null ? null : new(field, state.Ray.Intensity, finalIndex) });
            launchSegments++;
            global = world;
            position = next;
            index = finalIndex;
            force = finalForce;
            momentum = nextMomentum;
        }
        state = state with
        {
            Ray = state.Ray with { Origin = global, Direction = document.ToWorldDirection(item.Id, frame.ToGlobalDirection(direction)) },
            PendingDistance = 0,
            PathLength = path,
            OpticalPathLength = optical,
            Field = field,
            FieldRefractiveIndex = index
        };
        return null;

        bool Inside(Vector3D p) => lens.Polyhedra is { } volume ? volume.Includes(p) : p.Z >= 0 && p.Z <= lens.CenterThicknessMillimeters
            && (front is null || p.Z >= front.Sag(p.X, p.Y))
            && (lens.IsBox ? Math.Abs(p.X) <= lens.HalfX && Math.Abs(p.Y) <= lens.HalfY
                : p.X * p.X + p.Y * p.Y <= lens.SemiDiameterMillimeters * lens.SemiDiameterMillimeters);
    }
}
