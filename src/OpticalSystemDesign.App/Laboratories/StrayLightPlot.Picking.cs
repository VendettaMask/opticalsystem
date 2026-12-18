using System.Globalization;
using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.StrayLight;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class StrayLightPlot
{
    // Pick against the same projected profiles used to draw both halves of the section.
    private sealed record Shape(Geometry Outline, HousingPart? Part, int? Glass);
    private sealed record Rim(Point A, Point B, Diaphragm? Stop);
    private sealed record Popup(Point At, Size View, HousingPart? Part, int? Glass, Diaphragm? Stop);
    private readonly List<Shape> _shapes = [];
    private readonly List<Rim> _rims = [];
    private Popup? _popup;
    internal bool HasPopup => _popup != null;
    internal string? PopupTitle { get; private set; }

    private static double Distance(Point p, Rim rim)
    {
        Vector segment = rim.B - rim.A;
        Vector offset = p - rim.A;
        double length2 = segment.X * segment.X + segment.Y * segment.Y;
        if (length2 == 0) return offset.Length;
        double t = Math.Clamp((offset.X * segment.X + offset.Y * segment.Y) / length2, 0, 1);
        return (offset - segment * t).Length;
    }

    private void SelectAt(Point point)
    {
        _popup = null;
        if (_model is not { } model) return;
        // A plate can be much thinner than one screen pixel. Give only its
        // visible edge a small picking tolerance, without changing its drawing.
        var rim = _rims.MinBy(r => Distance(point, r));
        if (rim != null && Distance(point, rim) <= 4)
            _popup = new(point, Bounds.Size, null, null, rim.Stop);
        else
        {
            var shape = _shapes.LastOrDefault(s => s.Outline.FillContains(point));
            if (shape == null)
            {
                var pick = new Pen(Brushes.Black, 5);
                shape = _shapes.LastOrDefault(s => s.Part?.Kind is PartKind.Diaphragm or PartKind.GapBaffle or PartKind.Iris
                    && s.Outline.StrokeContains(pick, point));
            }
            if (shape != null)
            {
                var stop = shape.Part is { } part ? model.Diaphragms.FirstOrDefault(d =>
                    d.Mount == ApertureMount.Plate && d.PartNumber == part.Number) : null;
                _popup = new(point, Bounds.Size, shape.Part, shape.Glass, stop);
            }
        }
        InvalidateVisual();
    }

    private void DrawPopup(DrawingContext dc, Housing model, IBrush ink, bool dark)
    {
        if (_popup is not { } selected || selected.View != Bounds.Size)
        {
            _popup = null;
            return;
        }
        string title;
        var rows = new List<string>();
        IBrush tone = ink;
        if (selected.Stop is { } stop)
        {
            title = (stop.Surface is int n ? $"S{n}   " : "") + StrayLightWindow.ApertureName(stop);
            var kind = stop.Role == ApertureRole.GapBaffle ? PartKind.GapBaffle :
                stop.Style == StopStyle.Iris ? PartKind.Iris : PartKind.Diaphragm;
            tone = SectionPartColors.Resolve(kind).For(dark).Ink;
            rows.Add($"Ø {2 * stop.Radius:G6} mm     Z {stop.Z:G6} mm");
            if (stop.Thickness > 0) rows.Add($"{Text("片厚")}  {stop.Thickness:G5} mm");
            if (stop.ClampWidth is double clamp) rows.Add($"{Text("夹持宽度")}  {clamp:G5} mm");
        }
        else if (selected.Part is { } part)
        {
            title = $"{part.Number}   {StrayLightWindow.PartName(part.Kind)}";
            tone = _colors[part.Number].For(dark).Ink;
            rows.Add($"Z  {part.Z0:G6} – {part.Z1:G6} mm");
            rows.Add($"{Text("最小内径 (mm)")}  {2 * part.MinRadius:G6}");
            rows.Add($"{Text("最大外径 (mm)")}  {2 * part.MaxRadius:G6}");
        }
        else if (selected.Glass is int index)
        {
            var front = model.Section.Interfaces[index];
            var rear = model.Section.Interfaces[index + 1];
            var material = model.Lens.SurfaceGroup.Items[front.SourceSurfaceNumber].MaterialAfter.Name;
            title = $"S{front.SourceSurfaceNumber} – S{rear.SourceSurfaceNumber}   {material}";
            rows.Add($"{Text("机械直径")}  {2 * front.MechanicalSemiDiameterMillimeters:G6} mm");
            rows.Add($"{Text("中心厚度")}  {rear.VertexZMillimeters - front.VertexZMillimeters:G6} mm");
        }
        else
        {
            title = Text("像面");
            rows.Add($"Z  {model.SensorZ:G6} mm");
            rows.Add($"{model.SensorWidth:G6} × {model.SensorWidth:G6} mm");
        }
        PopupTitle = title;
        var label = new FormattedText(title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyle, FontWeight.SemiBold), FontSize, tone);
        var body = new FormattedText(string.Join(Environment.NewLine, rows), CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface(FontFamily), FontSize, ink);
        label.MaxTextWidth = body.MaxTextWidth = Bounds.Width - 40;
        double width = Math.Min(Bounds.Width - 12, Math.Max(label.Width, body.Width) + 24);
        double height = Math.Min(Bounds.Height - 12, label.Height + body.Height + 20);
        double x = selected.At.X + 16;
        if (x + width > Bounds.Width - 6) x = selected.At.X - width - 16;
        var box = new Rect(Math.Clamp(x, 6, Bounds.Width - width - 6),
            Math.Clamp(selected.At.Y - height / 2, 6, Bounds.Height - height - 6), width, height);
        dc.DrawEllipse(tone, new Pen(Background, 1), selected.At, 3.5, 3.5);
        dc.DrawRectangle(Background, new Pen(tone, 1), box, 5, 5);
        using var inside = dc.PushClip(box.Deflate(4));
        dc.DrawText(label, box.TopLeft + new Vector(12, 8));
        dc.DrawText(body, box.TopLeft + new Vector(12, 12 + label.Height));
    }
}
