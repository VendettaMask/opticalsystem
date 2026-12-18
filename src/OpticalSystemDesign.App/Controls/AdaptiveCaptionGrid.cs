using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

/// <summary>Use spare space in the drawing caption without changing the plot or document block.</summary>
internal class AdaptiveCaptionGrid : Grid
{
    private const double MaximumScale = 1.5;
    private (TextBlock Label, double Ratio)[]? _labels;
    private Control[]? _containers;
    private double _lastWidth = double.NaN;
    private Size _lastContent;
    private double _lastBudget;
    private double _lastFontSize;
    private double _scale = 1;

    protected virtual Control SummaryRegion => this;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsFinite(availableSize.Width) || availableSize.Width <= 0)
            return base.MeasureOverride(availableSize);

        // The page first probes with infinite height for overflow, then allocates the
        // same caption row. Reserve both frame rules even on the unbounded pass.
        var budget = Math.Min(availableSize.Height, UniformDiagramPage.CaptionHeight - 2);
        var naturalSize = new Size(availableSize.Width, double.PositiveInfinity);
        var region = SummaryRegion;
        if (_labels is null)
        {
            var controls = region.GetVisualDescendants().OfType<Control>().ToArray();
            _labels = controls.OfType<TextBlock>().Select(t => (t, t.FontSize / DisplayTypography.FontSize)).ToArray();
            _containers = controls.Where(c => c is Panel or Decorator).Reverse().ToArray();
        }

        Size MeasureAt(double scale)
        {
            if (scale != _scale || _lastFontSize != DisplayTypography.FontSize)
            {
                foreach (var (label, ratio) in _labels)
                    label.FontSize = ratio * DisplayTypography.FontSize * scale;
                // Multiple probes can run in one layout pass, before the layout
                // manager propagates changes from a nested legend or metrics grid.
                foreach (var container in _containers!) container.InvalidateMeasure();
                if (region != this) region.InvalidateMeasure();
                _scale = scale;
                _lastFontSize = DisplayTypography.FontSize;
            }
            var size = base.MeasureOverride(naturalSize);
            foreach (var (label, _) in _labels)
            {
                if (!label.IsVisible || !label.IsMeasureValid || label.DesiredSize.Width <= 0) continue;
                // Single-line detector names and capped statistics can lose text
                // without growing taller. Do not enlarge into a new ellipsis.
                if ((label.TextTrimming != TextTrimming.None && label.TextLayout.TextLines.Any(line => line.HasCollapsed))
                    || (label.TextWrapping == TextWrapping.NoWrap && label.TextLayout.Width > label.DesiredSize.Width + 1))
                    return new Size(size.Width, double.PositiveInfinity);
            }
            return region == this ? size : region.DesiredSize;
        }

        var fontChanged = _lastFontSize != DisplayTypography.FontSize;
        var content = MeasureAt(_scale);
        if (fontChanged || _lastWidth != availableSize.Width || _lastBudget != budget || _lastContent != content)
        {
            // Test actual wrapped lines, not a character count. The user's configured
            // type sizes are the floor. Genuine source overflow remains visible.
            var low = 1.0;
            var high = MaximumScale;
            content = MeasureAt(high);
            if (content.Height > budget)
            {
                content = MeasureAt(low);
                if (content.Height < budget)
                {
                    for (var i = 0; i < 5; i++)
                    {
                        var mid = (low + high) / 2;
                        if (MeasureAt(mid).Height <= budget) low = mid;
                        else high = mid;
                    }
                    content = MeasureAt(low);
                }
            }
            _lastWidth = availableSize.Width;
            _lastBudget = budget;
            _lastContent = content;
        }
        return base.MeasureOverride(availableSize);
    }
}
