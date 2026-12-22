using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

/// <summary>Pack complete field plots into the space left by the shared legend.</summary>
internal sealed class StandardSpotGrid : Decorator
{
    private readonly IReadOnlyList<TitledSquarePlotCard> _cards;
    private readonly Canvas _canvas = new();

    internal StandardSpotGrid(IReadOnlyList<TitledSquarePlotCard> cards)
    {
        _cards = cards;
        foreach (var card in cards) _canvas.Children.Add(card);
        // Only dense sheets need scaling. Scale the group once so every field
        // retains the same physical scale, including an incomplete last row.
        Child = new Viewbox
        {
            Child = _canvas,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    internal int Columns { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : DiagramSheetLayout.Width;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : UniformDiagramPage.PlotHeight;
        var gap = DisplayTypography.Scale(12);
        var minimum = DisplayTypography.Scale(176);
        // The page selects its own aspect in Auto mode. Use its width before
        // the legend is deducted so a longer wavelength label cannot change rows.
        var sheetWidth = this.FindAncestorOfType<UniformDiagramPage>()?.Width ?? width;
        var squareColumns = sheetWidth > UniformDiagramPage.SheetWidth
            ? _cards.Count switch { 4 => 2, 9 => 3, _ => 0 }
            : 0;
        var bestSide = -1d;
        double side = 0, cardWidth = 0, title = 0, metrics = 0;
        var previousRows = 0;
        for (var columns = 1; columns <= _cards.Count; columns++)
        {
            if (squareColumns != 0 && columns != squareColumns) continue;
            var rows = (_cards.Count + columns - 1) / columns;
            // More columns for the same number of rows only narrow the plots.
            if (rows == previousRows) continue;
            previousRows = rows;
            // Give each square-grid column its full share for titles and metrics.
            // The plot itself remains square and is limited by the row height.
            var slotWidth = squareColumns != 0 ? width / columns : Math.Min(width / columns, height / rows);
            var cellWidth = Math.Max(minimum, slotWidth - gap);
            var labelSize = new Size(cellWidth, double.PositiveInfinity);
            double header = 0, footer = 0;
            foreach (var card in _cards)
            {
                card.Title.Measure(labelSize);
                card.Metrics.Measure(labelSize);
                header = Math.Max(header, card.Title.DesiredSize.Height);
                footer = Math.Max(footer, card.Metrics.DesiredSize.Height);
            }
            var candidate = Math.Max(minimum, Math.Min(cellWidth, height / rows - gap - header - footer));
            var scale = Math.Min(1, Math.Min(width / (columns * (cellWidth + gap)),
                height / (rows * (candidate + header + footer + gap))));
            if (candidate * scale <= bestSide) continue;
            bestSide = candidate * scale;
            Columns = columns;
            (side, cardWidth, title, metrics) = (candidate, cellWidth, header, footer);
        }

        var rowCount = (_cards.Count + Columns - 1) / Columns;
        var pitchX = Math.Clamp(width / Columns, cardWidth + gap, cardWidth * 1.2 + gap);
        var pitchY = side + title + metrics + gap;
        _canvas.Width = Columns * pitchX;
        _canvas.Height = rowCount * pitchY;
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var row = i / Columns;
            var inRow = Math.Min(Columns, _cards.Count - row * Columns);
            card.SetSlots(title, metrics);
            card.Width = cardWidth;
            card.Height = pitchY - gap;
            Canvas.SetLeft(card, (pitchX - cardWidth) / 2 + (i % Columns + (Columns - inRow) / 2d) * pitchX);
            Canvas.SetTop(card, gap / 2 + row * pitchY);
        }
        return base.MeasureOverride(new Size(width, height));
    }
}
