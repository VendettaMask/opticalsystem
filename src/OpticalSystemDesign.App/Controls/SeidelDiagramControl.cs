using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

public sealed class SeidelDiagramControl : Control, IInteractiveCanvasAutomationSource
{
    // Fractions of the original sheet (top to bottom). Keep the same portion of
    // the coefficients visible when the drawing changes aspect or DPI.
    private static readonly Rect FullView = new(0, 0, 1, 1);
    private Point? _drag;
    internal Rect Viewport { get; private set; } = FullView;
    internal Rect PlotBounds { get; private set; }

    public SeidelDiagramControl()
    {
        DisplayTypography.TrackAnalysisAxes(this);
        ClipToBounds = true;
        Focusable = true;
        InteractiveCanvasFocus.Attach(this);
        AutomationProperties.SetName(this, "Seidel 像差图");
        AutomationProperties.SetHelpText(this, UiLocalization.Text(
            "滚轮缩放，Shift 加滚轮横向缩放，Ctrl 加滚轮纵向缩放。左键拖动平移，双击复位。"));
    }

    private IBrush ThemeBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : fallback;

    private Color ThemeColor(string key, Color fallback, byte? alpha = null)
    {
        var color = this.TryFindResource(key, ActualThemeVariant, out var value)
            && value is ISolidColorBrush brush
                ? brush.Color
                : fallback;
        return alpha.HasValue ? Color.FromArgb(alpha.Value, color.R, color.G, color.B) : color;
    }

    private static readonly Color[] Colors =
    {
        Color.FromRgb(31, 119, 180), // SI: spherical
        Color.FromRgb(44, 160, 44), // SII: coma
        Color.FromRgb(214, 39, 40), // SIII: astigmatism
        Color.FromRgb(23, 190, 207), // SIV: Petzval
        Color.FromRgb(148, 103, 189), // SV: distortion
        Color.FromRgb(188, 189, 34), // axial color
        Color.FromRgb(255, 127, 14) // lateral color
    };

    private static readonly string[] Names =
    {
        "球差", "彗差", "像散", "场曲", "畸变", "轴上色差", "垂轴色差"
    };

    public AnalysisTableDto? Table { get; init; }
    internal IReadOnlyList<AnalysisSeriesDto> Series { get; init; } = [];

    public double MaximumAberration { get; init; } = 0.1;

    public double GridInterval { get; init; } = 0.01;

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new InteractiveCanvasAutomationPeer(this);

    string IInteractiveCanvasAutomationSource.AutomationValue => Table is null || Table.Rows.Count == 0
        ? "Seidel 像差图；没有可用数据。"
        : $"Seidel 像差图；{Table.Rows.Count} 个表面，{Math.Max(0, Table.Columns.Count - 1)} 类像差系数；"
          + $"显示范围 {ValueAt(Viewport.Bottom):G10} 到 {ValueAt(Viewport.Top):G10} 毫米。";

    void IInteractiveCanvasAutomationSource.InvokeAutomationAction() => ResetView();

    private double ScaleMaximum => Math.Max(1e-12, MaximumAberration);
    private double ValueAt(double fraction) => (1 - 2 * fraction) * ScaleMaximum;

    private void SetView(double left, double top, double width, double height)
    {
        Viewport = new Rect(Math.Clamp(left, 0, 1 - width), Math.Clamp(top, 0, 1 - height), width, height);
        InvalidateVisual();
    }

    private void ResetView() => SetView(0, 0, 1, 1);

    private void Zoom(Point anchor, double factor, KeyModifiers modifiers)
    {
        var plot = PlotBounds;
        if (plot.Width <= 0 || plot.Height <= 0 || Table is null) return;
        var horizontal = modifiers.HasFlag(KeyModifiers.Shift);
        var vertical = (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        var v = Viewport;
        var width = vertical && !horizontal ? v.Width
            : Math.Clamp(v.Width * factor, 1d / Math.Max(8, Table.Rows.Count), 1);
        var height = horizontal && !vertical ? v.Height : Math.Clamp(v.Height * factor, 1e-8, 1);
        if (width > 1 - 1e-12) width = 1;
        if (height > 1 - 1e-12) height = 1;
        SetView(v.Left + (v.Width - width) * (anchor.X - plot.Left) / plot.Width,
            v.Top + (v.Height - height) * (anchor.Y - plot.Top) / plot.Height, width, height);
    }

    private void Pan(double dx, double dy)
    {
        var v = Viewport;
        SetView(v.X + dx * v.Width, v.Y + dy * v.Height, v.Width, v.Height);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pointer = e.GetPosition(this);
        if (!PlotBounds.Contains(pointer)) return;
        // Some hosts translate Shift+wheel to a horizontal wheel event.
        var delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (delta == 0 || !double.IsFinite(delta)) return;
        Zoom(pointer, Math.Pow(0.82, delta), e.Delta.Y == 0 ? KeyModifiers.Shift : e.KeyModifiers);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || !PlotBounds.Contains(point.Position)) return;
        Focus();
        if (e.ClickCount >= 2) ResetView();
        else
        {
            _drag = point.Position;
            e.Pointer.Capture(this);
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not { } last || e.Pointer.Captured != this) return;
        var current = e.GetPosition(this);
        _drag = current;
        if (PlotBounds.Width > 0 && PlotBounds.Height > 0)
            Pan((last.X - current.X) / PlotBounds.Width, (last.Y - current.Y) / PlotBounds.Height);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is null || e.Pointer.Captured != this) return;
        _drag = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        _drag = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!InteractiveCanvasKeyboard.TryGetCommand(e.Key, out var command)) return;
        switch (command)
        {
            case InteractiveCanvasCommand.Reset: ResetView(); break;
            case InteractiveCanvasCommand.ZoomIn: Zoom(PlotBounds.Center, 0.82, e.KeyModifiers); break;
            case InteractiveCanvasCommand.ZoomOut: Zoom(PlotBounds.Center, 1 / 0.82, e.KeyModifiers); break;
            case InteractiveCanvasCommand.Left: Pan(-0.08, 0); break;
            case InteractiveCanvasCommand.Right: Pan(0.08, 0); break;
            case InteractiveCanvasCommand.Up: Pan(0, -0.08); break;
            case InteractiveCanvasCommand.Down: Pan(0, 0.08); break;
        }
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(ThemeBrush(ThemeResourceBindings.PlotBackground, Brushes.White), null, new Rect(Bounds.Size));
        if (Table is null || Table.Rows.Count == 0 || Bounds.Width < 180 || Bounds.Height < 180)
        {
            PlotBounds = default;
            return;
        }

        var maximum = ScaleMaximum;
        var legendColumns = Math.Clamp((int)(Bounds.Width / DisplayTypography.Scale(82)), 1, Colors.Length);
        var legendRows = (int)Math.Ceiling(Colors.Length / (double)legendColumns);
        var legendRowHeight = DisplayTypography.Scale(48);
        var lineHeight = DisplayTypography.AxisText("0", Brushes.Black).Height;
        var leftMargin = Math.Max(DisplayTypography.Scale(24), lineHeight + 4);
        var topMargin = Math.Max(DisplayTypography.Scale(44), lineHeight * 2 + DisplayTypography.Scale(2) + 10);
        var plot = new Rect(leftMargin, topMargin,
            Math.Max(1, Bounds.Width - leftMargin - DisplayTypography.Scale(24)),
            Math.Max(1, Bounds.Height - topMargin - DisplayTypography.Scale(20) - legendRows * legendRowHeight));
        PlotBounds = plot;
        var v = Viewport;
        var rowCount = Table.Rows.Count;
        var groupWidth = plot.Width / (rowCount * v.Width);
        var first = Math.Max(0, (int)Math.Floor(v.Left * rowCount));
        var end = Math.Min(rowCount, (int)Math.Ceiling(v.Right * rowCount));
        double GroupLeft(int index) => plot.Left + (index - v.Left * rowCount) * groupWidth;
        double MapY(double fraction) => plot.Top + (fraction - v.Top) * plot.Height / v.Height;
        var zeroY = MapY(0.5);
        var gridPen = new Pen(new SolidColorBrush(ThemeColor(ThemeResourceBindings.PlotGrid, Color.FromRgb(212, 212, 212))), 1);
        var axisBrush = ThemeBrush(ThemeResourceBindings.PlotAxis, new SolidColorBrush(Color.FromRgb(38, 38, 38)));
        var axisPen = new Pen(axisBrush, 1);
        var separatorPen = new Pen(axisBrush, Math.Min(1, groupWidth * 0.1));
        var textBrush = ThemeBrush(ThemeResourceBindings.PlotText, Brushes.Black);

        // Draw only the visible grid lines. Keep their origin at coefficient zero,
        // including when a vertical pan moves the baseline outside the plot.
        var spacing = Math.Clamp(GridInterval / maximum / 2, v.Height / 200, 0.5);
        var firstLine = (long)Math.Ceiling((0.5 - v.Bottom) / spacing);
        var lastLine = (long)Math.Floor((0.5 - v.Top) / spacing);
        for (var index = firstLine; index <= lastLine; index++)
        {
            var y = MapY(0.5 - index * spacing);
            context.DrawLine(
                index == 0 ? axisPen : gridPen,
                new Point(plot.Left, y),
                new Point(plot.Right, y));
        }

        // Place the total first. Stagger crowded labels within the existing header,
        // thinning only the labels when neither line fits. Every group keeps its slot.
        var lowerEdge = Bounds.Width;
        var upperEdge = Bounds.Width;
        var labelGap = DisplayTypography.Scale(2);
        context.DrawLine(separatorPen, plot.TopRight, plot.BottomRight);
        context.DrawLine(separatorPen, plot.TopLeft, plot.BottomLeft);
        for (var rowIndex = end - 1; rowIndex >= first; rowIndex--)
        {
            var x = GroupLeft(rowIndex);
            if (x > plot.Left && x < plot.Right)
                context.DrawLine(separatorPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var label = DisplayTypography.AxisText(Table.Rows[rowIndex][0], textBrush);
            var visibleLeft = Math.Max(x, plot.Left);
            var visibleRight = Math.Min(x + groupWidth, plot.Right);
            var left = (visibleLeft + visibleRight - label.Width) / 2;
            var right = left + label.Width;
            if (visibleRight - visibleLeft < Math.Min(groupWidth / 2, label.Width)) continue;
            var top = plot.Top - label.Height - 7;
            if (right <= lowerEdge)
                lowerEdge = left - labelGap;
            else if (right <= upperEdge)
            {
                upperEdge = left - labelGap;
                top -= label.Height + labelGap;
            }
            else
                continue;
            context.DrawText(label, new Point(left, Math.Max(3, top)));
        }

        // A one-DIP minimum per coefficient would spill into adjacent narrow groups.
        var barPitch = groupWidth * 0.72 / Colors.Length;
        var barWidth = barPitch - Math.Min(0.5, barPitch * 0.25);
        using (context.PushClip(plot))
        {
            for (var rowIndex = first; rowIndex < end; rowIndex++)
            {
                var groupLeft = GroupLeft(rowIndex) + groupWidth * 0.14;
                for (var column = 0; column < Colors.Length; column++)
                {
                    var coefficient = Coefficient(rowIndex, column);
                    if (!double.IsFinite(coefficient) || coefficient == 0) continue;
                    var valueY = MapY(0.5 - 0.5 * Math.Clamp(coefficient / maximum, -1, 1));
                    var top = Math.Max(plot.Top, Math.Min(zeroY, valueY));
                    var bottom = Math.Min(plot.Bottom, Math.Max(zeroY, valueY));
                    if (bottom <= top) continue;
                    var height = Math.Max(1, bottom - top);
                    context.DrawRectangle(new SolidColorBrush(Colors[column]), null,
                        new Rect(groupLeft + column * barPitch, coefficient > 0 ? bottom - height : top, barWidth, height));
                }
            }
        }

        if (v.Height < 1)
        {
            // Keep distinct endpoints even when zoomed far from zero.
            var format = v.Height < 1e-5 ? "G10" : "G6";
            var low = ValueAt(v.Bottom).ToString(format, CultureInfo.InvariantCulture);
            var high = ValueAt(v.Top).ToString(format, CultureInfo.InvariantCulture);
            var range = DisplayTypography.AxisText($"{low} … {high} mm", textBrush);
            if (range.Width <= plot.Height)
            {
                using var rotate = context.PushTransform(Matrix.CreateRotation(-Math.PI / 2));
                context.DrawText(range, new Point(-plot.Center.Y - range.Width / 2, (plot.Left - range.Height) / 2));
            }
        }

        var legendTop = plot.Bottom + DisplayTypography.Scale(10);
        var legendWidth = plot.Width / legendColumns;
        for (var index = 0; index < Colors.Length; index++)
        {
            var x = plot.Left + (index % legendColumns * legendWidth);
            var y = legendTop + index / legendColumns * legendRowHeight;
            context.DrawRectangle(
                new SolidColorBrush(Colors[index]),
                null,
                new Rect(x, y, legendWidth, DisplayTypography.Scale(16)));
            var label = CreateText(Names[index], 9, textBrush);
            context.DrawText(
                label,
                new Point(x + ((legendWidth - label.Width) / 2), y + DisplayTypography.Scale(22)));
        }
        InteractiveCanvasFocus.Draw(context, this);
    }

    // The printed table can round very small coefficients to zero. Prefer the
    // underlying series when present and retain support for table-only charts.
    internal double Coefficient(int row, int column)
    {
        if (Series.Count == Colors.Length && Series[column] is { Kind: AnalysisSeriesKind.Bar } series
            && series.Points.Count == Table!.Rows.Count && series.Points[row].X == row)
            return series.Points[row].Y;
        return double.TryParse(Table!.Rows[row].ElementAtOrDefault(column + 1),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;
    }

    private static FormattedText CreateText(string text, double size, IBrush brush)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            DisplayTypography.Typeface(),
            DisplayTypography.Scale(size),
            brush);
    }
}
