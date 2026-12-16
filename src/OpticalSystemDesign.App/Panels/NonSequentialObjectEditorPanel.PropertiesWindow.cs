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
        Width = 460;
        Height = Math.Clamp(availableHeight - 48, 360, 760);
        MinWidth = 240;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        UiLocalization.BindLanguage(this, () => Title = UiLocalization.Text("对象属性"));
        var message = new TextBlock
        {
            Margin = new Thickness(12, 6), MaxLines = 3, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = DisplayTypography.BodySmall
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
            _fields.Clear();
            _commonFields.Children.Clear();
            _parameters.Children.Clear();
            _batchFields.Clear();
            _batchDirty.Clear();
        };
        LoadSelection();
        window.Show(owner);
        return window;
    }

    private void CloseObjectProperties()
    {
        ObjectMenu.Close();
        _propertiesWindow?.Close();
    }
}
