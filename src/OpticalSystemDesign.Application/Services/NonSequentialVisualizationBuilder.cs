using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using BoxParameters = OpticalSystemDesign.Core.NonSequential.BoxParameters;
using CoreTerminationReason = OpticalSystemDesign.Core.Raytrace.NonSequentialTerminationReason;
using CylinderParameters = OpticalSystemDesign.Core.NonSequential.CylinderParameters;
using DetectorRectangleParameters = OpticalSystemDesign.Core.NonSequential.DetectorRectangleParameters;
using MeshObjectParameters = OpticalSystemDesign.Core.NonSequential.MeshObjectParameters;
using NonSequentialObjectKind = OpticalSystemDesign.Core.NonSequential.NonSequentialObjectKind;
using PlaneRectangleParameters = OpticalSystemDesign.Core.NonSequential.PlaneRectangleParameters;
using SourceEllipseParameters = OpticalSystemDesign.Core.NonSequential.SourceEllipseParameters;
using SourceGaussianParameters = OpticalSystemDesign.Core.NonSequential.SourceGaussianParameters;
using SourcePointParameters = OpticalSystemDesign.Core.NonSequential.SourcePointParameters;
using SourceRadialParameters = OpticalSystemDesign.Core.NonSequential.SourceRadialParameters;
using SourceRayParameters = OpticalSystemDesign.Core.NonSequential.SourceRayParameters;
using SourceRectangleParameters = OpticalSystemDesign.Core.NonSequential.SourceRectangleParameters;
using SourceTwoAngleParameters = OpticalSystemDesign.Core.NonSequential.SourceTwoAngleParameters;
using SourceVolumeCylinderParameters = OpticalSystemDesign.Core.NonSequential.SourceVolumeCylinderParameters;
using SourceVolumeEllipseParameters = OpticalSystemDesign.Core.NonSequential.SourceVolumeEllipseParameters;
using SourceVolumeRectangleParameters = OpticalSystemDesign.Core.NonSequential.SourceVolumeRectangleParameters;
using SphereParameters = OpticalSystemDesign.Core.NonSequential.SphereParameters;
using StandardLensParameters = OpticalSystemDesign.Core.NonSequential.StandardLensParameters;

namespace OpticalSystemDesign.Application.Services;

internal static class NonSequentialVisualizationBuilder
{
    public static Scene3Dto Build(
        Optic optic,
        NonSequentialDocument document,
        VisualizationRequestDto request,
        IReadOnlyList<NonSequentialRayBranch>? databaseBranches = null)
    {
        var numberById = document.Objects.Select((item, index) => (item.Id, Number: index + 1))
            .ToDictionary(item => item.Id, item => item.Number);
        var surfaces = document.Objects.Where(item => item.Visible)
            .Select(item => BuildObject(document, item, numberById[item.Id]))
            .ToArray();
        var branches = databaseBranches ?? Array.Empty<NonSequentialRayBranch>();
        var geometryPoints = surfaces.SelectMany(surface => surface.Faces.SelectMany(face => face.Points)).ToArray();
        var escapeTailLength = EscapeTailLength(geometryPoints);
        var wavelengths = new NonSequentialWavelengthIndex(document.Wavelengths);
        var rays = branches.Select((branch, index) =>
        {
            var segments = branch.Segments.Select((segment, segmentIndex) => new SceneRaySegment3Dto(
                ToPoint(segment.Start),
                ToPoint(segment.End),
                ToDirection(segment.OutgoingDirection),
                SegmentType(segment.InteractionKind),
                InteractionType(segment.InteractionKind),
                segmentIndex == 0 ? null : branch.Segments[segmentIndex - 1].ObjectId is Guid previous
                    ? numberById.GetValueOrDefault(previous)
                    : null,
                segment.ObjectId is Guid current ? numberById.GetValueOrDefault(current) : null)).ToList();
            if (branch.TerminationReason == CoreTerminationReason.Escaped
                && EscapeState(branch) is { } escape)
            {
                var end = escape.Origin + escape.Direction * escapeTailLength;
                segments.Add(new SceneRaySegment3Dto(
                    ToPoint(escape.Origin),
                    ToPoint(end),
                    ToDirection(escape.Direction),
                    SceneRaySegmentType.Unspecified,
                    SceneRayInteractionType.None,
                    branch.Segments.LastOrDefault()?.ObjectId is Guid previous
                        ? numberById.GetValueOrDefault(previous)
                        : null,
                    null));
            }

            var points = segments.SelectMany(segment => new[] { segment.Start, segment.End })
                .Distinct().ToArray();
            return new SceneRay3Dto(
                index + 1,
                0,
                0,
                Math.Max(0, wavelengths.FindIndex(BranchWavelength(document, branch), includeToleranceBoundary: false)),
                BranchWavelength(document, branch),
                false,
                branch.FinalIntensity,
                points,
                segments.ToArray())
            { NonSequentialSourceObjectId = branch.SourceObjectId, NonSequentialBranchId = branch.Id };
        }).ToArray();
        var allPoints = surfaces.SelectMany(surface => surface.Faces.SelectMany(face => face.Points))
            .Concat(rays.SelectMany(ray => ray.Points)).ToArray();
        var extentX = allPoints.Length == 0 ? 10 : Math.Max(1, allPoints.Max(point => Math.Abs(point.X)));
        var extentY = allPoints.Length == 0 ? 10 : Math.Max(1, allPoints.Max(point => Math.Abs(point.Y)));
        var zMin = allPoints.Length == 0 ? -10 : allPoints.Min(point => point.Z);
        var zMax = allPoints.Length == 0 ? 10 : allPoints.Max(point => point.Z);
        return new Scene3Dto(surfaces, Array.Empty<SceneLensElement3Dto>(), rays, extentX, extentY, zMin, zMax);
    }

    private static (Vector3D Origin, Vector3D Direction)? EscapeState(NonSequentialRayBranch branch)
    {
        if (branch.FinalOrigin is Vector3D origin
            && branch.FinalDirection is Vector3D direction
            && direction.Length > 1e-15)
        {
            return (origin, direction / direction.Length);
        }

        return branch.Segments.LastOrDefault() is { } last && last.OutgoingDirection.Length > 1e-15
            ? (last.End, last.OutgoingDirection / last.OutgoingDirection.Length)
            : null;
    }

    private static double EscapeTailLength(IReadOnlyList<ScenePoint3Dto> geometryPoints)
    {
        if (geometryPoints.Count == 0)
        {
            return 10;
        }

        var spanX = geometryPoints.Max(point => point.X) - geometryPoints.Min(point => point.X);
        var spanY = geometryPoints.Max(point => point.Y) - geometryPoints.Min(point => point.Y);
        var spanZ = geometryPoints.Max(point => point.Z) - geometryPoints.Min(point => point.Z);
        return Math.Max(10, Math.Max(spanX, Math.Max(spanY, spanZ)) * 0.75);
    }

    private static SceneSurface3Dto BuildObject(
        NonSequentialDocument document,
        NonSequentialObjectDefinition item,
        int number)
    {
        var localFaces = NonSequentialDisplayGeometry.LocalFaces(document, item);
        var faces = localFaces.Select(face => new SceneSurfaceFace3Dto(
            face.Select(point => ToPoint(document.ToWorldPoint(item.Id, point))).ToArray())).ToArray();
        var rim = localFaces.Length == 1 && localFaces[0].Length > 0
            ? localFaces[0].Append(localFaces[0][0])
                .Select(point => ToPoint(document.ToWorldPoint(item.Id, point))).ToArray()
            : Array.Empty<ScenePoint3Dto>();
        return new SceneSurface3Dto(
            number,
            item.Name,
            false,
            false,
            Material(document, item),
            rim,
            Array.Empty<ScenePoint3Dto>(),
            Array.Empty<ScenePoint3Dto>(),
            faces,
            RenderRole: item.Parameters switch
            {
                OpticalSystemDesign.Core.NonSequential.SourceParameters => SceneSurfaceRenderRole.Source,
                DetectorRectangleParameters => SceneSurfaceRenderRole.Detector,
                Core.NonSequential.DetectorVolumeParameters => SceneSurfaceRenderRole.Detector,
                _ => SceneSurfaceRenderRole.NonSequentialObject
            },
            DisplayWavelengthNanometers: SourceDisplayWavelength(document, item), Opacity: item.DisplayOpacity ?? 1,
            LocalFrame: item.DrawLocalAxes ? LocalFrame() : null);

        SceneLocalFrame3Dto LocalFrame()
        {
            var points = localFaces.SelectMany(f => f).ToArray();
            var length = points.Length == 0 ? 1 : Math.Max(1e-6,
                Math.Max(points.Max(p => p.X) - points.Min(p => p.X), Math.Max(points.Max(p => p.Y) - points.Min(p => p.Y),
                    points.Max(p => p.Z) - points.Min(p => p.Z))) * .2);
            return new(ToPoint(document.ToWorldPoint(item.Id, new(0, 0, 0))),
                ToPoint(document.ToWorldPoint(item.Id, new(length, 0, 0))),
                ToPoint(document.ToWorldPoint(item.Id, new(0, length, 0))),
                ToPoint(document.ToWorldPoint(item.Id, new(0, 0, length))), true, false);
        }
    }

    private static double? SourceDisplayWavelength(
        NonSequentialDocument document,
        NonSequentialObjectDefinition item)
    {
        if (item.Parameters is not OpticalSystemDesign.Core.NonSequential.SourceParameters source
            || source.WavelengthNumber < 1
            || source.WavelengthNumber > document.Wavelengths.Count)
        {
            return null;
        }

        var wavelength = document.Wavelengths[source.WavelengthNumber - 1].Nanometers;
        return double.IsFinite(wavelength) && wavelength > 0 ? wavelength : null;
    }

    private static string Material(NonSequentialDocument document, NonSequentialObjectDefinition item) => item.Parameters switch
    {
        OpticalSystemDesign.Core.NonSequential.MemsMirrorParameters => "MIRROR",
        Core.NonSequential.FreeformZParameters profile => profile.Behavior switch
        {
            Core.NonSequential.NonSequentialSurfaceBehavior.Reflective => "MIRROR",
            Core.NonSequential.NonSequentialSurfaceBehavior.Absorbing => "ABSORB",
            _ => profile.Material
        },
        OpticalSystemDesign.Core.NonSequential.BooleanSolidParameters boolean => boolean.Material,
        OpticalSystemDesign.Core.NonSequential.LensArrayParameters array => array.Material(document),
        OpticalSystemDesign.Core.NonSequential.TorusSurfaceParameters { Solid: true } value => value.Material,
        OpticalSystemDesign.Core.NonSequential.SweptObjectParameters sweep => sweep.Behavior == Core.NonSequential.NonSequentialSurfaceBehavior.Reflective ? "MIRROR" : sweep.Material,
        SphereParameters value => value.Material,
        CylinderParameters value => value.Material,
        BoxParameters value => value.Material,
        StandardLensParameters value => value.Behavior == Core.NonSequential.NonSequentialSurfaceBehavior.Reflective ? "MIRROR" : document.ResolveLensMaterial(value),
        Core.NonSequential.RectangularLensletArrayParameters value => value.Material,
        OpticalSystemDesign.Core.NonSequential.OpticalAssemblyParameters => "OPTICAL ASSEMBLY",
        MeshObjectParameters value => value.Material,
        DetectorRectangleParameters => "DETECTOR",
        Core.NonSequential.DetectorVolumeParameters => "DETECTOR",
        PlaneRectangleParameters value => value.MaterialAfter,
        SourceRayParameters or SourcePointParameters or SourceRectangleParameters or SourceGaussianParameters
            or SourceEllipseParameters or OpticalSystemDesign.Core.NonSequential.SourceDiodeParameters
            or OpticalSystemDesign.Core.NonSequential.SourceFileParameters
            or OpticalSystemDesign.Core.NonSequential.SourceFilamentParameters or SourceTwoAngleParameters or SourceRadialParameters
            or SourceVolumeRectangleParameters or SourceVolumeEllipseParameters
            or SourceVolumeCylinderParameters => "SOURCE",
        _ => string.Empty
    };

    private static double BranchWavelength(NonSequentialDocument document, NonSequentialRayBranch branch)
    {
        if (branch.WavelengthNanometers > 0) return branch.WavelengthNanometers;
        if (branch.Segments.FirstOrDefault() is { } segment) return segment.WavelengthNanometers;
        if (branch.SourceObjectId is { } id && document.TryFindObject(id, out var item)
            && item.Parameters is Core.NonSequential.SourceParameters source && source.WavelengthNumber > 0 && source.WavelengthNumber <= document.Wavelengths.Count)
            return document.Wavelengths[source.WavelengthNumber - 1].Nanometers;
        return document.Wavelengths.FirstOrDefault(w => w.IsPrimary)?.Nanometers ?? document.Wavelengths[0].Nanometers;
    }

    private static SceneRaySegmentType SegmentType(RayInteractionKind? kind) => kind switch
    {
        RayInteractionKind.Reflected => SceneRaySegmentType.Reflected,
        RayInteractionKind.DiffuseReflection => SceneRaySegmentType.Scattered,
        RayInteractionKind.DiffuseTransmission => SceneRaySegmentType.ScatteredTransmission,
        RayInteractionKind.TotalInternalReflection => SceneRaySegmentType.TotalInternalReflection,
        RayInteractionKind.Transmitted => SceneRaySegmentType.Transmitted,
        _ => SceneRaySegmentType.Incident
    };

    private static SceneRayInteractionType InteractionType(RayInteractionKind? kind) => kind switch
    {
        RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection => SceneRayInteractionType.Reflective,
        RayInteractionKind.Transmitted => SceneRayInteractionType.Refractive,
        RayInteractionKind.DiffuseReflection => SceneRayInteractionType.Scattered,
        RayInteractionKind.DiffuseTransmission => SceneRayInteractionType.ScatteredTransmission,
        _ => SceneRayInteractionType.None
    };

    private static ScenePoint3Dto ToPoint(Vector3D point) => new(point.X, point.Y, point.Z);
    private static SceneRayDirection3Dto ToDirection(Vector3D direction) => new(direction.X, direction.Y, direction.Z);
}
