using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

/// <summary>Edits portable macro source through the normal transactional optimization service.</summary>
public sealed class MeritMacroWindow : Window
{
    private readonly IOptimizationService _optimization;
    private readonly IWorkspaceEventStream _events;
    private readonly ComboBox _number = new() { MinWidth = 130, ItemsSource = Enumerable.Range(0, 100).Select(value => $"ZPL{value:00}.ZPL").ToArray() };
    private readonly TextBox _source = new() { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 160 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<int, string> _drafts = new();
    private int _selectedNumber = -1;
    private bool _saving;
    private bool _closed;
    private string _loadedSource = "";
    private readonly CancellationTokenSource _previewCancellation = new();
    private bool _previewing;

    public MeritMacroWindow(IOptimizationService optimization, IWorkspaceEventStream events, int initialNumber = 0)
    {
        _optimization = optimization; _events = events;
        Title = "ZPL 评价宏"; Width = 820; Height = 650; MinWidth = 400; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        _status.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        _source.Classes.Add(ProductFonts.NumericClass); UiLocalization.Preserve(_source);
        AutomationProperties.SetName(_source, "宏源码"); AutomationProperties.SetName(_number, "宏编号");
        ScrollViewer.SetHorizontalScrollBarVisibility(_source, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_source, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var import = new Button { ContentTemplate = LocalIconLabel.Template("file-import"), Content = "载入 ZPL 文件" }; import.Click += async (_, _) => await ImportAsync();
        var apply = new Button { ContentTemplate = LocalIconLabel.Template("action-accept"), Name = "MeritMacroApply", Content = "应用", MinWidth = 80 }; apply.Classes.Add("accent"); apply.Click += (_, _) => ApplyDraft();
        var remove = new Button { ContentTemplate = LocalIconLabel.Template("action-delete"), Content = "移除已存宏" }; remove.Click += (_, _) => RemoveSaved();
        var reload = new Button { ContentTemplate = LocalIconLabel.Template("action-undo"), Name = "MeritMacroReload", Content = "还原" }; reload.Click += (_, _) => { _drafts.Remove(_selectedNumber); LoadSelected(); };
        var close = new Button { ContentTemplate = LocalIconLabel.Template("x"), Content = "关闭", MinWidth = 80 }; close.Click += (_, _) => Close();
        var preview = new Button { ContentTemplate = LocalIconLabel.Template("action-run"), Name = "MeritMacroPreview", Content = "检查运行（传入值为 0）" }; preview.Click += async (_, _) => await PreviewAsync();
        var header = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(12, 12, 12, 8),
            Children =
            {
                new WrapPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "宏编号", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) }, _number, import } },
                new TextBlock { Text = "Data=0 执行宏；Data=1..50 读取本轮已写入的返回槽。源码随工程保存。", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "支持数组、字符串、分支、循环、子程序、OPTRETURN 及共享光学查询。", TextWrapping = TextWrapping.Wrap }
            }
        };
        var footer = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(12, 8, 12, 12),
            Children =
        { _status, new WrapPanel { Orientation = Orientation.Horizontal, Children = { apply, reload, remove, preview, close } } }
        };
        var root = new DockPanel(); DockPanel.SetDock(header, Avalonia.Controls.Dock.Top); DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(header); root.Children.Add(footer);
        root.Children.Add(new Border { Margin = new Thickness(12, 0), Child = _source }); Content = root;
        _number.SelectionChanged += (_, _) =>
        {
            if (_selectedNumber >= 0) _drafts[_selectedNumber] = _source.Text ?? "";
            _selectedNumber = _number.SelectedIndex; LoadSelected();
        };
        _number.SelectedIndex = Math.Clamp(initialNumber, 0, 99);
        _events.Changed += OnWorkspaceChanged; Closed += (_, _) => { _closed = true; _previewCancellation.Cancel(); _events.Changed -= OnWorkspaceChanged; };
        ThemeChrome.ApplyDialogDecoration(this); DisplayTypography.Apply(this); UiLocalization.Attach(this);
    }

    private void LoadSelected()
    {
        _loadedSource = _optimization.GetMeritMacros().FirstOrDefault(macro => macro.Number == _selectedNumber)?.Source ?? "";
        _source.Text = _drafts.GetValueOrDefault(_selectedNumber) ?? _loadedSource;
        _status.Text = "";
    }
    private async Task PreviewAsync()
    {
        if (_previewing) return;
        try
        {
            _previewing = true; var revision = _events.Revision;
            var result = await _optimization.PreviewMeritMacroAsync(_source.Text ?? "", new double[6], _previewCancellation.Token);
            if (_closed) return;
            if (_events.Revision != revision) { _status.Text = UiLocalization.Text("工程已变化，请重新检查运行。"); return; }
            var text = string.Join("\n", result.Results.OrderBy(p => p.Key).Select(p => $"OPTRETURN {p.Key} = {p.Value.ToString("G17", CultureInfo.InvariantCulture)}")) + "\n\n" + result.Output;
            var output = new TextBox() { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Margin = new(12) };
            output.Classes.Add(ProductFonts.NumericClass); UiLocalization.Preserve(output);
            ScrollViewer.SetHorizontalScrollBarVisibility(output, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(output, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            var window = new Window() { Title = "ZPL 检查输出", Width = 720, Height = 480, MinWidth = 400, MinHeight = 240, Content = output, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            window.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace); ThemeChrome.ApplyDialogDecoration(window); DisplayTypography.Apply(window); UiLocalization.Attach(window);
            await window.ShowDialog(this);
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        { _status.Text = exception.Message; }
        finally { _previewing = false; }
    }
    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs change)
    {
        if (_saving) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed) return;
            if (change.FileSwitched) { _drafts.Clear(); LoadSelected(); }
            else if ((_source.Text ?? "") == _loadedSource && !_drafts.ContainsKey(_selectedNumber)) LoadSelected();
        });
    }
    private void ApplyDraft()
    {
        try
        {
            _saving = true; _optimization.SaveMeritMacro(_selectedNumber, _source.Text ?? "");
            _drafts.Remove(_selectedNumber); _loadedSource = _source.Text ?? ""; _status.Text = UiLocalization.Text("宏已保存到工程。");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        { _status.Text = exception.Message; }
        finally { _saving = false; }
    }
    private void RemoveSaved()
    {
        _saving = true;
        try { _optimization.RemoveMeritMacro(_selectedNumber); _drafts.Remove(_selectedNumber); LoadSelected(); }
        finally { _saving = false; }
    }
    private async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = UiLocalization.Text("载入 ZPL 文件"), AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("ZPL") { Patterns = ["*.zpl", "*.ZPL"] }] });
        if (files.Count == 0) return;
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            if (stream.Length > 1_024_000) throw new ArgumentException(UiLocalization.Text("宏文件过大。"));
            using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var source = await reader.ReadToEndAsync();
            var name = Path.GetFileNameWithoutExtension(files[0].Name);
            if (name.Length != 5 || !name.StartsWith("ZPL", StringComparison.OrdinalIgnoreCase)
                || !int.TryParse(name.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                throw new ArgumentException(UiLocalization.Text("文件名必须为 ZPL00.ZPL 至 ZPL99.ZPL。"));
            _number.SelectedIndex = number; _source.Text = source; _drafts[number] = source;
            _status.Text = UiLocalization.Text("已载入草稿；应用后存入工程。");
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or NotSupportedException)
        { _status.Text = exception.Message; }
    }
}
