using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Visualization;

public sealed record Layout2DPoint(double Z, double Y);

public sealed record Layout3DPoint(double X, double Y, double Z);

public sealed record Layout2DDirection(double Z, double Y);

public sealed record Layout3DDirection(double X, double Y, double Z);

public enum LayoutRayInteractionType
{
    None,
    Refractive,
    Reflective,
    Diffractive,
    ThinLens,
    Phase
}

public enum LayoutRaySegmentType
{
    Unspecified,
    Incident,
    Transmitted,
    Reflected,
    TotalInternalReflection
}

public sealed record Layout2DRaySegment(
    Layout2DPoint Start,
    Layout2DPoint End,
    Layout2DDirection Direction,
    LayoutRaySegmentType SegmentType,
    LayoutRayInteractionType InteractionType,
    int? SourceSurfaceNumber,
    int? TargetSurfaceNumber, int? SourceFaceIndex = null, int? TargetFaceIndex = null);

public sealed record Layout3DRaySegment(
    Layout3DPoint Start,
    Layout3DPoint End,
    Layout3DDirection Direction,
    LayoutRaySegmentType SegmentType,
    LayoutRayInteractionType InteractionType,
    int? SourceSurfaceNumber,
    int? TargetSurfaceNumber, int? SourceFaceIndex = null, int? TargetFaceIndex = null);

public sealed record Layout3DSurfaceFace(IReadOnlyList<Layout3DPoint> Points);

public sealed record LayoutLocalFrame(Layout3DPoint Origin, Layout3DPoint XAxisEnd,
    Layout3DPoint YAxisEnd, Layout3DPoint ZAxisEnd, bool DrawAxes, bool DrawOrigin);

public sealed record Layout2DSurfaceCurve(
    int SurfaceNumber,
    string Label,
    bool IsStop,
    bool IsStandaloneStop,
    bool IsReferencePlane,
    IReadOnlyList<Layout2DPoint> Points,
    string? SurfaceColor = null,
    double Opacity = 1, bool HideEdges = false, bool HideSurface = false, LayoutLocalFrame? LocalFrame = null, IReadOnlyList<IReadOnlyList<Layout2DPoint>>? Contours = null);

public sealed record Layout2DLensEdge(
    int FrontSurfaceNumber,
    int BackSurfaceNumber,
    Layout2DPoint Start,
    Layout2DPoint End, double Opacity = 1);

public enum LayoutRayPattern { PupilRing, XYFan, XFan, YFan }

public sealed record LayoutBuildOptions(
    int? FirstSurface = null,
    int? LastSurface = null,
    int? FieldIndex = null,
    int? WavelengthIndex = null,
    bool IncludeAllWavelengths = false,
    int RayCount = 3,
    double LowerPupil = -0.85,
    double UpperPupil = 0.85,
    bool DeleteVignetted = true,
    bool MarginalAndChiefOnly = false,
    LayoutRayPattern RayPattern = LayoutRayPattern.PupilRing);

public sealed record Layout2DLensElement(
    int FrontSurfaceNumber,
    int BackSurfaceNumber,
    string Material,
    IReadOnlyList<Layout2DPoint> Boundary, double Opacity = 1);

public sealed record Layout2DRayPath(
    int RayNumber,
    int FieldIndex,
    int PupilIndex,
    int WavelengthIndex,
    double WavelengthNanometers,
    bool Vignetted,
    double FinalIntensity,
    IReadOnlyList<Layout2DPoint> Points,
    IReadOnlyList<Layout2DRaySegment> Segments);

public sealed record Layout2DScene(
    IReadOnlyList<Layout2DSurfaceCurve> Surfaces,
    IReadOnlyList<Layout2DLensElement> LensElements,
    IReadOnlyList<Layout2DLensEdge> LensEdges,
    IReadOnlyList<Layout2DRayPath> Rays,
    double ZMin,
    double ZMax,
    double YExtent);

public sealed record Layout3DSurfacePrimitive(
    int SurfaceNumber,
    string Label,
    bool IsStop,
    bool IsStandaloneStop,
    bool IsReferencePlane,
    string Material,
    IReadOnlyList<Layout3DPoint> Rim,
    IReadOnlyList<Layout3DPoint> MeridianY,
    IReadOnlyList<Layout3DPoint> MeridianX,
    IReadOnlyList<Layout3DSurfaceFace> Faces,
    bool IsImageSurface = false,
    string? SurfaceColor = null,
    double Opacity = 1, bool HideEdges = false, bool HideSurface = false, LayoutLocalFrame? LocalFrame = null, bool IsPolygonGroup = false);

public sealed record Layout3DLensElement(
    int FrontSurfaceNumber,
    int BackSurfaceNumber,
    string Material,
    double RefractiveIndex,
    IReadOnlyList<Layout3DPoint> FrontRim,
    IReadOnlyList<Layout3DPoint> BackRim,
    IReadOnlyList<Layout3DSurfaceFace> FrontFaces,
    IReadOnlyList<Layout3DSurfaceFace> BackFaces,
    IReadOnlyList<Layout3DPoint> MeridianBoundary, double Opacity = 1);

public sealed record Layout3DRayPath(
    int RayNumber,
    int FieldIndex,
    int PupilIndex,
    int WavelengthIndex,
    double WavelengthNanometers,
    bool Vignetted,
    double FinalIntensity,
    IReadOnlyList<Layout3DPoint> Points,
    IReadOnlyList<Layout3DRaySegment> Segments);

public sealed record Layout3DScene(
    IReadOnlyList<Layout3DSurfacePrimitive> Surfaces,
    IReadOnlyList<Layout3DLensElement> LensElements,
    IReadOnlyList<Layout3DRayPath> Rays,
    double XExtent,
    double YExtent,
    double ZMin,
    double ZMax);

public sealed partial class Layout2DBuilder
{
    private const int DefaultSurfaceSamples = 65;
    private const int DefaultRimSamples = 64;

    private readonly Optic _optic;

    public Layout2DBuilder(Optic optic)
    {
        _optic = optic;
    }

    public Layout2DScene Build(
        int surfaceSamples = DefaultSurfaceSamples,
        LayoutBuildOptions? options = null)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.Visualization, "2D 布局");
        surfaceSamples = NormalizeSampleCount(surfaceSamples);
        options ??= new LayoutBuildOptions();

        var surfaces = BuildSurfaceCurves(surfaceSamples)
            .Where(surface => IsSurfaceSelected(surface.SurfaceNumber, options))
            .ToList();
        var lensElements = BuildLensElements(surfaceSamples)
            .Where(element => IsSurfaceSelected(element.FrontSurfaceNumber, options)
                && IsSurfaceSelected(element.BackSurfaceNumber, options))
            .ToList();
        var lensEdges = BuildLensEdges(surfaceSamples)
            .Where(edge => IsSurfaceSelected(edge.FrontSurfaceNumber, options)
                && IsSurfaceSelected(edge.BackSurfaceNumber, options))
            .ToList();
        var rays = BuildRayPaths(includeDepth: false, options)
            .Select(path => new Layout2DRayPath(
                path.RayNumber,
                path.FieldIndex,
                path.PupilIndex,
                path.WavelengthIndex,
                path.WavelengthNanometers,
                path.Vignetted,
                path.FinalIntensity,
                path.Points.Select(point => new Layout2DPoint(point.Z, point.Y)).ToList(),
                path.Segments.Select(segment => new Layout2DRaySegment(
                    new Layout2DPoint(segment.Start.Z, segment.Start.Y),
                    new Layout2DPoint(segment.End.Z, segment.End.Y),
                    new Layout2DDirection(segment.Direction.Z, segment.Direction.Y),
                    segment.SegmentType,
                    segment.InteractionType,
                    segment.SourceSurfaceNumber,
                    segment.TargetSurfaceNumber, segment.SourceFaceIndex, segment.TargetFaceIndex)).ToArray()))
            .ToList();
        var extents = CalculateExtents(surfaces, rays);

        return new Layout2DScene(
            surfaces,
            lensElements,
            lensEdges,
            rays,
            extents.ZMin,
            extents.ZMax,
            extents.YExtent);
    }

    public Layout3DScene Build3D(
        int surfaceSamples = DefaultSurfaceSamples,
        int rimSamples = DefaultRimSamples,
        LayoutBuildOptions? options = null)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.Visualization, "3D 布局");
        surfaceSamples = NormalizeSampleCount(surfaceSamples);
        rimSamples = Math.Max(12, rimSamples);
        options ??= new LayoutBuildOptions(RayCount: 5);

        var surfaces = Build3DSurfaces(surfaceSamples, rimSamples)
            .Where(surface => IsSurfaceSelected(surface.SurfaceNumber, options))
            .ToList();
        var lensElements = Build3DLensElements(surfaceSamples, rimSamples)
            .Where(element => IsSurfaceSelected(element.FrontSurfaceNumber, options)
                && IsSurfaceSelected(element.BackSurfaceNumber, options))
            .ToList();
        var rays = BuildRayPaths(includeDepth: true, options);
        var extents = Calculate3DExtents(surfaces, lensElements, rays);

        return new Layout3DScene(
            surfaces,
            lensElements,
            rays,
            extents.XExtent,
            extents.YExtent,
            extents.ZMin,
            extents.ZMax);
    }

    private IReadOnlyList<Layout2DSurfaceCurve> BuildSurfaceCurves(int surfaceSamples)
    {
        var curves = new List<Layout2DSurfaceCurve>();
        var surfaceCount = _optic.SurfaceGroup.Items.Count;
        var planarFaces = PlanarDisplayFaces();

        foreach (var surface in _optic.SurfaceGroup.Items)
        {
            if (surface.SemiDiameter == 0 && surface.Geometry is not MixedGroupGeometry || surface.InteractionModel is CoordinateReferenceInteractionModel && !surface.IsStop)
            {
                if (BuildLocalFrame(surface) is { } referenceFrame)
                    curves.Add(new(surface.Number, surface.Label, false, false, true, [],
                        LocalFrame: referenceFrame));
                continue;
            }
            if (planarFaces.TryGetValue(surface.Number, out var planarFace))
            {
                curves.Add(new(surface.Number, surface.Label, surface.IsStop, false, false,
                    ProjectedHull(planarFace.Rim), surface.SurfaceColor, surface.Drawing.Opacity,
                    surface.Drawing.HideEdges, surface.Drawing.HideSurface, BuildLocalFrame(surface)));
                continue;
            }
            if (surface.Geometry is MixedGroupGeometry polygon)
            {
                var contours = PolygonFaces(surface, polygon).Select(face => (IReadOnlyList<Layout2DPoint>)face.Points
                    .Append(face.Points[0]).Select(point => new Layout2DPoint(point.Z, point.Y)).ToArray()).ToArray();
                curves.Add(new(surface.Number, surface.Label, surface.IsStop, false, false, [], surface.SurfaceColor,
                    surface.Drawing.Opacity, surface.Drawing.HideEdges, surface.Drawing.HideSurface, BuildLocalFrame(surface), contours));
                continue;
            }
            curves.Add(new Layout2DSurfaceCurve(
                surface.Number,
                surface.Label,
                surface.IsStop,
                IsStandaloneStop(surface),
                IsReferencePlane(surface, surfaceCount),
                BuildSurfaceCurvePoints(surface, DrawingSamples(surface, surfaceSamples), SurfaceExtent(surface)),
                surface.SurfaceColor, surface.Drawing.Opacity, surface.Drawing.HideEdges || surface.Drawing.EdgeMode == SurfaceEdgeMode.None,
                surface.Drawing.HideSurface, BuildLocalFrame(surface)));
        }

        return curves;
    }

    private IReadOnlyList<Layout2DLensElement> BuildLensElements(int surfaceSamples)
    {
        var elements = new List<Layout2DLensElement>();

        foreach (var group in BuildLensGroups())
        {
            if (TryPlanarVolumes(group, out var planarVolumes))
            {
                foreach (var volume in planarVolumes)
                    elements.Add(new(volume.Front.Number, volume.Back.Number, volume.Front.MaterialAfterName,
                        volume.Outline, Math.Min(volume.Front.Drawing.Opacity, volume.Back.Drawing.Opacity)));
                continue;
            }
            for (var index = 0; index < group.Count - 1; index++)
            {
                var surface = group[index];
                var next = group[index + 1];
                var extent = ElementExtent(surface, next);
                var tapered = surface.Drawing.EdgeMode == SurfaceEdgeMode.DirectToNext || surface.Drawing.HideEdges
                    || surface.Drawing.EdgeMode == SurfaceEdgeMode.None;
                var flat = surface.Drawing.EdgeMode == SurfaceEdgeMode.FlatToNext;
                var frontExtent = tapered || flat ? SurfaceExtent(surface) : extent;
                var backExtent = tapered ? SurfaceExtent(next) : flat ? SurfaceExtent(surface) : extent;
                var frontCurve = BuildExtendedSurfaceCurve(surface, DrawingSamples(surface, surfaceSamples), frontExtent);
                var backCurve = flat ? BuildSurfaceCurvePoints(next, DrawingSamples(next, surfaceSamples), backExtent)
                    : BuildExtendedSurfaceCurve(next, DrawingSamples(next, surfaceSamples), backExtent);
                var boundary = new List<Layout2DPoint>(frontCurve.Count + backCurve.Count);
                boundary.AddRange(frontCurve);
                for (var pointIndex = backCurve.Count - 1; pointIndex >= 0; pointIndex--)
                {
                    boundary.Add(backCurve[pointIndex]);
                }

                elements.Add(new Layout2DLensElement(
                    surface.Number,
                    next.Number,
                    surface.MaterialAfterName,
                    boundary, Math.Min(surface.Drawing.Opacity, next.Drawing.Opacity)));
            }
        }

        return elements;
    }

    private IReadOnlyList<Layout2DLensEdge> BuildLensEdges(int surfaceSamples)
    {
        var edges = new List<Layout2DLensEdge>();

        foreach (var group in BuildLensGroups())
        {
            if (TryPlanarVolumes(group, out var planarVolumes))
            {
                foreach (var volume in planarVolumes.Where(v => !v.Front.Drawing.HideEdges))
                    for (var i = 0; i + 1 < volume.FrontRim.Count; i++)
                    {
                        var f = volume.FrontRim[i]; var b = volume.BackRim[i];
                        if (Math.Abs(f.Z - b.Z) + Math.Abs(f.Y - b.Y) < 1e-9) continue;
                        edges.Add(new(volume.Front.Number, volume.Back.Number, new(f.Z, f.Y), new(b.Z, b.Y),
                            Math.Min(volume.Front.Drawing.Opacity, volume.Back.Drawing.Opacity)));
                    }
                continue;
            }
            for (var index = 0; index < group.Count - 1; index++)
            {
                var frontSurface = group[index];
                var backSurface = group[index + 1];
                if (frontSurface.Drawing.HideEdges || frontSurface.Drawing.EdgeMode == SurfaceEdgeMode.None) continue;
                var extent = ElementExtent(frontSurface, backSurface);
                var tapered = frontSurface.Drawing.EdgeMode == SurfaceEdgeMode.DirectToNext;
                var flat = frontSurface.Drawing.EdgeMode == SurfaceEdgeMode.FlatToNext;
                var frontExtent = tapered || flat ? SurfaceExtent(frontSurface) : extent;
                var backExtent = tapered ? SurfaceExtent(backSurface) : flat ? SurfaceExtent(frontSurface) : extent;
                var frontCurve = BuildExtendedSurfaceCurve(frontSurface, DrawingSamples(frontSurface, surfaceSamples), frontExtent);
                var backCurve = flat ? BuildSurfaceCurvePoints(backSurface, DrawingSamples(backSurface, surfaceSamples), backExtent)
                    : BuildExtendedSurfaceCurve(backSurface, DrawingSamples(backSurface, surfaceSamples), backExtent);
                var opacity = Math.Min(frontSurface.Drawing.Opacity, backSurface.Drawing.Opacity);
                edges.Add(new Layout2DLensEdge(
                    group[index].Number,
                    group[index + 1].Number,
                    frontCurve[0],
                    backCurve[0], opacity));
                edges.Add(new Layout2DLensEdge(
                    group[index].Number,
                    group[index + 1].Number,
                    frontCurve[^1],
                    backCurve[^1], opacity));
            }
        }

        return edges;
    }

    private IReadOnlyList<Layout3DSurfacePrimitive> Build3DSurfaces(int surfaceSamples, int rimSamples)
    {
        var primitives = new List<Layout3DSurfacePrimitive>();
        var surfaceCount = _optic.SurfaceGroup.Items.Count;
        var planarFaces = PlanarDisplayFaces();

        foreach (var surface in _optic.SurfaceGroup.Items)
        {
            if (surface.SemiDiameter == 0 && surface.Geometry is not MixedGroupGeometry || surface.InteractionModel is CoordinateReferenceInteractionModel && !surface.IsStop)
            {
                if (BuildLocalFrame(surface) is { } referenceFrame)
                    primitives.Add(new(surface.Number, surface.Label, false, false, true,
                        surface.MaterialAfterName, [], [], [], [], LocalFrame: referenceFrame));
                continue;
            }
            if (planarFaces.TryGetValue(surface.Number, out var planarFace))
            {
                primitives.Add(new(surface.Number, surface.Label, surface.IsStop, false, false, surface.MaterialAfterName,
                    planarFace.Rim, [], [], planarFace.Faces, SurfaceColor: surface.SurfaceColor,
                    Opacity: surface.Drawing.Opacity, HideEdges: surface.Drawing.HideEdges, HideSurface: surface.Drawing.HideSurface,
                    LocalFrame: BuildLocalFrame(surface)));
                continue;
            }
            if (surface.Geometry is MixedGroupGeometry polygon)
            {
                primitives.Add(new(surface.Number, surface.Label, surface.IsStop, false, false, polygon.VolumeMaterial.Name,
                    [], [], [], PolygonFaces(surface, polygon), SurfaceColor: surface.SurfaceColor,
                    Opacity: surface.Drawing.Opacity, HideEdges: surface.Drawing.HideEdges, HideSurface: surface.Drawing.HideSurface,
                    LocalFrame: BuildLocalFrame(surface), IsPolygonGroup: true));
                continue;
            }
            var semiDiameter = SurfaceExtent(surface);
            var samples = DrawingSamples(surface, surfaceSamples);
            var angularSamples = DrawingSamples(surface, rimSamples, odd: false);
            var rim = BuildSurfaceRim(surface, semiDiameter, angularSamples);
            var meridianY = new List<Layout3DPoint>(samples);
            var meridianX = new List<Layout3DPoint>(samples);
            for (var index = 0; index < samples; index++)
            {
                var t = index / (double)(samples - 1);
                var value = -semiDiameter + (2.0 * semiDiameter * t);
                meridianY.Add(ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(
                    new Vector3D(0, value, SafeSag(surface, 0, value)))));
                meridianX.Add(ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(
                    new Vector3D(value, 0, SafeSag(surface, value, 0)))));
            }

            primitives.Add(new Layout3DSurfacePrimitive(
                surface.Number,
                surface.Label,
                surface.IsStop,
                IsStandaloneStop(surface),
                IsReferencePlane(surface, surfaceCount),
                surface.MaterialAfterName,
                rim,
                meridianY,
                meridianX,
                BuildSurfaceFaces(surface, semiDiameter, samples, angularSamples),
                IsImageSurface: surface.Number == surfaceCount - 1,
                SurfaceColor: surface.SurfaceColor, Opacity: surface.Drawing.Opacity,
                HideEdges: surface.Drawing.HideEdges || surface.Drawing.EdgeMode == SurfaceEdgeMode.None,
                HideSurface: surface.Drawing.HideSurface, LocalFrame: BuildLocalFrame(surface)));
        }

        return primitives;
    }

    private IReadOnlyList<Layout3DLensElement> Build3DLensElements(
        int surfaceSamples,
        int rimSamples)
    {
        var elements = new List<Layout3DLensElement>();

        foreach (var group in BuildLensGroups())
        {
            if (TryPlanarVolumes(group, out var planarVolumes))
            {
                foreach (var volume in planarVolumes)
                    elements.Add(new(volume.Front.Number, volume.Back.Number, volume.Front.MaterialAfterName,
                        volume.Front.MaterialAfter is UnresolvedMaterial ? double.NaN
                            : VertexIndex(volume.Front.MaterialAfter, PrimaryWavelengthNanometers()),
                        volume.FrontRim, volume.BackRim, volume.FrontFaces, volume.BackFaces,
                        [], // Planar sections are derived from the actual cap and side faces.
                        Math.Min(volume.Front.Drawing.Opacity, volume.Back.Drawing.Opacity)));
                continue;
            }
            for (var index = 0; index < group.Count - 1; index++)
            {
                var surface = group[index];
                var next = group[index + 1];
                var extent = ElementExtent(surface, next);
                var angularSegments = Math.Clamp(Math.Max(DrawingSamples(surface, rimSamples, odd: false),
                    DrawingSamples(next, rimSamples, odd: false)), 32, 192);
                var tapered = surface.Drawing.EdgeMode == SurfaceEdgeMode.DirectToNext || surface.Drawing.HideEdges
                    || surface.Drawing.EdgeMode == SurfaceEdgeMode.None;
                var front = BuildElementSurface(surface, DrawingSamples(surface, surfaceSamples), angularSegments,
                    tapered ? SurfaceExtent(surface) : extent);
                var back = BuildElementSurface(next, DrawingSamples(next, surfaceSamples), angularSegments,
                    tapered ? SurfaceExtent(next) : extent);
                elements.Add(new Layout3DLensElement(
                    surface.Number,
                    next.Number,
                    surface.MaterialAfterName,
                    surface.MaterialAfter is UnresolvedMaterial ? double.NaN
                        : VertexIndex(surface.MaterialAfter, PrimaryWavelengthNanometers()),
                    front.Rim,
                    back.Rim,
                    front.Faces,
                    back.Faces,
                    front.Meridian.Concat(back.Meridian.Reverse()).ToArray(), Math.Min(surface.Drawing.Opacity, next.Drawing.Opacity)));
            }
        }

        foreach (var surface in _optic.SurfaceGroup.Items.Where(surface => surface.Geometry is MixedGroupGeometry))
        {
            var polygon = (MixedGroupGeometry)surface.Geometry;
            elements.Add(new(surface.Number, surface.Number, polygon.VolumeMaterial.Name,
                polygon.VolumeMaterial is UnresolvedMaterial ? double.NaN : polygon.VolumeMaterial.RefractiveIndex(PrimaryWavelengthNanometers()), [], [],
                PolygonFaces(surface, polygon), [], [], surface.Drawing.Opacity));
        }
        return elements;
    }

    private static IReadOnlyList<Layout3DSurfaceFace> PolygonFaces(OpticalSurface surface, MixedGroupGeometry polygon) =>
        polygon.Faces.Select(face => new Layout3DSurfaceFace(face.Vertices
            .Select(vertex => ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(vertex))).ToArray())).ToArray();

    private IReadOnlyList<Layout3DRayPath> BuildRayPaths(bool includeDepth, LayoutBuildOptions options)
    {
        if (_optic.SurfaceGroup.Items.Any(surface => surface.MaterialBefore is UnresolvedMaterial
                || surface.MaterialAfter is UnresolvedMaterial
                || surface.Geometry is MixedGroupGeometry group && group.VolumeMaterials.Any(m => m is UnresolvedMaterial)))
            return Array.Empty<Layout3DRayPath>();

        var specs = BuildViewerRays(includeDepth, options);
        if (specs.Count == 0)
        {
            return Array.Empty<Layout3DRayPath>();
        }

        using var trace = _optic.SequentialRayTracer.Trace(new RealRayBundle(specs.Select(spec => spec.Ray)),
            TraceRequest.FullHistory() with { RecordCompoundInteractions = _optic.SurfaceGroup.Items.Any(surface => surface.Geometry is MixedGroupGeometry || surface.MaterialAfter is Materials.GradientIndexMaterial) });
        var paths = new List<Layout3DRayPath>();
        var imageSurfaceNumber = _optic.SurfaceGroup.Items[^1].Number;

        for (var rayIndex = 0; rayIndex < trace.RayCount; rayIndex++)
        {
            IReadOnlyList<RayTraceSample> history = trace.GetRaySamples(rayIndex)
                .Where(sample => sample.HasValue).Select(sample => sample!.Value.ToRayTraceSample()).ToArray();
            var points = new List<Layout3DPoint> { ToLayoutPoint(specs[rayIndex].Ray.Origin) };
            var samples = new List<RayTraceSample>();
            var vignetted = false;
            var finalIntensity = 0.0;

            foreach (var sample in history)
            {
                points.Add(ToLayoutPoint(sample.Position));
                samples.Add(sample);
                finalIntensity = sample.Intensity;

                if (sample.Vignetted || sample.Intensity <= 0)
                {
                    vignetted = true;
                    break;
                }
            }

            vignetted = vignetted
                || history.Count == 0
                || history[^1].SurfaceNumber != imageSurfaceNumber
                || history[^1].Vignetted
                || history[^1].Intensity <= 0;

            if (points.Count >= 2)
            {
                var spec = specs[rayIndex];
                if (options.DeleteVignetted && vignetted)
                {
                    continue;
                }

                var segments = BuildRaySegments(specs[rayIndex].Ray, samples);
                if (options.FirstSurface.HasValue || options.LastSurface.HasValue)
                    segments = segments.Where(segment => segment.SourceSurfaceNumber >= (options.FirstSurface ?? 0)
                        && segment.TargetSurfaceNumber <= (options.LastSurface ?? int.MaxValue)).ToArray();
                points = segments.Count == 0 ? [] : new[] { segments[0].Start }.Concat(segments.Select(segment => segment.End)).ToList();
                segments = ApplyRayDrawing(segments);
                if (segments.Count == 0) continue;
                if (points.Count < 2)
                {
                    continue;
                }

                paths.Add(new Layout3DRayPath(
                    rayIndex,
                    spec.FieldIndex,
                    spec.PupilIndex,
                    spec.WavelengthIndex,
                    spec.WavelengthNanometers,
                    vignetted,
                    finalIntensity,
                    points,
                    segments));
            }
        }

        return paths;
    }

    private IReadOnlyList<ViewerRaySpec> BuildViewerRays(bool includeDepth, LayoutBuildOptions options)
    {
        if (_optic.SurfaceGroup.Items.Count == 0)
        {
            return Array.Empty<ViewerRaySpec>();
        }

        var wavelengths = SelectedWavelengths(options);
        var pupilSamples = BuildPupilSamples(includeDepth, options);
        var fields = new List<(int Index, double NormalizedX, double NormalizedY)>();
        var maximumField = FieldCoordinates.MaximumRadius(_optic.Fields);
        if (_optic.Fields.Count == 0)
        {
            fields.Add((0, 0, 0));
        }
        else
        {
            for (var fieldIndex = 0; fieldIndex < _optic.Fields.Count; fieldIndex++)
            {
                var field = _optic.Fields[fieldIndex];
                if (options.FieldIndex is int selectedField && selectedField != fieldIndex)
                {
                    continue;
                }

                fields.Add((
                    fieldIndex,
                    maximumField <= 1e-12 ? 0 : field.X / maximumField,
                    maximumField <= 1e-12 ? 0 : field.Y / maximumField));
            }
        }
        var specs = new List<ViewerRaySpec>();

        foreach (var field in fields)
        {
            foreach (var wavelength in wavelengths)
            {
                for (var pupilIndex = 0; pupilIndex < pupilSamples.Count; pupilIndex++)
                {
                    var sample = pupilSamples[pupilIndex];
                    var ray = _optic.SequentialRayTracer.RayGenerator.GenerateGeneric(
                        field.NormalizedX,
                        field.NormalizedY,
                        sample.X,
                        sample.Y,
                        RayGenerator.NanometersToMicrometers(wavelength.Nanometers),
                        aimAtStop: _optic.RayAimingEnabled).Rays.Single();
                    specs.Add(new ViewerRaySpec(
                        ray,
                        field.Index,
                        pupilIndex,
                        wavelength.Index,
                        wavelength.Nanometers));
                }
            }
        }

        return specs;
    }

    private IReadOnlyList<(int Index, double Nanometers)> SelectedWavelengths(LayoutBuildOptions options)
    {
        if (_optic.Wavelengths.Count == 0)
        {
            return new[] { (0, 587.6) };
        }

        if (options.WavelengthIndex is int selectedIndex)
        {
            selectedIndex = Math.Clamp(selectedIndex, 0, _optic.Wavelengths.Count - 1);
            return new[] { (selectedIndex, _optic.Wavelengths[selectedIndex].Nanometers) };
        }

        if (options.IncludeAllWavelengths)
        {
            return _optic.Wavelengths
                .Select((wavelength, index) => (index, wavelength.Nanometers))
                .ToArray();
        }

        var primaryIndex = Enumerable.Range(0, _optic.Wavelengths.Count)
            .FirstOrDefault(index => _optic.Wavelengths[index].IsPrimary);
        return new[] { (primaryIndex, _optic.Wavelengths[primaryIndex].Nanometers) };
    }

    private static IReadOnlyList<(double X, double Y)> BuildPupilSamples(
        bool includeDepth,
        LayoutBuildOptions options)
    {
        if (options.RayCount <= 0)
        {
            return Array.Empty<(double X, double Y)>();
        }

        var lower = Math.Clamp(Math.Min(options.LowerPupil, options.UpperPupil), -1, 1);
        var upper = Math.Clamp(Math.Max(options.LowerPupil, options.UpperPupil), -1, 1);
        if (options.MarginalAndChiefOnly)
        {
            return new[] { (0.0, lower), (0.0, 0.0), (0.0, upper) }
                .Distinct()
                .ToArray();
        }

        var count = Math.Clamp(options.RayCount, 1, 101);
        if (!includeDepth || options.RayPattern != LayoutRayPattern.PupilRing)
        {
            if (count == 1)
            {
                return new[] { (0.0, 0.0) };
            }

            var coordinates = Enumerable.Range(0, count)
                .Select(index => lower + (upper - lower) * index / (count - 1)).ToArray();
            var yFan = coordinates.Select(value => (0.0, value));
            if (!includeDepth || options.RayPattern == LayoutRayPattern.YFan) return yFan.ToArray();
            var xFan = coordinates.Select(value => (value, 0.0));
            return options.RayPattern == LayoutRayPattern.XFan ? xFan.ToArray() : xFan.Union(yFan).ToArray();
        }

        if (count == 1)
        {
            return new[] { (0.0, 0.0) };
        }

        var center = (lower + upper) / 2.0;
        var radiusY = Math.Max(0.01, (upper - lower) / 2.0);
        var samples = new List<(double X, double Y)> { (0, center) };
        for (var index = 0; index < count - 1; index++)
        {
            var angle = 2.0 * Math.PI * index / (count - 1);
            samples.Add((Math.Cos(angle) * 0.85, center + (Math.Sin(angle) * radiusY)));
        }

        return samples;
    }

    private static bool IsSurfaceSelected(int surfaceNumber, LayoutBuildOptions options) =>
        (!options.FirstSurface.HasValue || surfaceNumber >= options.FirstSurface.Value)
        && (!options.LastSurface.HasValue || surfaceNumber <= options.LastSurface.Value);

    internal IReadOnlyList<Layout3DRaySegment> BuildRaySegments(
        RealRay sourceRay,
        IReadOnlyList<RayTraceSample> history)
    {
        if (history.Count == 0)
        {
            return Array.Empty<Layout3DRaySegment>();
        }

        var segments = new List<Layout3DRaySegment>(history.Count);
        var position = sourceRay.Origin;
        var direction = sourceRay.Direction;
        int? surfaceNumber = null, faceIndex = null;
        RayInteractionKind? kind = null;
        void Add(Vector3D target, int targetSurface, int? targetFace, Vector3D outgoing, RayInteractionKind? interaction)
        {
            var incident = surfaceNumber is null || surfaceNumber == _optic.SurfaceGroup.Items[0].Number
                && ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items[0]);
            segments.Add(new(ToLayoutPoint(position), ToLayoutPoint(target), ToLayoutDirection(direction),
                incident ? LayoutRaySegmentType.Incident : SegmentTypeFor(kind),
                incident ? LayoutRayInteractionType.None : kind is RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection
                    ? LayoutRayInteractionType.Reflective : InteractionTypeFor(surfaceNumber!.Value),
                surfaceNumber, targetSurface, faceIndex, targetFace));
            position = target; direction = outgoing; kind = interaction; surfaceNumber = targetSurface; faceIndex = targetFace;
        }
        foreach (var sample in history)
        {
            if (sample.GradientPath is { } path)
                for (int i = 1; i + 1 < path.Count; i++)
                    Add(path[i].Position, sample.SurfaceNumber, null, path[i].Direction, RayInteractionKind.Transmitted);
            if (sample.CompoundInteractions is { } interactions)
                foreach (var hit in interactions)
                    Add(hit.Position, sample.SurfaceNumber, hit.FaceIndex, hit.Direction, hit.InteractionKind);
            if (sample.CompoundInteractions is null || !sample.Vignetted)
                Add(sample.Position, sample.SurfaceNumber, null, sample.Direction, sample.InteractionKind);
        }

        return segments;
    }

    private LayoutRayInteractionType InteractionTypeFor(int surfaceNumber)
    {
        var surface = _optic.SurfaceGroup.Items.FirstOrDefault(item => item.Number == surfaceNumber);
        if (surface is null)
        {
            return LayoutRayInteractionType.None;
        }

        return surface.InteractionModel switch
        {
            DiffractiveInteractionModel => LayoutRayInteractionType.Diffractive,
            ThinLensInteractionModel => LayoutRayInteractionType.ThinLens,
            ParaxialLensInteractionModel => LayoutRayInteractionType.ThinLens,
            PhaseInteractionModel => LayoutRayInteractionType.Phase,
            RefractiveReflectiveInteractionModel model when model.IsReflective || surface.IsReflective =>
                LayoutRayInteractionType.Reflective,
            RefractiveReflectiveInteractionModel => LayoutRayInteractionType.Refractive,
            _ when surface.IsReflective => LayoutRayInteractionType.Reflective,
            _ => LayoutRayInteractionType.None
        };
    }

    private static LayoutRaySegmentType SegmentTypeFor(RayInteractionKind? kind) => kind switch
    {
        RayInteractionKind.Transmitted => LayoutRaySegmentType.Transmitted,
        RayInteractionKind.Reflected => LayoutRaySegmentType.Reflected,
        RayInteractionKind.TotalInternalReflection => LayoutRaySegmentType.TotalInternalReflection,
        _ => LayoutRaySegmentType.Unspecified
    };

    private IReadOnlyList<IReadOnlyList<OpticalSurface>> BuildLensGroups()
    {
        var surfaces = _optic.SurfaceGroup.Items;
        var groups = new List<IReadOnlyList<OpticalSurface>>();
        var lensSurfaces = new List<OpticalSurface>();

        for (var index = 1; index < surfaces.Count - 1; index++)
        {
            var surface = surfaces[index];
            if (surface.InteractionModel is CoordinateReferenceInteractionModel) continue;
            if (surface.IsReflective)
            {
                if (lensSurfaces.Count > 0)
                {
                    lensSurfaces.Add(surface);
                    groups.Add(lensSurfaces.ToArray());
                    lensSurfaces.Clear();
                }

                continue;
            }

            var currentIsGlass = HasOpticalMaterialAfter(surface);
            var previousIsGlass = index > 0 && HasOpticalMaterialAfter(surfaces[index - 1]);
            if (currentIsGlass)
            {
                lensSurfaces.Add(surface);
            }
            else if (previousIsGlass && lensSurfaces.Count > 0)
            {
                lensSurfaces.Add(surface);
                groups.Add(lensSurfaces.ToArray());
                lensSurfaces.Clear();
            }
        }

        if (lensSurfaces.Count > 1)
        {
            groups.Add(lensSurfaces.ToArray());
        }

        return groups;
    }

    private IReadOnlyList<Layout2DPoint> BuildExtendedSurfaceCurve(
        OpticalSurface surface,
        int surfaceSamples,
        double targetExtent)
    {
        var surfaceExtent = SurfaceExtent(surface);
        var points = BuildSurfaceCurvePoints(surface, surfaceSamples, surfaceExtent);
        if (targetExtent <= surfaceExtent + 1e-9)
        {
            return points;
        }

        var extended = new List<Layout2DPoint>(points.Count + 2)
        {
            BuildSurfaceProfilePoint(surface, -targetExtent, -surfaceExtent)
        };
        extended.AddRange(points);
        extended.Add(BuildSurfaceProfilePoint(surface, targetExtent, surfaceExtent));
        return extended;
    }

    private static IReadOnlyList<Layout2DPoint> BuildSurfaceCurvePoints(
        OpticalSurface surface,
        int surfaceSamples,
        double extent)
    {
        var points = new List<Layout2DPoint>(surfaceSamples);
        for (var index = 0; index < surfaceSamples; index++)
        {
            var t = index / (double)(surfaceSamples - 1);
            var y = -extent + (2.0 * extent * t);
            points.Add(BuildSurfaceProfilePoint(surface, y, y));
        }

        return points;
    }

    private static Layout2DPoint BuildSurfaceProfilePoint(OpticalSurface surface, double localY, double sagSampleY)
    {
        var global = surface.CoordinateSystem.ToGlobalPoint(
            new Vector3D(0, localY, SafeSag(surface, 0, sagSampleY)));
        return new Layout2DPoint(global.Z, global.Y);
    }

    private static IReadOnlyList<Layout3DPoint> BuildSurfaceRim(
        OpticalSurface surface,
        double extent,
        int rimSamples)
    {
        var rim = new List<Layout3DPoint>(rimSamples + 1);
        for (var index = 0; index <= rimSamples; index++)
        {
            var angle = (2.0 * Math.PI * index) / rimSamples;
            var x = Math.Cos(angle) * extent;
            var y = Math.Sin(angle) * extent;
            rim.Add(ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(
                new Vector3D(x, y, SafeSag(surface, x, y)))));
        }

        return rim;
    }

    private static ElementSurfaceMesh BuildElementSurface(
        OpticalSurface surface,
        int surfaceSamples,
        int angularSegments,
        double targetExtent)
    {
        var extent = SurfaceExtent(surface);
        // Sample the actual local sag at every azimuth, then transform the
        // complete point. Revolving a global YZ slice loses decenter, tilt
        // and any sag dependence on local X.
        Layout3DPoint Sample(double x, double y)
        {
            var radius = Math.Sqrt(x * x + y * y);
            var sagScale = radius > extent ? extent / radius : 1;
            return ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(new Vector3D(
                x, y, SafeSag(surface, x * sagScale, y * sagScale))));
        }

        var radialSegments = Math.Clamp((surfaceSamples - 1) / 2, 1, 96);
        var radii = Enumerable.Range(1, radialSegments)
            .Select(index => extent * index / radialSegments).ToList();
        // Preserve a flat local shoulder beyond the clear surface instead of
        // extrapolating its curvature into the mechanical edge.
        if (targetExtent > extent + 1e-9) radii.Add(targetExtent);
        var rings = radii.Select(radius => Enumerable.Range(0, angularSegments)
            .Select(index =>
            {
                var angle = 2 * Math.PI * index / angularSegments;
                return Sample(radius * Math.Cos(angle), radius * Math.Sin(angle));
            }).ToArray()).ToArray();
        var faces = new List<Layout3DSurfaceFace>(radii.Count * angularSegments);
        var center = Sample(0, 0);
        for (var angularIndex = 0; angularIndex < angularSegments; angularIndex++)
        {
            var next = (angularIndex + 1) % angularSegments;
            faces.Add(new Layout3DSurfaceFace(new[] { center, rings[0][angularIndex], rings[0][next] }));
        }
        for (var radialIndex = 1; radialIndex < rings.Length; radialIndex++)
        {
            for (var angularIndex = 0; angularIndex < angularSegments; angularIndex++)
            {
                var next = (angularIndex + 1) % angularSegments;
                faces.Add(new Layout3DSurfaceFace(new[]
                {
                    rings[radialIndex - 1][angularIndex], rings[radialIndex][angularIndex],
                    rings[radialIndex][next], rings[radialIndex - 1][next]
                }));
            }
        }

        var meridian = Enumerable.Range(0, surfaceSamples).Select(index =>
            Sample(0, -extent + 2 * extent * index / (surfaceSamples - 1))).ToList();
        if (targetExtent > extent + 1e-9)
        {
            meridian.Insert(0, Sample(0, -targetExtent));
            meridian.Add(Sample(0, targetExtent));
        }
        var rim = rings[^1].Append(rings[^1][0]).ToArray();
        return new ElementSurfaceMesh(rim, faces, meridian);
    }

    private sealed record ElementSurfaceMesh(
        IReadOnlyList<Layout3DPoint> Rim,
        IReadOnlyList<Layout3DSurfaceFace> Faces,
        IReadOnlyList<Layout3DPoint> Meridian);

    private static IReadOnlyList<Layout3DSurfaceFace> BuildSurfaceFaces(
        OpticalSurface surface,
        double extent,
        int surfaceSamples,
        int rimSamples)
    {
        var radialSegments = Math.Clamp((surfaceSamples - 1) / 4, 8, 48);
        var angularSegments = Math.Clamp(rimSamples, 32, 192);
        var center = ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(
            new Vector3D(0, 0, SafeSag(surface, 0, 0))));
        var rings = new List<IReadOnlyList<Layout3DPoint>>(radialSegments);

        for (var radialIndex = 1; radialIndex <= radialSegments; radialIndex++)
        {
            var radius = extent * radialIndex / radialSegments;
            var ring = new List<Layout3DPoint>(angularSegments);
            for (var angularIndex = 0; angularIndex < angularSegments; angularIndex++)
            {
                var angle = (2.0 * Math.PI * angularIndex) / angularSegments;
                var x = Math.Cos(angle) * radius;
                var y = Math.Sin(angle) * radius;
                ring.Add(ToLayoutPoint(surface.CoordinateSystem.ToGlobalPoint(
                    new Vector3D(x, y, SafeSag(surface, x, y)))));
            }

            rings.Add(ring);
        }

        var faces = new List<Layout3DSurfaceFace>(radialSegments * angularSegments);
        for (var angularIndex = 0; angularIndex < angularSegments; angularIndex++)
        {
            var nextAngularIndex = (angularIndex + 1) % angularSegments;
            faces.Add(new Layout3DSurfaceFace(new[]
            {
                center,
                rings[0][angularIndex],
                rings[0][nextAngularIndex]
            }));
        }

        for (var radialIndex = 1; radialIndex < rings.Count; radialIndex++)
        {
            var inner = rings[radialIndex - 1];
            var outer = rings[radialIndex];
            for (var angularIndex = 0; angularIndex < angularSegments; angularIndex++)
            {
                var nextAngularIndex = (angularIndex + 1) % angularSegments;
                faces.Add(new Layout3DSurfaceFace(new[]
                {
                    inner[angularIndex],
                    outer[angularIndex],
                    outer[nextAngularIndex],
                    inner[nextAngularIndex]
                }));
            }
        }

        return faces;
    }

    private static double VertexIndex(IMaterial material, double wavelength) => material is GradientIndexMaterial gradient
        ? gradient.InterfaceRefractiveIndex(Vector3D.Zero, wavelength) : material.RefractiveIndex(wavelength);

    private bool HasOpticalMaterialAfter(OpticalSurface surface)
    {
        return surface.MaterialAfter is UnresolvedMaterial
            || VertexIndex(surface.MaterialAfter, PrimaryWavelengthNanometers()) > 1.0001;
    }

    private bool IsStandaloneStop(OpticalSurface surface)
    {
        if (!surface.IsStop || !surface.IsPlane || surface.IsReflective)
        {
            return false;
        }

        var wavelength = PrimaryWavelengthNanometers();
        var surfaceIndex = _optic.SurfaceGroup.Items.IndexOf(surface);
        var materialBefore = surfaceIndex > 0
            ? _optic.SurfaceGroup.Items[surfaceIndex - 1].MaterialAfter
            : surface.MaterialBefore;
        if (materialBefore is UnresolvedMaterial || surface.MaterialAfter is UnresolvedMaterial)
            return false;
        var indexBefore = surfaceIndex > 0 && materialBefore is GradientIndexMaterial gradient
            ? gradient.InterfaceRefractiveIndex(_optic.SurfaceGroup.Items[surfaceIndex - 1].CoordinateSystem.ToLocalPoint(surface.CoordinateSystem.Origin), wavelength)
            : VertexIndex(materialBefore, wavelength);
        var indexAfter = VertexIndex(surface.MaterialAfter, wavelength);
        return Math.Abs(indexAfter - indexBefore) <= 1e-9;
    }

    private static double SurfaceExtent(OpticalSurface surface)
    {
        var extent = Math.Max(0.1, surface.SemiDiameter + surface.ChipZone);
        if (surface.Geometry is StandardGeometry standard && 1.0 + standard.Conic > 0)
        {
            var realDomain = Math.Abs(standard.Radius) / Math.Sqrt(1.0 + standard.Conic);
            extent = Math.Min(extent, realDomain * 0.98);
        }

        return extent;
    }

    private static double ElementExtent(OpticalSurface front, OpticalSurface back)
    {
        var target = Math.Max(
            Math.Max(SurfaceExtent(front), front.MechanicalSemiDiameter),
            Math.Max(SurfaceExtent(back), back.MechanicalSemiDiameter));
        var previous = 0.0;
        const int searchSteps = 256;
        const double minimumGap = 1e-6;

        for (var index = 1; index <= searchSteps; index++)
        {
            var current = target * index / searchSteps;
            if (ElementGap(front, back, current) > minimumGap)
            {
                previous = current;
                continue;
            }

            var low = previous;
            var high = current;
            for (var iteration = 0; iteration < 48; iteration++)
            {
                var middle = (low + high) / 2.0;
                if (ElementGap(front, back, middle) > minimumGap)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            return Math.Max(0.1, low * 0.995);
        }

        return target;
    }

    private static double ElementGap(OpticalSurface front, OpticalSurface back, double y)
    {
        return Math.Min(
            SurfaceZ(back, y) - SurfaceZ(front, y),
            SurfaceZ(back, -y) - SurfaceZ(front, -y));
    }

    private static double SurfaceZ(OpticalSurface surface, double y)
    {
        var extent = SurfaceExtent(surface);
        var sampledY = Math.Clamp(y, -extent, extent);
        return surface.CoordinateSystem.ToGlobalPoint(
            new Vector3D(0, sampledY, SafeSag(surface, 0, sampledY))).Z;
    }

    private static bool IsReferencePlane(OpticalSurface surface, int surfaceCount)
    {
        return surface.Number == 0 || surface.Number == surfaceCount - 1;
    }

    private static int NormalizeSampleCount(int surfaceSamples)
    {
        surfaceSamples = Math.Max(3, surfaceSamples);
        return surfaceSamples % 2 == 0 ? surfaceSamples + 1 : surfaceSamples;
    }

    private static double SafeSag(OpticalSurface surface, double x, double y)
    {
        var sag = surface.Geometry.Sag(x, y);
        return double.IsFinite(sag) ? sag : 0;
    }

    private double PrimaryWavelengthNanometers()
    {
        return _optic.Wavelengths.FirstOrDefault(wavelength => wavelength.IsPrimary)?.Nanometers
            ?? _optic.Wavelengths.FirstOrDefault()?.Nanometers
            ?? 587.6;
    }

    private static Vector3D Normalize(Vector3D vector)
    {
        var length = vector.Length;
        return length <= 1e-12 ? new Vector3D(0, 0, 1) : vector / length;
    }

    private static Layout3DPoint ToLayoutPoint(Vector3D point)
    {
        return new Layout3DPoint(point.X, point.Y, point.Z);
    }

    private static Layout3DDirection ToLayoutDirection(Vector3D direction)
    {
        var normalized = Normalize(direction);
        return new Layout3DDirection(normalized.X, normalized.Y, normalized.Z);
    }

    private (double ZMin, double ZMax, double YExtent) CalculateExtents(
        IReadOnlyList<Layout2DSurfaceCurve> surfaces,
        IReadOnlyList<Layout2DRayPath> rays)
    {
        var zValues = new List<double>();
        var yValues = new List<double>();

        foreach (var surface in surfaces)
        {
            foreach (var point in surface.Contours?.SelectMany(contour => contour) ?? surface.Points)
            {
                zValues.Add(point.Z);
                yValues.Add(point.Y);
            }
            if (surface.LocalFrame is { } frame)
                foreach (var point in new[] { frame.Origin, frame.XAxisEnd, frame.YAxisEnd, frame.ZAxisEnd })
                { zValues.Add(point.Z); yValues.Add(point.Y); }
        }

        foreach (var ray in rays)
        {
            foreach (var point in ray.Points)
            {
                zValues.Add(point.Z);
                yValues.Add(point.Y);
            }
        }

        if (zValues.Count == 0)
        {
            zValues.Add(0);
            zValues.Add(Math.Max(1, _optic.SurfaceGroup.TotalTrack));
        }

        var zMin = zValues.Min();
        var zMax = zValues.Max();
        var zSpan = Math.Max(1, zMax - zMin);
        zMin -= zSpan * 0.06;
        zMax += zSpan * 0.06;

        var yExtent = Math.Max(1, yValues.Select(Math.Abs).DefaultIfEmpty(1).Max());
        yExtent *= 1.2;

        return (zMin, zMax, yExtent);
    }

    private (double XExtent, double YExtent, double ZMin, double ZMax) Calculate3DExtents(
        IReadOnlyList<Layout3DSurfacePrimitive> surfaces,
        IReadOnlyList<Layout3DLensElement> elements,
        IReadOnlyList<Layout3DRayPath> rays)
    {
        var xValues = new List<double>();
        var yValues = new List<double>();
        var zValues = new List<double>();

        void Add(Layout3DPoint point)
        {
            xValues.Add(point.X);
            yValues.Add(point.Y);
            zValues.Add(point.Z);
        }

        foreach (var surface in surfaces)
        {
            if (surface.LocalFrame is { } frame)
                foreach (var point in new[] { frame.Origin, frame.XAxisEnd, frame.YAxisEnd, frame.ZAxisEnd }) Add(point);
            foreach (var point in surface.Rim)
            {
                Add(point);
            }

            foreach (var point in surface.MeridianY)
            {
                Add(point);
            }

            foreach (var point in surface.MeridianX)
            {
                Add(point);
            }

            foreach (var face in surface.Faces)
            {
                foreach (var point in face.Points)
                {
                    Add(point);
                }
            }
        }

        foreach (var element in elements)
        {
            foreach (var point in element.FrontFaces.Concat(element.BackFaces).SelectMany(face => face.Points))
                Add(point);
        }

        foreach (var ray in rays)
        {
            foreach (var point in ray.Points)
            {
                Add(point);
            }
        }

        if (zValues.Count == 0)
        {
            zValues.Add(0);
            zValues.Add(Math.Max(1, _optic.SurfaceGroup.TotalTrack));
        }

        var zMin = zValues.Min();
        var zMax = zValues.Max();
        var zSpan = Math.Max(1, zMax - zMin);
        zMin -= zSpan * 0.06;
        zMax += zSpan * 0.06;

        return (
            Math.Max(1, xValues.Select(Math.Abs).DefaultIfEmpty(1).Max()) * 1.2,
            Math.Max(1, yValues.Select(Math.Abs).DefaultIfEmpty(1).Max()) * 1.2,
            zMin,
            zMax);
    }

    private sealed record ViewerRaySpec(
        RealRay Ray,
        int FieldIndex,
        int PupilIndex,
        int WavelengthIndex,
        double WavelengthNanometers);
}
