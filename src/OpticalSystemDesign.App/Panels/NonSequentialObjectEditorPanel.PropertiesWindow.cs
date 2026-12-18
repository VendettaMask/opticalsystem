using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App.Panels;

internal sealed class NonSequentialPropertiesWindow : Window
{
    public NonSequentialPropertiesWindow(Control inspector, TextBlock status, double availableHeight)
    {
        Name = "nsc-properties-window";
        Width = 472;
        Height = Math.Clamp(availableHeight - 48, 360, 656);
        MinWidth = 240;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        UiLocalization.BindLanguage(this, () => Title = UiLocalization.Text("对象属性"));
        var message = new TextBlock
        {
            Margin = new Thickness(12, 6),
            MaxLines = 3,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = DisplayTypography.BodySmall
        };
        message.Bind(TextBlock.TextProperty, status.GetObservable(TextBlock.TextProperty));
        message.Bind(ToolTip.TipProperty, status.GetObservable(TextBlock.TextProperty));
        message.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        var host = new DockPanel();
        DockPanel.SetDock(message, Avalonia.Controls.Dock.Bottom);
        host.Children.Add(message);
        host.Children.Add(inspector);
        Closed += (_, _) => host.Children.Remove(inspector);
        Content = host;
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        ThemeChrome.ApplyDialogDecoration(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) { e.Handled = true; Close(); }
    }
}

public sealed partial class NonSequentialObjectEditorPanel
{
    private Control? _inspector;
    private NonSequentialPropertiesWindow? _propertiesWindow;
    internal Window? PropertiesWindow => _propertiesWindow;
    internal ContextMenu ObjectMenu { get; } = new() { Name = "nsc-object-menu" };

    private void ConfigurePropertyCommands()
    {
        _model.ObjectContextRequested += number =>
        {
            if (_document?.Objects.FirstOrDefault(o => o.ObjectNumber == number) is { } obj)
                ShowObjectMenu(_model, obj.Id);
        };
        _grid.AddHandler(ContextRequestedEvent, (sender, e) =>
        {
            if (e.Source is not Control origin) return;
            var row = origin as DataGridRow ?? origin.FindAncestorOfType<DataGridRow>();
            var item = row?.DataContext as ObjectRow;
            if (item is null && !e.TryGetPosition(_grid, out _)) item = _grid.SelectedItem as ObjectRow;
            if (item is null || origin is TextBox || origin.FindAncestorOfType<TextBox>() is not null) return;
            e.Handled = true;
            if (!_grid.CommitEdit(DataGridEditingUnit.Cell, true) || !_grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            ShowObjectMenu(_grid, item.Id);
        }, RoutingStrategies.Tunnel);
        // The tree and the data grid handle Enter themselves during bubbling.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Alt || _selectedIds.Count == 0) return;
            e.Handled = true;
            if (_grid.IsKeyboardFocusWithin &&
                (!_grid.CommitEdit(DataGridEditingUnit.Cell, true) || !_grid.CommitEdit(DataGridEditingUnit.Row, true))) return;
            OpenObjectProperties();
        }, RoutingStrategies.Tunnel);
    }

    private void ShowObjectMenu(Control target, Guid id)
    {
        if (_disposed) return;
        if (!_selectedIds.Contains(id)) SelectObjects([id]);
        var ids = _selectedIds.ToArray();
        if (ids.Length == 0) return;
        ObjectMenu.Items.Clear();
        ObjectMenu.Items.Add(PropertiesMenuItem(() => ids));
        AddTransformCommands(ObjectMenu, () => ids, id);
        if (target == _model)
        {
            ObjectMenu.Items.Add(new Separator());
            void Command(string text, string icon, Action execute, bool enabled = true)
            {
                var item = new MenuItem { Icon = Glyph(icon), IsEnabled = enabled };
                UiLocalization.BindMenuItem(item, text);
                item.Click += (_, _) =>
                {
                    if (_disposed || !_selectedIds.SetEquals(ids)) return;
                    try { execute(); } catch (Exception error) { _summary.Text = error.Message; }
                };
                ObjectMenu.Items.Add(item);
            }
            Command("定位", "action-search", FocusSelection);
            Command("隐藏", "eye", () => SetFlags(ids, visible: false));
            Command("复制", "copy", CopySelection, ids.Length == 1);
            Command("删除", "action-delete", () => _service.DeleteObjects(ids));
        }
        ObjectMenu.Open(target);
    }

    private MenuItem PropertiesMenuItem(Func<Guid[]> targets)
    {
        var item = new MenuItem { Name = "nsc-edit-properties", Icon = Glyph("system-settings"), InputGesture = new KeyGesture(Key.Enter, KeyModifiers.Alt) };
        UiLocalization.BindMenuItem(item, "对象属性");
        item.Click += (_, _) =>
        {
            if (_disposed) return;
            var ids = targets();
            if (ids.Length == 0) return;
            if (!_selectedIds.SetEquals(ids)) SelectObjects(ids);
            OpenObjectProperties();
        };
        return item;
    }

    internal Window? OpenObjectProperties()
    {
        if (_disposed || _selectedIds.Count == 0 || TopLevel.GetTopLevel(this) is not Window owner) return null;
        if (_propertiesWindow is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return existing;
        }
        _inspector ??= BuildProperties();
        var window = _propertiesWindow = new NonSequentialPropertiesWindow(_inspector, _summary, owner.ClientSize.Height);
        window.Closed += (_, _) =>
        {
            _propertiesWindow = null;
            _propertyTabs.Children.Clear();
            _tabKey = null;
            _fields.Clear();
            _commonFields.Children.Clear();
            _parameters.Children.Clear();
            _batchFields.Clear();
            _batchDirty.Clear();
        };
        LoadSelection();
        PositionBesideSelection(owner, window);
        window.Show(owner);
        return window;
    }

    private static void PositionBesideSelection(Window owner, Window window)
    {
        // Use the current monitor and keep the title bar reachable at mixed display scales.
        if (owner.Screens.ScreenFromTopLevel(owner) is not { } screen) return;
        var area = screen.WorkingArea;
        var scale = owner.RenderScaling;
        int width = (int)Math.Ceiling((window.Width + 16) * scale);
        int height = (int)Math.Ceiling((window.Height + 48) * scale);
        var upperRight = owner.PointToScreen(new Point(owner.ClientSize.Width, 0));
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(
            Math.Clamp(upperRight.X - width, area.X, Math.Max(area.X, area.Right - width)),
            Math.Clamp(upperRight.Y + (int)(scale * Math.Max(0, (owner.ClientSize.Height - window.Height) / 2)),
                area.Y, Math.Max(area.Y, area.Bottom - height)));
    }

    private void CloseObjectProperties()
    {
        ObjectMenu.Close();
        _transformWindow?.Close();
        _propertiesWindow?.Close();
    }
}
