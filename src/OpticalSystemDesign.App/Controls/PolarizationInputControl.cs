using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

/// <summary>Vector input-state key, drawn from the same typed Jones input used by the computation.</summary>
public sealed class PolarizationInputControl : Control
{
    public IReadOnlyList<AnalysisPointDto> Points { get; init; } = [];
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var brush = this.TryFindResource(ThemeResourceBindings.PlotText, ActualThemeVariant, out var value) && value is IBrush themed
            ? themed : Brushes.Black;
        var box = new Rect(1, 1, Math.Max(0, Bounds.Width - 2), Math.Max(0, Bounds.Height - 2));
        context.DrawRectangle(null, new Pen(brush, .8), box);
        if (Points.Count == 0) return;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            Point Map(AnalysisPointDto p) => new(box.Center.X + p.X * box.Width * .42, box.Center.Y - p.Y * box.Height * .42);
            path.BeginFigure(Map(Points[0]), false);
            foreach (var point in Points.Skip(1)) path.LineTo(Map(point));
            path.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, 1), geometry);
    }
}
