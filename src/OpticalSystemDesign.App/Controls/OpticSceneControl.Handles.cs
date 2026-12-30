using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.App.Controls;

internal sealed record ObjectHandleTarget(Vector3D Origin, Matrix3x3 Basis, IReadOnlySet<int> Moving,
    bool Rotate, Func<NonSequentialTransform, long?> Commit);

public sealed partial class OpticSceneControl
{
    private ObjectHandleTarget? _handles;
    private HandleDrag? _handleDrag;
    private HandlePreview? _pendingPreview;
    private HandleCamera? _handleCamera;
    private int _hoverAxis = -1;
    private Cursor? _handleCursor;
    internal sealed record HandleCamera(double X, double Y, double Z, double Scale, Size Size);
    internal long? PendingHandleRevision { get; private set; }
    internal bool DraggingHandle => _handleDrag is not null;
    internal IReadOnlyList<AxisHandle> Handles { get; private set; } = [];
    internal sealed record AxisHandle(int Index, Vector3D Axis, Point Center, Vector PixelsPerMm,
        Vector U, Vector V, Vector Tangent, Point[] Path, Point Label, HandleCamera Camera)
    {
        internal bool Rotate => Path.Length > 2;
        internal bool EndOn => !Rotate && Path.Length == 1;
        internal Point RingPoint(double angle) => Center + U * Math.Cos(angle) + V * Math.Sin(angle);
        internal double Angle(Point point)
        {
            var relative = point - Center;
            var determinant = Cross2(U, V);
            return Math.Atan2(Cross2(U, relative) / determinant, Cross2(relative, V) / determinant);
        }
    }

    private sealed class HandleDrag(ObjectHandleTarget target, AxisHandle? handle, HandleCamera camera, Point start, IPointer pointer)
    {
        internal ObjectHandleTarget Target { get; } = target;
        internal AxisHandle? Handle { get; } = handle;
        internal HandleCamera Camera { get; } = camera;
        internal Vector3D RotationAxis { get; set; } = handle?.Axis ?? default;
        internal Point Start { get; } = start;
        internal IPointer Pointer { get; } = pointer;
        internal double StartAngle { get; } = handle is { Rotate: true } && handle.Tangent == default ? handle.Angle(start) : 0;
        internal double Amount { get; set; }
        internal HandlePreview? Preview { get; set; }
    }

    private sealed record HandlePreview(SceneMesh FixedMesh, SceneMesh MovingMesh,
        SceneSurface3Dto[] FixedObjects, SceneSurface3Dto[] MovingObjects, Vector3D Center)
    {
        internal Vector3D Offset { get; set; }
        internal Matrix3x3 Rotation { get; set; } = Matrix3x3.Identity;
        internal ScenePoint3Dto Transform(ScenePoint3Dto point)
        {
            var value = Center + Offset + Rotation.Transform(new Vector3D(point.X, point.Y, point.Z) - Center);
            return new(value.X, value.Y, value.Z);
        }
    }

    internal void SetHandles(ObjectHandleTarget? target)
    {
        CancelHandleDrag();
        _handles = target;
        Handles = [];
        SetHover(-1);
        InvalidateVisual();
    }

    private void SetHover(int index)
    {
        if (_hoverAxis == index) return;
        _hoverAxis = index;
        Cursor = index < 0 ? null : _handleCursor ??= new Cursor(StandardCursorType.Hand);
        InvalidateVisual();
    }

    private static double Cross2(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
    private static double ProjectOn(Vector a, Vector b) => (a.X * b.X + a.Y * b.Y) / (b.X * b.X + b.Y * b.Y);
    private static double PathDistance(Point point, Point[] path)
    {
        var best = ((Vector)(point - path[0])).Length;
        for (int i = 1; i < path.Length; i++)
        {
            Vector line = path[i] - path[i - 1];
            if (line.Length < 1e-6) continue;
            Vector offset = point - path[i - 1];
            best = Math.Min(best, (offset - line * Math.Clamp(ProjectOn(offset, line), 0, 1)).Length);
        }
        return best;
    }

    internal AxisHandle? HandleAt(Point point)
    {
        AxisHandle? hit = null;
        double best = 8;
        foreach (var axis in Handles)
            if (((Vector)(point - axis.Label)).Length <= 10) return axis;
        foreach (var axis in Handles)
        {
            var distance = PathDistance(point, axis.Path);
            if (distance < best) { best = distance; hit = axis; }
        }
        return hit;
    }

    private bool BeginHandleDrag(PointerPressedEventArgs e, Point position)
    {
        if (_handles is not { } target || e.KeyModifiers != KeyModifiers.None || Handles.Count == 0) return false;
        var axis = HandleAt(position);
        // Only a hit on an explicitly selected body may start an unconstrained edit.
        if (axis is null && (ObjectNumberAt(position) is not { } number || !HighlightedObjectNumbers.Contains(number)))
            return false;
        _handleDrag = new(target, axis, Handles[0].Camera, position, e.Pointer);
        e.Pointer.Capture(this);
        SetHover(axis?.Index ?? -1);
        InvalidateVisual();
        e.Handled = true;
        return true;
    }

    private void UpdateHandleDrag(HandleDrag drag, Point position)
    {
        if (Scene?.ThreeDimensional is not { } scene) return;
        Vector difference = position - drag.Start;
        if (drag.Preview is null && difference.Length < 3) return;
        if (drag.Preview is null)
        {
            // Split the retained geometry just once. Each pointer event changes the projection
            // of the moving mesh only. Old traced rays do not belong to the draft geometry.
            var groups = scene.Surfaces.ToLookup(s => drag.Target.Moving.Contains(s.SurfaceNumber));
            var fixedObjects = groups[false].ToArray();
            var movingObjects = groups[true].ToArray();
            drag.Preview = new(BuildMesh(scene with { Surfaces = fixedObjects, Rays = [] }),
                BuildMesh(scene with { Surfaces = movingObjects, Rays = [] }, drawAxis: false),
                fixedObjects, movingObjects, drag.Target.Origin);
        }
        if (drag.Handle is not { } axis)
        {
            // Invert the orthographic projection at the selected body's depth.
            var (sy, cy) = Math.SinCos(_yaw);
            var (sp, cp) = Math.SinCos(_pitch);
            var right = new Vector3D(sy, 0, cy);
            var down = new Vector3D(cy * sp, -cp, -sy * sp);
            if (drag.Target.Rotate)
            {
                drag.RotationAxis = down * difference.X - right * difference.Y;
                drag.Amount = difference.Length * .01 * 180 / Math.PI;
            }
            else
            {
                var offset = (right * difference.X + down * difference.Y) / (drag.Camera.Scale * _viewport.Zoom);
                drag.Preview.Offset = offset with { Y = offset.Y / VerticalStretch };
                drag.Amount = drag.Preview.Offset.Length;
            }
        }
        else if (!axis.Rotate)
        {
            drag.Amount = ProjectOn(difference, axis.PixelsPerMm);
            drag.Preview.Offset = axis.Axis * drag.Amount;
        }
        else if (axis.Tangent != default)
            drag.Amount = ProjectOn(difference, axis.Tangent) * 180 / Math.PI;
        else if (((Vector)(position - axis.Center)).Length > 4)
        {
            var angle = axis.Angle(position);
            var fromStart = (angle - drag.StartAngle) * 180 / Math.PI;
            drag.Amount += Math.IEEERemainder(fromStart - drag.Amount, 360);
        }
        if (drag.Target.Rotate)
            drag.Preview.Rotation = drag.Amount == 0 ? Matrix3x3.Identity
                : NonSequentialTransform.RotationMatrix(drag.RotationAxis, drag.Amount);
        InvalidateVisual();
    }

    private void FinishHandleDrag(HandleDrag drag, Point position)
    {
        UpdateHandleDrag(drag, position);
        CancelHandleDrag();
        if (drag.Preview is null)
        {
            if (drag.Handle is null) PickObjectAt(position);
            return;
        }
        if (Math.Abs(drag.Target.Rotate ? Math.IEEERemainder(drag.Amount, 360) : drag.Amount) < 1e-10) return;
        NonSequentialTransform command = drag.Target.Rotate ? new NonSequentialTransform.Rotate(drag.RotationAxis, drag.Amount)
            : new NonSequentialTransform.Move(drag.Preview.Offset);
        if (drag.Target.Commit(command) is not { } revision) return;
        // Keep the final pose visible while the new layout trace is being prepared.
        _handleCamera = drag.Camera;
        _pendingPreview = drag.Preview;
        PendingHandleRevision = revision;
        Handles = [];
    }

    private void CancelHandleDrag()
    {
        if (_handleDrag is not { } drag) return;
        _handleDrag = null;
        if (drag.Pointer.Captured == this) drag.Pointer.Capture(null);
        SetHover(-1);
        InvalidateVisual();
    }

    private void ResetHandleProjection(bool resetCamera = false)
    {
        CancelHandleDrag();
        Handles = [];
        SetHover(-1);
        if (resetCamera) _handleCamera = null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_handleDrag is null) SetHover(-1);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        CancelHandleDrag();
        base.OnLostFocus(e);
    }

    private static StreamGeometry HandlePath(Point[] points, bool filled = false)
    {
        var path = new StreamGeometry();
        using var stream = path.Open();
        stream.BeginFigure(points[0], filled);
        foreach (var p in points.AsSpan(1)) stream.LineTo(p);
        stream.EndFigure(filled);
        return path;
    }

    private void DrawHandles(DrawingContext context, Func<ScenePoint3Dto, Point> project, HandleCamera camera)
    {
        if (_handles is not { } target || _pendingPreview is not null || _renderSceneForExport) return;
        var pivot = target.Origin + (_handleDrag?.Preview?.Offset ?? default);
        var center = project(new(pivot.X, pivot.Y, pivot.Z));
        var scale = camera.Scale * _viewport.Zoom;
        if (!Finite(center) || !(scale > 0)) { Handles = []; return; }
        var radius = Math.Clamp(Math.Min(Bounds.Width, Bounds.Height) * 0.18, 40, 76);
        Vector3D[] world = [target.Basis.Transform(new(1, 0, 0)), target.Basis.Transform(new(0, 1, 0)), target.Basis.Transform(new(0, 0, 1))];
        Vector Screen(Vector3D axis) => ProjectDirectionToView(new(axis.X, axis.Y * VerticalStretch, axis.Z));
        var screen = world.Select(Screen).ToArray();
        var axes = new AxisHandle[3];
        var view = ViewDirection(_yaw, _pitch);
        double Depth(Vector3D axis) => view.X * axis.X + view.Y * axis.Y + view.Z * axis.Z;
        for (var i = 0; i < 3; i++)
        {
            var direction = screen[i];
            var perMm = direction * scale;
            Point[] path;
            var label = center;
            Vector u = default, v = default, tangent = default;
            if (target.Rotate)
            {
                int j = (i + 1) % 3, k = (i + 2) % 3;
                u = screen[j] * radius;
                v = screen[k] * radius;
                // An edge-on ring projects to a line. Slide along its front tangent
                // instead of inverting a nearly singular ellipse.
                if (Math.Abs(Cross2(u, v)) < radius * radius * 0.15)
                    tangent = v * Depth(world[j]) - u * Depth(world[k]);
                path = new Point[97];
                for (int p = 0; p < path.Length; p++)
                {
                    var (sin, cos) = Math.SinCos(p * Math.Tau / (path.Length - 1));
                    path[p] = center + u * cos + v * sin;
                }
            }
            else if (direction.Length < 0.12)
            {
                perMm = new(0, -scale);
                path = [center];
            }
            else
            {
                var unit = direction / direction.Length;
                var length = radius * (0.72 + 0.34 * direction.Length);
                // A camera looking across an axis plane can put two arrows on the same ray.
                if (axes.Take(i).Any(a => !a.EndOn && ((Vector)(a.Label - center) / ((Vector)(a.Label - center)).Length - unit).Length < 0.32))
                    length = radius * 0.38;
                var tip = center + unit * length;
                path = [center + unit * 12, tip];
                label = tip + unit * 14;
            }
            axes[i] = new(i, world[i], center, perMm, u, v, tangent, path, label, camera);
        }
        if (target.Rotate)
        {
            // Label a point on each ring away from intersections and viewport edges.
            for (int i = 0; i < axes.Length; i++)
            {
                var other = axes.Where(a => a.Index != i).ToArray();
                var viewport = new Rect(Bounds.Size).Deflate(13);
                double Score(Point p)
                {
                    double clearance = other.Min(a => PathDistance(p, a.Path));
                    double separation = i == 0 ? radius : axes.Take(i).Min(a => ((Vector)(p - a.Label)).Length);
                    // Round away projection noise so opposite points don't trade places on zoom.
                    return Math.Round(Math.Min(35, clearance) + ((Vector)(p - center)).Length * 0.18 +
                        Math.Min(radius, separation) * 0.5, 2) + (viewport.Contains(p) ? 100 : 0);
                }
                var label = axes[i].Path.Where((_, index) => index % 4 == 0).MaxBy(Score);
                axes[i] = axes[i] with { Label = label };
            }
        }
        Handles = axes;
        var active = _handleDrag?.Handle?.Index ?? _hoverAxis;
        var outline = ThemeBrush(ThemeResourceBindings.SceneOrientationFill, Brushes.White);
        var colors = OrientationAxesForRendering();
        foreach (var axis in axes.OrderBy(a => a.Index == active))
        {
            var color = new SolidColorBrush(colors[axis.Index].Color);
            var width = active == axis.Index ? 4.5 : target.Rotate ? 2.4 : 3.2;
            if (axis.EndOn) continue;
            var path = HandlePath(axis.Path);
            context.DrawGeometry(null, new Pen(outline, width + 2.5), path);
            context.DrawGeometry(null, new Pen(color, width), path);
            if (!target.Rotate)
            {
                var tip = axis.Path[1];
                Vector along = tip - center;
                along /= along.Length;
                var side = new Vector(-along.Y, along.X) * (width + 2);
                var back = tip - along * 12;
                context.DrawGeometry(color, new Pen(outline, 1), HandlePath([tip + along * 3, back + side, back - side], true));
            }
        }
        if (_handleDrag is { Handle.Rotate: true, Preview: not null } turn && turn.Handle.Tangent == default)
        {
            var ring = turn.Handle;
            var start = ring.RingPoint(turn.StartAngle);
            var end = ring.RingPoint(turn.StartAngle + turn.Amount * Math.PI / 180);
            var pen = new Pen(new SolidColorBrush(colors[ring.Index].Color), 1.8);
            context.DrawLine(new Pen(outline, 2, DashStyle.Dash), center, start);
            context.DrawLine(new Pen(outline, 4), center, end);
            context.DrawLine(pen, center, end);
            context.DrawEllipse(outline, pen, end, 4, 4);
        }
        context.DrawEllipse(outline, new Pen(ThemeBrush(ThemeResourceBindings.SceneOrientationBorder, Brushes.Gray), 1.5), center, 5, 5);
        foreach (var axis in axes)
        {
            var brush = new SolidColorBrush(colors[axis.Index].Color);
            var label = new FormattedText(colors[axis.Index].Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                DisplayTypography.Typeface(), 12, Brushes.White);
            double size = active == axis.Index ? 11 : 9;
            context.DrawEllipse(brush, new Pen(outline, 1.5), axis.Label, size, size);
            context.DrawText(label, axis.Label - new Vector(label.Width / 2, label.Height / 2));
        }
        if (_handleDrag is { } drag)
        {
            var label = drag.Handle is { } handle ? colors[handle.Index].Label + "  " : "";
            var value = drag.Target.Rotate ? $"{label}{drag.Amount:+0.###;-0.###;0}°" : $"{label}{drag.Amount:+0.####;-0.####;0} mm";
            var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                DisplayTypography.Typeface(), DisplayTypography.Body, Brushes.White);
            var x = Math.Clamp(center.X - text.Width / 2, 12, Math.Max(12, Bounds.Width - text.Width - 12));
            var y = center.Y - radius - text.Height - 34;
            if (y < 10) y = center.Y + radius + 30;
            y = Math.Clamp(y, 10, Math.Max(10, Bounds.Height - text.Height - 10));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(235, 26, 42, 63)), null,
                new Rect(x - 8, y - 4, text.Width + 16, text.Height + 8), 5, 5);
            context.DrawText(text, new Point(x, y));
        }
    }
}
