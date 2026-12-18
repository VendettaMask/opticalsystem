using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Services;
using Library = OpticalSystemDesign.Application.Services.NonSequentialSourceLibrary;
using SourceInfo = OpticalSystemDesign.Application.Services.NonSequentialRaySourceInfo;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class NonSequentialRayLibraryWindow
{
    private readonly Library? _library;
    private readonly bool _picking;
    internal bool IsCatalog => _library is not null;
    private readonly TextBox _filter = new() { Name = "source-library-search" };
    private readonly ComboBox _category = new() { Name = "source-library-type", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _catalog = new() { Name = "source-library-files" };
    private readonly TextBlock _location = DataLabel("source-library-directory");
    private readonly Button _choose = Command("action-accept", "使用光线文件", "source-library-choose");
    private readonly TextBox _iesText = UiLocalization.Preserve(new TextBox
    {
        Name = "source-library-ies",
        IsReadOnly = true,
        AcceptsReturn = true,
        IsVisible = false,
        TextWrapping = TextWrapping.NoWrap,
        VerticalContentAlignment = VerticalAlignment.Top
    });
    private IReadOnlyList<Library.Entry> _entries = [];
    private SourceInfo? _librarySource;
    private int _scanVersion, _previewVersion;
    private bool _updatingList;
    private readonly SemaphoreSlim _readGate = new(1);

    private void BuildLibrary(WrapPanel commands, DockPanel sidebar)
    {
        var import = Command("file-import", "导入到库", "source-library-import");
        var folder = Command("file-open", "打开库目录", "source-library-folder");
        var refresh = Command("action-recalculate", "刷新", "source-library-refresh");
        import.Click += async (_, _) =>
        {
            import.IsEnabled = false;
            try { await ImportAsync(); }
            finally { import.IsEnabled = true; }
        };
        refresh.Click += async (_, _) => await RefreshLibraryAsync();
        folder.Click += async (_, _) =>
        {
            try
            {
                if (!await Launcher.LaunchDirectoryInfoAsync(Directory.CreateDirectory(_library!.Root)))
                    ShowLibraryError(UiLocalization.Text("无法打开光源库目录。"));
            }
            catch (Exception ex) when (IsFileError(ex)) { ShowLibraryError(ex.Message); }
        };
        if (_picking)
        {
            _choose.Click += (_, _) => { if (Current?.File is { } rays) Close(rays); };
            commands.Children.Add(_choose);
        }
        commands.Children.AddRange([import, folder, refresh]);
        _location.FontSize = DisplayTypography.BodySmall;
        _location.Opacity = .8;
        _location.Margin = new Thickness(12, 5);
        _location.MaxLines = 1;
        ToolTip.SetTip(_location, _library!.Root);
        _catalog.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _catalog.ItemTemplate = new FuncDataTemplate<Library.Entry>((e, _) =>
        {
            if (e is null) return new TextBlock();
            var title = DataLabel("", true);
            title.Text = e.DisplayName;
            var format = DataLabel("");
            format.FontSize = DisplayTypography.BodySmall;
            format.Opacity = .78;
            format.Text = Path.GetExtension(e.Name).TrimStart('.').ToUpperInvariant() + "   ·   " +
                UiLocalization.Text(e.Type switch
                {
                    Library.Kind.Rays when e.Companion is not null => "含配套光谱",
                    Library.Kind.Rays => "光线文件",
                    Library.Kind.Spectrum => "光谱文件",
                    _ => "IES 配光"
                });
            var label = new StackPanel { Margin = new Thickness(2, 4), Spacing = 4, Children = { title, format } };
            ToolTip.SetTip(label, e.Companion is null ? e.Name : e.Name + "\n" + e.Companion);
            return label;
        });
        _catalog.SelectionChanged += async (_, _) => { if (!_updatingList) await SelectLibraryEntryAsync(); };
        _category.IsVisible = !_picking;
        _category.SelectionChanged += (_, _) => { if (!_updatingList) FilterLibrary(); };
        _filter.TextChanged += (_, _) => { if (!_updatingList) FilterLibrary(); };
        var controls = new StackPanel { Margin = new Thickness(10, 6, 10, 10), Spacing = 6, Children = { _category, _filter } };
        DockPanel.SetDock(controls, Avalonia.Controls.Dock.Top);
        sidebar.Children.AddRange([controls, _catalog]);
        UiLocalization.Preserve(_empty);
        Present();
    }

    private void LocalizeLibrary()
    {
        _updatingList = true;
        var index = Math.Max(0, _category.SelectedIndex);
        _category.ItemsSource = new[] { "全部文件", "光线文件", "光谱文件", "IES 配光" }.Select(UiLocalization.Text).ToArray();
        _category.SelectedIndex = index;
        _location.Text = _picking ? UiLocalization.Text("仅使用光线文件。光谱供预览，追迹仍按工程波长设置。") : _library!.Root;
        _filter.PlaceholderText = UiLocalization.Text("搜索型号或文件名…");
        _updatingList = false;
        FilterLibrary();
    }

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException
        or ArgumentException or NotSupportedException or FormatException or OverflowException or System.ComponentModel.Win32Exception;

    private void ShowLibraryError(string message)
    {
        _error.Text = UiLocalization.Text(message);
        ToolTip.SetTip(_error, _error.Text);
        _error.IsVisible = true;
    }

    internal async Task RefreshLibraryAsync(string? select = null)
    {
        var version = ++_scanVersion;
        try
        {
            var entries = await Task.Run(_library!.Scan);
            if (_closed || version != _scanVersion) return;
            _entries = entries;
            await FilterLibraryAsync(select, true);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            if (!_closed && version == _scanVersion) ShowLibraryError(ex.Message);
        }
    }

    private void FilterLibrary() => _ = FilterLibraryAsync();

    private async Task FilterLibraryAsync(string? select = null, bool reload = false)
    {
        var previous = _catalog.SelectedItem as Library.Entry;
        var query = _filter.Text?.Trim() ?? "";
        var category = _picking ? 1 : _category.SelectedIndex;
        var matches = _entries.Where(e => (category <= 0 || (int)e.Type + 1 == category)
            && (e.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || e.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        _updatingList = true;
        _catalog.ItemsSource = matches;
        _catalog.SelectedItem = matches.FirstOrDefault(e => e.Name == (select ?? previous?.Name)) ?? matches.FirstOrDefault();
        _updatingList = false;
        if (reload || previous is null || !Equals(previous, _catalog.SelectedItem)) await SelectLibraryEntryAsync();
    }

    private async Task SelectLibraryEntryAsync()
    {
        var version = ++_previewVersion;
        _librarySource = null;
        _iesText.IsVisible = false;
        _iesText.Text = "";
        _previews.Clear();
        Present();
        if (_catalog.SelectedItem is not Library.Entry entry)
        {
            _empty.Text = UiLocalization.Text(_entries.Count == 0 ? "光源库为空。请导入光线、光谱或 IES 文件。" : "没有匹配的文件。");
            return;
        }
        _empty.Text = UiLocalization.Text("正在读取光源文件…");
        await _readGate.WaitAsync();
        try
        {
            if (_closed || version != _previewVersion) return;
            var preview = await Task.Run(() => _library!.Load(entry));
            if (_closed || version != _previewVersion) return;
            _librarySource = preview.Source;
            Present();
            if (preview.Photometry is { } ies)
            {
                _title.Text = entry.Name;
                _details.Text = UiLocalization.Text("IES 配光 · 文件预览（前 8192 个字符）");
                _iesText.Text = ies[..Math.Min(8192, ies.Length)];
                _iesText.IsVisible = true;
                _empty.IsVisible = false;
            }
            else _tabs.SelectedIndex = preview.Source!.Bands.Count > 0 ? 0 : 1;
            if (preview.Warning is not null) ShowLibraryError(preview.Warning);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            if (_closed || version != _previewVersion) return;
            _empty.Text = entry.Name;
            ShowLibraryError(ex.Message);
        }
        finally { _readGate.Release(); }
    }

    private async Task ImportAsync()
    {
        try
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = UiLocalization.Text("导入到库"),
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("DAT / SPCD / CSV / TXT / IES")
                    { Patterns = ["*.dat", "*.spcd", "*.csv", "*.txt", "*.ies"] }]
            });
            if (picked.Count == 0 || _closed) return;
            var errors = new List<string>();
            string? selected = null;
            foreach (var file in picked)
            {
                if (_closed) break;
                try
                {
                    await using var stream = await file.OpenReadAsync();
                    var name = file.Name;
                    var imported = await Task.Run(() => _library!.Import(name, stream));
                    if (selected is null || name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)) selected = imported;
                }
                catch (Exception ex) when (IsFileError(ex)) { errors.Add(file.Name + " · " + UiLocalization.Text(ex.Message)); }
            }
            if (_closed) return;
            _filter.Text = "";
            _category.SelectedIndex = 0;
            await RefreshLibraryAsync(selected);
            if (errors.Count > 0) ShowLibraryError(string.Join("\n", errors));
        }
        catch (Exception ex) when (IsFileError(ex)) { ShowLibraryError(ex.Message); }
    }
}
