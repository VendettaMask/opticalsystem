using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.ViewModels;
using OpticalSystemDesign.Application.Contracts;
using T = OpticalSystemDesign.App.Services.ThemeResourceBindings;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class FieldEditorPanel : UserControl, IDisplaySettingsAware, IDisposable
{
    private readonly IPrescriptionService _prescription;
    private readonly IMultiConfigurationService _configurations;
    private readonly IWorkspaceEventStream _events;
    private readonly ComboBox _definition = new() { Name = "FieldDefinition", MinWidth = 126 };
    private readonly TextBlock _position = PositionLabel("FieldPosition");
    private readonly TextBlock _configuration = PositionLabel("FieldConfiguration");
    private readonly Button _previous = Arrow("PreviousField", "上一个视场", false);
    private readonly Button _next = Arrow("NextField", "下一个视场", true);
    private readonly Button _previousConfiguration = Arrow("PreviousFieldConfiguration", "上一个结构", false);
    private readonly Button _nextConfiguration = Arrow("NextFieldConfiguration", "下一个结构", true);
    private readonly Button _add = Command("AddField", "action-add", "添加视场");
    private readonly Button _delete = Command("DeleteField", "action-delete", "删除视场");
    private readonly Button _showMap = new()
    {
        Name = "ShowFieldMap", Padding = new Thickness(0), MinWidth = 0, MinHeight = 0,
        CornerRadius = new CornerRadius(0), ClipToBounds = true
    };
    private readonly LocalIcon _mapArrow = new() { Width = 16, Height = 16, StrokeWidth = 3 };
    private readonly StackPanel _mapHandle = new() { Spacing = 6 };
    private readonly LayoutTransformControl _mapCaption = new() { Child = new TextBlock { Text = "视场图" } };
    private readonly TextBlock _error = new() { Name = "FieldError", TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(10, 4), IsVisible = false };
    private readonly FieldMapControl _map = new() { Name = "FieldMap" };
    private readonly Grid _body = new();
    private readonly GridSplitter _split = new() { HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch };
    private readonly IDisposable _language;
    private FieldEditorRow[] _rows = [];
    private long _revision;
    private bool _busy;
    private bool _disposed;
    private bool _stacked;
    private GridLength _tableWidth = new(3, GridUnitType.Star);
    private GridLength _mapWidth = new(2, GridUnitType.Star);
    private GridLength _tableHeight = new(2, GridUnitType.Star);
    private GridLength _mapHeight = new(3, GridUnitType.Star);

    internal FieldEditorPanel(IPrescriptionService prescription, IMultiConfigurationService configurations,
        IWorkspaceEventStream events)
    {
        _prescription = prescription;
        _configurations = configurations;
        _events = events;
        _definition.ItemsSource = prescription.GetOptions().FieldDefinitions;
        UiLocalization.BindChoices(_definition);
        _definition.SelectionChanged += (_, _) =>
        {
            if (_busy || _definition.SelectedItem is not string value) return;
            if (!Change(() => _prescription.SetFieldDefinition(value, _revision)))
            {
                _busy = true;
                try { _definition.SelectedItem = _prescription.GetSystemSettings().FieldDefinition; }
                finally { _busy = false; }
            }
        };
        _previous.Click += (_, _) => SelectField(_grid.SelectedIndex - 1);
        _next.Click += (_, _) => SelectField(_grid.SelectedIndex + 1);
        _map.Selected += SelectField;
        _previousConfiguration.Click += (_, _) => SwitchConfiguration(-1);
        _nextConfiguration.Click += (_, _) => SwitchConfiguration(1);
        _add.Click += (_, _) => Change(_prescription.AddField, _rows.Length);
        _delete.Click += (_, _) =>
        {
            var index = _grid.SelectedIndex;
            if (_rows.Length > 1 && index >= 0)
                Change(() => _prescription.RemoveField(index, _revision), index);
        };
        ConfigureTable();
        _body.Children.Add(_grid);
        _body.Children.Add(_split);
        _body.Children.Add(_map);
        _body.Children.Add(_showMap);
        _body.BindThemeResource(Panel.BackgroundProperty, T.Surface);
        _split.BindThemeResource(BackgroundProperty, T.Border);
        _error.BindThemeResource(TextBlock.ForegroundProperty, T.TextError);
        var circle = new Border
        {
            Child = _mapArrow, Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1)
        };
        circle.BindThemeResource(Border.BorderBrushProperty, T.TextMuted);
        _mapHandle.Children.Add(circle);
        _mapHandle.Children.Add(_mapCaption);
        _showMap.Content = _mapHandle;
        _showMap.BindThemeResource(BackgroundProperty, T.Workspace);
        _showMap.BindThemeResource(BorderBrushProperty, T.Border);
        _showMap.Click += (_, _) =>
        {
            _map.IsVisible = !_map.IsVisible;
            ArrangePanes();
        };
        _body.SizeChanged += (_, args) =>
        {
            var stacked = args.NewSize.Width < 840;
            if (stacked == _stacked) return;
            _stacked = stacked;
            ArrangePanes();
        };
        ArrangePanes();
        var toolbar = new WrapPanel
        {
            Margin = new Thickness(10, 6), ItemSpacing = 20, LineSpacing = 5,
            Children =
            {
                Group(_previous, _position, _next),
                Group(_add, _delete),
                Group(_previousConfiguration, _configuration, _nextConfiguration),
                Group(new TextBlock { Text = "视场类型", VerticalAlignment = VerticalAlignment.Center }, _definition)
            }
        };
        var header = new Border { Child = toolbar, BorderThickness = new Thickness(0, 0, 0, 1) };
        header.BindThemeResource(Border.BackgroundProperty, T.LensEditorHeaderBackground);
        header.BindThemeResource(Border.BorderBrushProperty, T.Border);
        Grid.SetRow(_error, 1);
        Grid.SetRow(_body, 2);
        Content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { header, _error, _body } };
        _language = UiLocalization.BindLanguage(this, RefreshCaptions);
        _events.Changed += WorkspaceChanged;
        Reload(0);
    }

    private static StackPanel Group(params Control[] items)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 6 };
        foreach (var item in items) group.Children.Add(item);
        return group;
    }

    private static TextBlock PositionLabel(string name) => UiLocalization.Preserve(new TextBlock
    {
        Name = name, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold
    });

    private static Button Arrow(string name, string caption, bool next)
    {
        var button = new Button
        {
            Name = name, Width = 28, Height = 28, MinHeight = 0, MinWidth = 0,
            CornerRadius = new CornerRadius(14), Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new LocalIcon { IconName = next ? "action-next" : "action-previous", Width = 14, Height = 14 }
        };
        UiLocalization.BindLanguage(button, () => AutomationProperties.SetName(button, UiLocalization.Text(caption)));
        return button;
    }

    private static Button Command(string name, string icon, string caption) =>
        new() { Name = name, Content = caption, ContentTemplate = LocalIconLabel.Template(icon) };

    private void ArrangePanes()
    {
        if (_body.ColumnDefinitions.Count == 3 && _split.IsVisible)
        {
            _tableWidth = _body.ColumnDefinitions[0].Width;
            _mapWidth = _body.ColumnDefinitions[2].Width;
        }
        if (_body.RowDefinitions.Count == 3 && _split.IsVisible)
        {
            _tableHeight = _body.RowDefinitions[0].Height;
            _mapHeight = _body.RowDefinitions[2].Height;
        }
        var open = _map.IsVisible;
        _split.IsVisible = open;
        var wide = open && !_stacked;
        var tall = open && _stacked;
        _body.ColumnDefinitions = wide ? new ColumnDefinitions
        {
            new() { Width = _tableWidth, MinWidth = 360 }, new(4, GridUnitType.Pixel),
            new() { Width = _mapWidth, MinWidth = 320 }
        } : new ColumnDefinitions("*");
        _body.RowDefinitions = tall ? new RowDefinitions
        {
            new() { Height = _tableHeight }, new(4, GridUnitType.Pixel), new() { Height = _mapHeight }
        } : new RowDefinitions("*");
        _split.ResizeDirection = _stacked ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        Grid.SetColumn(_split, wide ? 1 : 0);
        Grid.SetRow(_split, tall ? 1 : 0);
        foreach (var view in new Control[] { _map, _showMap })
        {
            Grid.SetColumn(view, wide ? 2 : 0);
            Grid.SetRow(view, tall ? 2 : 0);
        }
        _mapHandle.Orientation = _stacked ? Orientation.Horizontal : Orientation.Vertical;
        _mapCaption.LayoutTransform = _stacked ? null : new RotateTransform(90);
        _mapArrow.RenderTransform = _stacked ? new RotateTransform(90) : null;
        _mapArrow.IconName = open ? "action-next" : "action-previous";
        _showMap.HorizontalAlignment = _stacked ? HorizontalAlignment.Stretch
            : open ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _showMap.VerticalAlignment = !_stacked ? VerticalAlignment.Stretch
            : open ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        _showMap.HorizontalContentAlignment = _stacked ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _showMap.VerticalContentAlignment = _stacked ? VerticalAlignment.Center : VerticalAlignment.Top;
        _showMap.BorderThickness = _stacked ? new Thickness(0, 1) : new Thickness(1, 0);
        _mapHandle.Margin = _stacked ? new Thickness(8, 0) : new Thickness(0, 6);
        RefreshMapHandle();
    }

    private void RefreshMapHandle()
    {
        var size = Math.Max(28, Math.Ceiling(DisplayTypography.FontSize * 1.6) + 4);
        _showMap.Width = _stacked ? double.NaN : size;
        _showMap.Height = _stacked ? size : double.NaN;
        _map.Margin = _stacked ? new Thickness(0, size, 0, 0) : new Thickness(size, 0, 0, 0);
        _grid.Margin = _map.IsVisible ? default
            : _stacked ? new Thickness(0, 0, 0, size) : new Thickness(0, 0, size, 0);
        var action = UiLocalization.Text(_map.IsVisible ? "收起视场图" : "展开视场图");
        AutomationProperties.SetName(_showMap, action);
        ToolTip.SetTip(_showMap, action);
    }

    private void SwitchConfiguration(int delta)
    {
        var state = _configurations.GetNavigationState();
        var target = state.ActiveIndex + delta;
        if (target >= 0 && target < state.Count) Change(() => _configurations.Activate(target));
    }

    private void SelectField(int index)
    {
        if (index < 0 || index >= _rows.Length || !FinishEdit()) return;
        _grid.SelectedIndex = index;
        _grid.ScrollIntoView(_rows[index], null);
    }

    private bool FinishEdit() => !_disposed && !_busy &&
        _grid.CommitEdit(DataGridEditingUnit.Cell, true) && _grid.CommitEdit(DataGridEditingUnit.Row, true);

    private bool Change(Action action, int? selection = null)
    {
        if (!FinishEdit()) return false;
        if (!Write(action)) return false;
        Reload(selection ?? _grid.SelectedIndex);
        if (_grid.SelectedItem is { } item) _grid.ScrollIntoView(item, null);
        return true;
    }

    private bool Write(Action action)
    {
        _busy = true;
        try
        {
            if (_revision != _events.Revision) throw new InvalidOperationException("工程已变化，请重新选择视场。");
            action();
            _revision = _events.Revision;
            _error.IsVisible = false;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            ShowError(ex.Message);
            return false;
        }
        finally { _busy = false; }
    }

    private void ShowError(string message)
    {
        _error.Text = UiLocalization.Text(message);
        _error.IsVisible = true;
    }

    private void WorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        if (_disposed || (_busy && Dispatcher.UIThread.CheckAccess())) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && (args.FileSwitched || _revision != _events.Revision))
                Reload(args.FileSwitched ? 0 : _grid.SelectedIndex);
        });
    }

    private void Reload(int selected)
    {
        if (_disposed) return;
        _busy = true;
        try
        {
            _grid.CancelEdit(DataGridEditingUnit.Cell);
            _grid.CancelEdit(DataGridEditingUnit.Row);
            _revision = _events.Revision;
            _definition.SelectedItem = _prescription.GetSystemSettings().FieldDefinition;
            _rows = _prescription.GetFields().Select(field => new FieldEditorRow(field)).ToArray();
            _grid.ItemsSource = _rows;
            _grid.SelectedIndex = _rows.Length == 0 ? -1 : Math.Clamp(selected, 0, _rows.Length - 1);
            _error.IsVisible = false;
            RefreshCaptions();
        }
        finally { _busy = false; }
    }

    private void RefreshCaptions()
    {
        var definition = _definition.SelectedItem as string ?? "角度";
        var unit = definition == "角度" ? "°" : "mm";
        var kind = UiLocalization.Text(definition);
        var x = $"X {kind} ({unit})";
        var y = $"Y {kind} ({unit})";
        _grid.Columns[2].Header = x;
        _grid.Columns[3].Header = y;
        foreach (var column in _grid.Columns.Skip(1))
            column.MinWidth = DisplayTypography.Scale(78);
        _map.SetFields(_rows, x, y);
        RefreshMapHandle();
        var state = _configurations.GetNavigationState();
        _configuration.Text = UiLocalization.Text($"结构 {state.ActiveIndex + 1}/{state.Count}");
        SetArrow(_previousConfiguration, state.ActiveIndex > 0, "上一个结构", "已是第一个结构");
        SetArrow(_nextConfiguration, state.ActiveIndex + 1 < state.Count, "下一个结构", "已是最后一个结构");
        _grid.RowHeight = Math.Max(UiDensity.CompactTableRowHeight, DisplayTypography.FontSize * 1.6 + 10);
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var index = _grid.SelectedIndex;
        _position.Text = UiLocalization.Text($"视场 {index + 1}") + $" / {_rows.Length}";
        _map.Select(index);
        SetArrow(_previous, index > 0, "上一个视场", "已是第一个视场");
        SetArrow(_next, index >= 0 && index + 1 < _rows.Length, "下一个视场", "已是最后一个视场");
        ControlAvailability.Set(_delete, index >= 0 && _rows.Length > 1, UiLocalization.Text("系统必须至少保留一个视场。"));
    }

    private static void SetArrow(Button button, bool enabled, string caption, string reason)
    {
        ControlAvailability.Set(button, enabled, UiLocalization.Text(reason));
        if (enabled) ToolTip.SetTip(button, UiLocalization.Text(caption));
    }

    public void RefreshDisplaySettings() => Reload(_grid.SelectedIndex);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _events.Changed -= WorkspaceChanged;
        _language.Dispose();
    }
}
