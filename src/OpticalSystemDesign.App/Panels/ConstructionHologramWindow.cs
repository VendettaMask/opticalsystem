using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed class ConstructionHologramWindow : Window
{
    private readonly IOptimizationService _optimization;
    private readonly IWorkspaceEventStream _events;
    private long _revision;
    private IReadOnlyList<ConstructionHologramDto> _surfaces;
    private readonly ComboBox _surface = new() { Name = "HologramConstructionSurface", MinWidth = 130 };
    private readonly NumericUpDown _order = new() { Name = "HologramConstructionOrder", Minimum = -1000000, Maximum = 1000000, Increment = 1, Value = 1, FormatString = "0", MinWidth = 100 };
    private readonly TextBox _first = new() { Name = "HologramConstructionFirst", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48 };
    private readonly TextBox _second = new() { Name = "HologramConstructionSecond", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 48 };
    private readonly TextBlock _saved = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _unbound = new() { Text = "尚未绑定构建光路。", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply = new() { ContentTemplate = LocalIconLabel.Template("action-accept"), Name = "HologramConstructionApply", Content = "应用", MinWidth = 80, Margin = new(0, 0, 8, 0) };
    private bool _saving;
    private readonly CancellationTokenSource _closed = new();
    public ConstructionHologramWindow(IOptimizationService optimization, IWorkspaceEventStream events)
    {
        _optimization = optimization; _events = events; _revision = events.Revision; _surfaces = optimization.GetConstructionHolograms();
        Title = "全息构建光路"; Width = 680; Height = 570; MinWidth = 400; MinHeight = 410; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        _status.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        _surface.ItemsSource = _surfaces.Select(s => $"{s.SurfaceNumber}: {s.SurfaceLabel}").ToArray(); UiLocalization.Preserve(_surface);
        UiLocalization.Preserve(_first); UiLocalization.Preserve(_second); UiLocalization.Preserve(_saved);
        _surface.SelectionChanged += (_, _) => Selected();
        var chooseFirst = new Button() { ContentTemplate = LocalIconLabel.Template("file-open"), Content = "选择构建光路 1" }; chooseFirst.Click += async (_, _) => await ChooseAsync(_first);
        var chooseSecond = new Button() { ContentTemplate = LocalIconLabel.Template("file-open"), Content = "选择构建光路 2" }; chooseSecond.Click += async (_, _) => await ChooseAsync(_second);
        var close = new Button() { ContentTemplate = LocalIconLabel.Template("x"), Content = "关闭", MinWidth = 80 }; close.Click += (_, _) => Close();
        _apply.Classes.Add("accent"); _apply.Click += async (_, _) => await ApplyAsync();
        var body = new StackPanel()
        {
            Spacing = 10,
            Children ={
            new TextBlock(){Text="两个单配置顺序镜头用于实际记录全息面，完整数据随工程保存。",TextWrapping=TextWrapping.Wrap},
            new TextBlock(){Text="构建镜头需使用同一波长、单视场、浮动光阑口径和平面记录光阑。",TextWrapping=TextWrapping.Wrap},
            new WrapPanel(){Children={
                new StackPanel(){Orientation=Orientation.Horizontal,Margin=new(0,0,12,8),Spacing=8,Children={new TextBlock(){Text="全息面",VerticalAlignment=VerticalAlignment.Center},_surface}},
                new StackPanel(){Orientation=Orientation.Horizontal,Margin=new(0,0,0,8),Spacing=8,Children={new TextBlock(){Text="衍射级次",VerticalAlignment=VerticalAlignment.Center},_order}}}},
            _saved,_unbound,chooseFirst,_first,chooseSecond,_second,_status}
        };
        var footer = new WrapPanel() { Orientation = Orientation.Horizontal, Margin = new(0, 12, 0, 0), Children = { _apply, close } };
        var root = new DockPanel() { Margin = new(16) }; DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom); root.Children.Add(footer);
        root.Children.Add(new ScrollViewer() { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }); Content = root;
        _surface.SelectedIndex = _surfaces.Count > 0 ? 0 : -1; _apply.IsEnabled = _surfaces.Count > 0;
        _surface.IsEnabled = _order.IsEnabled = chooseFirst.IsEnabled = chooseSecond.IsEnabled = _surfaces.Count > 0;
        if (_surfaces.Count == 0) { _unbound.IsVisible = false; _status.Text = "当前没有可用平面，请先在镜头数据中添加平面。"; }
        ThemeChrome.ApplyDialogDecoration(this); DisplayTypography.Apply(this); UiLocalization.Attach(this);
        Closed += (_, _) => _closed.Cancel();
    }
    private void Selected()
    {
        if (_surface.SelectedIndex < 0 || _surface.SelectedIndex >= _surfaces.Count) return;
        var selected = _surfaces[_surface.SelectedIndex]; _order.Value = selected.Order;
        _saved.IsVisible = selected.IsBound; _unbound.IsVisible = !selected.IsBound;
        _saved.Text = selected.IsBound ? $"1: {selected.FirstSystem}\n2: {selected.SecondSystem}" : "";
        _first.Text = ""; _second.Text = ""; _status.Text = "";
    }
    private async Task ChooseAsync(TextBox target)
    {
        if (_saving) return;
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = UiLocalization.Text("选择构建镜头"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(UiLocalization.Text("光学设计文件")) { Patterns = ["*.staropt", "*.optic.json", "*.zmx"] }]
        });
        if (files.Count > 0 && !_closed.IsCancellationRequested) target.Text = files[0].TryGetLocalPath() ?? "";
    }
    private async Task ApplyAsync()
    {
        if (_saving || _surface.SelectedIndex < 0) return;
        if (string.IsNullOrWhiteSpace(_first.Text) || string.IsNullOrWhiteSpace(_second.Text))
        { _status.Text = UiLocalization.Text("请选择两套构建光路。"); return; }
        try
        {
            var order = _order.Value ?? 1;
            if (order != decimal.Truncate(order)) throw new ArgumentException(UiLocalization.Text("衍射级次必须为整数。"));
            _saving = true; _apply.IsEnabled = false; _surface.IsEnabled = false; _order.IsEnabled = false;
            await _optimization.BindConstructionHologramAsync(_surfaces[_surface.SelectedIndex].SurfaceNumber, _first.Text!, _second.Text!,
                (int)order, _revision, _closed.Token);
            if (_closed.IsCancellationRequested) return;
            _revision = _events.Revision; _surfaces = _optimization.GetConstructionHolograms();
            _saved.Text = $"1: {_surfaces[_surface.SelectedIndex].FirstSystem}\n2: {_surfaces[_surface.SelectedIndex].SecondSystem}";
            _saved.IsVisible = true; _unbound.IsVisible = false;
            _status.Text = UiLocalization.Text("构建光路已应用，可撤销。");
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        { _status.Text = exception.Message; }
        finally { _saving = false; if (!_closed.IsCancellationRequested) { _apply.IsEnabled = true; _surface.IsEnabled = true; _order.IsEnabled = true; } }
    }
}
