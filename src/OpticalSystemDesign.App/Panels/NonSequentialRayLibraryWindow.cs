using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using Library = OpticalSystemDesign.Application.Services.NonSequentialSourceLibrary;
using RayFile = OpticalSystemDesign.Core.NonSequential.RayFileData;
using SourceInfo = OpticalSystemDesign.Application.Services.NonSequentialRaySourceInfo;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class NonSequentialRayLibraryWindow : Window
{
    private readonly IWorkbenchApplication? _app;
    private readonly List<SourceInfo> _external = [];
    private readonly ListBox _sources = new() { Name = "ray-library-sources" };
    private readonly TextBlock _title = DataLabel("ray-library-name", true);
    private readonly TextBlock _details = DataLabel("ray-library-details");
    private readonly TextBlock _origin = DataLabel("ray-library-origin");
    private readonly TextBlock _coordinates = DataLabel("ray-library-xy", true);
    private readonly TextBlock _peak = DataLabel("ray-library-peak", true);
    private readonly TextBlock _error = DataLabel("ray-library-error");
    private readonly RaySourcePlot _spectrum = new(false);
    private readonly RaySourcePlot _xy = new(true);
    private readonly AnalysisResultTabs _tabs = new() { Name = "ray-library-tabs", TabStripPlacement = Avalonia.Controls.Dock.Bottom };
    private readonly DataGrid _rays = Table("ray-library-rays");
    private readonly DataGrid _bands = Table("ray-library-bands");
    private readonly Button _previous = new() { ContentTemplate = LocalIconLabel.Template("action-previous"), Content = "上一页", Name = "ray-library-previous" };
    private readonly Button _next = new() { ContentTemplate = LocalIconLabel.Template("action-next"), Content = "下一页", Name = "ray-library-next" };
    private readonly TextBlock _pageLabel = DataLabel("ray-library-page");
    private readonly Button _load = Command("coating-spectrum", "载入光谱", "ray-library-load-spectrum");
    private readonly Button _restore = Command("action-undo", "还原光谱", "ray-library-reset");
    private readonly Button _open = Command("file-open", "打开光线文件", "ray-library-open");
    private readonly Button _closeFile = new() { ContentTemplate = LocalIconLabel.Template("x"), Content = "关闭光线文件", Name = "ray-library-close-file" };
    private readonly TextBlock _empty = new()
    {
        Name = "ray-library-empty",
        Text = "工程中没有文件光源。打开 DAT 文件即可查看光线记录。",
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(24),
        FontSize = DisplayTypography.CardTitle
    };
    private const int PageSize = 256;
    private int _page;
    private bool _closed;
    private readonly Dictionary<Guid, (string Name, IReadOnlyList<Core.NonSequential.NonSequentialSpectralSample> Bands)> _previews = [];
    private SourceInfo? Selected => _library is null ? _sources.SelectedItem as SourceInfo : _librarySource;
    internal SourceInfo? Current => Selected is { } source && _previews.TryGetValue(source.Id, out var preview)
        ? source with { Bands = preview.Bands, Origin = preview.Name } : Selected;

    public NonSequentialRayLibraryWindow(IWorkbenchApplication app) : this(app, null, false) { }
    internal NonSequentialRayLibraryWindow(Library library, bool picking = false) : this(null, library, picking) { }

    private NonSequentialRayLibraryWindow(IWorkbenchApplication? app, Library? library, bool picking)
    {
        _app = app;
        _library = library;
        _picking = picking;
        Name = library is null ? "nsc-ray-library-window" : "nsc-source-library-window";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 1180; Height = 680; MinWidth = 620; MinHeight = 440;
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        ThemeChrome.ApplyDialogDecoration(this);
        _error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        _error.IsVisible = false;
        _sources.ItemTemplate = new FuncDataTemplate<SourceInfo>((entry, _) =>
        {
            if (entry is null) return new TextBlock();
            var name = DataLabel("", true);
            var file = DataLabel("");
            name.Text = entry.File is null ? UiLocalization.Text(entry.Name) : entry.Name;
            file.Text = entry.File?.FileName ?? UiLocalization.Text(entry.Origin);
            if (entry.File?.FileName == entry.Name) file.Text = UiLocalization.Text("外部文件");
            file.FontSize = DisplayTypography.BodySmall;
            file.MaxLines = 1;
            file.TextWrapping = TextWrapping.NoWrap;
            file.Opacity = .78;
            var label = new StackPanel { Spacing = 4, Margin = new Thickness(2, 4), Children = { name, file } };
            ToolTip.SetTip(label, name.Text + "\n" + file.Text);
            return label;
        });
        _sources.SelectionChanged += (_, _) => Present();
        _open.Click += async (_, _) => await PickAsync(false);
        _load.Click += async (_, _) => await PickAsync(true);
        _restore.Click += (_, _) => { if (Selected is { } s) _previews.Remove(s.Id); Present(); };
        _closeFile.Click += (_, _) =>
        {
            if (Selected is not { } s || !_external.Remove(s)) return;
            _previews.Remove(s.Id);
            Reload();
        };
        _previous.Click += (_, _) => { _page--; Page(); };
        _next.Click += (_, _) => { _page++; Page(); };
        Content = Build();
        _tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, _tabs)) Page(); };
        UiLocalization.BindLanguage(this, () =>
        {
            Title = UiLocalization.Text(library is null ? "光线数据库" : "光源库");
            if (!_closed && library is null) Reload();
            if (library is not null) LocalizeLibrary();
        });
        if (app is not null) app.Events.Changed += WorkspaceChanged;
        if (library is not null) Opened += async (_, _) => await RefreshLibraryAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            if (app is not null) app.Events.Changed -= WorkspaceChanged;
            _spectrum.Dispose(); _xy.Dispose();
        };
    }

    private Control Build()
    {
        var commands = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
        var bar = new StackPanel { Margin = new Thickness(12, 8), Spacing = 5, Children = { commands, _error } };
        DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
        var sidebar = new DockPanel();
        if (_library is null)
        {
            commands.Children.AddRange([_open, _closeFile]);
            var heading = new TextBlock { Text = "文件光源", FontWeight = FontWeight.SemiBold, Margin = new Thickness(12, 10) };
            DockPanel.SetDock(heading, Avalonia.Controls.Dock.Top);
            sidebar.Children.AddRange([heading, _sources]);
        }
        else BuildLibrary(commands, sidebar);
        commands.Children.AddRange([_load, _restore]);
        sidebar.BindThemeResource(Panel.BackgroundProperty, ThemeResourceBindings.Surface);
        _sources.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        var pageBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 8),
            Children = { _previous, _pageLabel, _next }
        };
        DockPanel.SetDock(pageBar, Avalonia.Controls.Dock.Bottom);
        Columns(_rays, ("#", "Number", 74), ("X (mm)", "X", 110), ("Y (mm)", "Y", 110), ("Z (mm)", "Z", 110),
            ("L", "L", 108), ("M", "M", 108), ("N", "N", 108), ("文件通量", "Flux", 132));
        Columns(_bands, ("波长 (nm)", "Wave", 148), ("相对功率 (%)", "Percent", 170), ("功率 (W)", "Power", 162));
        _tabs.ItemsSource = new[]
        {
            AnalysisPanel.AnalysisResultTab("光谱与色坐标", Graphs()),
            AnalysisPanel.AnalysisResultTab("光线记录", new DockPanel { Children = { pageBar, _rays } }),
            AnalysisPanel.AnalysisResultTab("光谱数据", _bands)
        };
        _tabs.SelectedIndex = 0;
        var metadata = new StackPanel { Spacing = 5, Margin = new Thickness(4, 0, 0, 12), Children = { _title, _details, _origin } };
        DockPanel.SetDock(metadata, Avalonia.Controls.Dock.Top);
        var right = new DockPanel { Margin = new Thickness(14, 10, 14, 4), Children = { metadata, new Grid { Children = { _tabs, _empty, _iesText } } } };
        var body = new Grid { ColumnDefinitions = new("260,*"), Children = { sidebar, right } };
        Grid.SetColumn(right, 1);
        body.SizeChanged += (_, e) => body.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(e.NewSize.Width * .24, 180, 285));
        var layout = new DockPanel { Children = { bar } };
        if (_library is not null)
        {
            DockPanel.SetDock(_location, Avalonia.Controls.Dock.Bottom);
            layout.Children.Add(_location);
        }
        layout.Children.Add(body);
        return layout;
    }

    private Control Graphs()
    {
        static Border Plot(string title, Control chart, TextBlock footer)
        {
            var caption = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(12, 10, 0, 0) };
            footer.Margin = new Thickness(10, 4, 10, 12);
            footer.HorizontalAlignment = HorizontalAlignment.Center;
            DockPanel.SetDock(caption, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
            var border = new Border
            {
                BorderThickness = new Thickness(1),
                MinHeight = 300,
                Child = new DockPanel { Children = { caption, footer, chart } }
            };
            border.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
            border.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.PlotBackground);
            caption.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.PlotText);
            footer.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.PlotText);
            return border;
        }
        var spectrum = Plot("光谱图", _spectrum, _peak);
        var color = Plot("色坐标 · CIE 1931 2°", _xy, _coordinates);
        var content = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("*,0"), Children = { spectrum, color } };
        Grid.SetColumn(color, 1);
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 670;
            content.ColumnDefinitions[1].Width = wide ? GridLength.Star : new GridLength(0);
            content.RowDefinitions[1].Height = wide ? new GridLength(0) : GridLength.Star;
            content.ColumnSpacing = wide ? 10 : 0; content.RowSpacing = wide ? 0 : 10;
            Grid.SetColumn(color, wide ? 1 : 0); Grid.SetRow(color, wide ? 0 : 1);
            content.Margin = new Thickness(0, 0, wide ? 0 : 19, 0);
            content.MinHeight = Math.Max(wide ? 300 : 666, e.NewSize.Height - 2);
        };
        return scroll;
    }

    private void WorkspaceChanged(object? sender, WorkspaceChangedEventArgs args) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_closed) return;
            if (args.FileSwitched)
                foreach (var key in _previews.Keys.Where(k => _external.All(s => s.Id != k)).ToArray()) _previews.Remove(key);
            Reload();
        });

    private void Reload(Guid? select = null)
    {
        var id = select ?? Selected?.Id;
        var rows = SourceInfo.FromDocument(_app!.NonSequential.GetDocument()).Concat(_external).ToArray();
        _sources.ItemsSource = rows;
        _sources.SelectedItem = rows.FirstOrDefault(s => s.Id == id) ?? rows.FirstOrDefault();
        Present();
    }

    private void Present()
    {
        _error.IsVisible = false;
        var source = Current;
        _tabs.IsVisible = source is not null; _empty.IsVisible = source is null;
        _load.IsEnabled = source?.File is not null;
        _choose.IsEnabled = source?.File is not null;
        _restore.IsEnabled = source is not null && _previews.ContainsKey(source.Id);
        _closeFile.IsVisible = Selected is { } selected && _external.Contains(selected);
        _page = 0;
        _spectrum.Display(source); _xy.Display(source);
        _title.Text = _details.Text = _origin.Text = _coordinates.Text = _peak.Text = "";
        _rays.ItemsSource = _bands.ItemsSource = null;
        if (source is null) return;
        _title.Text = source.File is null && _library is null ? UiLocalization.Text(source.Name) : source.Name;
        _details.Text = (source.File is { } file && file.FileName != source.Name ? file.FileName + "   ·   " : "")
            + UiLocalization.Format("{0} 条光线", source.RayCount.ToString("N0", CultureInfo.InvariantCulture))
            + (source.Watts is { } w ? $"   ·   {w:G7} W" : "")
            + (!source.Enabled ? "   ·   " + UiLocalization.Text("不参与追迹") : "");
        _origin.Text = !_restore.IsEnabled ? UiLocalization.Text(source.Origin)
            : UiLocalization.Format("光谱预览 · {0}（未修改工程）", source.Origin);
        if (_library is not null && !_restore.IsEnabled)
        {
            if (source.File is null)
            {
                _details.Text = UiLocalization.Format("{0} 个光谱采样点", source.Bands.Count);
                _origin.Text = "";
            }
            else if (_catalog.SelectedItem is Library.Entry { Companion: { } paired } && paired == source.Origin)
                _origin.Text = UiLocalization.Format("配套光谱 · {0}", paired);
        }
        if (source.Bands.Count == 0) _origin.Text += "   ·   " + UiLocalization.Text("可载入两列光谱文件（nm、相对功率）。");
        if (source.Chromaticity() is { } xy) _coordinates.Text = FormattableString.Invariant($"x = {xy.X:F5}      y = {xy.Y:F5}");
        if (source.Bands.Count > 0)
        {
            var max = source.Bands.Max(b => b.RelativePower);
            var peaks = source.Bands.Where(b => b.RelativePower == max).ToArray();
            _peak.Text = peaks.Length <= 4
                ? UiLocalization.Format("峰值波长 {0} nm", string.Join(" / ", peaks.Select(b => F(b.Nanometers))))
                : UiLocalization.Format("{0} 个等高峰值", peaks.Length);
        }
        var rayTab = (TabItem)_tabs.Items[1]!;
        rayTab.IsEnabled = source.File is not null;
        if (_tabs.SelectedIndex == 1 && source.File is null) _tabs.SelectedIndex = 0;
        Page();
    }

    private void Page()
    {
        if (Current is not { } source) return;
        if (_tabs.SelectedIndex == 2)
        {
            _bands.ItemsSource = source.Bands.Select(b => new BandRow(F(b.Nanometers), F(100 * b.RelativePower),
                source.Watts is { } watts ? F(watts * b.RelativePower) : "—")).ToArray();
        }
        if (_tabs.SelectedIndex != 1 || source.File is not { } file) return;
        var pages = (file.Count + PageSize - 1) / PageSize;
        _page = Math.Clamp(_page, 0, pages - 1);
        _previous.IsEnabled = _page > 0; _next.IsEnabled = _page + 1 < pages;
        _pageLabel.Text = $"{_page + 1} / {pages}";
        var first = _page * PageSize;
        _rays.ItemsSource = Enumerable.Range(first, Math.Min(PageSize, file.Count - first)).Select(i =>
        {
            var r = file[i];
            return new RayRow(i + 1, F(r.Position.X), F(r.Position.Y), F(r.Position.Z), F(r.Direction.X), F(r.Direction.Y), F(r.Direction.Z), F(r.Flux));
        }).ToArray();
    }

    private async Task PickAsync(bool spectrum)
    {
        try
        {
            var source = Selected;
            var folder = (_library ?? Library.Default()).Folder(spectrum ? Library.Kind.Spectrum : Library.Kind.Rays);
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = UiLocalization.Text(spectrum ? "载入光谱" : "打开光线文件"),
                AllowMultiple = false,
                SuggestedStartLocation = Directory.Exists(folder) ? await StorageProvider.TryGetFolderFromPathAsync(folder) : null,
                FileTypeFilter = [spectrum ? new FilePickerFileType("SPCD / CSV / TXT") { Patterns = ["*.spcd", "*.csv", "*.txt"] }
                    : new FilePickerFileType("DAT") { Patterns = ["*.dat"] }]
            });
            if (files.Count == 0 || _closed) return;
            await using var stream = await files[0].OpenReadAsync();
            if (stream.Length < 1 || stream.Length > (spectrum ? 1024 * 1024 : RayFile.MaximumBytes))
                throw new InvalidDataException("文件为空或超出读取限额。");
            var bytes = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes);
            if (spectrum)
            {
                if (!_closed && ReferenceEquals(source, Selected)) PreviewSpectrum(files[0].Name, Encoding.UTF8.GetString(bytes));
            }
            else await OpenFileAsync(files[0].Name, bytes);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            _error.Text = UiLocalization.Text(ex.Message); _error.IsVisible = true;
        }
    }

    internal async Task OpenFileAsync(string name, byte[] bytes)
    {
        var source = await Task.Run(() => SourceInfo.FromFile(new RayFile(name, Convert.ToBase64String(bytes))));
        if (_closed) return;
        _external.Add(source);
        Reload(source.Id);
        _tabs.SelectedIndex = source.Bands.Count == 0 ? 1 : 0;
    }

    internal void PreviewSpectrum(string name, string text)
    {
        if (Selected is not { File: not null } source) return;
        _previews[source.Id] = (name, SourceInfo.ReadSpectrum(text, name));
        _tabs.SelectedIndex = 0;
        Present();
    }

    private static Button Command(string icon, string title, string name)
    {
        var button = new Button { Name = name, Content = new LocalIconLabel(icon, title, 18) };
        UiLocalization.BindLanguage(button, () => AutomationProperties.SetName(button, UiLocalization.Text(title)));
        return button;
    }

    private static TextBlock DataLabel(string name, bool strong = false) => UiLocalization.Preserve(new TextBlock
    {
        Name = string.IsNullOrEmpty(name) ? null : name,
        TextWrapping = TextWrapping.Wrap,
        MaxLines = 2,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal
    });

    private static DataGrid Table(string name) => new()
    {
        Name = name,
        AutoGenerateColumns = false,
        IsReadOnly = true,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        CanUserResizeColumns = true,
        RowHeight = UiDensity.CompactTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight
    };

    private static void Columns(DataGrid table, params (string Header, string Property, int Width)[] columns)
    {
        foreach (var c in columns)
        {
            var col = new DataGridTextColumn { MinWidth = c.Width, Width = DataGridLength.Auto, Binding = new Binding(c.Property) };
            UiLocalization.BindLanguage(col, () => col.Header = UiLocalization.Text(c.Header));
            table.Columns.Add(col);
        }
    }

    private static string F(double value) => value.ToString("G7", CultureInfo.InvariantCulture);
    private sealed record RayRow(int Number, string X, string Y, string Z, string L, string M, string N, string Flux);
    private sealed record BandRow(string Wave, string Percent, string Power);
}
