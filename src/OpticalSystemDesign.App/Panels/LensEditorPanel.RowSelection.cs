using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.ViewModels;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class LensEditorPanel
{
    private readonly SurfaceSelectionOverlay _selectionOverlay;

    private Grid CreateSurfaceTable()
    {
        // The full row frame replaces the focused cell's outline only in row mode.
        foreach (var name in new[] { "FocusVisual", "CurrencyVisual" })
        {
            _grid.Styles.Add(new Style(s => s.OfType<DataGrid>().Class("surface-row-selection")
                .Descendant().OfType<DataGridCell>().Template().Name(name))
            {
                Setters = { new Setter(OpacityProperty, 0d) }
            });
        }
        _grid.AddHandler(InputElement.PointerPressedEvent, OnSurfacePressed, RoutingStrategies.Tunnel);
        _grid.AddHandler(InputElement.KeyDownEvent, OnSurfaceKeyDown, RoutingStrategies.Tunnel);
        _grid.SelectionChanged += (_, _) => _selectionOverlay.InvalidateVisual();
        _grid.LayoutUpdated += (_, _) =>
        {
            if (_selectionOverlay.IsVisible) _selectionOverlay.InvalidateVisual();
        };
        return new Grid { Children = { _grid, _selectionOverlay } };
    }

    private int[] SelectedNumbers() => _grid.SelectedItems.OfType<SurfaceEditorRow>()
        .Select(row => row.Number).Order().ToArray();

    private void SetRowSelection(bool enabled)
    {
        if (_selectionOverlay.IsVisible == enabled) return;
        _selectionOverlay.IsVisible = enabled;
        _grid.Classes.Set("surface-row-selection", enabled);
    }

    private void OnSurfacePressed(object? sender, PointerPressedEventArgs args)
    {
        var source = args.Source as Control;
        var row = source as DataGridRow ?? source?.FindAncestorOfType<DataGridRow>();
        if (row?.DataContext is not SurfaceEditorRow item) return;
        var point = args.GetCurrentPoint(_grid);
        if (point.Properties.IsRightButtonPressed)
        {
            // Keep the native right press from collapsing a multiple selection.
            if (_grid.SelectedItems.Count > 1 && _grid.SelectedItems.Contains(item)) args.Handled = true;
            return;
        }
        if (point.Properties.IsLeftButtonPressed)
            SetRowSelection(point.Position.X <= _grid.BorderThickness.Left + _grid.Columns[0].ActualWidth);
    }

    private void OnSurfaceKeyDown(object? sender, KeyEventArgs args)
    {
        if (_disposed || args.KeyModifiers != SurfaceShortcutModifier ||
            args.Source is TextBox || (args.Source as Control)?.FindAncestorOfType<TextBox>() is not null) return;
        if (args.Key == Key.A)
        {
            SetRowSelection(true);
            _grid.SelectAll();
            args.Handled = true;
        }
        else if (_selectionOverlay.IsVisible && args.Key is Key.C or Key.V)
        {
            args.Handled = true;
            TransferSurfaces(SelectedNumbers(), _events.Revision, paste: args.Key == Key.V);
        }
    }

    // Draw over the visible rows so frozen columns, tinted materials and opaque solve
    // cells share one continuous highlight, even when the table is scrolled.
    private sealed class SurfaceSelectionOverlay : Control
    {
        private static readonly StyledProperty<IBrush?> AccentProperty =
            AvaloniaProperty.Register<SurfaceSelectionOverlay, IBrush?>("Accent");
        private readonly DataGrid _grid;

        static SurfaceSelectionOverlay() => AffectsRender<SurfaceSelectionOverlay>(AccentProperty);

        public SurfaceSelectionOverlay(DataGrid grid)
        {
            _grid = grid;
            Name = "LensRowSelection";
            IsVisible = false;
            IsHitTestVisible = false;
            this.BindThemeResource(AccentProperty, ThemeResourceBindings.TextAccent);
        }

        public override void Render(DrawingContext context)
        {
            if (GetValue(AccentProperty) is not { } accent || _grid.SelectedItems.Count == 0) return;
            var presenter = _grid.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();
            if (presenter?.TranslatePoint(default, this) is not { } origin) return;
            var viewport = new Rect(origin, presenter.Bounds.Size);
            using var clip = context.PushClip(viewport);
            var pen = new Pen(accent, 1.5);
            var visible = new List<Rect>();
            foreach (var child in presenter.GetVisualChildren())
            {
                if (child is not DataGridRow { IsVisible: true } row || !_grid.SelectedItems.Contains(row.DataContext)
                    || row.TranslatePoint(default, this) is not { } top) continue;
                visible.Add(new Rect(viewport.X, top.Y, viewport.Width, row.Bounds.Height));
            }
            // Recycled rows are not necessarily arranged in visual-tree order.
            visible.Sort(static (a, b) => a.Y.CompareTo(b.Y));
            Rect? range = null;
            foreach (var bounds in visible)
            {
                if (range is { } previous)
                {
                    if (Math.Abs(previous.Bottom - bounds.Y) < 0.5)
                    {
                        range = previous.Union(bounds);
                        continue;
                    }
                    DrawSelection(previous);
                }
                range = bounds;
            }
            if (range is { } last) DrawSelection(last);

            void DrawSelection(Rect bounds)
            {
                using (context.PushOpacity(0.13)) context.FillRectangle(accent, bounds);
                context.DrawRectangle(null, pen, bounds.Deflate(0.75));
                context.FillRectangle(accent, new Rect(bounds.X, bounds.Y, 4, bounds.Height));
            }
        }
    }
}
