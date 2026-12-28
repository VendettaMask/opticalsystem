using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class StrayLightPlot : TemplatedControl
{
    private readonly bool curve;
    internal StrayLightPlot(bool curve)
    {
        this.curve = curve;
        if (curve) DisplayTypography.TrackAnalysisAxes(this);
    }

    private Housing? _model;
    private Dictionary<int, SectionPartColors.Swatch> _colors = [];
    private DirectionResult? _selected;
    private IReadOnlyList<DirectionResult> _rows = [];
    private readonly List<(Point At, DirectionResult Row)> _points = [];
    public Action<DirectionResult>? Pick { get; init; }
    internal bool Full { get; set; }
    private double _zoom = 1;
    private Vector _pan;
    private Point? _drag;
    private bool _panning;
    private double _fitScale, _centerZ;
    private Diaphragm? _inspected;
    private bool _showEdge;
    internal double Zoom => _zoom;
    internal Point SectionPoint(double z, double radius) => new(
        Bounds.Width / 2 + _pan.X + (z - _centerZ) * _fitScale * _zoom,
        Bounds.Height / 2 + _pan.Y - radius * _fitScale * _zoom);

    internal void Fit()
    {
        _popup = null; _inspected = null; _zoom = 1; _pan = default; InvalidateVisual();
    }
    internal void Inspect(Seat front, Seat back)
    {
        _popup = null;
        if (_fitScale <= 0 || _model == null) return;
        _inspected = null;
        double lo = Math.Min(front.Inner, back.Inner), hi = Math.Max(front.Outer, back.Outer);
        double horizontal = Bounds.Width * .45 / Math.Max(2, back.Z - front.Z);
        double vertical = Bounds.Height * .60 / Math.Max(1, hi - lo);
        _zoom = Math.Clamp(Math.Min(horizontal, vertical) / _fitScale, 1, 32);
        _pan = new Vector(_centerZ - (front.Z + back.Z) / 2, (lo + hi) / 2) * (_fitScale * _zoom);
        InvalidateVisual();
    }

    internal void Inspect(Diaphragm aperture)
    {
        _popup = null;
        if (_fitScale <= 0 || _model == null || aperture.Radius is not double radius) return;
        // First show the entire radial section from the throat to the two
        // seats. Double-tap the same row again to inspect the bevel itself.
        _showEdge = (aperture.OuterRadius == null && aperture.Style == StopStyle.Original) || (_inspected == aperture && !_showEdge);
        _inspected = aperture;
        if (!_showEdge && aperture.MouthFrontZ is double front && aperture.MouthRearZ is double rear &&
            aperture.MouthRadius is double mouth)
        {
            double high = Math.Max(mouth, aperture.OuterRadius ?? 0) + _model.Settings.Wall;
            double scale = Math.Min((Bounds.Width - 50) / ((rear - front) * 1.35), (Bounds.Height - 50) / ((high - radius) * 1.25));
            _zoom = Math.Clamp(scale / _fitScale, 1, 64);
            _pan = new Vector(_centerZ - (front + rear) / 2, (high + radius) / 2) * (_fitScale * _zoom);
            InvalidateVisual();
            return;
        }
        double span = _showEdge ? 0 : aperture.OuterRadius!.Value - radius;
        if (!_showEdge && aperture.RetainerNumber is int retainer)
            span = _model.Parts[retainer - 1].MaxRadius - radius;
        _zoom = Math.Clamp((Bounds.Height - 48) / (_fitScale * Math.Max(span * 1.2, Math.Max(2, aperture.Thickness * 8))), 1, 64);
        _pan = new Vector(_centerZ - aperture.Z, radius + span / 2) * (_fitScale * _zoom);
        InvalidateVisual();
    }

    internal void Update(Housing? model, IReadOnlyList<DirectionResult> rows, DirectionResult? selected)
    {
        if (model != _model)
        {
            Fit();
            _colors = model == null ? [] : SectionPartColors.Assign(model.Parts);
        }
        _model = model; _rows = rows; _selected = selected; InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!curve && _model != null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Focus();
            if (e.ClickCount == 2) Fit();
            else { _drag = e.GetPosition(this); _panning = false; e.Pointer.Capture(this); }
            e.Handled = true;
        }
        if (!curve || _points.Count == 0) return;
        var p = e.GetPosition(this);
        Pick?.Invoke(_points.MinBy(x => Math.Pow(x.At.X - p.X, 2) + Math.Pow(x.At.Y - p.Y, 2)).Row);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (curve || _model == null) return;
        ZoomBy(Math.Pow(1.2, e.Delta.Y), e.GetPosition(this) - new Rect(Bounds.Size).Center);
        e.Handled = true;
    }

    private void ZoomBy(double factor, Vector anchor = default)
    {
        _popup = null;
        var next = Math.Clamp(_zoom * factor, 1, 64);
        _pan = next == 1 ? default : anchor - (anchor - _pan) * (next / _zoom);
        _zoom = next; InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (curve || _model == null) return;
        if (e.Key == Key.Escape && _popup != null)
        {
            _popup = null; InvalidateVisual(); e.Handled = true; return;
        }
        if (!InteractiveCanvasKeyboard.TryGetCommand(e.Key, out var command)) return;
        _popup = null;
        switch (command)
        {
            case InteractiveCanvasCommand.Reset: Fit(); break;
            case InteractiveCanvasCommand.ZoomIn: ZoomBy(1.2); break;
            case InteractiveCanvasCommand.ZoomOut: ZoomBy(1 / 1.2); break;
            case InteractiveCanvasCommand.Left: _pan += new Vector(-16, 0); break;
            case InteractiveCanvasCommand.Right: _pan += new Vector(16, 0); break;
            case InteractiveCanvasCommand.Up: _pan += new Vector(0, -16); break;
            case InteractiveCanvasCommand.Down: _pan += new Vector(0, 16); break;
        }
        InvalidateVisual();
        e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not { } last) return;
        var p = e.GetPosition(this);
        if (!_panning && ((Vector)(p - last)).Length < 4) return;
        _panning = true; _popup = null;
        _pan += p - last; _drag = p; InvalidateVisual(); e.Handled = true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_drag is { } start)
        {
            var point = e.GetPosition(this);
            if (!_panning && ((Vector)(point - start)).Length < 4) SelectAt(point);
            _drag = null; e.Pointer.Capture(null); e.Handled = true;
        }
        base.OnPointerReleased(e);
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _drag = null; base.OnPointerCaptureLost(e);
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        var w = Bounds.Width; var h = Bounds.Height;
        _points.Clear();
        PopupTitle = null;
        _shapes.Clear();
        _rims.Clear();
        if (_model is not { } model || w < 130 || h < 60) return;
        var ink = Foreground ?? Brushes.Gray;
        var outline = new Pen(ink, 1);
        var accent = new SolidColorBrush(ScientificColorMaps.ColorFor(ScientificColorMap.Viridis, .52));
        var warm = new SolidColorBrush(ScientificColorMaps.ColorFor(ScientificColorMap.Inferno, .72));
        void Label(string s, double x, double y)
        {
            var text = DisplayTypography.AxisText(s, ink);
            dc.DrawText(text, new(Math.Clamp(x, 1, Math.Max(1, w - text.Width - 2)), y));
        }
        if (curve)
        {
            if (_rows.Count == 0) return;
            var lo = _rows.Min(r => r.Theta); var hi = _rows.Max(r => r.Theta);
            var positive = _rows.Where(r => r.Pst > 0).Select(r => Math.Log10(r.Pst)).ToArray();
            double max = Math.Ceiling(positive.DefaultIfEmpty(0).Max());
            double min = Math.Min(max - 1, Math.Floor(positive.DefaultIfEmpty(-1).Min()));
            var size = DisplayTypography.AnalysisAxisFontSize;
            var left = Math.Max(68, size * 3.5);
            var bottom = h - Math.Max(29, 1.5 * size + 5);
            dc.DrawLine(outline, new(left, 15), new(left, bottom));
            dc.DrawLine(outline, new(left, bottom), new(w - 15, bottom));
            Label($"1e{max:0}", 2, 5); Label($"1e{min:0}", 2, bottom - 21 - size * .6); Label("0", left - size - 4, bottom - size * .6);
            Label($"{lo:G5}°", left - 8, bottom + 3); Label($"θ  {hi:G5}°", w - 80, bottom + 3);
            foreach (var group in _rows.GroupBy(r => r.Theta == 0 ? _selected?.Phi ?? 0 : r.Phi))
            {
                Point? previous = null;
                var pen = new Pen(group.Key == _selected?.Phi ? accent : ink, group.Key == _selected?.Phi ? 2 : 1);
                foreach (var r in group)
                {
                    var p = new Point(hi == lo ? (left + w - 15) / 2 : left + (w - 15 - left) * (r.Theta - lo) / (hi - lo),
                        r.Pst > 0 ? 15 + (max - Math.Log10(r.Pst)) / (max - min) * (bottom - 36) : bottom);
                    _points.Add((p, r));
                    if (previous is { } q && r.Pst > 0) dc.DrawLine(pen, q, p);
                    previous = r.Pst > 0 ? p : null;
                    bool selected = r == _selected;
                    dc.DrawEllipse(selected ? warm : pen.Brush, null, p, selected ? 5 : 2.8, selected ? 5 : 2.8);
                }
            }
            return;
        }
        using var clip = dc.PushClip(new Rect(Bounds.Size));
        var first = model.EntryZ;
        var end = Full ? model.SensorZ : model.Parts.Select(p => p.Z1).DefaultIfEmpty(model.Section.MaximumZ).Max();
        var extent = model.Parts.Select(p => p.MaxRadius).DefaultIfEmpty(model.Section.Interfaces.Max(f => f.MechanicalSemiDiameterMillimeters)).Max();
        if (Full) extent = Math.Max(extent, model.SensorWidth / 2);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var fit = Math.Min((w - 32) / (end - first), (h - 32) / (2 * extent));
        if (_fitScale > 0 && fit > 0 && fit != _fitScale) _pan *= fit / _fitScale;
        _fitScale = fit;
        var scale = _fitScale * _zoom;
        if (scale <= 0) return;
        _centerZ = (end + first) / 2;
        Point Plot(double z, double y) => SectionPoint(z, y);
        bool dark = ThemeRegistry.IsDarkVisual(ActualThemeVariant);
        var stopInk = SectionPartColors.Resolve(PartKind.Diaphragm).For(dark).Ink;
        dc.DrawLine(new Pen(ink, 1, DashStyle.Dash), Plot(first, 0), Plot(end, 0));
        void Polygon(List<Point> pts, IBrush fill, int hatch = 0, Pen? border = null, HousingPart? part = null, int? glass = null)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(pts[0], true);
                foreach (var p in pts.Skip(1)) c.LineTo(p);
                c.EndFigure(true);
            }
            _shapes.Add(new(g, part, glass));
            dc.DrawGeometry(fill, border ?? outline, g);
            if (hatch == 0) return;
            using var inside = dc.PushGeometryClip(g);
            var bounds = g.Bounds;
            var hatchPen = new Pen(border?.Brush ?? ink, .7);
            using var shading = dc.PushOpacity(.58);
            bounds = bounds.Intersect(new Rect(Bounds.Size));
            for (double x = bounds.Left - bounds.Height; x < bounds.Right + bounds.Height; x += 7)
                dc.DrawLine(hatchPen, new(x, bounds.Top), new(x + hatch * bounds.Height, bounds.Bottom));
        }
        static bool Plate(HousingPart p) => p.Kind is PartKind.Diaphragm or PartKind.GapBaffle or PartKind.Iris;
        // Draw the actual plate last so neither spacer outline hides a thin
        // section. Do not substitute a vertical stroke or an oversized dot.
        foreach (var piece in model.Parts.OrderBy(Plate))
        {
            var paint = _colors[piece.Number].For(dark);
            int hatch = Plate(piece) ? 0 : piece.Kind == PartKind.Barrel ? 1 : -1;
            var boundary = new Pen(paint.Ink, hatch == 0 ? .65 : 1);
            foreach (int sign in new[] { 1, -1 })
                Polygon(piece.Profile.Select(p => Plot(p.Z, sign * p.R)).ToList(), paint.Fill, hatch, boundary, piece);
        }
        var groupModel = model.Section;
        List<Point> Surface(int index)
        {
            var face = groupModel.Interfaces[index];
            int steps = (int)Math.Clamp(48 * Math.Sqrt(_zoom), 48, 384);
            var profile = face.Profile!;
            return Enumerable.Range(-steps, 2 * steps + 1).Select(k => profile.CapRadius * (k / (double)steps))
                .Prepend(-profile.Radius).Append(profile.Radius).Distinct()
                .Select(r => Plot(profile.Z(Math.Abs(r)), r)).ToList();
        }
        for (int j = 0; j < groupModel.Interfaces.Count - 1; j++)
            if (!groupModel.IsAmbientRegion(j))
                Polygon(Surface(j).Concat(Surface(j + 1).AsEnumerable().Reverse()).ToList(),
                    new SolidColorBrush(accent.Color, .16), glass: j);
        if (Full)
        {
            var a = Plot(model.SensorZ, model.SensorWidth / 2);
            var b = Plot(model.SensorZ, -model.SensorWidth / 2);
            dc.DrawLine(new Pen(warm, 3), a, b);
            _rims.Add(new(a, b, null));
        }
        if (_selected is { } row)
        {
            using var raysClip = dc.PushClip(new Rect(Plot(first, 0).X, 0, (end - first) * scale, h));
            foreach (var ray in row.Paths)
            {
                // Use a meridian through the attributed hit so a skew ray's
                // first scatter or reflection lies on the displayed outline.
                double angle = row.Phi * Math.PI / 180;
                if (ray.ProjectionEvent is int index)
                {
                    var hit = ray.Points[index];
                    if (hit.X != 0 || hit.Y != 0) angle = Math.Atan2(hit.Y, hit.X);
                }
                var pen = new Pen(ray.Stray ? warm : accent, ray.Events.Count > 0 ? 2 : 1.15);
                Point? prev = null;
                for (int i = 0; i < ray.Points.Count; i++)
                {
                    var point = ray.Points[i];
                    var p = Plot(point.Z, point.X * Math.Cos(angle) + point.Y * Math.Sin(angle));
                    if (prev is { } q && point.Z >= first)
                    {
                        if (q.X < Plot(first, 0).X && p.X > q.X) q += (p - q) * ((Plot(first, 0).X - q.X) / (p.X - q.X));
                        dc.DrawLine(pen, q, p);
                    }
                    if (ray.Events.Contains(i)) dc.DrawEllipse(warm, new Pen(Background, 1), p, 4, 4);
                    prev = p;
                }
            }
        }
        foreach (var mount in model.Mounts)
            foreach (var seat in new[] { mount.Front, mount.Back })
                foreach (int sign in new[] { 1, -1 })
                {
                    if (seat.BearingWidth > 0)
                        dc.DrawLine(new Pen(warm, 3), Plot(seat.Z, sign * seat.Inner), Plot(seat.Z, sign * seat.Outer));
                    else dc.DrawEllipse(warm, null, Plot(seat.Z, sign * seat.Radius), 2.5, 2.5);
                }
        foreach (var d in model.Diaphragms)
        {
            if (d.Radius is not double radius) continue;
            var rimInk = d.Role == ApertureRole.GapBaffle
                ? SectionPartColors.Resolve(PartKind.GapBaffle).For(dark).Ink : stopInk;
            foreach (int sign in new[] { 1, -1 })
            {
                var edge = Plot(d.Z, sign * radius);
                _rims.Add(new(edge, edge, d));
                void DrawRim(Pen pen, Point a, Point b)
                {
                    dc.DrawLine(pen, a, b);
                    _rims.Add(new(a, b, d));
                }
                if (d.Mount == ApertureMount.Integral && d.PartNumber is int number)
                {
                    var profilePoints = model.Parts[number - 1].Profile;
                    for (int j = 1; j < profilePoints.Count - 1; j++)
                    {
                        if (profilePoints[j] != (d.Z, radius)) continue;
                        if (d.Style == StopStyle.FixedFlare)
                            for (int k = Math.Max(1, j - 3); k <= Math.Min(profilePoints.Count - 1, j + 4); k++)
                            {
                                var u = profilePoints[k - 1]; var v = profilePoints[k];
                                _rims.Add(new(Plot(u.Z, sign * u.R), Plot(v.Z, sign * v.R), d));
                            }
                        var a = profilePoints[j - 1]; var b = profilePoints[j + 1];
                        var bevelPen = new Pen(rimInk, 1.25);
                        DrawRim(bevelPen, Plot(a.Z, sign * a.R), edge);
                        DrawRim(bevelPen, edge, Plot(b.Z, sign * b.R));
                        break;
                    }
                }
                if (d.Mount != ApertureMount.Plate && _selected == null)
                {
                    // A witness mark locates a short curved rim or a bare
                    // reference at the correct height without implying a plate.
                    DrawRim(new Pen(rimInk, 1), edge - new Vector(6, 0), edge + new Vector(6, 0));
                }
                if (d.Mount == ApertureMount.Surface && d.Surface is int i && model.Section.Interfaces[i - 1].Profile is { } profile)
                {
                    var last = edge;
                    for (int j = 1; j <= 24 && radius < profile.Radius; j++)
                    {
                        double r = Math.Min(profile.Radius, radius + (profile.Radius - radius) * j / 24);
                        var next = Plot(profile.Z(r), sign * r);
                        DrawRim(new Pen(rimInk, 2), last, next);
                        last = next;
                    }
                }
            }
        }
        DrawPopup(dc, model, ink, dark);
    }
}
