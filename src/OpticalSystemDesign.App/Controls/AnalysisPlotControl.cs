using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using AnalysisPlotOptions = OpticalSystemDesign.Application.Contracts.AnalysisPlotOptionsDto;
using AnalysisPoint = OpticalSystemDesign.Application.Contracts.AnalysisPointDto;
using AnalysisSeries = OpticalSystemDesign.Application.Contracts.AnalysisSeriesDto;

namespace OpticalSystemDesign.App.Controls;

public sealed partial class AnalysisPlotControl : Control, IInteractiveCanvasAutomationSource
{
    public static readonly AttachedProperty<AnalysisCurveWidth> CurveWidthProperty =
        AvaloniaProperty.RegisterAttached<AnalysisPlotControl, Control, AnalysisCurveWidth>(
            "CurveWidth", AnalysisCurveWidth.Standard, inherits: true);

    static AnalysisPlotControl()
    {
        AffectsRender<AnalysisPlotControl>(CurveWidthProperty);
        AffectsRender<AnalysisPlotControl>(UseSeriesColorMapProperty);
    }

    public static readonly StyledProperty<bool> UseSeriesColorMapProperty =
        AvaloniaProperty.Register<AnalysisPlotControl, bool>(nameof(UseSeriesColorMap));

    public bool UseSeriesColorMap
    {
        get => GetValue(UseSeriesColorMapProperty);
        set => SetValue(UseSeriesColorMapProperty, value);
    }

    internal bool SampledHeatmap { get; init; }

    internal Color ScalarColor(AnalysisSeries series, double value) =>
        UseSeriesColorMap ? ColorFor(series.ColorMap, value)
            : ScientificColorMaps.ScalarColor(series.ColorMap, value);

    public AnalysisCurveWidth CurveWidth
    {
        get => GetValue(CurveWidthProperty);
        set => SetValue(CurveWidthProperty, value);
    }

    private double CurveStrokeWidth(AnalysisSeries series) => series.LineWidth *
        (series.Kind is AnalysisSeriesKind.Line or AnalysisSeriesKind.ColoredLine
            ? CurveWidth switch { AnalysisCurveWidth.Thin => 1, AnalysisCurveWidth.Thick => 2, _ => 1.5 }
            : 1);

    internal const double PlotTextSize = 11.5;
    internal bool SquarePlotArea { get; init; }
    internal bool CompactMatrixAxes { get; init; }

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.FromRgb(255, 255, 255));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(38, 38, 38));
    private static readonly IBrush TickBrush = new SolidColorBrush(Color.FromRgb(80, 80, 80));
    private static readonly IBrush BarBrush = new SolidColorBrush(Color.FromArgb(190, 31, 145, 94));
    private static readonly IPen AxisPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(38, 38, 38)), 1);
    private static readonly Color[] Palette =
    {
        Color.FromRgb(31, 119, 180),
        Color.FromRgb(255, 127, 14),
        Color.FromRgb(44, 160, 44),
        Color.FromRgb(214, 39, 40),
        Color.FromRgb(148, 103, 189),
        Color.FromRgb(140, 86, 75),
        Color.FromRgb(227, 119, 194),
        Color.FromRgb(127, 127, 127),
        Color.FromRgb(188, 189, 34),
        Color.FromRgb(23, 190, 207),
        Color.FromRgb(20, 20, 20)
    };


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

    private Pen ThemePen(string key, IPen fallback) => new(
        ThemeBrush(key, fallback.Brush ?? Brushes.Black),
        fallback.Thickness,
        fallback.DashStyle,
        fallback.LineCap,
        fallback.LineJoin,
        fallback.MiterLimit);
    internal static Color SeriesColor(int colorIndex)
    {
        var normalizedIndex = colorIndex == int.MinValue ? 0 : Math.Abs(colorIndex);
        return Palette[normalizedIndex % Palette.Length];
    }

    internal static Color SeriesColor(AnalysisSeries series)
    {
        return TryGetWavelengthNanometers(series, out var wavelengthNanometers)
            ? SpectralColorMap.FromNanometers(wavelengthNanometers)
            : SeriesColor(series.ColorIndex);
    }

    internal static Color WavelengthColor(double wavelengthNanometers) =>
        SpectralColorMap.FromNanometers(wavelengthNanometers);

    internal static bool TryGetWavelengthNanometers(
        AnalysisSeries series,
        out double wavelengthNanometers)
    {
        const string wavelengthPrefix = "wavelength:";
        if (!string.IsNullOrWhiteSpace(series.LegendKey))
        {
            if (series.LegendKey.StartsWith(wavelengthPrefix, StringComparison.OrdinalIgnoreCase)
                && double.TryParse(
                    series.LegendKey[wavelengthPrefix.Length..],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var keyedMicrometers))
            {
                wavelengthNanometers = keyedMicrometers * 1000;
                return double.IsFinite(wavelengthNanometers) && wavelengthNanometers > 0;
            }

            wavelengthNanometers = 0;
            return false;
        }

        return TryParseWavelength(series.LegendLabel, out wavelengthNanometers)
            || TryParseWavelength(series.Name, out wavelengthNanometers);
    }

    private static bool TryParseWavelength(string text, out double wavelengthNanometers)
    {
        wavelengthNanometers = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var (unit, multiplier) in new[]
        {
            ("µm", 1000.0),
            ("μm", 1000.0),
            ("um", 1000.0),
            ("nm", 1.0)
        })
        {
            var unitIndex = text.IndexOf(unit, StringComparison.OrdinalIgnoreCase);
            if (unitIndex < 0)
            {
                continue;
            }

            var prefix = text[..unitIndex].TrimEnd();
            var start = prefix.Length;
            while (start > 0)
            {
                var character = prefix[start - 1];
                if (!char.IsDigit(character)
                    && character is not '.' and not ',' and not '+' and not '-' and not 'e' and not 'E')
                {
                    break;
                }

                start--;
            }

            var numberText = prefix[start..].Replace(',', '.');
            if (double.TryParse(
                numberText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var wavelength))
            {
                wavelengthNanometers = wavelength * multiplier;
                return double.IsFinite(wavelengthNanometers) && wavelengthNanometers > 0;
            }
        }

        return false;
    }

    private IReadOnlyList<AnalysisSeries> _series = Array.Empty<AnalysisSeries>();
    private IReadOnlyList<AnalysisSeries> _sourceSeries = Array.Empty<AnalysisSeries>();
    private AnalysisPlotOptions _plotOptions = new();
    private PlotViewport? _viewport;
    private Rect _lastPlot;
    private readonly List<Rect> _xTickLabelBounds = [];
    private readonly List<Rect> _yTickLabelBounds = [];
    private PlotViewport _lastRenderedViewport;
    private bool _panning;
    private Point _lastPointer;
    private Point? _hoverPointer;

    internal bool UseHeatmapIntervals { get; init; }

    public AnalysisPlotControl()
    {
        UiLocalization.BindLanguage(this, InvalidateVisual);
        ScientificColorMaps.Track(this);
        ClipToBounds = true;
        Focusable = true;
        InteractiveCanvasFocus.Attach(this);
        AutomationProperties.SetName(this, "分析图表");
        AutomationProperties.SetHelpText(this, "使用方向键平移，使用加号或减号缩放，按 Home 重置视图。");
    }

    public IReadOnlyList<AnalysisSeries> Series
    {
        get => _series;
        set
        {
            _series = value ?? Array.Empty<AnalysisSeries>();
            _sourceSeries = _series;
            ClearPixelImages();
            ResetView();
            InvalidateVisual();
        }
    }

    internal void SetVisibleSeries(IReadOnlyList<AnalysisSeries> series)
    {
        // Legend filtering changes the drawn data, not the result's axes or view.
        _series = series;
        _hoverPointer = null;
        InvalidateVisual();
    }

    public AnalysisPlotOptions PlotOptions
    {
        get => _plotOptions;
        set
        {
            _plotOptions = value ?? new AnalysisPlotOptions();
            ResetView();
            InvalidateVisual();
        }
    }

    public void ResetView()
    {
        _viewport = null;
        _lastPlot = default;
        _lastRenderedViewport = default;
        _hoverPointer = null;
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new InteractiveCanvasAutomationPeer(this);

    string IInteractiveCanvasAutomationSource.AutomationValue
    {
        get
        {
            var title = string.IsNullOrWhiteSpace(_plotOptions.Title) ? "分析图表" : _plotOptions.Title;
            long pointCount = 0;
            var xMinimum = double.PositiveInfinity;
            var xMaximum = double.NegativeInfinity;
            var yMinimum = double.PositiveInfinity;
            var yMaximum = double.NegativeInfinity;
            foreach (var point in _series.SelectMany(series => series.Points))
            {
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) continue;
                pointCount++;
                xMinimum = Math.Min(xMinimum, point.X);
                xMaximum = Math.Max(xMaximum, point.X);
                yMinimum = Math.Min(yMinimum, point.Y);
                yMaximum = Math.Max(yMaximum, point.Y);
            }
            if (pointCount == 0)
            {
                if (_sourceSeries.Any(series => series.Points.Any(IsFinite)))
                    return $"{title}；所有数据系列已隐藏，坐标和网格保留。";
                return $"{title}；没有可用数据。";
            }
            var names = string.Join("，", _series.Select(series => series.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .Take(8));
            return $"{title}；{_series.Count} 个系列，{pointCount} 个点；"
                + $"X 范围 {xMinimum:G6} 到 {xMaximum:G6}；"
                + $"Y 范围 {yMinimum:G6} 到 {yMaximum:G6}。"
                + (names.Length == 0 ? string.Empty : $" 系列：{names}。");
        }
    }

    void IInteractiveCanvasAutomationSource.InvokeAutomationAction() => ResetView();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!InteractiveCanvasKeyboard.TryGetCommand(e.Key, out var command))
        {
            return;
        }

        switch (command)
        {
            case InteractiveCanvasCommand.Reset:
                ResetView();
                break;
            case InteractiveCanvasCommand.ZoomIn:
                ZoomView(0.8);
                break;
            case InteractiveCanvasCommand.ZoomOut:
                ZoomView(1.25);
                break;
            case InteractiveCanvasCommand.Left:
                PanView(PlotOptions.ReverseX ? 0.08 : -0.08, 0);
                break;
            case InteractiveCanvasCommand.Right:
                PanView(PlotOptions.ReverseX ? -0.08 : 0.08, 0);
                break;
            case InteractiveCanvasCommand.Up:
                PanView(0, 0.08);
                break;
            case InteractiveCanvasCommand.Down:
                PanView(0, -0.08);
                break;
        }

        e.Handled = true;
    }

    private void ZoomView(double factor)
    {
        var viewport = CurrentViewport();
        if (viewport is null)
        {
            return;
        }

        var current = viewport.Value;
        var centerX = (current.XMinimum + current.XMaximum) / 2;
        var centerY = (current.YMinimum + current.YMaximum) / 2;
        var halfWidth = current.XSpan * factor / 2;
        var halfHeight = current.YSpan * factor / 2;
        _viewport = new PlotViewport(
            centerX - halfWidth,
            centerX + halfWidth,
            centerY - halfHeight,
            centerY + halfHeight);
        InvalidateVisual();
    }

    private void PanView(double xFraction, double yFraction)
    {
        var viewport = CurrentViewport();
        if (viewport is null)
        {
            return;
        }

        var current = viewport.Value;
        var xShift = current.XSpan * xFraction;
        var yShift = current.YSpan * yFraction;
        _viewport = new PlotViewport(
            current.XMinimum + xShift,
            current.XMaximum + xShift,
            current.YMinimum + yShift,
            current.YMaximum + yShift);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var position = e.GetPosition(this);
        var viewport = CurrentViewport();
        if (!_lastPlot.Contains(position) || viewport is null)
        {
            return;
        }

        var factor = Math.Pow(0.82, e.Delta.Y);
        var current = viewport.Value;
        var dataX = UnmapX(position.X, _lastPlot, current, PlotOptions.ReverseX);
        var dataY = UnmapY(position.Y, _lastPlot, current);
        _viewport = new PlotViewport(
            dataX - ((dataX - current.XMinimum) * factor),
            dataX + ((current.XMaximum - dataX) * factor),
            dataY - ((dataY - current.YMinimum) * factor),
            dataY + ((current.YMaximum - dataY) * factor));
        _hoverPointer = position;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || !_lastPlot.Contains(point.Position))
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            ResetView();
            e.Handled = true;
            return;
        }

        Focus();
        _panning = true;
        _lastPointer = point.Position;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        _hoverPointer = _lastPlot.Contains(position) ? position : null;
        var viewport = CurrentViewport();
        if (_panning && viewport is not null)
        {
            var delta = position - _lastPointer;
            _lastPointer = position;
            var current = viewport.Value;
            var xShift = (PlotOptions.ReverseX ? 1 : -1)
                * (delta.X / Math.Max(1, _lastPlot.Width))
                * current.XSpan;
            var yShift = (delta.Y / Math.Max(1, _lastPlot.Height)) * current.YSpan;
            _viewport = new PlotViewport(
                current.XMinimum + xShift,
                current.XMaximum + xShift,
                current.YMinimum + yShift,
                current.YMaximum + yShift);
        }

        InvalidateVisual();
        e.Handled = _panning;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_panning)
        {
            return;
        }

        _panning = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_panning)
        {
            _hoverPointer = null;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(ThemeBrush(ThemeResourceBindings.PlotBackground, BackgroundBrush), null, new Rect(Bounds.Size));
        var axisSeries = NormalizeSeriesUnits(_sourceSeries)
            .Select(item => (Series: item, Points: item.Points.Where(IsFinite).ToArray()))
            .Where(item => item.Points.Length > 0)
            .ToArray();
        if (axisSeries.Length == 0 || Bounds.Width < 48 || Bounds.Height < 48)
        {
            InteractiveCanvasFocus.Draw(context, this);
            return;
        }

        var compact = Bounds.Width < 160 || Bounds.Height < 140;
        var primarySeries = axisSeries[0].Series;
        var visibleSeries = ReferenceEquals(_series, _sourceSeries)
            ? axisSeries
            : _series.Select(item => NormalizeSeriesUnits(item, primarySeries))
                .Select(item => (Series: item, Points: item.Points.Where(IsFinite).ToArray()))
                .Where(item => item.Points.Length > 0)
                .ToArray();
        var primaryXAxisLabel = AnalysisAxisFormatting.FormatLabel(
            primarySeries.XAxisLabel,
            primarySeries.XQuantity,
            primarySeries.XUnit);
        var primaryYAxisLabel = AnalysisAxisFormatting.FormatLabel(
            primarySeries.YAxisLabel,
            primarySeries.YQuantity,
            primarySeries.YUnit);
        var compactWithoutTicks = CanUseMinimalAxisMargins(
            compact,
            PlotOptions.HideAxes,
            PlotOptions.HideTickLabels,
            primaryXAxisLabel,
            primaryYAxisLabel);
        var legendItems = axisSeries.Where(item => !string.IsNullOrWhiteSpace(item.Series.Name)).ToArray();
        var legendBelow = !compact
            && PlotOptions.ShowLegend
            && PlotOptions.LegendBelow
            && legendItems.Length > 0;
        var legendWidth = !compact && !legendBelow && PlotOptions.ShowLegend && legendItems.Length > 0
            ? Math.Min(190, Bounds.Width * 0.28)
            : 0;
        var legendBelowHeight = legendBelow ? 32.0 : 0;
        var valueSeries = axisSeries
            .Where(item => item.Series.Kind is AnalysisSeriesKind.Heatmap or AnalysisSeriesKind.ColoredLine)
            .Select(item => item.Series)
            .FirstOrDefault();
        var colorbarWidth = !compact
            && valueSeries is not null
            && !string.IsNullOrWhiteSpace(valueSeries.ValueLabel)
                ? 92
                : 0;
        var top = compactWithoutTicks
            ? string.IsNullOrWhiteSpace(PlotOptions.Title) ? 4.0 : 24.0
            : PlotOptions.HideAxes
                ? string.IsNullOrWhiteSpace(PlotOptions.Title) ? 8.0 : 38.0
                : string.IsNullOrWhiteSpace(PlotOptions.Title) ? 22.0 : 46.0;
        double left = compactWithoutTicks
            ? 4
            : PlotOptions.HideAxes ? 8 : PlotOptions.HideTickLabels ? 52 : 76;
        double bottom = compactWithoutTicks
            ? 4
            : (PlotOptions.HideAxes ? 8 : PlotOptions.HideTickLabels ? 46 : 62)
                + legendBelowHeight;
        double right = (compactWithoutTicks ? 4 : PlotOptions.HideAxes ? 8 : 20)
            + legendWidth
            + colorbarWidth;
        top = DisplayTypography.Scale(top);
        left = DisplayTypography.Scale(left);
        bottom = DisplayTypography.Scale(bottom);
        right = DisplayTypography.Scale(right);
        var titleText = CreateText(UiLocalization.Text(PlotOptions.Title), PlotTextSize,
            ThemeBrush(ThemeResourceBindings.PlotText, TextBrush), FontWeight.SemiBold);
        titleText.MaxTextWidth = Math.Max(1, Bounds.Width - left - right);
        if (!string.IsNullOrWhiteSpace(PlotOptions.Title))
            top = Math.Max(top, titleText.Height + DisplayTypography.Scale(18));
        if (!PlotOptions.HideAxes)
        {
            var xCaption = CreateText(UiLocalization.Text(primaryXAxisLabel), PlotTextSize, Brushes.Black);
            xCaption.MaxTextWidth = Math.Max(1, Bounds.Width - left - right);
            bottom = Math.Max(bottom, DisplayTypography.Scale(XAxisLabelOffset(PlotOptions.HideTickLabels) + 8) + xCaption.Height);
        }
        if (legendBelow && legendItems.All(item => IsAthermalSeries(item.Series)))
        {
            var widths = legendItems.Select(item => ThermalLegendWidth(item.Series)).ToArray();
            var rows = PackLegendRows(widths, Math.Max(1, Bounds.Width - left - right));
            bottom += (rows.Count - 1) * DisplayTypography.Scale(24);
        }
        var plot = new Rect(
            left,
            top,
            Math.Max(1, Bounds.Width - left - right),
            Math.Max(1, Bounds.Height - top - bottom));
        // A square host alone does not account for the unequal X/Y caption margins.
        if (CompactMatrixAxes)
        {
            // Centre each square on its row and column labels, with no tick-label gutter.
            var inset = DisplayTypography.Scale(23);
            var side = Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) - 2 * inset);
            plot = new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
        }
        else if (SquarePlotArea)
        {
            // Centre the frame under the field title and above its two radius values.
            var inset = DisplayTypography.Scale(30);
            var topInset = DisplayTypography.Scale(10);
            var side = Math.Max(1, Math.Min(Bounds.Width - 2 * inset, Bounds.Height - topInset - bottom));
            plot = new Rect((Bounds.Width - side) / 2, (Bounds.Height - side - bottom + topInset) / 2, side, side);
        }
        var allPoints = axisSeries.SelectMany(item => item.Points).ToArray();
        var xMin = PlotOptions.XMinimum ?? allPoints.Min(point => point.X);
        var xMax = PlotOptions.XMaximum ?? allPoints.Max(point => point.X);
        var yMin = PlotOptions.YMinimum ?? allPoints.Min(point => point.Y);
        var yMax = PlotOptions.YMaximum ?? allPoints.Max(point => point.Y);
        if (axisSeries.Any(item => item.Series.Kind == AnalysisSeriesKind.Bar))
        {
            yMin = Math.Min(0, yMin);
            yMax = Math.Max(0, yMax);
        }

        ExpandRange(ref xMin, ref xMax, PlotOptions.XMinimum.HasValue, PlotOptions.XMaximum.HasValue);
        ExpandRange(ref yMin, ref yMax, PlotOptions.YMinimum.HasValue, PlotOptions.YMaximum.HasValue);
        if (PlotOptions.SymmetricX)
        {
            var limit = Math.Max(Math.Abs(xMin), Math.Abs(xMax));
            xMin = -limit;
            xMax = limit;
        }

        var fitHeatmap = UseHeatmapIntervals || SampledHeatmap;
        if (PlotOptions.EqualAspect && !fitHeatmap && !(SquarePlotArea && xMax - xMin == yMax - yMin))
        {
            MakeEqualAspect(plot, ref xMin, ref xMax, ref yMin, ref yMax);
        }

        if (_viewport is { } viewport && HasValidViewport(viewport))
        {
            xMin = viewport.XMinimum;
            xMax = viewport.XMaximum;
            yMin = viewport.YMinimum;
            yMax = viewport.YMaximum;
        }

        if (fitHeatmap)
        {
            var scale = Math.Min(plot.Width / (xMax - xMin), plot.Height / (yMax - yMin));
            var width = (xMax - xMin) * scale;
            var height = (yMax - yMin) * scale;
            plot = new Rect(plot.Center.X - width / 2, plot.Center.Y - height / 2, width, height);
        }

        _lastPlot = plot;
        _lastRenderedViewport = new PlotViewport(xMin, xMax, yMin, yMax);

        double MapX(double value) => PlotOptions.ReverseX
            ? plot.Right - ((value - xMin) / (xMax - xMin) * plot.Width)
            : plot.Left + ((value - xMin) / (xMax - xMin) * plot.Width);
        double MapY(double value) => plot.Bottom - ((value - yMin) / (yMax - yMin) * plot.Height);

        if (!string.IsNullOrWhiteSpace(PlotOptions.Title))
        {
            var titleY = DisplayTypography.Scale(13);
            if (SampledHeatmap)
                titleY = Math.Max(titleY, plot.Top - titleText.Height - DisplayTypography.Scale(14));
            context.DrawText(titleText, new Point(plot.Center.X - titleText.Width / 2, titleY));
        }
        using (context.PushClip(plot))
        {
            foreach (var item in visibleSeries.Where(item => item.Series.Kind is AnalysisSeriesKind.Heatmap or AnalysisSeriesKind.Raster))
            {
                DrawSeries(context, item.Series, item.Series.Points, plot, MapX, MapY, yMin, yMax);
            }
        }

        if (!PlotOptions.HideAxes)
        {
            DrawGridAndTicks(context, plot, xMin, xMax, yMin, yMax);
            DrawAxes(context, plot);
            DrawZeroLines(context, plot, xMin, xMax, yMin, yMax, MapX, MapY);
        }

        using (context.PushClip(plot))
        {
            foreach (var item in visibleSeries.Where(item => item.Series.Kind is not (AnalysisSeriesKind.Heatmap or AnalysisSeriesKind.Raster)))
            {
                DrawSeries(context, item.Series, item.Series.Points, plot, MapX, MapY, yMin, yMax);
            }

            if (PlotOptions.ShowPointLabels)
            {
                DrawPointLabels(context, visibleSeries, plot, MapX, MapY, PlotOptions.AvoidOverlappingPointLabels);
            }
        }

        if (!PlotOptions.HideAxes)
        {
            DrawAxisLabels(
                context,
                primarySeries,
                plot,
                PlotOptions.HideTickLabels);
        }
        if (colorbarWidth > 0 && valueSeries is not null)
        {
            DrawColorbar(context, valueSeries, plot);
        }

        if (legendWidth > 0)
        {
            DrawLegend(context, legendItems, plot);
        }
        else if (legendBelow)
        {
            DrawLegendBelow(context, legendItems, plot);
        }

        DrawInteractionOverlay(context, visibleSeries, plot, MapX, MapY);
        InteractiveCanvasFocus.Draw(context, this);
    }

    private void DrawInteractionOverlay(
        DrawingContext context,
        IReadOnlyList<(AnalysisSeries Series, AnalysisPoint[] Points)> visibleSeries,
        Rect plot,
        Func<double, double> mapX,
        Func<double, double> mapY)
    {
        if (_hoverPointer is not Point pointer || !plot.Contains(pointer))
        {
            if (SampledHeatmap || plot.Width < 320 || plot.Height < 180)
            {
                return;
            }

            var hint = CreateText(UiLocalization.Text("滚轮缩放 · 拖动平移 · 双击复位 · 悬停读数"), PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotHint, new SolidColorBrush(Color.FromRgb(110, 110, 115))));
            hint.MaxTextWidth = Math.Max(1, plot.Width - 16);
            context.DrawText(hint, new Point(plot.Right - hint.Width - 8, plot.Bottom - hint.Height - 6));
            return;
        }

        HoverSample? nearest = null;
        var nearestDistance = double.PositiveInfinity;
        foreach (var item in visibleSeries)
        {
            var stride = Math.Max(1, item.Points.Length / 5000);
            for (var index = 0; index < item.Points.Length; index += stride)
            {
                var point = item.Points[index];
                var screenPoint = new Point(mapX(point.X), mapY(point.Y));
                if (!plot.Contains(screenPoint))
                {
                    continue;
                }

                var deltaX = screenPoint.X - pointer.X;
                var deltaY = screenPoint.Y - pointer.Y;
                var distance = Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
                if (distance >= nearestDistance)
                {
                    continue;
                }

                nearestDistance = distance;
                nearest = new HoverSample(item.Series, point, screenPoint);
            }
        }

        if (nearest is null || nearestDistance > 24)
        {
            return;
        }

        var sample = nearest.Value;
        var guidePen = new Pen(new SolidColorBrush(ThemeColor(ThemeResourceBindings.PlotHint, Color.FromRgb(110, 110, 115), 115)), 1, DashStyle.Dash);
        context.DrawLine(guidePen, new Point(sample.ScreenPoint.X, plot.Top), new Point(sample.ScreenPoint.X, plot.Bottom));
        context.DrawLine(guidePen, new Point(plot.Left, sample.ScreenPoint.Y), new Point(plot.Right, sample.ScreenPoint.Y));
        var color = SeriesColor(sample.Series);
        context.DrawEllipse(
            ThemeBrush(ThemeResourceBindings.PlotHoverMarkerFill, Brushes.White),
            new Pen(new SolidColorBrush(color), 2),
            sample.ScreenPoint,
            4,
            4);
        var xLabel = AnalysisAxisFormatting.FormatLabel(
            sample.Series.XAxisLabel,
            sample.Series.XQuantity,
            sample.Series.XUnit);
        var yLabel = AnalysisAxisFormatting.FormatLabel(
            sample.Series.YAxisLabel,
            sample.Series.YQuantity,
            sample.Series.YUnit);
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(sample.Series.Name))
        {
            lines.Add(sample.Series.Name);
        }

        if (!string.IsNullOrWhiteSpace(sample.Point.Label)
            && !sample.Point.Label.Equals(sample.Series.Name, StringComparison.Ordinal))
        {
            lines.Add(sample.Point.Label);
        }

        lines.Add($"{UiLocalization.Text(xLabel)}: {AnalysisAxisFormatting.FormatValue(sample.Point.X, sample.Series.XUnit)}");
        lines.Add($"{UiLocalization.Text(yLabel)}: {AnalysisAxisFormatting.FormatValue(sample.Point.Y, sample.Series.YUnit)}");
        if (sample.Point.Value.HasValue)
        {
            lines.Add($"{UiLocalization.Text("值")}: {AnalysisAxisFormatting.FormatValue(sample.Point.Value.Value, sample.Series.ValueUnit)}");
        }
        else if (sample.Point.Red.HasValue && sample.Point.Green.HasValue && sample.Point.Blue.HasValue)
        {
            lines.Add(
                $"RGB: {FormatTick(sample.Point.Red.Value)}, {FormatTick(sample.Point.Green.Value)}, {FormatTick(sample.Point.Blue.Value)}");
        }

        var text = CreateText(string.Join(Environment.NewLine, lines), PlotTextSize, ThemeBrush(ThemeResourceBindings.TextOnAccent, Brushes.White), FontWeight.SemiBold);
        var tooltipWidth = text.Width + 16;
        var tooltipHeight = text.Height + 12;
        var tooltipX = Math.Min(plot.Right - tooltipWidth - 4, pointer.X + 14);
        var tooltipY = Math.Min(plot.Bottom - tooltipHeight - 4, pointer.Y + 14);
        tooltipX = Math.Max(plot.Left + 4, tooltipX);
        tooltipY = Math.Max(plot.Top + 4, tooltipY);
        var tooltip = new Rect(tooltipX, tooltipY, tooltipWidth, tooltipHeight);
        context.DrawRectangle(
            ThemeBrush(ThemeResourceBindings.PlotTooltipBackground, new SolidColorBrush(Color.FromArgb(226, 35, 35, 38))),
            new Pen(ThemeBrush(ThemeResourceBindings.PlotTooltipBorder, new SolidColorBrush(Color.FromArgb(150, 255, 255, 255))), 1),
            tooltip);
        context.DrawText(text, new Point(tooltip.Left + 8, tooltip.Top + 6));
    }

    private void DrawGridAndTicks(
        DrawingContext context,
        Rect plot,
        double xMin,
        double xMax,
        double yMin,
        double yMax)
    {
        var gridColor = ThemeColor(ThemeResourceBindings.PlotGrid, Color.FromRgb(180, 180, 180));
        var gridPen = new Pen(
            new SolidColorBrush(Color.FromArgb(
                (byte)Math.Clamp(Math.Round(PlotOptions.GridOpacity * 255), 0, 255),
                gridColor.R,
                gridColor.G,
                gridColor.B)),
            1,
            PlotOptions.DottedGrid ? new DashStyle(new[] { 1.0, 3.0 }, 0) : null);
        var divisions = UseHeatmapIntervals || SampledHeatmap ? 2 : 5;
        var fieldNumbers = _sourceSeries.Count > 0 && _sourceSeries.All(series => series.XQuantity == AnalysisAxisQuantity.FieldNumber)
            ? _sourceSeries.SelectMany(series => series.Points).Select(point => point.X)
                .Where(value => double.IsFinite(value) && value >= xMin && value <= xMax)
                .Distinct().Order().ToArray() : null;
        // Field identifiers are discrete even after zooming or hiding curves.
        // Bound label work for documents containing many configured fields.
        if (fieldNumbers is { Length: > 20 })
        {
            var stride = (int)Math.Ceiling(fieldNumbers.Length / 20d);
            fieldNumbers = fieldNumbers.Where((_, index) => index % stride == 0)
                .Append(fieldNumbers[^1]).Distinct().ToArray();
        }
        for (var index = 0; index <= divisions; index++)
        {
            var fraction = index / (double)divisions;
            var x = plot.Left + (plot.Width * fraction);
            var y = plot.Bottom - (plot.Height * fraction);
            if (fieldNumbers is null) context.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            context.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        if (fieldNumbers is not null)
            foreach (var number in fieldNumbers)
            {
                var x = FieldPosition(number);
                context.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            }
        _xTickLabelBounds.Clear();
        _yTickLabelBounds.Clear();
        if (PlotOptions.HideTickLabels) return;

        // Reserve the endpoints first, then add intermediate ticks only where
        // the actual configured glyph sizes fit. Grid lines and data stay fixed.
        foreach (var index in new[] { 0, divisions }.Concat(Enumerable.Range(1, divisions - 1)))
        {
            var fraction = index / (double)divisions;
            var x = plot.Left + plot.Width * fraction;
            var y = plot.Bottom - plot.Height * fraction;
            var xValue = PlotOptions.ReverseX ? xMax - (xMax - xMin) * fraction : xMin + (xMax - xMin) * fraction;
            var brush = ThemeBrush(ThemeResourceBindings.PlotTick, TickBrush);
            var xText = CreateText(FormatTick(xValue), PlotTextSize, brush);
            var yText = CreateText(FormatTick(yMin + (yMax - yMin) * fraction), PlotTextSize, brush);
            var xBounds = new Rect(x - xText.Width / 2,
                plot.Bottom + Math.Max(DisplayTypography.Scale(7), yText.Height / 2 + DisplayTypography.Scale(4)),
                xText.Width, xText.Height);
            var yBounds = new Rect(plot.Left - yText.Width - 8, y - yText.Height / 2, yText.Width, yText.Height);
            if (fieldNumbers is null) DrawTick(xText, xBounds, _xTickLabelBounds);
            DrawTick(yText, yBounds, _yTickLabelBounds);
        }
        if (fieldNumbers is not null)
            foreach (var number in fieldNumbers)
            {
                var text = CreateText(number.ToString("0", CultureInfo.InvariantCulture), PlotTextSize,
                    ThemeBrush(ThemeResourceBindings.PlotTick, TickBrush));
                DrawTick(text, new Rect(FieldPosition(number) - text.Width / 2,
                    plot.Bottom + Math.Max(DisplayTypography.Scale(7), text.Height / 2 + DisplayTypography.Scale(4)),
                    text.Width, text.Height), _xTickLabelBounds);
            }

        double FieldPosition(double number)
        {
            var fraction = (number - xMin) / (xMax - xMin);
            return plot.Left + plot.Width * (PlotOptions.ReverseX ? 1 - fraction : fraction);
        }

        void DrawTick(FormattedText text, Rect bounds, List<Rect> occupied)
        {
            if (occupied.Any(previous => previous.Inflate(DisplayTypography.Scale(4)).Intersects(bounds))) return;
            occupied.Add(bounds);
            context.DrawText(text, bounds.TopLeft);
        }
    }

    private void DrawAxes(DrawingContext context, Rect plot)
    {
        var axisPen = ThemePen(ThemeResourceBindings.PlotAxis, AxisPen);
        context.DrawLine(axisPen, plot.BottomLeft, plot.BottomRight);
        context.DrawLine(axisPen, plot.TopLeft, plot.BottomLeft);
        if (!PlotOptions.HideTopAndRightAxes)
        {
            context.DrawLine(axisPen, plot.TopLeft, plot.TopRight);
            context.DrawLine(axisPen, plot.TopRight, plot.BottomRight);
        }
    }
    private void DrawZeroLines(
        DrawingContext context,
        Rect plot,
        double xMin,
        double xMax,
        double yMin,
        double yMax,
        Func<double, double> mapX,
        Func<double, double> mapY)
    {
        if (PlotOptions.ShowVerticalZeroLine && xMin <= 0 && xMax >= 0)
        {
            var x = mapX(0);
            var zeroPen = new Pen(
                ThemeBrush(ThemeResourceBindings.PlotZeroLine, new SolidColorBrush(Color.FromRgb(20, 20, 20))),
                PlotOptions.VerticalZeroLineWidth,
                DashFor(PlotOptions.VerticalZeroLineStyle));
            context.DrawLine(zeroPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }

        if (PlotOptions.ShowHorizontalZeroLine && yMin <= 0 && yMax >= 0)
        {
            var y = mapY(0);
            context.DrawLine(ThemePen(ThemeResourceBindings.PlotAxis, AxisPen), new Point(plot.Left, y), new Point(plot.Right, y));
        }
    }

    private void DrawSeries(
        DrawingContext context,
        AnalysisSeries series,
        IReadOnlyList<AnalysisPoint> points,
        Rect plot,
        Func<double, double> mapX,
        Func<double, double> mapY,
        double yMin,
        double yMax)
    {
        var color = SeriesColor(series);
        var brush = new SolidColorBrush(Color.FromArgb(
            (byte)Math.Clamp(Math.Round(series.Opacity * 255), 0, 255),
            color.R,
            color.G,
            color.B));
        var pen = new Pen(brush, CurveStrokeWidth(series), DashFor(series.LineStyle));
        if (series.Kind == AnalysisSeriesKind.Heatmap)
        {
            DrawHeatmap(context, series, points, mapX, mapY);
            return;
        }

        if (series.Kind == AnalysisSeriesKind.Raster)
        {
            DrawRaster(context, series, points, mapX, mapY);
            return;
        }

        if (series.Kind == AnalysisSeriesKind.ColoredLine)
        {
            DrawColoredLine(context, points, mapX, mapY, CurveStrokeWidth(series), series.ColorMap);
            return;
        }

        if (series.Kind == AnalysisSeriesKind.Bar)
        {
            var baseline = mapY(Math.Clamp(0, yMin, yMax));
            DrawBars(context, points, plot, mapX, mapY, baseline);
            return;
        }

        if (series.Kind == AnalysisSeriesKind.Line)
        {
            for (var index = 1; index < points.Count; index++)
            {
                if (!IsFinite(points[index - 1]) || !IsFinite(points[index]))
                {
                    continue;
                }

                context.DrawLine(
                    pen,
                    new Point(mapX(points[index - 1].X), mapY(points[index - 1].Y)),
                    new Point(mapX(points[index].X), mapY(points[index].Y)));
            }
        }

        if (series.Kind == AnalysisSeriesKind.Scatter || series.ShowMarkers)
        {
            foreach (var point in points)
            {
                if (!IsFinite(point))
                {
                    continue;
                }

                DrawMarker(
                    context,
                    brush,
                    new Point(mapX(point.X), mapY(point.Y)),
                    series.MarkerStyle,
                    series.MarkerSize);
            }
        }
    }

    private void DrawHeatmap(
        DrawingContext context,
        AnalysisSeries series,
        IReadOnlyList<AnalysisPoint> points,
        Func<double, double> mapX,
        Func<double, double> mapY)
    {
        if (!UseHeatmapIntervals && TryDrawPixelImage(context, series, mapX, mapY)) return;
        var valued = points.Where(point => IsFinite(point) && point.Value.HasValue && double.IsFinite(point.Value.Value)).ToArray();
        if (valued.Length == 0)
        {
            return;
        }

        var values = valued.Select(point => point.Value!.Value).ToArray();
        var minimum = series.ValueMinimum ?? values.Min();
        var maximum = series.ValueMaximum ?? values.Max();
        var xValues = valued.Select(point => point.X).Distinct().Order().ToArray();
        var yValues = valued.Select(point => point.Y).Distinct().Order().ToArray();
        if (UseHeatmapIntervals)
        {
            // Endpoint samples describe vertices. The midpoint of each
            // bilinear patch gives one color for the complete interval.
            var samples = valued.ToDictionary(point => (point.X, point.Y), point => point.Value!.Value);
            for (var row = 1; row < yValues.Length; row++)
            {
                var low = yValues[row - 1];
                var high = yValues[row];
                var top = mapY(high);
                var bottom = mapY(low);
                for (var column = 1; column < xValues.Length; column++)
                {
                    var left = xValues[column - 1];
                    var right = xValues[column];
                    if (!samples.TryGetValue((left, low), out var lowLeft) || !samples.TryGetValue((right, low), out var lowRight)
                        || !samples.TryGetValue((left, high), out var highLeft) || !samples.TryGetValue((right, high), out var highRight))
                        continue;

                    var value = (lowLeft + lowRight + highLeft + highRight) / 4;
                    var normalized = maximum == minimum ? 0.5 : (value - minimum) / (maximum - minimum);
                    var a = mapX(left);
                    var b = mapX(right);
                    context.DrawRectangle(new SolidColorBrush(ScalarColor(series, normalized)), null,
                        new Rect(Math.Min(a, b), top, Math.Abs(b - a), bottom - top));
                }
            }
            return;
        }

        var xStep = xValues.Length > 1 ? xValues.Zip(xValues.Skip(1), (left, right) => right - left).Where(step => step > 0).DefaultIfEmpty(1).Min() : 1;
        var yStep = yValues.Length > 1 ? yValues.Zip(yValues.Skip(1), (left, right) => right - left).Where(step => step > 0).DefaultIfEmpty(1).Min() : 1;
        using var tileEdges = SampledHeatmap
            ? context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased })
            : default;
        foreach (var point in valued)
        {
            var normalized = Math.Abs(maximum - minimum) <= 1e-30 ? 0.5 : (point.Value!.Value - minimum) / (maximum - minimum);
            var brush = new SolidColorBrush(ScalarColor(series, normalized));
            var left = mapX(point.X - (xStep / 2));
            var right = mapX(point.X + (xStep / 2));
            var top = mapY(point.Y + (yStep / 2));
            var bottom = mapY(point.Y - (yStep / 2));
            context.DrawRectangle(brush, null, new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top)));
        }
    }

    private void DrawRaster(
        DrawingContext context,
        AnalysisSeries series,
        IReadOnlyList<AnalysisPoint> points,
        Func<double, double> mapX,
        Func<double, double> mapY)
    {
        if (TryDrawPixelImage(context, series, mapX, mapY)) return;
        var pixels = points.Where(point =>
            IsFinite(point)
            && point.Red.HasValue
            && point.Green.HasValue
            && point.Blue.HasValue).ToArray();
        if (pixels.Length == 0)
        {
            return;
        }

        var xValues = pixels.Select(point => point.X).Distinct().Order().ToArray();
        var yValues = pixels.Select(point => point.Y).Distinct().Order().ToArray();
        var xStep = xValues.Length > 1 ? xValues[1] - xValues[0] : 1;
        var yStep = yValues.Length > 1 ? yValues[1] - yValues[0] : 1;
        if ((long)xValues.Length * yValues.Length == pixels.Length && pixels.Length <= 4_194_304)
        {
            var xIndices = xValues.Select((v, i) => (v, i)).ToDictionary(p => p.v, p => p.i);
            var yIndices = yValues.Select((v, i) => (v, i)).ToDictionary(p => p.v, p => yValues.Length - 1 - p.i);
            var rgba = new byte[pixels.Length * 4];
            var occupied = new bool[pixels.Length];
            var complete = true;
            foreach (var pixel in pixels)
            {
                var index = yIndices[pixel.Y] * xValues.Length + xIndices[pixel.X];
                if (occupied[index]) { complete = false; break; }
                occupied[index] = true;
                byte Channel(double? value) => (byte)Math.Clamp(Math.Round(Math.Clamp(value!.Value, 0, 1) * 255), 0, 255);
                rgba[4 * index] = Channel(pixel.Blue); rgba[4 * index + 1] = Channel(pixel.Green);
                rgba[4 * index + 2] = Channel(pixel.Red); rgba[4 * index + 3] = 255;
            }
            if (complete)
            {
                // Copy into an immutable native image before recording the draw.
                // A writable bitmap's deferred upload can outlive this render call.
                var pin = System.Runtime.InteropServices.GCHandle.Alloc(rgba, System.Runtime.InteropServices.GCHandleType.Pinned);
                Bitmap bitmap;
                try
                {
                    bitmap = new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque,
                    pin.AddrOfPinnedObject(), new PixelSize(xValues.Length, yValues.Length), new Vector(96, 96), xValues.Length * 4);
                }
                finally { pin.Free(); }
                using var imageLifetime = bitmap;
                using var sampling = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None });
                var left = mapX(xValues[0] - xStep / 2); var right = mapX(xValues[^1] + xStep / 2);
                var top = mapY(yValues[^1] + yStep / 2); var bottom = mapY(yValues[0] - yStep / 2);
                context.DrawImage(bitmap, new Rect(left, top, right - left, bottom - top));
                return;
            }
        }
        // These are adjacent measured pixels. Antialiasing each tile separately
        // exposes the page background as a grid between otherwise opaque pixels.
        using var pixelEdges = context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased });
        foreach (var pixel in pixels)
        {
            byte Channel(double? value) => (byte)Math.Clamp(Math.Round(Math.Clamp(value!.Value, 0, 1) * 255), 0, 255);
            var brush = new SolidColorBrush(Color.FromRgb(Channel(pixel.Red), Channel(pixel.Green), Channel(pixel.Blue)));
            var left = mapX(pixel.X - (xStep / 2));
            var right = mapX(pixel.X + (xStep / 2));
            var top = mapY(pixel.Y + (yStep / 2));
            var bottom = mapY(pixel.Y - (yStep / 2));
            context.DrawRectangle(brush, null, new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top)));
        }
    }

    private static void DrawColoredLine(
        DrawingContext context,
        IReadOnlyList<AnalysisPoint> points,
        Func<double, double> mapX,
        Func<double, double> mapY,
        double lineWidth,
        AnalysisColorMap colorMap)
    {
        var values = points.Where(point => point.Value.HasValue && double.IsFinite(point.Value.Value))
            .Select(point => point.Value!.Value).ToArray();
        if (values.Length == 0)
        {
            return;
        }

        var minimum = values.Min();
        var maximum = values.Max();
        for (var index = 1; index < points.Count; index++)
        {
            var left = points[index - 1];
            var right = points[index];
            if (!IsFinite(left) || !IsFinite(right) || !left.Value.HasValue || !right.Value.HasValue)
            {
                continue;
            }

            var value = (left.Value.Value + right.Value.Value) / 2;
            var normalized = Math.Abs(maximum - minimum) <= 1e-30 ? 0.5 : (value - minimum) / (maximum - minimum);
            var pen = new Pen(new SolidColorBrush(ColorFor(colorMap, normalized)), lineWidth);
            context.DrawLine(pen, new Point(mapX(left.X), mapY(left.Y)), new Point(mapX(right.X), mapY(right.Y)));
        }
    }

    private static Color Viridis(double value)
    {
        value = Math.Clamp(value, 0, 1);
        var anchors = new[]
        {
            (T: 0.0, Color: Color.FromRgb(68, 1, 84)),
            (T: 0.25, Color: Color.FromRgb(59, 82, 139)),
            (T: 0.5, Color: Color.FromRgb(33, 145, 140)),
            (T: 0.75, Color: Color.FromRgb(94, 201, 98)),
            (T: 1.0, Color: Color.FromRgb(253, 231, 37))
        };
        var upper = Array.FindIndex(anchors, anchor => anchor.T >= value);
        if (upper <= 0)
        {
            return anchors[0].Color;
        }

        var lower = anchors[upper - 1];
        var high = anchors[upper];
        var fraction = (value - lower.T) / (high.T - lower.T);
        byte Mix(byte left, byte right) => (byte)Math.Round(left + ((right - left) * fraction));
        return Color.FromRgb(
            Mix(lower.Color.R, high.Color.R),
            Mix(lower.Color.G, high.Color.G),
            Mix(lower.Color.B, high.Color.B));
    }

    private static Color Inferno(double value)
    {
        value = Math.Clamp(value, 0, 1);
        var anchors = new[]
        {
            (T: 0.0, Color: Color.FromRgb(0, 0, 4)),
            (T: 0.2, Color: Color.FromRgb(66, 10, 104)),
            (T: 0.4, Color: Color.FromRgb(147, 38, 103)),
            (T: 0.6, Color: Color.FromRgb(221, 81, 58)),
            (T: 0.8, Color: Color.FromRgb(252, 165, 10)),
            (T: 1.0, Color: Color.FromRgb(252, 255, 164))
        };
        var upper = Array.FindIndex(anchors, anchor => anchor.T >= value);
        if (upper <= 0)
        {
            return anchors[0].Color;
        }

        var lower = anchors[upper - 1];
        var high = anchors[upper];
        var fraction = (value - lower.T) / (high.T - lower.T);
        byte Mix(byte left, byte right) => (byte)Math.Round(left + ((right - left) * fraction));
        return Color.FromRgb(
            Mix(lower.Color.R, high.Color.R),
            Mix(lower.Color.G, high.Color.G),
            Mix(lower.Color.B, high.Color.B));
    }

    private static Color Jet(double value)
    {
        value = Math.Clamp(value, 0, 1);
        var red = Segment(value, new[] { (0.0, 0.0), (0.35, 0.0), (0.66, 1.0), (0.89, 1.0), (1.0, 0.5) });
        var green = Segment(value, new[] { (0.0, 0.0), (0.125, 0.0), (0.375, 1.0), (0.64, 1.0), (0.91, 0.0), (1.0, 0.0) });
        var blue = Segment(value, new[] { (0.0, 0.5), (0.11, 1.0), (0.34, 1.0), (0.65, 0.0), (1.0, 0.0) });
        return Color.FromRgb(
            (byte)Math.Round(red * 255),
            (byte)Math.Round(green * 255),
            (byte)Math.Round(blue * 255));
    }

    private static double Segment(double value, IReadOnlyList<(double Position, double Value)> points)
    {
        for (var index = 1; index < points.Count; index++)
        {
            if (value > points[index].Position)
            {
                continue;
            }

            var left = points[index - 1];
            var right = points[index];
            var fraction = (value - left.Position) / (right.Position - left.Position);
            return left.Value + ((right.Value - left.Value) * fraction);
        }

        return points[^1].Value;
    }

    internal static Color ColorFor(AnalysisColorMap colorMap, double value)
    {
        return colorMap switch
        {
            AnalysisColorMap.Inferno => Inferno(value),
            AnalysisColorMap.Jet => Jet(value),
            AnalysisColorMap.Gray => Color.FromRgb((byte)Math.Round(Math.Clamp(value, 0, 1) * 255), (byte)Math.Round(Math.Clamp(value, 0, 1) * 255), (byte)Math.Round(Math.Clamp(value, 0, 1) * 255)),
            AnalysisColorMap.InverseGray => Color.FromRgb((byte)Math.Round((1 - Math.Clamp(value, 0, 1)) * 255), (byte)Math.Round((1 - Math.Clamp(value, 0, 1)) * 255), (byte)Math.Round((1 - Math.Clamp(value, 0, 1)) * 255)),
            _ => Viridis(value)
        };
    }

    private void DrawColorbar(DrawingContext context, AnalysisSeries series, Rect plot)
    {
        var values = series.Points
            .Where(point => point.Value.HasValue && double.IsFinite(point.Value.Value))
            .Select(point => point.Value!.Value)
            .ToArray();
        if (values.Length == 0)
        {
            return;
        }

        var minimum = series.ValueMinimum ?? values.Min();
        var maximum = series.ValueMaximum ?? values.Max();
        const double width = 14;
        var height = SampledHeatmap ? plot.Height * 0.86 : Math.Min(220, plot.Height * 0.7);
        var left = plot.Right + 24;
        var top = plot.Center.Y - (height / 2);
        const int steps = 96;
        using (context.PushClip(new Rect(left, top, width, height)))
        {
            for (var index = 0; index < steps; index++)
            {
                var fraction = index / (double)(steps - 1);
                var y = top + height * (steps - 1 - index) / steps;
                context.DrawRectangle(
                    new SolidColorBrush(series.Kind == AnalysisSeriesKind.Heatmap
                        ? ScalarColor(series, fraction) : ColorFor(series.ColorMap, fraction)),
                    null,
                    new Rect(left, y, width, height / steps + 1));
            }
        }

        context.DrawRectangle(null, ThemePen(ThemeResourceBindings.PlotAxis, AxisPen), new Rect(left, top, width, height));
        var intervals = SampledHeatmap ? 4 : 1;
        for (var index = 0; index <= intervals; index++)
        {
            var fraction = index / (double)intervals;
            var tick = CreateText(FormatTick(minimum + (maximum - minimum) * fraction),
                PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotTick, TickBrush));
            context.DrawText(tick, new Point(left + width + 6, top + (height * (1 - fraction)) - tick.Height / 2));
        }
        var label = CreateText(UiLocalization.Text(SampledHeatmap
                ? AnalysisAxisFormatting.FormatLabel(UiLocalization.Text(series.ValueLabel), series.ValueQuantity, series.ValueUnit)
                : series.ValueLabel),
            PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotText, TextBrush));
        if (SampledHeatmap)
        {
            context.DrawText(label, new Point(left, top - label.Height - 6));
            return;
        }
        var center = new Point(left + 66, top + (height / 2));
        using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2, center)))
        {
            context.DrawText(label, new Point(center.X - (label.Width / 2), center.Y - (label.Height / 2)));
        }
    }

    private static void DrawMarker(
        DrawingContext context,
        IBrush brush,
        Point center,
        AnalysisMarkerStyle markerStyle,
        double size)
    {
        switch (markerStyle)
        {
            case AnalysisMarkerStyle.Cross:
                var crossPen = new Pen(brush, Math.Max(1, size * 0.45));
                context.DrawLine(
                    crossPen,
                    new Point(center.X - size, center.Y - size),
                    new Point(center.X + size, center.Y + size));
                context.DrawLine(
                    crossPen,
                    new Point(center.X - size, center.Y + size),
                    new Point(center.X + size, center.Y - size));
                break;
            case AnalysisMarkerStyle.Square:
                context.DrawRectangle(brush, null, new Rect(center.X - size, center.Y - size, size * 2, size * 2));
                break;
            case AnalysisMarkerStyle.Triangle:
                var top = new Point(center.X, center.Y - size);
                var left = new Point(center.X - size, center.Y + size);
                var right = new Point(center.X + size, center.Y + size);
                var geometry = new StreamGeometry();
                using (var geometryContext = geometry.Open())
                {
                    geometryContext.BeginFigure(top, true);
                    geometryContext.LineTo(left);
                    geometryContext.LineTo(right);
                    geometryContext.EndFigure(true);
                }

                context.DrawGeometry(brush, null, geometry);
                break;
            default:
                context.DrawEllipse(brush, null, center, size, size);
                break;
        }
    }

    private void DrawBars(
        DrawingContext context,
        IReadOnlyList<AnalysisPoint> points,
        Rect plot,
        Func<double, double> mapX,
        Func<double, double> mapY,
        double baseline)
    {
        var width = Math.Clamp(plot.Width / Math.Max(2, points.Count * 1.8), 8, 56);
        foreach (var point in points)
        {
            var x = mapX(point.X) - (width / 2);
            var y = mapY(point.Y);
            context.DrawRectangle(
                ThemeBrush(ThemeResourceBindings.PlotBar, BarBrush),
                null,
                new Rect(x, Math.Min(y, baseline), width, Math.Max(1, Math.Abs(baseline - y))));
        }
    }

    private static void DrawPointLabels(
        DrawingContext context,
        IReadOnlyList<(AnalysisSeries Series, AnalysisPoint[] Points)> visibleSeries,
        Rect plot,
        Func<double, double> mapX,
        Func<double, double> mapY,
        bool avoidOverlap)
    {
        var occupied = new List<Rect>();
        var scatter = visibleSeries.Where(item => item.Series.Kind == AnalysisSeriesKind.Scatter);
        // Reserve space for the selected glass (larger marker) before catalog labels.
        if (avoidOverlap) scatter = scatter.OrderByDescending(item => item.Series.MarkerSize);
        foreach (var item in scatter)
        {
            var color = SeriesColor(item.Series);
            var brush = new SolidColorBrush(Color.FromArgb(220, color.R, color.G, color.B));
            foreach (var point in item.Points)
            {
                if (string.IsNullOrWhiteSpace(point.Label))
                {
                    continue;
                }

                var position = new Point(mapX(point.X) + 3, mapY(point.Y) - 7);
                if (!plot.Contains(position))
                {
                    continue;
                }

                var label = CreateText(point.Label, PlotTextSize, brush);
                var bounds = new Rect(position, new Size(label.Width, label.Height));
                if (avoidOverlap)
                {
                    if (bounds.Right > plot.Right || bounds.Bottom > plot.Bottom
                        || occupied.Any(previous => previous.Intersects(bounds))) continue;
                    occupied.Add(bounds.Inflate(2));
                }
                context.DrawText(label, position);
            }
        }
    }

    private void DrawAxisLabels(
        DrawingContext context,
        AnalysisSeries series,
        Rect plot,
        bool hideTickLabels)
    {
        var xLabelText = AnalysisAxisFormatting.FormatLabel(
            series.XAxisLabel,
            series.XQuantity,
            series.XUnit);
        var xLabel = CreateText(UiLocalization.Text(xLabelText), PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotText, TextBrush));
        xLabel.MaxTextWidth = Math.Max(1, plot.Width);
        context.DrawText(
            xLabel,
            new Point(
                plot.Center.X - (xLabel.Width / 2),
                plot.Bottom + DisplayTypography.Scale(CompactMatrixAxes ? 3 : XAxisLabelOffset(hideTickLabels))));

        var yLabelText = AnalysisAxisFormatting.FormatLabel(
            series.YAxisLabel,
            series.YQuantity,
            series.YUnit);
        var yLabel = CreateText(UiLocalization.Text(yLabelText), PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotText, TextBrush));
        yLabel.MaxTextWidth = Math.Max(1, plot.Height);
        var center = new Point(Math.Max(yLabel.Height / 2 + 2, DisplayTypography.Scale(CompactMatrixAxes ? 11 : 17)), plot.Center.Y);
        using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2, center)))
        {
            context.DrawText(yLabel, new Point(center.X - (yLabel.Width / 2), center.Y - (yLabel.Height / 2)));
        }
    }

    internal static double XAxisLabelOffset(bool hideTickLabels) =>
        hideTickLabels ? 18 : 35;

    internal static IReadOnlyList<AnalysisSeries> NormalizeSeriesUnits(
        IReadOnlyList<AnalysisSeries> series)
    {
        var primary = series.FirstOrDefault(item => item.Points.Count > 0);
        if (primary is null)
        {
            return series;
        }

        return series.Select(item => NormalizeSeriesUnits(item, primary)).ToArray();
    }

    private static AnalysisSeries NormalizeSeriesUnits(
        AnalysisSeries series,
        AnalysisSeries primary)
    {
        var convertX = series.XUnit != primary.XUnit && series.XQuantity == primary.XQuantity
            && AnalysisAxisFormatting.CanConvert(series.XUnit, primary.XUnit);
        var convertY = series.YUnit != primary.YUnit && series.YQuantity == primary.YQuantity
            && AnalysisAxisFormatting.CanConvert(series.YUnit, primary.YUnit);
        if (!convertX && !convertY)
        {
            return series;
        }

        return series with
        {
            Points = series.Points.Select(point => point with
            {
                X = convertX
                    ? AnalysisAxisFormatting.Convert(point.X, series.XUnit, primary.XUnit)
                    : point.X,
                Y = convertY
                    ? AnalysisAxisFormatting.Convert(point.Y, series.YUnit, primary.YUnit)
                    : point.Y
            }).ToArray(),
            XUnit = convertX ? primary.XUnit : series.XUnit,
            YUnit = convertY ? primary.YUnit : series.YUnit
        };
    }

    internal static bool CanUseMinimalAxisMargins(
        bool compact,
        bool hideAxes,
        bool hideTickLabels,
        string? xAxisLabel,
        string? yAxisLabel) =>
        compact
        && hideTickLabels
        && (hideAxes
            || (string.IsNullOrWhiteSpace(xAxisLabel)
                && string.IsNullOrWhiteSpace(yAxisLabel)));

    private void DrawLegend(
        DrawingContext context,
        IReadOnlyList<(AnalysisSeries Series, AnalysisPoint[] Points)> legendItems,
        Rect plot)
    {
        var x = plot.Right + 22;
        var lineHeight = Math.Min(22, Math.Max(13, plot.Height / Math.Max(1, legendItems.Count)));
        var totalHeight = legendItems.Count * lineHeight;
        var y = plot.Center.Y - (totalHeight / 2);
        foreach (var item in legendItems)
        {
            var brush = new SolidColorBrush(SeriesColor(item.Series));
            var pen = new Pen(brush, CurveStrokeWidth(item.Series), DashFor(item.Series.LineStyle));
            context.DrawLine(pen, new Point(x, y + 8), new Point(x + 28, y + 8));
            if (item.Series.Kind == AnalysisSeriesKind.Scatter || item.Series.ShowMarkers)
            {
                DrawMarker(context, brush, new Point(x + 14, y + 8), item.Series.MarkerStyle, 3);
            }

            var label = CreateText(item.Series.Name, PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotText, TextBrush));
            context.DrawText(label, new Point(x + 36, y));
            y += lineHeight;
        }
    }

    private void DrawLegendBelow(
        DrawingContext context,
        IReadOnlyList<(AnalysisSeries Series, AnalysisPoint[] Points)> legendItems,
        Rect plot)
    {
        var thermal = legendItems.All(item => IsAthermalSeries(item.Series));
        var entries = legendItems.Select(item =>
        {
            var label = CreateText(thermal ? UiLocalization.Text(item.Series.Name) : item.Series.Name,
                PlotTextSize, ThemeBrush(ThemeResourceBindings.PlotText, TextBrush));
            return (item.Series, Label: label, Width: thermal ? ThermalLegendWidth(item.Series) : 34 + label.Width + 20);
        }).ToArray();
        if (thermal)
        {
            var rows = PackLegendRows(entries.Select(entry => entry.Width).ToArray(), plot.Width);
            var yThermal = plot.Bottom + DisplayTypography.Scale(58);
            foreach (var row in rows)
            {
                var xThermal = plot.Center.X - row.Sum(index => entries[index].Width) / 2;
                foreach (var index in row)
                {
                    var entry = entries[index];
                    var brush = new SolidColorBrush(SeriesColor(entry.Series));
                    var pen = new Pen(brush, CurveStrokeWidth(entry.Series), DashFor(entry.Series.LineStyle));
                    var markerY = yThermal + DisplayTypography.Scale(8);
                    context.DrawLine(pen, new Point(xThermal, markerY), new Point(xThermal + DisplayTypography.Scale(26), markerY));
                    if (entry.Series.Kind == AnalysisSeriesKind.Scatter || entry.Series.ShowMarkers)
                        DrawMarker(context, brush, new Point(xThermal + DisplayTypography.Scale(13), markerY), entry.Series.MarkerStyle, 3);
                    context.DrawText(entry.Label, new Point(xThermal + DisplayTypography.Scale(32), yThermal));
                    xThermal += entry.Width;
                }
                yThermal += DisplayTypography.Scale(24);
            }
            return;
        }
        var totalWidth = entries.Sum(entry => entry.Width);
        var x = Math.Max(plot.Left, plot.Center.X - (totalWidth / 2));
        var y = plot.Bottom + 58;
        foreach (var entry in entries)
        {
            var color = SeriesColor(entry.Series);
            var brush = new SolidColorBrush(color);
            var pen = new Pen(brush, CurveStrokeWidth(entry.Series), DashFor(entry.Series.LineStyle));
            context.DrawLine(pen, new Point(x, y + 8), new Point(x + 26, y + 8));
            if (entry.Series.Kind == AnalysisSeriesKind.Scatter || entry.Series.ShowMarkers)
            {
                DrawMarker(context, brush, new Point(x + 13, y + 8), entry.Series.MarkerStyle, 3);
            }

            context.DrawText(entry.Label, new Point(x + 32, y));
            x += entry.Width;
        }
    }

    private static bool IsAthermalSeries(AnalysisSeries series) =>
        series.XQuantity == AnalysisAxisQuantity.ChromaticPower && series.YQuantity == AnalysisAxisQuantity.ThermalOpticalPower;

    private static double ThermalLegendWidth(AnalysisSeries series) =>
        DisplayTypography.Scale(54) + CreateText(UiLocalization.Text(series.Name), PlotTextSize, Brushes.Black).Width;

    private static List<List<int>> PackLegendRows(IReadOnlyList<double> widths, double availableWidth)
    {
        var rows = new List<List<int>> { new() };
        var used = 0d;
        for (var index = 0; index < widths.Count; index++)
        {
            if (used > 0 && used + widths[index] > availableWidth) { rows.Add(new()); used = 0; }
            rows[^1].Add(index); used += widths[index];
        }
        return rows;
    }

    private static IDashStyle? DashFor(AnalysisLineStyle style)
    {
        return style switch
        {
            AnalysisLineStyle.Dashed => DashStyle.Dash,
            AnalysisLineStyle.Dotted => new DashStyle(new[] { 1.0, 3.0 }, 0),
            _ => null
        };
    }

    private static FormattedText CreateText(
        string text,
        double size,
        IBrush brush,
        FontWeight? weight = null)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            DisplayTypography.Typeface(weight),
            DisplayTypography.Scale(size),
            brush);
    }

    private static string FormatTick(double value)
    {
        return NumericDisplayFormatter.Format(value);
    }

    private static bool IsFinite(AnalysisPoint point)
    {
        return double.IsFinite(point.X) && double.IsFinite(point.Y);
    }

    private static bool HasValidViewport(PlotViewport viewport)
    {
        return double.IsFinite(viewport.XMinimum)
            && double.IsFinite(viewport.XMaximum)
            && double.IsFinite(viewport.YMinimum)
            && double.IsFinite(viewport.YMaximum)
            && viewport.XSpan > 1e-18
            && viewport.YSpan > 1e-18;
    }

    private PlotViewport? CurrentViewport()
    {
        if (_viewport is { } pending && HasValidViewport(pending))
        {
            return pending;
        }

        return HasValidViewport(_lastRenderedViewport) ? _lastRenderedViewport : null;
    }

    private static double UnmapX(
        double value,
        Rect plot,
        PlotViewport viewport,
        bool reverse)
    {
        var fraction = (value - plot.Left) / Math.Max(1, plot.Width);
        return reverse
            ? viewport.XMaximum - (fraction * viewport.XSpan)
            : viewport.XMinimum + (fraction * viewport.XSpan);
    }

    private static double UnmapY(double value, Rect plot, PlotViewport viewport)
    {
        return viewport.YMinimum + (((plot.Bottom - value) / Math.Max(1, plot.Height)) * viewport.YSpan);
    }

    private static void MakeEqualAspect(
        Rect plot,
        ref double xMin,
        ref double xMax,
        ref double yMin,
        ref double yMax)
    {
        var xUnitsPerPixel = (xMax - xMin) / plot.Width;
        var yUnitsPerPixel = (yMax - yMin) / plot.Height;
        if (xUnitsPerPixel > yUnitsPerPixel)
        {
            var center = (yMin + yMax) / 2;
            var halfRange = xUnitsPerPixel * plot.Height / 2;
            yMin = center - halfRange;
            yMax = center + halfRange;
        }
        else
        {
            var center = (xMin + xMax) / 2;
            var halfRange = yUnitsPerPixel * plot.Width / 2;
            xMin = center - halfRange;
            xMax = center + halfRange;
        }
    }

    private static void ExpandRange(
        ref double minimum,
        ref double maximum,
        bool fixedMinimum,
        bool fixedMaximum)
    {
        if (Math.Abs(maximum - minimum) < 1e-12)
        {
            var margin = Math.Max(1, Math.Abs(maximum) * 0.1);
            if (!fixedMinimum)
            {
                minimum -= margin;
            }

            if (!fixedMaximum)
            {
                maximum += margin;
            }

            if (Math.Abs(maximum - minimum) < 1e-12)
            {
                maximum = minimum + 1;
            }

            return;
        }

        var padding = (maximum - minimum) * 0.06;
        if (!fixedMinimum)
        {
            minimum -= padding;
        }

        if (!fixedMaximum)
        {
            maximum += padding;
        }
    }

    private readonly record struct PlotViewport(
        double XMinimum,
        double XMaximum,
        double YMinimum,
        double YMaximum)
    {
        public double XSpan => XMaximum - XMinimum;

        public double YSpan => YMaximum - YMinimum;
    }

    private readonly record struct HoverSample(
        AnalysisSeries Series,
        AnalysisPoint Point,
        Point ScreenPoint);
}
