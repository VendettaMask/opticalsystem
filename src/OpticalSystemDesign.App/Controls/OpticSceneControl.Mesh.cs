using System.Numerics;
using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

public sealed partial class OpticSceneControl
{
    private sealed record GeometryBounds(ScenePoint3Dto[] Points, ScenePoint3Dto Center, double ZMin,
        double ZMax, double XExtent, double YExtent, bool OpticalOnly);
    private readonly Dictionary<(Scene3Dto, bool, bool), GeometryBounds> _geometryBounds = new();
    private Scene3Dto? _boundsOwner;
    private GeometryBounds RetainedBounds(Scene3Dto scene, bool objectFit, bool rays)
    {
        if (!ReferenceEquals(_boundsOwner, Scene?.ThreeDimensional))
        { _geometryBounds.Clear(); _boundsOwner = Scene?.ThreeDimensional; }
        if (_geometryBounds.TryGetValue((scene, objectFit, rays), out var cached)) return cached;
        var hasGeometry = scene.Surfaces.Any(s => s.RenderRole != SceneSurfaceRenderRole.Source && s.Faces.Any(f => f.Points.Count > 0));
        var paths = rays ? scene.Rays.SelectMany(r => hasGeometry
            ? r.Segments.Where(s => s.SegmentType != SceneRaySegmentType.Unspecified).SelectMany(s => new[] { s.Start, s.End }) : r.Points) : [];
        var points = objectFit ? scene.Surfaces.SelectMany(s => s.Faces.SelectMany(f => f.Points)).Concat(paths)
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z)).ToArray() : [];
        var minX = points.Length == 0 ? 0 : points.Min(p => p.X); var maxX = points.Length == 0 ? 0 : points.Max(p => p.X);
        var minY = points.Length == 0 ? 0 : points.Min(p => p.Y); var maxY = points.Length == 0 ? 0 : points.Max(p => p.Y);
        var minZ = points.Length == 0 ? scene.ZMin : points.Min(p => p.Z); var maxZ = points.Length == 0 ? scene.ZMax : points.Max(p => p.Z);
        var result = new GeometryBounds(points, new((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2), minZ, maxZ,
            points.Length == 0 ? scene.XExtent : Math.Max(1, (maxX - minX) / 2),
            points.Length == 0 ? scene.YExtent : Math.Max(1, (maxY - minY) / 2),
            scene.Surfaces.All(s => s.RenderRole == SceneSurfaceRenderRole.OpticalSurface));
        _geometryBounds[(scene, objectFit, rays)] = result;
        return result;
    }
    private sealed record MeshKey(Scene3Dto Scene, OpticSceneRenderMode Mode, OpticSceneVisualStyle Style,
        bool Cutaway, bool Rays, bool Arrows, double RayWidth, OpticSceneRayColorMode RayColor,
        bool NonSequential, int? Surface, string Objects);
    private readonly Dictionary<Scene3Dto, (MeshKey Key, SceneMesh Mesh)> _sceneMeshes =
        new(ReferenceEqualityComparer.Instance);
    private readonly List<(SceneMesh Mesh, SceneMeshFrame Frame)> _meshPickingFrames = [];
    private bool _meshPickDirty;

    internal SceneMesh RetainedMesh(Scene3Dto scene)
    {
        var key = new MeshKey(scene, RenderMode, VisualStyle, CutawayEnabled, ShowRays, ShowRayArrows,
            RayLineWidth, RayColorMode, Scene?.NonSequentialLayoutResult is not null,
            HighlightedSurfaceNumber, string.Join(",", HighlightedObjectNumbers.Order()));
        if (_sceneMeshes.TryGetValue(scene, out var cached) && cached.Key == key) return cached.Mesh;
        // Keep the current scene and its configuration slices, not every previously opened file.
        if (_sceneMeshes.Count > 0 && !ReferenceEquals(_meshOwner, Scene?.ThreeDimensional)) _sceneMeshes.Clear();
        _meshOwner = Scene?.ThreeDimensional;
        var mesh = BuildMesh(scene);
        _sceneMeshes[scene] = (key, mesh);
        return mesh;
    }
    private Scene3Dto? _meshOwner;

    private SceneMesh BuildMesh(Scene3Dto scene, bool drawAxis = true)
    {
        _ = GlassMaterials;
        var origin = new ScenePoint3Dto(0, 0, (scene.ZMin + scene.ZMax) / 2);
        if (scene.Surfaces.SelectMany(s => s.Faces).SelectMany(f => f.Points)
            .FirstOrDefault(p => double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z)) is { } first)
            origin = first;
        var vertices = new List<SceneMeshVertex>(); var opaque = new List<uint>();
        var transparent = new List<uint>(); var lines = new List<SceneMeshLine>();
        var picks = new List<SceneMeshPickFace>();
        var solid = VisualStyle == OpticSceneVisualStyle.SolidModel;
        var forceOpaque = solid && RenderMode == OpticSceneRenderMode.Solid;
        Vector3 V(ScenePoint3Dto p) => new((float)(p.X - origin.X), (float)(p.Y - origin.Y), (float)(p.Z - origin.Z));
        bool Highlight(int n) => n == HighlightedSurfaceNumber || HighlightedObjectNumbers.Contains(n);
        void Face(IReadOnlyList<ScenePoint3Dto> source, Color? color, double opacity = 1,
            double ior = 0, double thickness = 0, bool side = false, bool clip = true, bool makeOpaque = false)
        {
            if (!double.IsFinite(ior)) { ior = 0; color = ((ISolidColorBrush)ThreeDLensCutBrush).Color; }
            var points = (CutawayEnabled && clip ? ClipPolygonToCutaway(source) : source).Select(V).ToArray();
            if (points.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))) return;
            var indices = SceneMeshMath.Triangulate(points);
            if (indices.Length == 0) return;
            var normal = Vector3.Normalize(Vector3.Cross(points[indices[1]] - points[indices[0]], points[indices[2]] - points[indices[0]]));
            var offset = (uint)vertices.Count;
            var c = SceneMeshMath.Color(makeOpaque ? WithAlpha(color ?? Colors.White, 255) : color ?? Colors.White, DisplayOpacity(opacity));
            if (ior > 0 && color is null) c = new(-1, -1, -1, c.W);
            foreach (var p in points) vertices.Add(new(p, normal, c, new((float)ior, (float)thickness, side ? 1 : 0, makeOpaque ? 1 : 0)));
            var target = c.W >= 0.9999f && (ior <= 0 || makeOpaque) ? opaque : transparent;
            foreach (var i in indices) target.Add(offset + i);
        }
        void Path(IReadOnlyList<ScenePoint3Dto> points, IPen pen, double opacity = 1, bool clip = true,
            bool overlay = false, bool arrow = false, bool behindTransparent = false, bool unbounded = false)
        {
            if (pen.Brush is not ISolidColorBrush brush) return;
            var paths = CutawayEnabled && clip ? ClipPolylineToCutaway(points) : new[] { points };
            foreach (var path in paths)
                for (var i = 1; i < path.Count; i++)
                {
                    var a = V(path[i - 1]); var b = V(path[i]);
                    if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || !float.IsFinite(a.Z)
                        || !float.IsFinite(b.X) || !float.IsFinite(b.Y) || !float.IsFinite(b.Z)) continue;
                    lines.Add(new(a, b, SceneMeshMath.Color(brush.Color, opacity * brush.Opacity),
                        (float)pen.Thickness, overlay, arrow && i == path.Count - 1, pen.DashStyle is not null, behindTransparent, unbounded));
                }
        }
        void Outline(IReadOnlyList<ScenePoint3Dto> face, IPen pen, double opacity = 1, bool clip = true)
        {
            var points = CutawayEnabled && clip ? ClipPolygonToCutaway(face) : face;
            if (points.Count > 1) Path(points.Append(points[0]).ToArray(), pen, opacity, false);
        }

        var settings = scene.Surfaces.ToDictionary(s => (s.ConfigurationNumber, s.SurfaceNumber));
        var rendered = new HashSet<(int, int)>();
        foreach (var e in scene.LensElements)
        {
            var front = settings.GetValueOrDefault((e.ConfigurationNumber, e.FrontSurfaceNumber));
            var back = settings.GetValueOrDefault((e.ConfigurationNumber, e.BackSurfaceNumber));
            var tint = GlassColorFor(e.Material);
            var thickness = ElementThickness(e, settings);
            foreach (var (surface, number, faces, rim) in new[] {
                (front, e.FrontSurfaceNumber, e.FrontFaces, e.FrontRim),
                (back, e.BackSurfaceNumber, e.BackFaces, e.BackRim) })
            {
                if (surface is { HideSurface: true } || (surface?.Opacity ?? 1) <= 0) continue;
                var color = SurfaceColorFor(surface?.SurfaceColor) ?? tint;
                if (RenderMode != OpticSceneRenderMode.Wireframe && rendered.Add((e.ConfigurationNumber, number)))
                    foreach (var face in faces) Face(face.Points,
                        Highlight(number) ? ((ISolidColorBrush)SelectedSurfaceFaceBrush).Color : color,
                        surface?.Opacity ?? 1, Highlight(number) ? 0 : e.RefractiveIndex, thickness, makeOpaque: forceOpaque);
                if ((!forceOpaque || faces.Count == 0) && surface is not { HideEdges: true })
                    Path(rim, Highlight(number) ? SelectedSurfacePen : color is { } c ? new Pen(new SolidColorBrush(c), solid ? 1.2 : 1.7)
                        : solid ? SolidLensEdgePen : ThreeDLensEdgePen, surface?.Opacity ?? 1);
            }
            if (front is not { HideEdges: true } && e.Opacity > 0)
            {
                var count = Math.Min(e.FrontRim.Count, e.BackRim.Count) - 1;
                if (RenderMode != OpticSceneRenderMode.Wireframe)
                {
                    for (var i = 0; i < count; i++) Face([e.FrontRim[i], e.FrontRim[i + 1], e.BackRim[i + 1], e.BackRim[i]],
                        tint, e.Opacity, e.RefractiveIndex, thickness, true, makeOpaque: forceOpaque);
                    if (CutawayEnabled) foreach (var cap in CutawayCapsForRendering(e))
                        Face(cap, tint ?? ((ISolidColorBrush)(solid ? SolidLensCutBrush : ThreeDLensCutBrush)).Color,
                            e.Opacity, makeOpaque: forceOpaque);
                }
                else for (var i = 0; i < count; i += Math.Max(1, count / 4))
                    Path([e.FrontRim[i], e.BackRim[i]], solid ? SolidLensMeridianPen : ThreeDWirePen, e.Opacity);
            }
        }
        var elementNumbers = scene.LensElements.SelectMany(e => new[] {
            (e.ConfigurationNumber, e.FrontSurfaceNumber), (e.ConfigurationNumber, e.BackSurfaceNumber) }).ToHashSet();
        foreach (var s in scene.Surfaces)
        {
            if (s.HideSurface || s.Opacity <= 0) continue;
            var highlighted = Highlight(s.SurfaceNumber);
            if (s.RenderRole != SceneSurfaceRenderRole.OpticalSurface)
            {
                foreach (var face in s.Faces)
                {
                    var visible = CutawayEnabled ? ClipPolygonToCutaway(face.Points) : face.Points;
                    if (visible.Count < 3) continue;
                    picks.Add(new(s.SurfaceNumber, visible.Select(V).ToArray()));
                    if (RenderMode != OpticSceneRenderMode.Wireframe)
                        Face(visible, ((ISolidColorBrush)(highlighted ? SelectedSurfaceFaceBrush : NonSequentialObjectBrush(s))).Color,
                            s.Opacity, clip: false, makeOpaque: forceOpaque && s.RenderRole == SceneSurfaceRenderRole.NonSequentialObject);
                    if (!s.HideEdges) Outline(visible, highlighted ? SelectedSurfacePen : NonSequentialOutlinePen(s), s.Opacity, false);
                }
                continue;
            }
            var inElement = elementNumbers.Contains((s.ConfigurationNumber, s.SurfaceNumber));
            if (solid && s.IsImageSurface)
                foreach (var face in s.Faces) Face(face.Points, SurfaceColorFor(s.SurfaceColor) is { } c
                    ? WithAlpha(c, 30) : ((ISolidColorBrush)SolidImageSurfaceBrush).Color, s.Opacity, clip: false);
            var drawSurface = (!forceOpaque || !inElement || highlighted)
                && (s.IsPolygonGroup || s.SurfaceColor is not null || !inElement || RenderMode == OpticSceneRenderMode.Wireframe);
            if ((!drawSurface && !s.IsImageSurface) || s.HideEdges) continue;
            IPen pen = highlighted ? SelectedSurfacePen : SurfaceColorFor(s.SurfaceColor) is { } custom
                ? new Pen(new SolidColorBrush(custom), 1.7) : s.IsStandaloneStop ? StopPen
                : s.IsReferencePlane ? solid ? SolidReferencePlanePen : ReferencePlanePen
                : solid ? SolidLensEdgePen : ThreeDWirePen;
            var clip = !s.IsReferencePlane && !s.IsImageSurface;
            if (s.IsPolygonGroup) foreach (var face in s.Faces) Outline(face.Points, pen, s.Opacity, clip);
            else
            {
                Path(s.Rim, pen, s.Opacity, clip);
                if (!solid && !s.IsReferencePlane) { Path(s.MeridianY, pen, s.Opacity, clip); Path(s.MeridianX, pen, s.Opacity, clip); }
            }
        }
        if (drawAxis) Path([new(0, 0, scene.ZMin), new(0, 0, scene.ZMax)], solid ? SolidAxisPen : AxisPen, clip: false, behindTransparent: true, unbounded: true);
        if (ShowRays)
        {
            // Escape tails show an unbounded direction. They must not expand the
            // depth interval until nearby optical faces lose depth precision.
            var boundedObjects = scene.Surfaces.Any(s => s.RenderRole != SceneSurfaceRenderRole.OpticalSurface)
                && scene.Surfaces.Any(s => s.RenderRole != SceneSurfaceRenderRole.Source && s.Faces.Any(f => f.Points.Count > 0));
            var reference = scene.Rays.Select(r => r.FinalIntensity).DefaultIfEmpty(1).Max();
            foreach (var ray in scene.Rays)
            {
                var pen = RayPenFor(ray.FieldIndex, ray.WavelengthNanometers, ray.Vignetted, RayLineWidth,
                    RayLayoutOpacity(ray.FinalIntensity, reference, Scene?.NonSequentialLayoutResult is not null),
                    ray.ConfigurationNumber, ray.WavelengthIndex);
                foreach (var segment in ray.Segments)
                {
                    var oriented = OrientSegment(segment);
                    Path([oriented.Start, oriented.End], pen, overlay: !solid, arrow: ShowRayArrows, behindTransparent: solid,
                        unbounded: boundedObjects && segment.SegmentType == SceneRaySegmentType.Unspecified);
                }
            }
        }
        return new(origin, vertices.ToArray(), opaque.ToArray(), transparent.ToArray(), lines.ToArray(), picks.ToArray());
    }

    private bool DrawRetainedMesh(DrawingContext context, Scene3Dto scene, Func<ScenePoint3Dto, Point> project,
        Func<ScenePoint3Dto, double> depth, SceneMesh? preview = null)
    {
        var mesh = preview ?? RetainedMesh(scene);
        var o = mesh.Origin; var p = project(o);
        var x = project(new(o.X + 1, o.Y, o.Z)) - p;
        var y = project(new(o.X, o.Y + 1, o.Z)) - p;
        var z = project(new(o.X, o.Y, o.Z + 1)) - p;
        var radius = mesh.Radius * Math.Max(1, VerticalStretch) * 2;
        var d = depth(o);
        var matrix = new Matrix4x4((float)(2 * x.X / Bounds.Width), (float)(-2 * x.Y / Bounds.Height), (float)(-(depth(new(o.X + 1, o.Y, o.Z)) - d) / radius), 0,
            (float)(2 * y.X / Bounds.Width), (float)(-2 * y.Y / Bounds.Height), (float)(-(depth(new(o.X, o.Y + 1, o.Z)) - d) / radius), 0,
            (float)(2 * z.X / Bounds.Width), (float)(-2 * z.Y / Bounds.Height), (float)(-(depth(new(o.X, o.Y, o.Z + 1)) - d) / radius), 0,
            (float)(2 * p.X / Bounds.Width - 1), (float)(1 - 2 * p.Y / Bounds.Height), 0, 1);
        var direction = ViewDirection(_yaw, _pitch);
        var frame = new SceneMeshFrame(matrix, new((float)direction.X, (float)direction.Y, (float)direction.Z), Bounds.Size,
            RenderMode == OpticSceneRenderMode.Transparent);
        if (preview is null) { _meshPickingFrames.Add((mesh, frame)); _meshPickDirty = true; }
        try { context.Custom(new SceneMeshDrawOperation(mesh, frame)); return true; }
        catch (NotSupportedException) { return false; } // vector-only recording/export contexts
    }
}
