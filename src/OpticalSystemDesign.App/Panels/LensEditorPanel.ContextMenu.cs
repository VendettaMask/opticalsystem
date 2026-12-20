using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.ViewModels;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class LensEditorPanel
{
    private readonly ContextMenu _surfaceContextMenu = new();
    private readonly MenuItem _insertSurfaceBelow = new() { Header = "下插入" };
    private readonly MenuItem _insertSurfaceAbove = new() { Header = "上插入" };
    private readonly MenuItem _deleteSurface = new() { Header = "删除" };
    private readonly MenuItem _insertCoordinateAboveMenu = new() { Header = "上插入坐标间断" };
    private readonly MenuItem _insertCoordinateBelowMenu = new() { Header = "下插入坐标间断" };
    private static readonly KeyModifiers SurfaceShortcutModifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
    private readonly MenuItem _copySurfaces = new() { InputGesture = new KeyGesture(Key.C, SurfaceShortcutModifier) };
    private readonly MenuItem _pasteSurfaces = new() { InputGesture = new KeyGesture(Key.V, SurfaceShortcutModifier) };
    private int[] _surfaceContextSelection = [];
    private int? _surfaceContextNumber;
    private long _surfaceContextRevision;

    private void ConfigureSurfaceContextMenu()
    {
        UiLocalization.BindMenuItem(_insertSurfaceBelow, "下插入");
        UiLocalization.BindMenuItem(_insertSurfaceAbove, "上插入");
        UiLocalization.BindMenuItem(_deleteSurface, "删除");
        UiLocalization.BindMenuItem(_insertCoordinateBelowMenu, "下插入坐标间断");
        UiLocalization.BindMenuItem(_insertCoordinateAboveMenu, "上插入坐标间断");
        UiLocalization.BindMenuItem(_copySurfaces, "复制");
        UiLocalization.BindMenuItem(_pasteSurfaces, "粘贴");
        _surfaceContextMenu.ItemsSource = new[] { _insertSurfaceBelow, _insertSurfaceAbove, _insertCoordinateBelowMenu, _insertCoordinateAboveMenu, _copySurfaces, _pasteSurfaces, _deleteSurface };
        _copySurfaces.Click += (_, _) => TransferSurfaces(_surfaceContextSelection, _surfaceContextRevision, paste: false);
        _pasteSurfaces.Click += (_, _) => TransferSurfaces(_surfaceContextSelection, _surfaceContextRevision, paste: true);
        _insertSurfaceBelow.Click += (_, _) => EditContextSurface(after: true);
        _insertSurfaceAbove.Click += (_, _) => EditContextSurface(after: false);
        _deleteSurface.Click += (_, _) => EditContextSurface(after: null);
        _insertCoordinateAboveMenu.Click += (_, _) => EditContextCoordinate(false);
        _insertCoordinateBelowMenu.Click += (_, _) => EditContextCoordinate(true);
        // Tunnel before a cell's TextBox can open its own editing menu.
        _grid.AddHandler(InputElement.ContextRequestedEvent, OnSurfaceContextRequested, RoutingStrategies.Tunnel);
    }

    private void OnSurfaceContextRequested(object? sender, ContextRequestedEventArgs args)
    {
        args.Handled = true;
        ClearSurfaceContext();
        var source = args.Source as Control;
        var visualRow = source as DataGridRow ?? source?.GetVisualAncestors().OfType<DataGridRow>().FirstOrDefault();
        var row = visualRow?.DataContext as SurfaceEditorRow;
        if (row is null && !args.TryGetPosition(_grid, out _))
        {
            row = _grid.SelectedItem as SurfaceEditorRow; // Keyboard context-menu key.
        }
        if (row is null || _disposed) return;

        var solveCell = source is null
            ? null
            : source.GetVisualAncestors().OfType<Control>().Prepend(source)
                .FirstOrDefault(control => control.Name is
                    "RadiusSolveCell" or "ThicknessSolveCell" or "SemiDiameterSolveCell");
        if (solveCell is not null)
        {
            switch (solveCell.Name)
            {
                case "RadiusSolveCell":
                    BeginRadiusSolve(row.Number);
                    break;
                case "ThicknessSolveCell":
                    BeginThicknessSolve(row.Number);
                    break;
                case "SemiDiameterSolveCell":
                    BeginSemiDiameterSolve(row.Number);
                    break;
            }
            return;
        }

        // Finish pending edits before capturing the row/revision, so a delayed LostFocus
        // cannot write an old row back after insertion or deletion has renumbered it.
        if (!_grid.CommitEdit(DataGridEditingUnit.Cell, true)
            || !_grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
        _grid.Focus();
        if (!_grid.SelectedItems.Contains(row)) _grid.SelectedItem = row;
        SetRowSelection(true);
        _surfaceContextSelection = SelectedNumbers();
        _surfaceContextNumber = row.Number;
        _surfaceContextRevision = _events.Revision;
        var imageNumber = _prescription.GetSurfaces().Count - 1;
        _insertSurfaceBelow.IsEnabled = row.Number >= 0 && row.Number < imageNumber;
        _insertSurfaceAbove.IsEnabled = row.Number > 0 && row.Number <= imageNumber;
        _deleteSurface.IsEnabled = row.Number > 0 && row.Number < imageNumber;
        _copySurfaces.IsEnabled = _surfaceContextSelection.Any(n => n > 0 && n < imageNumber);
        _pasteSurfaces.IsEnabled = _prescription.CopiedSurfaceCount > 0;
        _insertCoordinateAboveMenu.IsEnabled = _insertSurfaceAbove.IsEnabled;
        _insertCoordinateBelowMenu.IsEnabled = _insertSurfaceBelow.IsEnabled;
        _surfaceContextMenu.Open(_grid);
    }

    private void TransferSurfaces(int[] selection, long revision, bool paste)
    {
        ClearSurfaceContext();
        if (_disposed || revision != _events.Revision || selection.Length == 0) return;
        var image = _grid.ItemsSource!.Cast<SurfaceEditorRow>().Count() - 1;
        try
        {
            if (!paste)
            {
                var interior = selection.Where(n => n > 0 && n < image).ToArray();
                if (interior.Length > 0) _prescription.CopySurfaces(interior, revision);
                return;
            }
            if (_prescription.CopiedSurfaceCount == 0) return;
            var start = Math.Min(image, selection[^1] + 1);
            var count = _prescription.PasteSurfaces(start, revision);
            var pastedRevision = _events.Revision;
            // The workspace refresh replaces ItemsSource and restores the current cell.
            // Apply the new range after that refresh and the context menu's focus return.
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed || pastedRevision != _events.Revision) return;
                var inserted = _grid.ItemsSource!.Cast<SurfaceEditorRow>().Skip(start).Take(count).ToArray();
                if (inserted.Length != count) return;
                SetRowSelection(true);
                _grid.Focus();
                _grid.ScrollIntoView(inserted[0], null);
                OperandRowContextMenu.SelectRows(_grid, inserted);
            }, DispatcherPriority.Background);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            _componentSummary.Text = UiLocalization.Format("未应用：{0}", UiLocalization.Text(error.Message));
        }
    }

    private void EditContextSurface(bool? after)
    {
        var number = _surfaceContextNumber;
        var current = _surfaceContextRevision == _events.Revision;
        ClearSurfaceContext();
        if (_disposed || !current || number is null) return;

        var imageNumber = _prescription.GetSurfaces().Count - 1;
        int selectedNumber;
        try
        {
            if (after.HasValue)
            {
                var insertion = number.Value + (after.Value ? 1 : 0);
                if (insertion <= 0 || insertion > imageNumber) return;
                selectedNumber = _prescription.InsertSurface(number.Value, after.Value);
            }
            else
            {
                if (number.Value <= 0 || number.Value >= imageNumber) return;
                _prescription.RemoveSurface(number.Value);
                selectedNumber = Math.Min(number.Value, Math.Max(1, imageNumber - 2));
            }
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            _componentSummary.Text = UiLocalization.Format("未应用：{0}", UiLocalization.Text(error.Message));
            return;
        }

        Refresh();
        _grid.SelectedItem = _grid.ItemsSource!.Cast<SurfaceEditorRow>()
            .FirstOrDefault(row => row.Number == selectedNumber);
        _grid.ScrollIntoView(_grid.SelectedItem, null);
    }

    private void EditContextCoordinate(bool after)
    {
        var number = _surfaceContextNumber;
        var revision = _surfaceContextRevision;
        ClearSurfaceContext();
        if (_disposed || number is null || revision != _events.Revision) return;
        try
        {
            var inserted = _prescription.InsertCoordinateBreak(number.Value, after, revision);
            Refresh();
            _grid.SelectedItem = _grid.ItemsSource!.Cast<SurfaceEditorRow>().Single(r => r.Number == inserted);
            _grid.ScrollIntoView(_grid.SelectedItem, null);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            _componentSummary.Text = UiLocalization.Format("未应用：{0}", UiLocalization.Text(error.Message));
        }
    }

    private void ClearSurfaceContext()
    {
        _surfaceContextMenu.Close();
        _surfaceContextNumber = null;
        _surfaceContextSelection = [];
    }
}
