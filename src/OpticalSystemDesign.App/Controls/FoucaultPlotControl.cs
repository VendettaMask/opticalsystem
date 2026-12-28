using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

public sealed class FoucaultPlotControl : Control, IReadOnlyChartAutomationSource
{
    public FoucaultPlotControl()
    {
        ScientificColorMaps.Track(this);
        DisplayTypography.TrackAnalysisAxes(this);
        ClipToBounds = true;
        AutomationProperties.SetName(this, "刀口阴影图");
        AutomationProperties.SetHelpText(this, "只读图表；可在分析结果的数据页查看完整采样数据。");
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

    public AnalysisSeriesDto? Series { get; init; }

    public string DisplayAs { get; init; } = "灰度";

    public bool Logarithmic { get; init; }

    private double MaximumIntensity => Math.Max(1, Series?.Points.Select(p => p.Value ?? 0).DefaultIfEmpty(0).Max() ?? 1);

    internal double DisplayIntensityFraction(double value) => DisplayIntensityFraction(value, MaximumIntensity);

    private double DisplayIntensityFraction(double value, double maximum) => Logarithmic
        ? Math.Clamp((10 * Math.Log10(Math.Max(1e-6, value / maximum)) + 60) / 60, 0, 1)
        : Math.Clamp(value / maximum, 0, 1);

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new ReadOnlyChartAutomationPeer(this);

    string IReadOnlyChartAutomationSource.AutomationValue =>
        ReadOnlyChartSummary.Series("刀口阴影图", Series);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(ThemeBrush(ThemeResourceBindings.PlotBackground, Brushes.White), null, Bounds);
        if (Series is null || Series.Points.Count == 0 || Bounds.Width < 240 || Bounds.Height < 210)
        {
            return;
        }

        var xs = Series.Points.Select(point => point.X).Distinct().Order().ToArray();
        var ys = Series.Points.Select(point => point.Y).Distinct().Order().ToArray();
        var stepX = xs.Length > 1 ? xs[1] - xs[0] : 2;
        var stepY = ys.Length > 1 ? ys[1] - ys[0] : 2;

        var xMin = xs[0] - stepX / 2; var xMax = xs[^1] + stepX / 2;
        var yMin = ys[0] - stepY / 2; var yMax = ys[^1] + stepY / 2;
        var ink = ThemeBrush(ThemeResourceBindings.PlotText, Brushes.Black);
        var axes = new PlotAxisLabels(Series.XAxisLabel, Series.YAxisLabel, ink, ink);
        for (var i = 0; i <= 2; i++)
        {
            axes.AddX(i / 2d, (xMin + (xMax - xMin) * i / 2).ToString("G4", CultureInfo.InvariantCulture));
            axes.AddY(i / 2d, (yMin + (yMax - yMin) * i / 2).ToString("G4", CultureInfo.InvariantCulture));
        }

        var maximumIntensity = MaximumIntensity;
        var quantity = string.IsNullOrWhiteSpace(Series.ValueLabel) ? "相对强度" : Series.ValueLabel;
        var legend = new PlotColorScale(UiLocalization.Text(quantity) + (Logarithmic ? " (dB)" : ""), "",
            Enumerable.Range(0, 11).Select(i => (i / 10d,
                (Logarithmic ? -60 + 6 * i : maximumIntensity * i / 10).ToString("0.##", CultureInfo.InvariantCulture))), ink, ink);
        var barWidth = DisplayTypography.Scale(38);
        var rightMargin = legend.Margin(barWidth, Bounds.Width * .35);
        var leftMargin = Math.Max(DisplayTypography.Scale(62), axes.LeftMargin);
        var topMargin = Math.Max(DisplayTypography.Scale(34), axes.TickHeight / 2 + 3);
        var offset = DisplayTypography.Scale(30);
        var side = Math.Max(1, Math.Min(Bounds.Width - leftMargin - rightMargin,
            Bounds.Height - topMargin - Math.Max(DisplayTypography.Scale(71), axes.BottomMargin(offset))));
        axes.WrapTitles(side, side);
        var plot = new Rect((Bounds.Width + leftMargin - rightMargin - side) / 2, topMargin, side, side);
        double MapX(double x) => plot.Left + (x - xMin) / (xMax - xMin) * plot.Width;
        double MapY(double y) => plot.Bottom - (y - yMin) / (yMax - yMin) * plot.Height;

        foreach (var point in Series.Points)
        {
            var value = DisplayIntensityFraction(point.Value ?? 0, maximumIntensity);
            var cellLeft = MapX(point.X - (stepX / 2));
            var cellRight = MapX(point.X + (stepX / 2));
            var top = MapY(point.Y + (stepY / 2));
            var bottom = MapY(point.Y - (stepY / 2));
            context.DrawRectangle(
                new SolidColorBrush(DisplayColor(value)),
                null,
                new Rect(cellLeft, top, Math.Max(1, cellRight - cellLeft + 0.5), Math.Max(1, bottom - top + 0.5)));
        }

        var axisPen = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis, new SolidColorBrush(Color.FromRgb(45, 45, 45))), 0.9);
        context.DrawRectangle(null, axisPen, plot);
        axes.Draw(context, plot, Bounds.Width, offset);
        var bar = legend.Bar(new Rect(plot.Right, plot.Top, rightMargin, plot.Height), barWidth);
        DrawColorBar(context, bar);
        legend.Draw(context, bar, Bounds.Width);
    }

    private void DrawColorBar(DrawingContext context, Rect bar)
    {
        const int strips = 100;
        for (var index = 0; index < strips; index++)
        {
            var fraction = index / (double)(strips - 1);
            var y = bar.Bottom - ((index + 1) * bar.Height / strips);
            context.DrawRectangle(
                new SolidColorBrush(DisplayColor(fraction)),
                null,
                new Rect(bar.Left, y, bar.Width, (bar.Height / strips) + 1));
        }

        context.DrawRectangle(null, new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis, Brushes.Black), 0.7), bar);
    }

    internal Color DisplayColor(double value)
    {
        if (DisplayAs.Contains("灰", StringComparison.Ordinal))
        {
            var component = (byte)Math.Round(value * 255);
            return Color.FromRgb(component, component, component);
        }

        return ScientificColorMaps.ColorFor(ScientificColorMaps.Current, value);
    }
}
