using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Laboratories.NanoInk;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed class NanoViewport : NanoDrawing
{
    // Display only. Material sampling uses the analytic libctl geometry.
    private static IEnumerable<NanoVertex> Outline(NanoStructure item, double radius)
    {
        if (item.WedgeDegrees != null) yield return new(0, 0);
        int count = item.WedgeDegrees == null ? 48 : 49;
        for (int i = 0; i < count; i++)
        {
            var (sin, cos) = Math.SinCos((item.WedgeStartDegrees + (item.WedgeDegrees ?? 360) * i / 48) * Math.PI / 180);
            yield return new(radius * cos, radius * sin);
        }
    }

    private readonly string _view;
    private NanoScene _model = NanoScene.Example;
    private int _selected, _column = 3, _row = 3;
    private const double HomeYaw = .55, HomeTilt = .35;
    private double _yaw = HomeYaw, _tilt = HomeTilt, _zoom = 1;
    private Point? _down, _last;
    private readonly List<(Rect Bounds, int Index, int X, int Y, Geometry? Face)> _hits = [];
    internal Action<int, int, int>? Selected;
    internal bool ShowRegion = true, ShowIllumination = true, ShowMonitor = true;

    private static Point[] CutCorners(NanoFieldMonitor monitor, Func<double, double, double, Point> project)
    {
        var cut = monitor.Section!;
        Point At(double u, double v)
        {
            var p = monitor.Point(u * cut.WidthNm, v * cut.HeightNm);
            return project(p.X, p.Y, p.Z);
        }
        return [At(-.5, -.5), At(.5, -.5), At(.5, .5), At(-.5, .5)];
    }

    internal NanoViewport(string view) { _view = view; Name = "nano-view-" + view; }
    internal void ShowScene(NanoScene model, int selected, int column, int row)
    {
        _model = model;
        _selected = selected;
        _column = column; _row = row;
        InvalidateVisual();
    }

    internal void Fit()
    {
        _yaw = HomeYaw; _tilt = HomeTilt; _zoom = 1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) { Fit(); return; }
        _down = _last = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_view != "3D" || _last is not { } p || e.Pointer.Captured != this) return;
        var pt = e.GetPosition(this);
        _yaw += (pt.X - p.X) * .009;
        _tilt = Math.Clamp(_tilt + (pt.Y - p.Y) * .008, .08, 1.49);
        _last = pt;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_down is not { } p) return;
        _down = _last = null;
        e.Pointer.Capture(null);
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - p.X) + Math.Abs(point.Y - p.Y) > 4) return;
        for (int i = _hits.Count - 1; i >= 0; i--)
        {
            var hit = _hits[i];
            if (hit.Bounds.Contains(point) && (hit.Face == null || hit.Face.FillContains(point)))
            {
                Selected?.Invoke(hit.Index, hit.X, hit.Y);
                return;
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * Math.Pow(1.13, e.Delta.Y), .25, 16);
        InvalidateVisual();
        e.Handled = true;
    }

    public override void Render(DrawingContext c)
    {
        base.Render(c);
        var w = Bounds.Width; var h = Bounds.Height;
        _hits.Clear();
        if (w < 50 || h < 46) return;
        c.DrawRectangle(Background, null, new Rect(Bounds.Size));
        if (_view == "3D" && ThemeBrush(ThemeResourceBindings.SceneBackground) is ISolidColorBrush primary
            && ThemeBrush(ThemeResourceBindings.SceneBackgroundAlt) is ISolidColorBrush secondary)
        {
            var wash = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft,
                EndPoint = RelativePoint.BottomRight,
                GradientStops = { new GradientStop(primary.Color, 0), new GradientStop(secondary.Color, 1) }
            };
            c.DrawRectangle(wash, null, new Rect(Bounds.Size));
        }
        if (_view == "3D") DrawOrbitView(c, w, h); else Section(c, w, h);
        Write(c, _view, _view == "3D" ? 15 : 9, 15, w > 290 ? 15 : 13, bold: true);
    }

    private static string Tint(NanoMaterial material) => material switch
    {
        NanoMaterial.Silica => "#68B7DE",
        NanoMaterial.Silicon => "#606B9B",
        NanoMaterial.SiliconNitride => "#348F8D",
        _ => "#047EAD"
    };

    private void DrawOrbitView(DrawingContext c, double w, double h)
    {
        var m = _model;
        double ax = Math.Cos(_yaw), ay = Math.Sin(_yaw), sin = Math.Sin(_tilt), cos = Math.Cos(_tilt);
        double x = m.BaseX / 2, y = m.BaseY / 2, high = Math.Max(m.SourceZ, m.MonitorZ), low = -m.Thickness;
        var domain = m.Finite?.HalfExtents(m.MeshStep, m.Pml);
        bool substrate = m.Finite?.IncludeSubstrate != false;
        if (domain is { } size)
        {
            x = Math.Max(size.X, substrate ? x : 0);
            y = Math.Max(size.Y, substrate ? y : 0);
            high = size.Z;
            low = -Math.Max(size.Z, substrate ? m.Thickness : 0);
        }
        foreach (var obj in m.Structures)
        {
            x = Math.Max(x, Math.Abs(obj.X) + ((obj.CountX - 1) * obj.PitchX + obj.SizeX) / 2);
            y = Math.Max(y, Math.Abs(obj.Y) + ((obj.CountY - 1) * obj.PitchY + obj.SizeY) / 2);
            high = Math.Max(high, obj.Z + obj.Height / 2);
            low = Math.Min(low, obj.Z - obj.Height / 2);
        }
        double rx = domain?.X ?? x + m.Margin * .5, ry = domain?.Y ?? y + m.Margin * .5;
        var mid = (high + low) / 2;
        // Fit the whole orbit, not the projected bounds of the current frame.
        // Yaw sweeps a disk in XY, and tilt can project its radius and half-height onto Y.
        var radiusXY = Math.Sqrt(Math.Pow(Math.Max(x, rx), 2) + Math.Pow(Math.Max(y, ry), 2));
        var halfHeight = (high - low) / 2;
        var radius3D = Math.Sqrt(radiusXY * radiusXY + halfHeight * halfHeight);
        var scale = _zoom * Math.Min(.958 * w / (2 * radiusXY), .902 * h / (2 * radius3D));
        var pivot = new Point(w / 2, h / 2);
        double Depth(double a, double b) => ay * a - ax * b;
        Point Project(double a, double b, double z) => pivot + new Point(ax * a + ay * b,
            Depth(a, b) * sin - (z - mid) * cos) * scale;
        Point[] Face(double a, double b, double z, double dx = 0, double dy = 0) =>
            [Project(dx - a, dy - b, z), Project(dx + a, dy - b, z),
             Project(dx + a, dy + b, z), Project(dx - a, dy + b, z)];
        void Prism(double a, double b, double z0, double z1, double dx, double dy, IBrush top, IBrush side,
            IPen outline, int index = -1, int column = 0, int row = 0)
        {
            void Surface(IBrush brush, params Point[] points)
            {
                var path = Poly(c, brush, outline, points);
                if (index >= 0) _hits.Add((path.Bounds, index, column, row, path));
            }
            var bottom = Face(a, b, z0, dx, dy); var cap = Face(a, b, z1, dx, dy);
            for (int i = 0; i < 4; i++)
            {
                var j = (i + 1) % 4;
                if (bottom[j].X <= bottom[i].X) continue;
                Surface(side, bottom[i], bottom[j], cap[j], cap[i]);
            }
            Surface(top, cap);
        }

        var shadow = new RadialGradientBrush
        {
            GradientStops =
            { new GradientStop(Color.Parse("#4B16466A"), 0), new GradientStop(Color.Parse("#00234F76"), 1) }
        };
        var center = Project(0, 0, -m.Thickness);
        if (substrate) c.DrawEllipse(shadow, null, center, .54 * w * _zoom, .29 * h * _zoom);
        var glass = Fade("#BEA9DBF8", "#A660B5DD", true);
        glass.GradientStops.Insert(1, new GradientStop(Color.Parse("#C467A7C9"), .18));
        glass.GradientStops.Insert(2, new GradientStop(Color.Parse("#D0BEF3FF"), .42));
        glass.GradientStops.Insert(3, new GradientStop(Color.Parse("#B579B4D0"), .77));
        if (substrate)
            Prism(m.BaseX / 2, m.BaseY / 2, -m.Thickness, 0, 0, 0,
                Fade("#86AAE2FF", "#D3D5F0FB"), glass,
                new Pen(_selected == -1 ? Brushes.Orange : Ink("#79ACD2"), .9));
        var region = new Pen(Ink("#3889FF"), 1.1, new DashStyle([5, 4], 0));
        var upper = Face(rx, ry, high); var lower = Face(rx, ry, low);
        if (domain is { } box)
        {
            void Frame(double a, double b, double z, Pen pen)
            {
                var top = Face(a, b, z);
                var bottom = Face(a, b, -z);
                Poly(c, null, pen, top);
                Poly(c, null, pen, bottom);
                for (int i = 0; i < 4; i++) c.DrawLine(pen, top[i], bottom[i]);
            }
            if (ShowRegion) Frame(rx, ry, box.Z, new Pen(Ink("#8A6685B7"), 1));
            double a = rx - box.Pml, b = ry - box.Pml, z = box.Z - box.Pml;
            if (Math.Min(a, Math.Min(b, z)) > 0)
            {
                if (ShowRegion) Frame(a, b, z, region);
                if (ShowMonitor)
                    foreach (var monitor in m.Monitors.Where(x => x.Section == null))
                    {
                        double d = monitor.OffsetNm;
                        Point[] points = monitor.Plane switch
                        {
                            NanoFieldPlane.XZ => [Project(-a, d, -z), Project(a, d, -z), Project(a, d, z), Project(-a, d, z)],
                            NanoFieldPlane.YZ => [Project(d, -b, -z), Project(d, b, -z), Project(d, b, z), Project(d, -b, z)],
                            _ => Face(a, b, d)
                        };
                        Poly(c, Fade("#7843EBFC", "#225DDCEF"), new Pen(Ink("#269DB6"), 1), points);
                    }
            }
        }
        else if (ShowRegion)
        {
            Poly(c, null, region, upper);
            for (int i = 0; i < 4; i++) if (lower[i].Y < center.Y) c.DrawLine(region, upper[i], lower[i]);
        }
        if (ShowMonitor && domain == null && m.FieldMonitor?.Section == null)
            Poly(c, Fade("#7843EBFC", "#225DDCEF"), new Pen(Ink("#6490DAF5"), .7), Face(x, y, m.MonitorZ));

        var objects = new List<(int Id, NanoStructure Item, int I, int J, double X, double Y, double Sort)>();
        for (int n = 0; n < m.Structures.Length; n++)
        {
            foreach (var obj in m.Structures[n].Parts())
            for (int i = 0; i < obj.CountX; i++)
                for (int j = 0; j < obj.CountY; j++)
                {
                    double a = obj.CenterX(i), b = obj.CenterY(j);
                    objects.Add((n, obj, i, j, a, b, Depth(a, b) * cos + obj.Z * sin));
                }
        }
        objects.Sort((a, b) => a.Sort.CompareTo(b.Sort));
        var sides = new Dictionary<NanoMaterial, IBrush>();
        var tops = new Dictionary<NanoMaterial, IBrush>();
        foreach (var material in m.Structures.Select(o => o.Material).Distinct())
        {
            string color = Tint(material);
            var side = Fade("#073954", "#032D40", true);
            side.GradientStops.Insert(1, new GradientStop(Color.Parse(color), .12));
            side.GradientStops.Insert(2, new GradientStop(Color.Parse("#024962"), .50));
            side.GradientStops.Insert(3, new GradientStop(Color.Parse("#055670"), .85));
            sides[material] = side;
            tops[material] = Fade("#60D6F2", color);
        }
        var highlight = new Pen(Ink("#FFAD09"), 2);
        var edge = new Pen(Ink("#6BD8F8"), .7);
        foreach (var cell in objects)
        {
            var s = cell.Item;
            var bottom = Project(cell.X, cell.Y, s.Z - s.Height / 2);
            var top = Project(cell.X, cell.Y, s.Z + s.Height / 2);
            bool pick = cell.Id == _selected && cell.I == _column && cell.J == _row;
            // Display operands independently so a cut or mask can still be selected.
            using var opacity = c.PushOpacity(s.Operation == NanoOperation.Union ? 1 : .42);
            var outline = pick ? highlight : s.Operation == NanoOperation.Union ? edge :
                new Pen(Ink(s.Operation == NanoOperation.Difference ? "#FF6A49" : "#AD5FFF"), 1.7, new DashStyle([4, 2], 0));
            if (s.Shape is NanoShape.Cone or NanoShape.Wedge)
            {
                Point[] Ring(double radius, double z) => Outline(s, radius).Select(v =>
                    Project(cell.X + v.X, cell.Y + v.Y, z)).ToArray();
                var lowerCap = Ring(s.Radius, s.Z - s.Height / 2);
                var upperCap = Ring(s.TopRadius ?? s.Radius, s.Z + s.Height / 2);
                if (s.Radius > 0) Poly(c, sides[s.Material], outline, lowerCap);
                for (int i = 0; i < lowerCap.Length; i++)
                {
                    int j = (i + 1) % lowerCap.Length;
                    var wall = Poly(c, sides[s.Material], s.WedgeDegrees != null && j < 2 ? outline : null,
                        lowerCap[i], lowerCap[j], upperCap[j], upperCap[i]);
                    _hits.Add((wall.Bounds, cell.Id, cell.I, cell.J, wall));
                }
                if (s.TopRadius != 0)
                {
                    var face = Poly(c, tops[s.Material], outline, upperCap);
                    _hits.Add((face.Bounds, cell.Id, cell.I, cell.J, face));
                }
                continue;
            }
            if (s.Vertices is { } polygon)
            {
                Point[] Cap(double z) => polygon.Select(v => Project(cell.X + v.X, cell.Y + v.Y, z)).ToArray();
                var down = Cap(s.Z - s.Height / 2);
                var up = Cap(s.Z + s.Height / 2);
                for (int i = 0; i < polygon.Length; i++)
                {
                    int j = (i + 1) % polygon.Length;
                    var side = Poly(c, sides[s.Material], outline, down[i], down[j], up[j], up[i]);
                    _hits.Add((side.Bounds, cell.Id, cell.I, cell.J, side));
                }
                var cap = Poly(c, tops[s.Material], outline, up);
                _hits.Add((cap.Bounds, cell.Id, cell.I, cell.J, cap));
                continue;
            }
            if (s.Shape == NanoShape.Ellipsoid)
            {
                var silhouette = new Point[48];
                for (int i = 0; i < silhouette.Length; i++)
                {
                    var (v, u) = Math.SinCos(2 * Math.PI * i / silhouette.Length);
                    double a = s.Width * (ax * u + ay * sin * v), b = s.Length * (ay * u - ax * sin * v);
                    double d = -s.Height * cos * v, norm = 2 * Math.Sqrt(a*a + b*b + d*d);
                    silhouette[i] = Project(cell.X + s.Width * a / norm, cell.Y + s.Length * b / norm, s.Z + s.Height * d / norm);
                }
                var shape = Poly(c, tops[s.Material], outline, silhouette);
                _hits.Add((shape.Bounds, cell.Id, cell.I, cell.J, shape));
                continue;
            }
            if (s.Shape == NanoShape.Box)
            {
                Prism(s.Width / 2, s.Length / 2, s.Z - s.Height / 2, s.Z + s.Height / 2,
                    cell.X, cell.Y, tops[s.Material], sides[s.Material], outline, cell.Id, cell.I, cell.J);
                continue;
            }
            double r = s.SizeX / 2 * scale;
            double ryCell = r * sin;
            var body = new Rect(top.X - r, top.Y, 2 * r, Math.Max(0, bottom.Y - top.Y));
            _hits.Add((new Rect(body.X, body.Y - ryCell, body.Width, body.Height + 2 * ryCell), cell.Id, cell.I, cell.J, null));
            if (substrate && objects.Count < 512 && s.Z - s.Height / 2 == 0)
            {
                c.DrawEllipse(shadow, null, bottom + new Point(r * .25, 3), 2.2 * r, ryCell * 3);
                var reflection = Fade("#63034266", "#0008587B");
                c.DrawRectangle(reflection, null, new Rect(bottom.X - r, bottom.Y, 2 * r,
                    Math.Min(scale * m.Thickness, body.Height * .6)));
            }
            c.DrawEllipse(sides[s.Material], pick ? highlight : null, bottom, r, ryCell);
            c.DrawRectangle(sides[s.Material], null, body);
            if (pick)
            {
                c.DrawLine(highlight, body.TopLeft, body.BottomLeft);
                c.DrawLine(highlight, body.TopRight, body.BottomRight);
            }
            c.DrawEllipse(tops[s.Material], outline, top, r, ryCell);
        }
        if (ShowMonitor)
            foreach (var monitor in m.Monitors.Where(x => x.Section != null))
                Poly(c, Ink("#4623C9DC"), new Pen(Ink("#269DB6"), 1.3), CutCorners(monitor, Project));
        if (ShowRegion && domain == null)
        {
            for (int i = 0; i < 4; i++)
            {
                if (lower[i].Y >= center.Y) c.DrawLine(region, upper[i], lower[i]);
                int j = (i + 1) % 4;
                if (lower[j].X > lower[i].X) c.DrawLine(region, lower[i], lower[j]);
            }
        }
        if (ShowIllumination && m.Finite is { } finite)
        {
            foreach (var entry in finite.Sources(m))
            {
                var source = entry.Dipole;
                var at = Project(source.XNm, source.YNm, source.ZNm);
                if (entry.Profile is { Dimensions: > 0 } volume)
                {
                    var border = new Pen(Ink("#DF7628"), 1.2);
                    Point[] Level(double dz) => Face(volume.SizeXNm / 2, volume.SizeYNm / 2, source.ZNm + dz, source.XNm, source.YNm);
                    var front = Level(volume.SizeZNm / 2);
                    var back = Level(-volume.SizeZNm / 2);
                    Poly(c, Ink("#33FF9820"), border, front);
                    Poly(c, null, border, back);
                    for (int i = 0; i < 4; i++) c.DrawLine(border, front[i], back[i]);
                }
                var direction = source.Axis switch
                {
                    NanoFieldComponent.Ex or NanoFieldComponent.Hx => new Point(ax, ay * sin),
                    NanoFieldComponent.Ey or NanoFieldComponent.Hy => new Point(ay, -ax * sin),
                    _ => new Point(0, -cos)
                };
                Dipole(c, at, direction * 16);
                Write(c, source.Axis.ToString(), at.X, at.Y - 25, 14, .5, Ink(DarkPlot ? "#FFBC72" : "#924314"), true);
            }
        }
        else if (ShowIllumination)
        {
            var beam = m.Incident;
            var tip = Project(0, 0, m.SourceZ);
            var delta = new Point(ax * beam.X + ay * beam.Y, Depth(beam.X, beam.Y) * sin + beam.Normal * cos);
            DrawBeam(c, tip, delta, Math.Min(52, h * .12), Math.Min(w / 18, 35));
        }
        Axes(c, new(31, h - 34), true);
        if (w > 300 && h > 190)
        {
            var home = new Point(w - 45, 36);
            var cube = new Pen(Ink("#768BA5"), 1);
            Point A(double u, double v) => home + new Point(u, v);
            Poly(c, Brushes.White, cube, A(-27, -11), A(0, -23), A(27, -11), A(1, 2));
            Poly(c, Fade("#F8FCFF", "#CCDBEB"), cube, A(-27, -11), A(1, 2), A(1, 34), A(-27, 20));
            Poly(c, Fade("#FAFEFF", "#BFCFE4"), cube, A(1, 2), A(27, -11), A(27, 20), A(1, 34));
            Write(c, "X", home.X - 13, home.Y + 11, 13, .5, Brushes.Black);
            Write(c, "Y", home.X + 14, home.Y + 11, 13, .5, Brushes.Black);
            Write(c, "Z", home.X, home.Y - 11, 13, .5, Brushes.Black);
            double unit = Math.Pow(10, Math.Floor(Math.Log10(w * .27 / scale)));
            if (unit * scale < w * .04) unit *= 5; else if (unit * scale < w * .09) unit *= 2;
            var p1 = new Point(w - 16 - unit * scale, h - 20);
            var p2 = new Point(w - 16, h - 20);
            var pen = new Pen(Foreground, 2);
            c.DrawLine(pen, p1, p2);
            foreach (var p in new[] { p1, p2 }) c.DrawLine(pen, p - new Point(0, 5), p + new Point(0, 5));
            Write(c, unit >= 1000 ? $"{unit / 1000:G3} μm" : $"{unit:G3} nm", (p1.X + p2.X) / 2, h - 37, 13, .5);
        }
    }

    private void Axes(DrawingContext c, Point at, bool spatial)
    {
        void Axis(string label, string color, double dx, double dy)
        {
            var brush = Ink(DarkPlot ? label switch { "X" => "#FF8078", "Y" => "#6BDD89", _ => "#78AEFF" } : color);
            var tip = at + new Point(dx, dy);
            c.DrawLine(new Pen(brush, 1.6), at, tip);
            var length = Math.Sqrt(dx * dx + dy * dy);
            var dir = new Point(dx / length, dy / length);
            var side = new Point(-dir.Y, dir.X);
            Poly(c, brush, null, tip, tip - dir * 6 + side * 3, tip - dir * 6 - side * 3);
            Write(c, label, tip.X + dir.X * 9, tip.Y + dir.Y * 9, spatial ? 16 : 13, .5, brush, true);
        }
        if (spatial)
        {
            double a = Math.Cos(_yaw), b = Math.Sin(_yaw), t = Math.Sin(_tilt);
            Axis("X", "#E12C22", 39 * a, 39 * b * t); Axis("Y", "#148A28", 39 * b, -39 * a * t);
            Axis("Z", "#1843D7", 0, -32);
        }
        else
        {
            Axis(_view[..1], _view[0] == 'X' ? "#E12C22" : "#148A28", 20, 0);
            Axis(_view[1..], _view[1] == 'Z' ? "#1843D7" : "#148A28", 0, -20);
        }
    }
    private void Section(DrawingContext c, double w, double h)
    {
        bool plan = _view == "XY", alongY = _view == "YZ";
        bool detailed = w >= 224 && h >= 84;
        var m = _model;
        var chart = detailed ? new Rect(90, 12, w - 128, h - 42) : new Rect(36, 8, w - 43, h - 16);
        double half = (alongY ? m.BaseY : m.BaseX) / 2;
        var min = plan ? -m.BaseY / 2 : -m.Thickness;
        var max = plan ? m.BaseY / 2 : Math.Max(m.SourceZ, m.MonitorZ);
        var domain = m.Finite?.HalfExtents(m.MeshStep, m.Pml);
        if (domain is { } size)
        {
            half = alongY ? size.Y : size.X;
            max = plan ? size.Y : size.Z;
            min = -max;
        }
        foreach (var s in m.Structures)
        {
            half = Math.Max(half, alongY ? Math.Abs(s.Y) + (s.SizeY + s.PitchY * (s.CountY - 1)) / 2
                : Math.Abs(s.X) + (s.SizeX + s.PitchX * (s.CountX - 1)) / 2);
            double y = plan ? s.Y : s.Z;
            double span = plan ? (s.SizeY + s.PitchY * (s.CountY - 1)) / 2 : s.Height / 2;
            min = Math.Min(min, y - span); max = Math.Max(max, y + span);
        }
        int levels = chart.Height >= 165 ? 8 : chart.Height >= 84 ? 4 : 2;
        if (!plan)
        {
            double unit = Math.Pow(10, Math.Floor(Math.Log10((max - min) / 5)));
            double step = Math.Ceiling((max - min) / (5 * unit)) * unit;
            max = Math.Ceiling(max / step) * step;
            min = Math.Floor(min / step) * step;
            levels = (int)Math.Round((max - min) / step);
            if (chart.Height < 18 * levels) levels = chart.Height >= 84 ? 4 : 2;
        }
        double sx = chart.Width / (half * 2) * _zoom, sy = chart.Height / (max - min) * _zoom;
        double X(double u) => chart.Center.X + sx * u;
        double Y(double v) => chart.Center.Y - sy * (v - (min + max) / 2);
        int steps = chart.Width >= 400 ? 8 : chart.Width >= 188 ? 4 : 2;
        var grid = new Pen(ThemeBrush(ThemeResourceBindings.PlotGrid), .7);
        var axes = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1);
        for (int i = 0; i <= steps; i++)
        {
            var x = chart.X + i * chart.Width / steps;
            c.DrawLine(grid, new(x, chart.Y), new(x, chart.Bottom));
            if (detailed) Write(c, ((2d * i / steps - 1) * half / _zoom / 1000).ToString("0.###"), x, chart.Bottom + 12, w > 310 && _zoom == 1 ? 12 : 10.5, .5);
        }
        for (int i = 0; i <= levels; i++)
        {
            var y = chart.Bottom - chart.Height * i / levels;
            c.DrawLine(grid, new(chart.X, y), new(chart.Right, y));
            if (detailed) Write(c, (((max + min) / 2 + (max - min) * (i / (double)levels - .5) / _zoom) / 1000)
                .ToString("0.###", CultureInfo.InvariantCulture), chart.X - 6, y, w > 290 ? 13 : 11, 1);
        }
        using (c.PushClip(chart))
        {
            if (domain is { } box)
            {
                double a = alongY ? box.Y : box.X, b = plan ? box.Y : box.Z;
                Rect Area(double x, double y) => new(X(-x), Y(y), 2 * x * sx, 2 * y * sy);
                if (ShowRegion) c.DrawRectangle(null, new Pen(Ink("#866685B7"), 1.5), Area(a, b));
                a -= box.Pml;
                b -= box.Pml;
                if (a > 0 && b > 0)
                {
                    if (ShowRegion)
                        c.DrawRectangle(null, new Pen(Ink("#3889FF"), 1, new DashStyle([4, 3], 0)), Area(a, b));
                    if (ShowMonitor)
                        foreach (var monitor in m.Monitors.Where(x => x.Section == null))
                        {
                            var pen = new Pen(Ink("#269DB6"), 1.3);
                            var normal = monitor.Plane switch { NanoFieldPlane.XZ => 'Y', NanoFieldPlane.YZ => 'X', _ => 'Z' };
                            double d = monitor.OffsetNm;
                            if (_view[0] == normal) c.DrawLine(pen, new(X(d), Y(-b)), new(X(d), Y(b)));
                            else if (_view[1] == normal) c.DrawLine(pen, new(X(-a), Y(d)), new(X(a), Y(d)));
                            else c.DrawRectangle(Ink("#2643EBFC"), pen, Area(a, b));
                        }
                }
            }
            if (!plan && m.Finite?.IncludeSubstrate != false)
            {
                double left = (alongY ? m.BaseY : m.BaseX) / 2;
                c.DrawRectangle(Fade("#A1DFFF", "#65A6CA"), null, new Rect(X(-left), Y(0), 2 * left * sx, m.Thickness * sy));
            }
            for (int n = 0; n < m.Structures.Length; n++)
            foreach (var s in m.Structures[n].Parts())
            {
                var fill = Fade(Tint(s.Material), "#065575");
                int nx = alongY ? s.CountY : s.CountX;
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < (plan ? s.CountY : 1); j++)
                    {
                        double u = alongY ? s.CenterY(i) : s.CenterX(i);
                        double v = plan ? s.CenterY(j) : s.Z;
                        double a = (alongY ? s.SizeY : s.SizeX) * sx / 2;
                        double b = (plan ? s.SizeY : s.Height) * sy / 2;
                        var p = new Point(X(u), Y(v));
                        var bounds = new Rect(p.X - a, p.Y - b, a * 2, b * 2);
                        using var opacity = c.PushOpacity(s.Operation == NanoOperation.Union ? 1 : .42);
                        var border = s.Operation == NanoOperation.Union ? null :
                            new Pen(Ink(s.Operation == NanoOperation.Difference ? "#FF6A49" : "#AD5FFF"), 1.7, new DashStyle([4, 2], 0));
                        if (plan && s.Vertices is { } polygon)
                        {
                            var path = Poly(c, fill, border, polygon.Select(q => new Point(X(u + q.X), Y(v + q.Y))).ToArray());
                            _hits.Add((path.Bounds, n, i, j, path));
                            continue;
                        }
                        _hits.Add((bounds, n, alongY ? s.CountX / 2 : i, plan ? j : alongY ? i : s.CountY / 2, null));
                        if (s.Shape == NanoShape.Wedge)
                        {
                            var rim = Outline(s, s.Radius).ToArray();
                            if (plan) Poly(c, fill, border, rim.Select(q => new Point(X(u + q.X), Y(v + q.Y))).ToArray());
                            else
                            {
                                var values = rim.Select(q => alongY ? q.Y : q.X).ToArray();
                                c.DrawRectangle(fill, border, new Rect(X(u + values.Min()), p.Y - b,
                                    (values.Max() - values.Min()) * sx, 2 * b));
                            }
                        }
                        else if (!plan && s.TopRadius is double rt)
                            Poly(c, fill, border, new Point(p.X - rt * sx, p.Y - b), new Point(p.X + rt * sx, p.Y - b),
                                new Point(p.X + s.Radius * sx, p.Y + b), new Point(p.X - s.Radius * sx, p.Y + b));
                        else if (s.Shape == NanoShape.Ellipsoid || plan && s.Radial) c.DrawEllipse(fill, border, p, a, b);
                        else c.DrawRectangle(fill, border, bounds);
                    }
            }
        }
        if (ShowIllumination && m.Finite is { } finite)
        {
            foreach (var entry in finite.Sources(m))
            {
                var source = entry.Dipole;
                var at = new Point(X(alongY ? source.YNm : source.XNm), Y(plan ? source.YNm : source.ZNm));
                if (entry.Profile is { Dimensions: > 0 } profile)
                {
                    double du = Math.Max(1, (alongY ? profile.SizeYNm : profile.SizeXNm) * sx);
                    double dv = Math.Max(1, (plan ? profile.SizeYNm : profile.SizeZNm) * sy);
                    c.DrawRectangle(Ink("#33FF9820"), new Pen(Ink("#DF7628"), 1.2), new Rect(at.X - du/2, at.Y - dv/2, du, dv));
                }
                var axis = "XYZ"[(int)source.Axis % 3];
                using (c.PushClip(chart))
                    Dipole(c, at, new Point(_view[0] == axis ? 10 : 0, _view[1] == axis ? -10 : 0));
            }
        }
        else if (ShowIllumination && m.IncidenceDegrees != 0)
        {
            var beam = m.Incident;
            var direction = plan ? new Point(sx * beam.X, -sy * beam.Y)
                : new Point(sx * (alongY ? beam.Y : beam.X), sy * beam.Normal);
            using (c.PushClip(chart))
                DrawBeam(c, plan ? chart.Center : new Point(X(0), Y(m.SourceZ) + chart.Height * .18),
                    direction, Math.Min(30, chart.Height * .16), 0);
        }
        if (ShowMonitor)
            foreach (var monitor in m.Monitors.Where(x => x.Section != null))
            {
                using (c.PushClip(chart))
                    Poly(c, Ink("#4623C9DC"), new Pen(Ink("#269DB6"), 1.3),
                        CutCorners(monitor, (x, y, z) => new Point(X(alongY ? y : x), Y(plan ? y : z))));
            }
        c.DrawLine(axes, chart.TopLeft, chart.BottomLeft);
        c.DrawLine(axes, chart.BottomLeft, chart.BottomRight);
        if (detailed)
        {
            Axes(c, new(13, h - 25), false);
            Write(c, "(μm)", w - 3, h - 8, 10.5, 1);
        }
    }

    private static void Dipole(DrawingContext c, Point at, Point direction)
    {
        var orange = Ink("#F58712");
        c.DrawLine(new Pen(orange, 3), at - direction, at + direction);
        c.DrawEllipse(orange, new Pen(Brushes.White, 1.5), at, 4.5, 4.5);
    }

    private static void DrawBeam(DrawingContext c, Point tip, Point delta, double length, double spacing)
    {
        double norm = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
        var orange = Ink("#F58712");
        if (norm < 1e-10)
        {
            c.DrawEllipse(orange, null, tip, 3, 3);
            return;
        }
        var axis = delta * (1 / norm);
        var side = new Point(-axis.Y, axis.X);
        int count = spacing > 0 ? 1 : 0;
        double head = Math.Min(6, length * .27);
        for (int i = -count; i <= count; i++)
        {
            var p = tip + side * (i * spacing);
            c.DrawLine(new Pen(orange, 2), p - axis * length, p - axis * head);
            Poly(c, orange, null, p, p - axis * (1.8 * head) + side * (.8 * head),
                p - axis * (1.8 * head) - side * (.8 * head));
        }
    }
}
