using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.App.Panels;

internal readonly record struct PrismFaceId(int Part, int Number);
internal enum PrismView { Section, Model, Gap }

/// <summary>Orthographic views of the same extrusions and face IDs used by BuildAsset.</summary>
internal sealed class NonSequentialPrismPreview : Control
{
    private static readonly StyledProperty<IBrush?> Ink = AvaloniaProperty.Register<NonSequentialPrismPreview, IBrush?>("Ink");
    private static readonly StyledProperty<IBrush?> Second = AvaloniaProperty.Register<NonSequentialPrismPreview, IBrush?>("Second");
    private static readonly StyledProperty<IBrush?> Selected = AvaloniaProperty.Register<NonSequentialPrismPreview, IBrush?>("Selected");
    private static readonly StyledProperty<IBrush?> Paper = AvaloniaProperty.Register<NonSequentialPrismPreview, IBrush?>("Paper");
    private static readonly StyledProperty<IBrush?> Text = AvaloniaProperty.Register<NonSequentialPrismPreview, IBrush?>("Text");
    private readonly List<(PrismFaceId Face, Point[] Rim)> _hits = [];
    private readonly List<(PrismFaceId Face, Rect Bounds)> _badges = [];
    private PrismPlacement[] _parts = [];
    private Vector3D[][][] _corners = [];
    private Vector3D _pivot;
    private Size _fitSpan;
    private PrismFaceId _face;
    private double _gap;
    private double _azimuth = 34, _elevation = 23;
    private Vector _pan;
    private Point _start, _previous;
    private bool _moving, _panning;
    private IPointer? _pointer;
    public PrismView View { get; private set; }
    public double Zoom { get; private set; } = 1;
    public bool IsTransparent { get; set; } = true;
    public bool PanMode { get; set; }
    public event Action<PrismFaceId>? Picked;
    public event Action? ZoomChanged;

    static NonSequentialPrismPreview() => AffectsRender<NonSequentialPrismPreview>(Ink, Second, Selected, Paper, Text);

    public NonSequentialPrismPreview()
    {
        Name = "nsc-prism-profile";
        MinHeight = 245;
        ClipToBounds = true;
        this.BindThemeResource(Ink, ThemeResourceBindings.TextAccent);
        this.BindThemeResource(Second, ThemeResourceBindings.TextSuccess);
        this.BindThemeResource(Selected, ThemeResourceBindings.TextWarning);
        this.BindThemeResource(Paper, ThemeResourceBindings.Surface);
        this.BindThemeResource(Text, ThemeResourceBindings.TextPrimary);
    }

    public void Present(PrismPlacement[] parts, PrismFaceId face, PrismView view, double gap)
    {
        _parts = parts;
        _face = face;
        View = view;
        _gap = gap;
        if (parts.Length > 0) PrepareGeometry(parts);
        _hits.Clear();
        _badges.Clear();
        InvalidateVisual();
    }

    private void PrepareGeometry(PrismPlacement[] parts)
    {
        _corners = parts.Select(part =>
        {
            var profile = part.Design.Profile();
            return new[] { -.5, .5 }.Select(sign => profile.Select(v =>
                new Vector3D(v.X + part.X, part.Y + sign * part.Design.Depth, part.Z + v.Z)).ToArray()).ToArray();
        }).ToArray();
        var vertices = _corners.SelectMany(pair => pair).SelectMany(end => end).ToArray();
        var min = new Vector3D(vertices.Min(v => v.X), vertices.Min(v => v.Y), vertices.Min(v => v.Z));
        var max = new Vector3D(vertices.Max(v => v.X), vertices.Max(v => v.Y), vertices.Max(v => v.Z));
        _pivot = (min + max) * .5;
        // Fit the complete assembly in world space. Projected bounds change on every orbit.
        var diameter = 2 * vertices.Max(v => (v - _pivot).Length);
        _fitSpan = View == PrismView.Model ? new(diameter, diameter) : new(max.X - min.X, max.Z - min.Z);
    }

    public void Fit()
    {
        _azimuth = 34; _elevation = 23; _pan = default; Zoom = 1;
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    public void ZoomBy(double factor, Point? at = null)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var anchor = (at ?? center) - center;
        var next = Math.Clamp(Zoom * factor, .45, 4);
        _pan = anchor + (_pan - anchor) * (next / Zoom);
        Zoom = next;
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (View != PrismView.Model || _parts.Length == 0) return;
        ZoomBy(Math.Pow(1.15, e.Delta.Y), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        if (_pointer != null || _parts.Length == 0 || !(p.Properties.IsLeftButtonPressed || p.Properties.IsMiddleButtonPressed)) return;
        _pointer = e.Pointer;
        _start = _previous = p.Position;
        _moving = false;
        _panning = PanMode || p.Properties.IsMiddleButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_pointer != e.Pointer) return;
        var pos = e.GetPosition(this);
        if (!_moving && ((Vector)(pos - _start)).Length < 3) return;
        _moving = true;
        if (View != PrismView.Model) return;
        var delta = pos - _previous;
        _previous = pos;
        if (_panning) _pan += delta;
        else
        {
            _azimuth = (_azimuth - delta.X * .52) % 360;
            _elevation = Math.Clamp(_elevation + delta.Y * .52, -89, 89);
        }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _pointer = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pointer != e.Pointer) return;
        _pointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (!_moving && Hit(e.GetPosition(this)) is { } hit) Picked?.Invoke(hit);
    }

    internal PrismFaceId? Hit(Point p)
    {
        foreach (var (face, box) in _badges)
            if (box.Contains(p)) return face;
        // The final painted face is the foremost one. In section view, choose the nearest edge.
        PrismFaceId? nearest = null;
        double distance = 9;
        for (int k = _hits.Count - 1; k >= 0; k--)
        {
            var (id, rim) = _hits[k];
            if (rim.Length == 2)
            {
                Vector d = rim[1] - rim[0];
                var length = d.Length;
                if (length < 1e-9) continue;
                var t = Math.Clamp(Vector.Dot(p - rim[0], d) / (length * length), 0, 1);
                var error = ((Vector)(p - (rim[0] + d * t))).Length;
                if (error < distance) { distance = error; nearest = id; }
                continue;
            }
            bool inside = false;
            for (int i = 0; i < rim.Length; i++)
            {
                var a = rim[i]; var b = rim[(i + 1) % rim.Length];
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            if (inside) return id;
        }
        return nearest;
    }

    private static StreamGeometry Polygon(Point[] points)
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(points[0], true);
        foreach (var p in points.Skip(1)) path.LineTo(p);
        path.EndFigure(true);
        return geometry;
    }

    public override void Render(DrawingContext dc)
    {
        _hits.Clear();
        _badges.Clear();
        var width = Bounds.Width; var height = Bounds.Height;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (_parts.Length == 0 || width < 90 || height < 90 || GetValue(Ink) is not { } blue ||
            GetValue(Selected) is not { } gold || GetValue(Paper) is not { } paper || GetValue(Text) is not { } text) return;
        var green = GetValue(Second) ?? blue;
        var center = new Point(width / 2, height / 2);
        var labels = new List<Rect>();
        void Label(Point p, string value, IBrush brush, PrismFaceId? badge = null, bool optional = false)
        {
            var label = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                DisplayTypography.Typeface(), DisplayTypography.BodySmall, brush);
            var origin = new Point(Math.Clamp(p.X - label.Width / 2, 4, Math.Max(4, width - label.Width - 4)),
                Math.Clamp(p.Y - label.Height / 2, 2, Math.Max(2, height - label.Height - 2)));
            var box = new Rect(origin, new Size(label.Width, label.Height)).Inflate(new Thickness(4, 2));
            if (optional && labels.Any(r => r.Intersects(box))) return;
            labels.Add(box);
            if (badge is { } id)
            {
                _badges.Add((id, box));
                dc.DrawRectangle(paper, new Pen(brush, 1), box, 4, 4);
            }
            dc.DrawText(label, origin);
        }
        string Id(PrismFaceId id) => _parts.Length == 1 ? UiLocalization.Format("面 {0}", id.Number) : $"{(id.Part == 0 ? "A" : "B")}{id.Number}";
        void Edge(PrismFaceId id, Point a, Point b)
        {
            var c = id == _face ? gold : id.Part == 0 ? blue : green;
            var dash = _parts[id.Part].Design.Interactions[id.Number] == MeshFacetInteraction.Absorb ? DashStyle.Dash : null;
            dc.DrawLine(new Pen(c, id == _face ? 3.2 : 1.8, dash), a, b);
            _hits.Add((id, [a, b]));
        }
        if (View == PrismView.Gap && _parts.Length == 2)
        {
            for (var i = 0; i < 2; i++)
            {
                var id = new PrismFaceId(i, i == 0 ? 3 : 1);
                var y = center.Y + (i == 0 ? 32 : -32);
                var rect = new Rect(6, i == 0 ? y : 6, width - 12, center.Y - 38);
                using (dc.PushOpacity(.13)) dc.DrawRectangle(i == 0 ? blue : green, null, rect);
                Edge(id, new(6, y), new(width - 6, y));
                Label(rect.Center, Id(id), text);
            }
            var x = width * .24;
            dc.DrawLine(new Pen(text), new(x, center.Y - 32), new(x, center.Y + 32));
            foreach (var sign in new[] { -1, 1 })
            {
                var y = center.Y + sign * 32;
                dc.DrawGeometry(text, null, Polygon([new(x, y), new(x - 4, y - sign * 9), new(x + 4, y - sign * 9)]));
            }
            Label(center, $"{_gap:G6} μm", text);
            return;
        }

        bool model = View == PrismView.Model;
        var (sa, ca) = Math.SinCos(_azimuth * Math.PI / 180);
        var (sb, cb) = Math.SinCos(_elevation * Math.PI / 180);
        Point Project(double x, double y, double z) => model
            ? new(ca * x + sa * y, sb * (sa * x - ca * y) - cb * z) : new(x, -z);
        var scale = (model ? Zoom : 1) * Math.Min((width - 70) / _fitSpan.Width, (height - 64) / _fitSpan.Height);
        Point Screen(Vector3D vertex)
        {
            var p = vertex - _pivot;
            return center + (Vector)Project(p.X, p.Y, p.Z) * scale + (model ? _pan : default);
        }
        var badges = new List<(Point At, PrismFaceId Id)>();
        // The two RTIR bodies are separated by a plane normal to (-1, 0, 1).
        var order = _parts.Length == 2 && model && sb < sa * cb ? new[] { 1, 0 } : Enumerable.Range(0, _parts.Length).ToArray();
        foreach (var k in order)
        {
            var prism = _parts[k].Design;
            var near = _corners[k][0].Select(Screen).ToArray();
            var far = _corners[k][1].Select(Screen).ToArray();
            var side = k == 0 ? blue : green;
            int n = near.Length;
            if (!model)
            {
                using (dc.PushOpacity(.13)) dc.DrawGeometry(side, null, Polygon(near));
                if (_face.Part == k && (_face.Number == prism.FrontFace || _face.Number == prism.FrontFace + 1))
                    using (dc.PushOpacity(.2)) dc.DrawGeometry(gold, null, Polygon(near));
                for (int i = 0; i < n; i++)
                {
                    var id = new PrismFaceId(k, prism.EdgeFace(i));
                    var a = near[i]; var b = near[(i + 1) % n];
                    Edge(id, a, b);
                    Vector d = b - a;
                    if (d.Length > 32 && (_parts.Length > 1 || prism.Corners is not null || id.Number is 2 or 3))
                        badges.Add((a + d * .5 + new Vector(-d.Y, d.X) * (16 / d.Length), id));
                }
                if (_parts.Length == 1 && prism.Corners is null)
                {
                    var origin = near[0] + (near[1] - near[0]) * .5;
                    dc.DrawEllipse(side, null, origin, 3, 3);
                    Label(origin + new Vector(0, 16), $"{prism.BaseWidth:G6} mm", side);
                    Label(near[0] + new Vector(0, 16), $"{prism.LeftAngle:G5}°", side, optional: true);
                    Label(near[1] + new Vector(0, 16), $"{prism.RightAngle:G5}°", side, optional: true);
                    if (n == 4) Label(near[2] + (near[3] - near[2]) * .5 + new Vector(0, -16), $"{prism.TopWidth:G6} mm", side);
                }
                if (prism.Corners is not null && _parts.Length == 1)
                    for (int i = 0; i < n; i++)
                    {
                        dc.DrawEllipse(side, null, near[i], 3, 3);
                        Vector ray = near[i] - center;
                        Label(near[i] + ray * (16 / Math.Max(ray.Length, 1)), "ABCD"[i].ToString(), text, optional: true);
                    }
                continue;
            }

            var surfaces = new List<(PrismFaceId Id, Point[] Rim, double Area)>();
            void Surface(int face, Point[] rim)
            {
                double area = 0;
                for (int i = 0; i < rim.Length; i++)
                {
                    var a = rim[i]; var b = rim[(i + 1) % rim.Length];
                    area += a.X * b.Y - b.X * a.Y;
                }
                if (Math.Abs(area) > .001 && (IsTransparent || area < 0)) surfaces.Add((new(k, face), rim, area / 2));
            }
            Surface(prism.FrontFace, near);
            Surface(prism.FrontFace + 1, far.Reverse().ToArray());
            for (int i = 0; i < n; i++)
            {
                var j = (i + 1) % n;
                Surface(prism.EdgeFace(i), [near[i], far[i], far[j], near[j]]);
            }
            foreach (var (id, rim, area) in surfaces.OrderBy(f => f.Area < 0).ThenBy(f => f.Id == _face))
            {
                bool front = area < 0, selected = id == _face;
                var color = selected ? gold : prism.Interactions[id.Number] == MeshFacetInteraction.Absorb ? text : side;
                var geometry = Polygon(rim);
                if (!IsTransparent) dc.DrawGeometry(paper, null, geometry);
                double tint = selected ? .36 : id.Number == prism.FrontFace ? .25 : id.Number == 6 ? .1 : .17;
                using (dc.PushOpacity(front ? tint : selected ? .15 : .045)) dc.DrawGeometry(color, null, geometry);
                using (dc.PushOpacity(front || selected ? 1 : .32))
                    dc.DrawGeometry(null, new Pen(color, selected ? 2.6 : front ? 1.4 : 1, front ? null : DashStyle.Dash), geometry);
                _hits.Add((id, rim));
                if (front && (selected || Math.Abs(area) > 1200))
                    badges.Add((new(rim.Average(p => p.X), rim.Average(p => p.Y)), id));
            }
        }
        foreach (var (at, id) in badges.OrderByDescending(p => p.Id == _face))
        {
            if (at.X < 8 || at.Y < 8 || at.X > width - 8 || at.Y > height - 8 || model && Hit(at) != id) continue;
            var labelAt = at;
            var ink = id == _face ? gold : id.Part == 0 ? blue : green;
            if (model && at.Y < height * .32 && at.X > 86 && at.X < width - 86)
            {
                labelAt += new Vector(at.X > center.X ? 55 : -55, -22);
                dc.DrawLine(new Pen(ink), at, labelAt);
                dc.DrawEllipse(ink, null, at, 2, 2);
            }
            Label(labelAt, Id(id), ink, id, true);
        }
        if (model)
        {
            var o = new Point(width - 47, height - 48);
            void Axis(Point projection, IBrush brush, string name)
            {
                var delta = new Vector(projection.X, projection.Y);
                if (delta.Length < .2) return;
                dc.DrawLine(new Pen(brush, 1.5), o, o + delta * 23);
                Label(o + delta * 40, name, brush, optional: true);
            }
            Axis(Project(1, 0, 0), blue, "X"); Axis(Project(0, 1, 0), green, "Y"); Axis(Project(0, 0, 1), gold, "Z");
        }
    }
}
