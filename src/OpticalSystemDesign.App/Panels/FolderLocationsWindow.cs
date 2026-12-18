using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App.Panels;

internal sealed class FolderLocationsWindow : Window
{
    private readonly Func<IReadOnlyList<FolderLocation>> _collect;
    private readonly Func<string, Task<bool>> _open;
    private readonly TextBox _search = new() { Name = "folders-search", MinWidth = 0 };
    private readonly StackPanel _rows = new() { Name = "folders-list" };
    private readonly TextBlock _message = UiLocalization.Preserve(new TextBlock
    {
        Name = "folders-status",
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    });
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private (FolderLocation Item, bool Available)[] _locations = [];
    private int _generation;
    private int _matchCount;
    private bool _closed;

    internal FolderLocationsWindow(Func<IReadOnlyList<FolderLocation>> collect, Func<string, Task<bool>>? open = null)
    {
        _collect = collect;
        _open = open ?? (path => Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)));
        Name = "folder-locations-window";
        Width = 1000; Height = 760; MinWidth = 420; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeChrome.ApplyDialogDecoration(this);
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        SettingsPanelChrome.ApplyInputStyles(this);

        var refresh = new Button { Name = "folders-refresh", Content = new LocalIconLabel("action-recalculate", "刷新") };
        refresh.Click += async (_, _) => await RefreshAsync();
        _search.TextChanged += (_, _) => { _scroll.Offset = default; RenderRows(); };
        var toolbar = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(14, 11),
            Children = { _search, refresh }
        };
        Grid.SetColumn(refresh, 1);
        var close = new Button { Name = "folders-close", Content = "关闭", MinWidth = 86 };
        close.Click += (_, _) => Close();
        var footer = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(14, 9),
            Children = { _message, close }
        };
        Grid.SetColumn(close, 1);
        _scroll.Content = _rows;
        var body = new Border { Child = _scroll, BorderThickness = new Thickness(0, 1) };
        body.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        body.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { toolbar, body, footer } };
        Grid.SetRow(body, 1);
        Grid.SetRow(footer, 2);
        Content = layout;
        UiLocalization.BindLanguage(this, () =>
        {
            Title = UiLocalization.Text("文件夹位置");
            _search.PlaceholderText = UiLocalization.Text("搜索文件夹名称或路径…");
            AutomationProperties.SetName(_search, _search.PlaceholderText);
            RenderRows();
        });
        Activated += async (_, _) => await RefreshAsync();
        Opened += async (_, _) => { if (_generation == 0) await RefreshAsync(); };
        Closed += (_, _) => _closed = true;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
            {
                _search.Focus(); _search.SelectAll(); e.Handled = true;
            }
        };
    }

    internal async Task RefreshAsync()
    {
        var generation = ++_generation;
        try
        {
            var snapshot = _collect();
            var results = await Task.Run(() => snapshot.Select(f => (Item: f, Available: Directory.Exists(f.DirectoryPath)))
                .Where(r => r.Available || !r.Item.Optional).ToArray());
            if (_closed || generation != _generation) return;
            if (_locations.Length > 0 && _locations.SequenceEqual(results))
            {
                ShowCount();
                return;
            }
            _locations = results;
            RenderRows();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            if (!_closed && generation == _generation) Status(ex.Message, true);
        }
    }

    private void RenderRows()
    {
        _rows.Children.Clear();
        var query = _search.Text?.Trim() ?? "";
        bool Matches(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
        var matches = _locations.Where(r => Matches(UiLocalization.Text(r.Item.Group)) || Matches(UiLocalization.Text(r.Item.Label))
            || Matches(r.Item.DirectoryPath)).ToArray();
        _matchCount = matches.Length;
        foreach (var group in matches.GroupBy(r => r.Item.Group))
        {
            var heading = new TextBlock
            {
                Text = UiLocalization.Text(group.Key),
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(16, 6),
                FontSize = DisplayTypography.Body
            };
            heading.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
            var band = new Border { Child = heading };
            band.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TableHeader);
            _rows.Children.Add(band);
            foreach (var (item, available) in group) _rows.Children.Add(BuildRow(item, available));
        }
        if (matches.Length == 0)
            _rows.Children.Add(new TextBlock
            {
                Name = "folders-no-results",
                Text = UiLocalization.Text("没有匹配的文件夹。"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(14, 32)
            });
        ShowCount();
    }

    private void ShowCount() => Status(UiLocalization.Format("共 {0} 个文件夹", _matchCount));

    private Control BuildRow(FolderLocation item, bool available)
    {
        var label = UiLocalization.Text(item.Label);
        var caption = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeight.Medium
        };
        var path = UiLocalization.Preserve(new SelectableTextBlock
        {
            Name = "folders-path-" + item.Key,
            Text = item.DirectoryPath,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        path.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        AutomationProperties.SetName(path, label);
        var copy = ActionButton("copy", "clipboard-copy-text", UiLocalization.Text("复制路径"));
        var open = ActionButton("open", "file-open", UiLocalization.Text("打开文件夹"));
        open.IsEnabled = available;
        copy.Click += async (_, _) =>
        {
            try
            {
                if (Clipboard is not { } clipboard) { Status(UiLocalization.Text("无法复制路径。"), true); return; }
                await clipboard.SetTextAsync(item.DirectoryPath);
                Status(UiLocalization.Format("已复制“{0}”的路径。", label));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Status(UiLocalization.Text("无法复制路径。"), true); }
        };
        open.Click += async (_, _) =>
        {
            try
            {
                if (await _open(item.DirectoryPath)) return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                or ArgumentException or NotSupportedException or InvalidOperationException)
            { }
            await RefreshAsync();
            if (!_closed) Status(UiLocalization.Format("无法打开“{0}”所在的文件夹。", label), true);
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (!available)
        {
            var missing = new TextBlock { Text = UiLocalization.Text("不可用"), FontSize = DisplayTypography.BodySmall, VerticalAlignment = VerticalAlignment.Center };
            missing.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextWarning);
            actions.Children.Add(missing);
        }
        actions.Children.AddRange([copy, open]);
        var row = new Grid
        {
            Name = "folders-row-" + item.Key,
            ColumnDefinitions = new("156,*,Auto"),
            RowDefinitions = new("Auto,Auto"),
            Margin = new Thickness(16, 3, 24, 3),
            ColumnSpacing = 10,
            Children = { caption, path, actions }
        };
        Grid.SetColumn(path, 1);
        Grid.SetColumn(actions, 2);
        row.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 660;
            if (narrow == (Grid.GetRow(path) == 1)) return;
            row.ColumnDefinitions[0].Width = narrow ? GridLength.Star : new GridLength(156);
            row.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : GridLength.Star;
            Grid.SetRow(path, narrow ? 1 : 0);
            Grid.SetColumn(path, narrow ? 0 : 1);
            Grid.SetColumnSpan(path, narrow ? 3 : 1);
            path.Margin = narrow ? new Thickness(0, 0, 0, 5) : default;
        };
        var frame = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = row };
        frame.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return frame;

        Button ActionButton(string key, string icon, string action)
        {
            var button = new Button
            {
                Name = $"folders-{key}-{item.Key}",
                Padding = new Thickness(6, 4),
                MinWidth = 30,
                MinHeight = 28,
                Content = new LocalIcon { IconName = icon, Width = 16, Height = 16 },
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            var description = action + " · " + label;
            ToolTip.SetTip(button, description);
            AutomationProperties.SetName(button, description);
            return button;
        }
    }

    private void Status(string message, bool error = false)
    {
        _message.Text = message;
        _message.BindThemeResource(TextBlock.ForegroundProperty, error ? ThemeResourceBindings.TextError : ThemeResourceBindings.TextSecondary);
    }
}
