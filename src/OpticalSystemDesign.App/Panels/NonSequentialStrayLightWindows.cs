using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Panels;

internal sealed class NonSequentialStlImportWindow : Window
{
    private readonly ComboBox _unit = new() { ItemsSource = Enum.GetValues<NonSequentialMeshUnit>(), SelectedIndex = 0 };
    private readonly ComboBox _behavior = new() { ItemsSource = Enum.GetValues<NonSequentialSurfaceBehavior>(), SelectedItem = NonSequentialSurfaceBehavior.Absorbing };
    private readonly ComboBox _material;
    private readonly CheckBox _twoSided = new() { Content = "双面参与相交", IsChecked = true };

    public NonSequentialStlImportWindow(IReadOnlyList<string> materialNames)
    {
        Title = "STL 导入选项";
        Width = 430;
        Height = 330;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _material = UiLocalization.Preserve(new ComboBox { ItemsSource = materialNames, SelectedItem = "Air", MinWidth = 210 });
        var ok = new Button { Content = "导入", MinWidth = 88 };
        ok.Click += (_, _) => Close(new NonSequentialMeshImportOptionsDto(
            (NonSequentialMeshUnit)(_unit.SelectedItem ?? NonSequentialMeshUnit.Millimeter),
            (NonSequentialSurfaceBehavior)(_behavior.SelectedItem ?? NonSequentialSurfaceBehavior.Absorbing),
            Convert.ToString(_material.SelectedItem, CultureInfo.InvariantCulture) ?? "Air",
            _twoSided.IsChecked == true));
        var cancel = new Button { Content = "取消", MinWidth = 88 };
        cancel.Click += (_, _) => Close(null);
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(18),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "STL 文件本身不保存单位，请明确选择源文件单位。导入后统一换算为毫米。", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                Row("源文件单位", _unit),
                Row("表面交互", _behavior),
                Row("材料", _material),
                _twoSided,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, ok } }
            }
        };
        ThemeChrome.ApplyDialogDecoration(this);
    }

    private static Control Row(string label, Control editor) => new Grid
    {
        ColumnDefinitions = new ColumnDefinitions("120,*"),
        Children =
        {
            new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center },
            Place(editor)
        }
    };

    private static Control Place(Control value)
    {
        Grid.SetColumn(value, 1);
        return value;
    }
}

internal sealed class NonSequentialTraceControlWindow : Window
{
    private readonly INonSequentialAnalysisService _service;
    private readonly INonSequentialDocumentService _documentService;
    private readonly Button _pause = new() { Content = "暂停", IsEnabled = false, Name = "nsc-trace-pause" };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100, IsVisible = false, Name = "nsc-trace-progress" };
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly CheckBox _polarization = new() { Name = "nsc-trace-polarization", Content = "偏振追迹（Jones / Stokes）" };
    private readonly CheckBox _coherent = new() { Content = "相干探测（同波长、同相干组）" };
    private readonly ComboBox _source = new();
    private readonly CheckBox _analysis = new() { Content = "使用分析射线数量", IsChecked = true };
    private readonly CheckBox _detectorOnly = new() { Name = "nsc-trace-detector-only", Content = "仅探测器（不保存光路）" };
    private readonly Button _append = new() { Content = "仅追迹", Name = "nsc-trace-append", MinWidth = 88 };
    private readonly ComboBox _splitting = new()
    {
        ItemsSource = Enum.GetValues<NonSequentialSplittingMode>(),
        SelectedItem = NonSequentialSplittingMode.FullFresnel
    };
    private readonly TextBox _rayCount = new() { PlaceholderText = "留空则使用光源对象设置", Name = "nsc-trace-count" };
    private readonly TextBox _seed = new() { Text = "1", Name = "nsc-trace-seed" };
    private readonly TextBox _segments = new() { Text = "1000", Name = "nsc-trace-segments" };
    private readonly TextBox _branches = new() { Text = "1000000", Name = "nsc-trace-branches" };
    private readonly TextBox _minimumPower = new() { Text = "1e-9", Name = "nsc-trace-minimum" };
    private readonly TextBox _retained = new() { Text = "2000" };
    private readonly TextBox _filter = new() { PlaceholderText = "例如 SEQ(Q1,H3,R3,D8)" };
    private readonly TextBox _path = new() { PlaceholderText = "选择 .starrdb 保存位置" };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Name = "nsc-trace-status" };
    private CancellationTokenSource? _cancellation;

    public NonSequentialTraceControlWindow(
        INonSequentialDocumentService documentService,
        INonSequentialAnalysisService service)
    {
        _service = service;
        _documentService = documentService;
        var physics = documentService.GetDocument().TraceSettings;
        _seed.Text = physics.RandomSeed.ToString(CultureInfo.InvariantCulture);
        _segments.Text = physics.MaximumSegmentsPerRay.ToString(CultureInfo.InvariantCulture);
        _branches.Text = physics.MaximumActiveBranches.ToString(CultureInfo.InvariantCulture);
        _minimumPower.Text = physics.MinimumRelativeIntensity.ToString("R", CultureInfo.InvariantCulture);
        _splitting.SelectedItem = physics.SplitFresnelRays ? NonSequentialSplittingMode.FullFresnel : NonSequentialSplittingMode.None;
        _polarization.IsChecked = physics.UsePolarization; _coherent.IsChecked = physics.CoherentDetection;
        Title = "非序列追迹控制";
        Width = 600;
        Height = 750;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var sources = documentService.GetDocument().Objects
            .Where(item => item.Enabled && item.Parameters is SourceParameters)
            .Select(item => new SourceChoice(item.Id, $"{item.ObjectNumber} - {item.Name}"))
            .Prepend(new SourceChoice(null, "全部启用光源"))
            .ToArray();
        _source.ItemsSource = sources;
        _source.SelectedIndex = 0;
        var browse = new Button { Content = "浏览…" };
        browse.Click += async (_, _) => await BrowseAsync();
        var pathGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { _path, browse } };
        Grid.SetColumn(browse, 1);
        var clearAndTrace = new Button { Content = "清空并追迹", MinWidth = 100, Name = "nsc-trace-start" };
        var traceOnly = _append;
        _detectorOnly.IsChecked = _service.GetCurrentSession() is { HasRayDatabase: false };
        _detectorOnly.IsCheckedChanged += (_, _) => RefreshOutputControls();
        RefreshOutputControls();
        void RefreshOutputControls()
        {
            var full = _detectorOnly.IsChecked != true;
            pathGrid.IsEnabled = full;
            _retained.IsEnabled = full;
            _append.IsEnabled = full && _cancellation is null && _service.GetCurrentSession() is { HasRayDatabase: true, IsStale: false };
        }
        _pause.Click += (_, _) =>
        {
            if (_service.GetTraceProgress()?.IsPaused == true) _service.ResumeTrace();
            else _service.PauseTrace();
        };
        _progressTimer.Tick += (_, _) => UpdateTraceProgress();
        Closed += (_, _) =>
        {
            _cancellation?.Cancel();
            _progressTimer.Stop();
        };
        var clear = new Button { Content = "仅清空", MinWidth = 88 };
        var traceCommands = new[] { clearAndTrace, traceOnly, clear };
        clearAndTrace.Click += async (_, _) => await RunAsync(NonSequentialTraceCommand.ClearAndTrace, traceCommands);
        traceOnly.Click += async (_, _) => await RunAsync(NonSequentialTraceCommand.TraceOnly, traceCommands);
        clear.Click += async (_, _) => await RunAsync(NonSequentialTraceCommand.ClearOnly, traceCommands);
        var cancel = new Button { Content = "取消", MinWidth = 88, Name = "nsc-trace-cancel" };
        cancel.Click += (_, _) => _cancellation?.Cancel();
        var close = new Button { Content = "关闭", MinWidth = 88 };
        close.Click += (_, _) => Close();
        var fields = new StackPanel
        {
            Spacing = 10,
            Margin = new Avalonia.Thickness(0, 0, 18, 0),
            Children =
            {
                _detectorOnly,
                new TextBlock { Text = "仅探测器可直接查看和导出结果。追加追迹、路径分析和相机分析需要完整数据库，保存路径可留空。", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                Row("光源", _source),
                _analysis,
                _polarization, _coherent,
                Row("分裂模式", _splitting),
                Row("临时覆盖射线数", _rayCount),
                Row("随机种子", _seed),
                Row("每条最大段数", _segments),
                Row("最大活动分支", _branches),
                Row("最小相对能量", _minimumPower),
                Row("最多保留分支", _retained),
                Row("路径筛选", _filter),
                Row("另存数据库", pathGrid)
            }
        };
        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in new[] { _pause, cancel, clear, traceOnly, clearAndTrace, close })
        {
            button.Margin = new Avalonia.Thickness(4);
            commands.Children.Add(button);
        }
        var footer = new StackPanel { Spacing = 8, Children = { _status, _progress, commands } };
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(18),
            Children = { footer, new ScrollViewer { Content = fields, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } }
        };
        ThemeChrome.ApplyDialogDecoration(this);
        ShowSession();
    }

    private async Task BrowseAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "保存非序列光线数据库",
            SuggestedFileName = "non-sequential-rays.starrdb",
            DefaultExtension = "starrdb",
            FileTypeChoices = new[] { new FilePickerFileType("STAR 光线数据库") { Patterns = new[] { "*.starrdb" } } }
        });
        if (file is not null) _path.Text = file.Path.LocalPath;
    }

    private async Task RunAsync(NonSequentialTraceCommand command, IReadOnlyList<Button> commandButtons)
    {
        if (_cancellation is not null)
        {
            return;
        }
        var detectorOnly = _detectorOnly.IsChecked == true;
        var retained = 2_000;
        var seed = 1;
        var segments = 1_000;
        var branches = 1_000_000;
        var minimumPower = 1e-9;
        int? rayCount = null;
        if (command != NonSequentialTraceCommand.ClearOnly
            && (!detectorOnly && !int.TryParse(_retained.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out retained)
                || !int.TryParse(_seed.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out seed)
                || !int.TryParse(_segments.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out segments)
                || !int.TryParse(_branches.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out branches)
                || !double.TryParse(_minimumPower.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out minimumPower)))
        {
            _status.Text = "射线数、随机种子、限制参数或最小能量格式无效。";
            return;
        }
        if (command != NonSequentialTraceCommand.ClearOnly
            && !string.IsNullOrWhiteSpace(_rayCount.Text))
        {
            if (!int.TryParse(_rayCount.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRayCount))
            {
                _status.Text = "临时覆盖射线数不是有效整数。";
                return;
            }
            rayCount = parsedRayCount;
        }
        foreach (var button in commandButtons) button.IsEnabled = false;
        _detectorOnly.IsEnabled = false;
        _status.Text = "正在追迹…";
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _progress.IsVisible = command != NonSequentialTraceCommand.ClearOnly;
        _progress.Value = 0;
        _pause.IsEnabled = _progress.IsVisible;
        _progressTimer.Start();
        try
        {
            if (command != NonSequentialTraceCommand.ClearOnly)
            {
                var current = _documentService.GetDocument().TraceSettings;
                var polarized = _polarization.IsChecked == true; var coherent = _coherent.IsChecked == true;
                if (current.UsePolarization != polarized || current.CoherentDetection != coherent)
                {
                    if (command == NonSequentialTraceCommand.TraceOnly)
                        throw new InvalidOperationException("偏振/相干设置改变后，请使用“清空并追迹”。");
                    _documentService.UpdatePhysicsSettings(polarized, coherent);
                }
            }
            var result = await _service.TraceAsync(new NonSequentialTraceRunRequestDto(
                detectorOnly ? NonSequentialTraceOutputMode.DetectorOnly : NonSequentialTraceOutputMode.RayDatabase,
                SourceObjectId: (_source.SelectedItem as SourceChoice)?.Id,
                AnalysisRays: _analysis.IsChecked == true,
                MaximumRetainedBranches: retained,
                PathFilterExpression: string.IsNullOrWhiteSpace(_filter.Text) ? null : _filter.Text,
                RayDatabasePath: detectorOnly || string.IsNullOrWhiteSpace(_path.Text) ? null : _path.Text,
                Command: command,
                SplittingMode: (NonSequentialSplittingMode)(_splitting.SelectedItem ?? NonSequentialSplittingMode.FullFresnel),
                RandomSeed: seed,
                MaximumSegmentsPerRay: segments,
                MaximumActiveBranches: branches,
                MinimumRelativeIntensity: minimumPower,
                RayCountOverride: rayCount), cancellation.Token);
            _status.Text = command == NonSequentialTraceCommand.ClearOnly
                ? "探测器和当前追迹结果已清空。"
                : $"{result.SessionState}：本次 {result.TotalBranchCount} 个分支，筛选命中 {result.MatchedBranchCount}，耗时 {result.Elapsed:g}。\n"
                    + $"探测 {result.DetectorPowerWatts:G6} W，吸收 {result.AbsorbedPowerWatts:G6} W，逃逸 {result.EscapedPowerWatts:G6} W。"
                    + (result.BsdfStatistics is { } stats ? $"\nBSDF：{stats.SampleCount:N0} 次采样，均值 |cosθ|={stats.MeanCosine:G5}，反射 {stats.ReflectedPowerWatts:G6} W，透射 {stats.TransmittedPowerWatts:G6} W。" : string.Empty)
                    + (result.RayDatabasePath is null ? "\n" + UiLocalization.Text("仅探测器结果可用，未保存光路。") : $"\n数据库 {result.RayDatabaseBytes:N0} 字节：{result.RayDatabasePath}")
                    + (result.Warnings is { Count: > 0 } ? $"\n{string.Join(" ", result.Warnings)}" : string.Empty);
        }
        catch (OperationCanceledException) { _status.Text = "追迹已取消，上一份有效结果保持不变。"; }
        catch (Exception exception)
        {
            _status.Text = $"追迹失败：{exception.Message}";
        }
        finally
        {
            _progressTimer.Stop();
            _pause.IsEnabled = false;
            _pause.Content = UiLocalization.Text("暂停");
            _progress.IsVisible = false;
            if (ReferenceEquals(_cancellation, cancellation)) _cancellation = null;
            cancellation.Dispose();
            foreach (var button in commandButtons) button.IsEnabled = true;
            _detectorOnly.IsEnabled = true;
            _append.IsEnabled = !detectorOnly && _service.GetCurrentSession() is { HasRayDatabase: true, IsStale: false };
        }
    }

    private void UpdateTraceProgress()
    {
        if (_service.GetTraceProgress() is not { } progress) return;
        _pause.Content = UiLocalization.Text(progress.IsPaused ? "继续" : "暂停");
        _progress.Value = progress.TotalSourceRays == 0 ? 0
            : 100d * progress.LaunchedRays / progress.TotalSourceRays;
        _status.Text = UiLocalization.Text(progress.IsPaused ? "已暂停" : "正在追迹")
            + " · " + string.Format(CultureInfo.CurrentCulture,
                UiLocalization.Text("射线 {0:N0}/{1:N0} · 分支 {2:N0} · {3:F1} s"),
                progress.LaunchedRays, progress.TotalSourceRays, progress.CompletedBranches, progress.Elapsed.TotalSeconds);
    }

    private void ShowSession()
    {
        var session = _service.GetCurrentSession();
        _status.Text = session is null
            ? UiLocalization.Text("尚未生成非序列追迹结果。")
            : !session.HasTraceSummary
                ? UiLocalization.Format("{0} 条分支 · 未保存追迹统计 · {1}", session.BranchCount,
                    UiLocalization.Text(session.IsStale ? "结果需更新" : "结果可用"))
                : UiLocalization.Format("当前会话：{0} 个分支，{1} 次追迹{2}",
                    session.BranchCount.ToString("N0", CultureInfo.CurrentCulture), session.TracePassCount,
                    session.IsStale ? UiLocalization.Text(" · 结果已过期") : string.Empty);
    }

    private static Control Row(string label, Control editor)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*"), ColumnSpacing = 8 };
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }

    private sealed record SourceChoice(Guid? Id, string Label)
    {
        public override string ToString() => Id is null ? UiLocalization.Text("全部启用光源") : Label;
    }
}

internal sealed partial class NonSequentialRayDatabaseWindow : Window
{
    internal Task InitialLoad { get; }

    private readonly INonSequentialAnalysisService _service;
    private readonly string _path;
    private readonly TextBox _filter = new() { PlaceholderText = "Q/H/R/S/B/T/D/M/W、A/E/X、! & |、SEQ(...)" };
    private readonly TextBlock _header = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private NonSequentialRayDatabaseDto? _inspected;
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true };
    private readonly DataGrid _branchGrid = new() { AutoGenerateColumns = false, IsReadOnly = true, Name = "nsc-branch-grid" };
    private readonly TextBox _page = new() { Text = "1", Width = 64 };
    private readonly TextBox _branchId = new() { PlaceholderText = "分支 ID", Width = 100, Name = "nsc-branch-id" };
    private readonly StackPanel _pageBar;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _pageCancellation;
    private bool _closed;
    private int _loadGeneration;
    private int _pageGeneration;

    public NonSequentialRayDatabaseWindow(
        INonSequentialAnalysisService service,
        string path,
        bool showPathAnalysis = false)
    {
        _service = service;
        _path = path;
        UiLocalization.BindLanguage(_header, PresentDatabaseSummary);
        Title = "光线数据库与路径分析";
        Width = 1100;
        Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _grid.Columns.Add(Column("射线数", nameof(PathRow.RayCount), 80));
        _grid.Columns.Add(Column("功率 (W)", nameof(PathRow.Power), 110));
        _grid.Columns.Add(Column("占比", nameof(PathRow.Fraction), 80));
        _grid.Columns.Add(Column("终止", nameof(PathRow.Termination), 120));
        _grid.Columns.Add(Column("路径", nameof(PathRow.Path), 420));
        _grid.Columns.Add(Column("筛选表达式", nameof(PathRow.Filter), 300));
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.SelectedItem is PathRow row) _filter.Text = row.Filter;
        };
        var apply = new Button { Content = "应用筛选" };
        apply.Click += async (_, _) => await LoadAsync();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { _filter, apply } };
        Grid.SetColumn(apply, 1);
        _branchGrid.Columns.Add(Column("分支", nameof(BranchRow.Id), 75));
        _branchGrid.Columns.Add(Column("父分支", nameof(BranchRow.ParentId), 75));
        _branchGrid.Columns.Add(Column("层级", nameof(BranchRow.Level), 55));
        _branchGrid.Columns.Add(Column("终止", nameof(BranchRow.Termination), 120));
        _branchGrid.Columns.Add(Column("波长 (nm)", nameof(BranchRow.Wavelength), 100));
        _branchGrid.Columns.Add(Column("功率 (W)", nameof(BranchRow.Power), 100));
        _branchGrid.Columns.Add(Column("逐段对象/交互", nameof(BranchRow.Segments), 600));
        var previous = new Button { Content = "上一页" };
        previous.Click += (_, _) => ChangePage(-1);
        var next = new Button { Content = "下一页" };
        next.Click += (_, _) => ChangePage(1);
        var locate = new Button { Content = "定位分支", Name = "nsc-branch-locate" };
        locate.Click += async (_, _) => await LocateBranchAsync();
        var parent = new Button { Content = "父分支", Name = "nsc-branch-parent" };
        parent.Click += async (_, _) =>
        {
            if (_branchGrid.SelectedItem is BranchRow row && long.TryParse(row.ParentId, out var id))
            {
                _branchId.Text = id.ToString(CultureInfo.InvariantCulture);
                await LocateBranchAsync();
            }
        };
        _branchGrid.SelectionChanged += (_, _) =>
        {
            if (_branchGrid.SelectedItem is BranchRow row)
                _branchId.Text = row.Id.ToString(CultureInfo.InvariantCulture);
        };
        _branchGrid.DoubleTapped += async (_, _) => await LocateBranchAsync();
        var pageBar = _pageBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 0, 0, 8),
            Children = { previous, new TextBlock { Text = "页码", VerticalAlignment = VerticalAlignment.Center }, _page, next,
                _branchId, locate, parent }
        };
        var tabs = new TabControl
        {
            ItemsSource = new object[]
            {
                new TabItem { Header = "光线数据库", Content = new DockPanel { Children = { Dock(pageBar, Avalonia.Controls.Dock.Top), _branchGrid } } },
                new TabItem { Header = "路径分析", Content = _grid },
                CreatePowerTab()
            },
            SelectedIndex = showPathAnalysis ? 1 : 0
        };
        Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(12),
            Children = { Dock(_header, Avalonia.Controls.Dock.Top), Dock(top, Avalonia.Controls.Dock.Top), tabs }
        };
        ThemeChrome.ApplyDialogDecoration(this);
        Closed += (_, _) =>
        {
            _closed = true;
            ClosePowerTab();
            _loadCancellation?.Cancel();
            _pageCancellation?.Cancel();
            _loadCancellation?.Dispose();
            _pageCancellation?.Dispose();
        };
        InitialLoad = LoadAsync();
    }

    private void PresentDatabaseSummary()
    {
        if (_inspected is not { } database) return;
        _header.Text = UiLocalization.Format("{0} · 分支数 {1} · {2} · {3}", Path.GetFileName(database.Path),
            database.BranchCount.ToString("N0", CultureInfo.CurrentCulture), database.CreatedUtc.LocalDateTime.ToString("G"),
            UiLocalization.Text(database.IsStale ? "数据库已过期" : "与当前场景一致"))
            + Environment.NewLine + UiLocalization.Text("筛选应用于分析会话的探测器和路径统计。三维布局和按编号读取的分支不受影响。");
        ToolTip.SetTip(_header, database.Path);
    }

    private async Task LoadAsync()
    {
        var generation = ++_loadGeneration;
        _pageGeneration++;
        _pageCancellation?.Cancel();
        _pageCancellation?.Dispose();
        _pageCancellation = null;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        var cancellation = _loadCancellation = new CancellationTokenSource();
        _pageBar.IsEnabled = false;
        _branchGrid.IsEnabled = false;
        try
        {
            _inspected = null;
            _header.Text = "正在读取光线数据库…";
            var filter = _filter.Text;
            var database = await Task.Run(
                () => _service.InspectRayDatabase(_path, filter, cancellation.Token),
                cancellation.Token);
            if (_closed || cancellation.IsCancellationRequested || generation != _loadGeneration) return;
            _service.SelectRayDatabase(_path, filter);
            _inspected = database;
            PresentDatabaseSummary();
            _grid.ItemsSource = database.Paths.Select(item => new PathRow(item)).ToArray();
            await LoadPageAsync();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (_closed || generation != _loadGeneration) return;
            _header.Text = $"数据库读取失败：{exception.Message}";
            _grid.ItemsSource = Array.Empty<PathRow>();
            _branchGrid.ItemsSource = Array.Empty<BranchRow>();
        }
        finally
        {
            if (!_closed && generation == _loadGeneration)
            {
                _pageBar.IsEnabled = true;
                _branchGrid.IsEnabled = true;
            }
        }
    }

    private void ChangePage(int delta)
    {
        var value = int.TryParse(_page.Text, out var parsed) ? parsed : 1;
        _page.Text = Math.Max(1, value + delta).ToString(CultureInfo.InvariantCulture);
        _ = LoadPageAsync();
    }

    private async Task LoadPageAsync()
    {
        var generation = ++_pageGeneration;
        _pageCancellation?.Cancel();
        _pageCancellation?.Dispose();
        var cancellation = _pageCancellation = new CancellationTokenSource();
        try
        {
            var pageNumber = int.TryParse(_page.Text, out var parsed) ? Math.Max(1, parsed) : 1;
            var filter = _filter.Text;
            var page = await Task.Run(() =>
                _service.GetRayDatabasePage(_path, pageNumber - 1, 100, filter, cancellation.Token),
                cancellation.Token);
            if (_closed || cancellation.IsCancellationRequested || generation != _pageGeneration) return;
            _branchGrid.ItemsSource = page.Branches.Select(item => new BranchRow(item)).ToArray();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (_closed || generation != _pageGeneration) return;
            _header.Text += $"\n分页读取失败：{exception.Message}";
            _inspected = null;
            _branchGrid.ItemsSource = Array.Empty<BranchRow>();
        }
    }

    private async Task LocateBranchAsync()
    {
        _inspected = null;
        var generation = ++_pageGeneration;
        _pageCancellation?.Cancel();
        _pageCancellation?.Dispose();
        _pageCancellation = null;
        if (!long.TryParse(_branchId.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            _header.Text = UiLocalization.Text("请输入有效分支 ID。");
            return;
        }
        var cancellation = _pageCancellation = new CancellationTokenSource();
        try
        {
            var family = await Task.Run(() => _service.GetRayDatabaseBranch(_path, id, cancellation.Token), cancellation.Token);
            if (_closed || cancellation.IsCancellationRequested || generation != _pageGeneration) return;
            var branches = new List<NonSequentialRayBranchDto>();
            if (family.Parent is { } parent) branches.Add(parent);
            branches.Add(family.Branch);
            branches.AddRange(family.Children);
            var rows = branches.Select(branch => new BranchRow(branch)).ToArray();
            // Reset the old row before replacing the collection. Otherwise the grid can
            // carry a child row's position into its parent's family on the next layout.
            _branchGrid.SelectedIndex = -1;
            _branchGrid.ItemsSource = rows;
            _branchGrid.SelectedIndex = Array.FindIndex(rows, row => row.Id == family.Branch.Id);
            _branchId.Text = family.Branch.Id.ToString(CultureInfo.InvariantCulture);
            _header.Text = UiLocalization.Text("分支及父子路径")
                + FormattableString.Invariant($" · {id} · {family.Children.Count}/{family.TotalChildren}");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (!_closed && generation == _pageGeneration) _header.Text = exception.Message;
        }
    }

    private static Control Dock(Control control, Avalonia.Controls.Dock side)
    {
        control.Margin = new Avalonia.Thickness(0, 0, 0, 8);
        DockPanel.SetDock(control, side);
        return control;
    }

    private static DataGridTextColumn Column(string header, string property, double width) => new()
    {
        Header = header,
        Binding = new Avalonia.Data.Binding(property),
        Width = new DataGridLength(width)
    };

    private sealed class PathRow
    {
        public PathRow(NonSequentialPathSummaryDto value)
        {
            RayCount = value.RayCount;
            Power = value.TotalPowerWatts.ToString("G6", CultureInfo.InvariantCulture);
            Fraction = value.PowerFraction.ToString("P2", CultureInfo.CurrentCulture);
            Termination = value.TerminationReason;
            Path = value.Path;
            Filter = value.FilterExpression;
        }
        public int RayCount { get; }
        public string Power { get; }
        public string Fraction { get; }
        public string Termination { get; }
        public string Path { get; }
        public string Filter { get; }
    }

    private sealed class BranchRow
    {
        public BranchRow(NonSequentialRayBranchDto value)
        {
            Id = value.Id;
            ParentId = value.ParentId?.ToString(CultureInfo.InvariantCulture) ?? "-";
            Level = value.Level;
            Termination = value.TerminationReason;
            Wavelength = value.WavelengthNanometers.ToString("G7", CultureInfo.InvariantCulture);
            Power = value.FinalPowerWatts.ToString("G6", CultureInfo.InvariantCulture);
            Segments = string.Join(" → ", value.Segments.Select(segment =>
                $"O{segment.ObjectNumber}:{segment.ObjectName}/{segment.Interaction}"));
        }
        public long Id { get; }
        public string ParentId { get; }
        public int Level { get; }
        public string Termination { get; }
        public string Wavelength { get; }
        public string Power { get; }
        public string Segments { get; }
    }
}

internal sealed class NonSequentialDetectorViewerPanel : UserControl, IDisposable
{
    private readonly INonSequentialDocumentService _documentService;
    private readonly INonSequentialAnalysisService _service;
    private readonly ComboBox _detector = new();
    private readonly ComboBox _space = new()
    {
        ItemsSource = Enum.GetValues<NonSequentialDetectorSpace>(),
        SelectedItem = NonSequentialDetectorSpace.Position
    };
    private readonly ComboBox _dataType = new()
    {
        ItemsSource = Enum.GetValues<NonSequentialDetectorDataType>(),
        SelectedItem = NonSequentialDetectorDataType.IncoherentIrradiance
    };
    private readonly ComboBox _wavelength = new();
    private readonly TextBlock _sliceLabel = Label("Z 层（0 为全部）");
    private readonly NumericUpDown _slice = new() { Minimum = 0, Increment = 1, Value = 0, FormatString = "0", Width = 100 };
    private readonly ComboBox _coherenceGroup = new();
    private readonly ComboBox _coherentMode = new() { ItemsSource = new[] { "模态 1", "模态 2" }, SelectedIndex = 0 };
    private readonly ComboBox _fieldComponent = new()
    {
        ItemsSource = Enum.GetValues<Core.NonSequential.NonSequentialFieldComponent>(),
        SelectedItem = Core.NonSequential.NonSequentialFieldComponent.X,
        ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Core.NonSequential.NonSequentialFieldComponent>((value, _) =>
        {
            var text = new TextBlock();
            UiLocalization.BindLanguage(text, () => text.Text = value == Core.NonSequential.NonSequentialFieldComponent.Scalar
                ? UiLocalization.Text("标量") : value.ToString());
            return text;
        })
    };
    private readonly TextBox _filter = new() { PlaceholderText = "可选路径筛选" };
    private readonly CheckBox _logarithmic = new() { Content = "对数显示" };
    private readonly ComboBox _colorMap = new()
    {
        ItemsSource = new object[] { "全局配色" }.Concat(Enum.GetValues<AnalysisColorMap>().Cast<object>()).ToArray(),
        SelectedIndex = 0
    };
    private readonly ComboBox _normalization = new()
    {
        ItemsSource = Enum.GetValues<DetectorDisplayNormalization>(),
        SelectedItem = DetectorDisplayNormalization.Absolute
    };
    private readonly NumericUpDown _smoothing = new()
    {
        Minimum = 0,
        Maximum = NonSequentialDetectorDisplay.MaximumSmoothingRadius,
        Increment = 1,
        Value = 0,
        Width = 72
    };
    private readonly CheckBox _autoRange = new() { Content = "自动范围", IsChecked = true };
    private readonly NumericUpDown _rangeMinimum = new() { Value = 0, Width = 100, IsEnabled = false };
    private readonly NumericUpDown _rangeMaximum = new() { Value = 1, Width = 100, IsEnabled = false };
    private readonly ComboBox _profileAxis = new()
    {
        ItemsSource = Enum.GetValues<DetectorProfileAxis>(),
        SelectedItem = DetectorProfileAxis.X
    };
    private readonly NumericUpDown _profileIndex = new() { Minimum = 0, Maximum = 0, Value = 0, Width = 82 };
    private readonly NumericUpDown _cursorX = new() { Minimum = 0, Maximum = 0, Value = 0, Width = 82 };
    private readonly NumericUpDown _cursorY = new() { Minimum = 0, Maximum = 0, Value = 0, Width = 82 };
    private readonly TextBlock _cursorValue = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _statistics = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly AnalysisPlotControl _plot = new();
    private readonly AnalysisPlotControl _profilePlot = new();
    private readonly CheckBox _trueColor = new() { Content = "真彩色", IsChecked = true, IsVisible = false };
    private DetectorDisplayFrame? _displayFrame;
    private NonSequentialDetectorViewDto? _lastView;
    private CancellationTokenSource? _refreshCancellation;
    private bool _disposed;
    private bool _reloadingChoices;
    private long _selectionVersion;

    public NonSequentialDetectorViewerPanel(
        INonSequentialDocumentService documentService,
        INonSequentialAnalysisService service)
    {
        _documentService = documentService;
        _service = service;
        SetAutomationNames();
        ReloadChoices();
        UpdateDetectorSpace();
        _space.SelectionChanged += (_, _) => { UpdateDataTypeChoices(); InvalidateSelection(); };
        _dataType.SelectionChanged += (_, _) => InvalidateSelection();
        _detector.SelectionChanged += (_, _) => { UpdateDetectorSpace(); InvalidateSelection(); };
        _wavelength.SelectionChanged += (_, _) => InvalidateSelection();
        _slice.ValueChanged += (_, _) => InvalidateSelection();
        _coherenceGroup.SelectionChanged += (_, _) => InvalidateSelection();
        _coherentMode.SelectionChanged += (_, _) => InvalidateSelection();
        _fieldComponent.SelectionChanged += (_, _) => InvalidateSelection();
        _filter.TextChanged += (_, _) => InvalidateSelection();
        UpdateFieldControls();
        var refresh = new Button { Content = "刷新结果", MinWidth = 90 };
        refresh.Click += async (_, _) => await RefreshViewAsync();
        var export = new Button { Content = "导出 CSV", MinWidth = 90 };
        export.Click += async (_, _) => await ExportCsvAsync();
        var exportPng = new Button { Content = "导出 PNG", MinWidth = 90 };
        exportPng.Click += async (_, _) => await ExportPngAsync();
        var controls = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Avalonia.Thickness(0, 0, 0, 8),
            Children =
            {
                Label("探测器"), _detector,
                Label("空间"), _space,
                Label("数据"), _dataType,
                Label("波长"), _wavelength,
                _sliceLabel, _slice,
                Label("相干组"), _coherenceGroup,
                Label("偏振模态"), _coherentMode,
                Label("复场分量"), _fieldComponent,
                _trueColor, Label("色表"), _colorMap,
                Label("归一化"), _normalization,
                Label("平滑半径"), _smoothing,
                _logarithmic, _autoRange,
                Label("最小"), _rangeMinimum,
                Label("最大"), _rangeMaximum,
                refresh, export, exportPng
            }
        };
        var inspectionControls = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Avalonia.Thickness(0, 0, 0, 8),
            Children =
            {
                Label("剖面方向"), _profileAxis,
                Label("行/列"), _profileIndex,
                Label("像素 X"), _cursorX,
                Label("像素 Y"), _cursorY,
                _cursorValue
            }
        };
        var heatmapFrame = new AnalysisImageFrame { Child = _plot };
        var profileFrame = new AnalysisImageFrame { Child = _profilePlot };
        var plots = new Grid
        {
            RowDefinitions = new RowDefinitions("3*,8,*"),
            Children = { heatmapFrame, profileFrame }
        };
        Grid.SetRow(profileFrame, 2);
        var topControls = new StackPanel
        {
            Children = { controls, inspectionControls, _filter }
        };
        Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(12),
            Children =
            {
                Dock(topControls, Avalonia.Controls.Dock.Top),
                Dock(_statistics, Avalonia.Controls.Dock.Bottom),
                plots
            }
        };
        _colorMap.SelectionChanged += (_, _) => RenderLastView();
        _trueColor.IsCheckedChanged += (_, _) => RenderLastView();
        _normalization.SelectionChanged += (_, _) => RenderLastView();
        _smoothing.ValueChanged += (_, _) => RenderLastView();
        _logarithmic.IsCheckedChanged += (_, _) => RenderLastView();
        _autoRange.IsCheckedChanged += (_, _) =>
        {
            _rangeMinimum.IsEnabled = _autoRange.IsChecked != true;
            _rangeMaximum.IsEnabled = _autoRange.IsChecked != true;
            RenderLastView();
        };
        _rangeMinimum.ValueChanged += (_, _) => RenderLastView();
        _rangeMaximum.ValueChanged += (_, _) => RenderLastView();
        _profileAxis.SelectionChanged += (_, _) =>
        {
            UpdateInspectionBounds();
            RenderLastView();
        };
        _profileIndex.ValueChanged += (_, _) => RenderLastView();
        _cursorX.ValueChanged += (_, _) => UpdateCursorValue();
        _cursorY.ValueChanged += (_, _) => UpdateCursorValue();
        _service.SessionChanged += OnSessionChanged;
        _ = RefreshViewAsync();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _service.SessionChanged -= OnSessionChanged;
    }

    private void OnSessionChanged(object? sender, NonSequentialTraceSessionDto? session)
    {
        _ = Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!_disposed)
            {
                _ = RefreshViewAsync();
            }
        });
    }

    private void ReloadChoices()
    {
        _reloadingChoices = true;
        try
        {
            var selectedDetector = (_detector.SelectedItem as DetectorChoice)?.Id;
            var selectedWavelength = (_wavelength.SelectedItem as WavelengthChoice)?.Number ?? 0;
            var document = _documentService.GetDocument();
            var detectors = document.Objects
                .Where(item => item.Enabled && item.Kind is NonSequentialObjectKind.DetectorRectangle or NonSequentialObjectKind.DetectorVolume)
                .Select(item => new DetectorChoice(item.Id, $"{item.ObjectNumber} - {item.Name}"))
                .ToArray();
            _detector.ItemsSource = detectors;
            _detector.SelectedItem = detectors.FirstOrDefault(item => item.Id == selectedDetector)
                ?? detectors.FirstOrDefault();
            var wavelengths = document.Wavelengths
                .Select(item => new WavelengthChoice(item.Index + 1, $"{item.Index + 1} - {item.Label} {item.Nanometers:G7} nm"))
                .Prepend(new WavelengthChoice(0, UiLocalization.Text("全部波长")))
                .ToArray();
            _wavelength.ItemsSource = wavelengths;
            _wavelength.SelectedItem = wavelengths.FirstOrDefault(item => item.Number == selectedWavelength)
                ?? wavelengths[0];
            var selectedGroup = (_coherenceGroup.SelectedItem as CoherenceChoice)?.Id;
            var groups = document.Objects.Where(o => o.Enabled && o.Parameters is SourceParameters)
                .GroupBy(o => ((SourceParameters)o.Parameters).Physics?.CoherenceGroup ?? o.Id.ToString("N"), StringComparer.Ordinal)
                .Select(g => new CoherenceChoice(g.Key, ((SourceParameters)g.First().Parameters).Physics?.CoherenceGroup ?? $"{g.First().ObjectNumber} {g.First().Name}（独立）"))
                .Prepend(new CoherenceChoice(null, UiLocalization.Text("自动（仅单组）"))).ToArray();
            _coherenceGroup.ItemsSource = groups;
            _coherenceGroup.SelectedItem = groups.FirstOrDefault(g => g.Id == selectedGroup) ?? groups[0];
        }
        finally { _reloadingChoices = false; }
    }

    private void UpdateDetectorSpace()
    {
        var selectedObject = _detector.SelectedItem is DetectorChoice choice
            ? _documentService.GetDocument().Objects.SingleOrDefault(o => o.Id == choice.Id)?.Parameters : null;
        var polar = selectedObject is DetectorRectangleParameters { Polar: not null };
        var volume = selectedObject as Application.Contracts.DetectorVolumeParameters;
        var old = _reloadingChoices; _reloadingChoices = true;
        try
        {
            var previous = _space.SelectedItem;
            _sliceLabel.IsVisible = _slice.IsVisible = volume is not null;
            _slice.Maximum = volume?.Volume.PixelsZ ?? 0;
            var choices = volume is not null ? new[] { NonSequentialDetectorSpace.Position }
                : polar ? new[] { NonSequentialDetectorSpace.Angle }
                : new[] { NonSequentialDetectorSpace.Position, NonSequentialDetectorSpace.Angle };
            _space.ItemsSource = choices;
            _space.SelectedItem = previous is NonSequentialDetectorSpace selected && choices.Contains(selected) ? selected : choices[0];
            UpdateDataTypeChoices();
        }
        finally { _reloadingChoices = old; }
    }

    private void InvalidateSelection()
    {
        if (_reloadingChoices || _disposed) return;
        _selectionVersion++; _refreshCancellation?.Cancel();
        _lastView = null; _displayFrame = null;
        _trueColor.IsVisible = false;
        _plot.Series = Array.Empty<AnalysisSeriesDto>(); _profilePlot.Series = Array.Empty<AnalysisSeriesDto>();
        _statistics.Text = "选择已改变，请刷新结果。";
        UpdateFieldControls();
    }
    private void UpdateFieldControls()
    {
        var psf = _detector.SelectedItem is DetectorChoice selectedDetector
            ? (_documentService.GetDocument().Objects.SingleOrDefault(o => o.Id == selectedDetector.Id)?.Parameters as DetectorRectangleParameters)?.PsfWavelengthNumber ?? 0 : 0;
        var components = psf > 0 ? new[] { Core.NonSequential.NonSequentialFieldComponent.Scalar }
            : new[] { Core.NonSequential.NonSequentialFieldComponent.X, Core.NonSequential.NonSequentialFieldComponent.Y, Core.NonSequential.NonSequentialFieldComponent.Z };
        if (!_fieldComponent.Items.Cast<Core.NonSequential.NonSequentialFieldComponent>().SequenceEqual(components))
        {
            var current = _fieldComponent.SelectedItem;
            _fieldComponent.ItemsSource = components;
            _fieldComponent.SelectedItem = current is Core.NonSequential.NonSequentialFieldComponent c && components.Contains(c) ? c : components[0];
        }
        var type = _dataType.SelectedItem is NonSequentialDetectorDataType t ? t : NonSequentialDetectorDataType.IncoherentIrradiance;
        var field = type is NonSequentialDetectorDataType.FieldReal or NonSequentialDetectorDataType.FieldImaginary
            or NonSequentialDetectorDataType.FieldMagnitude or NonSequentialDetectorDataType.FieldPhase;
        ControlAvailability.Set(_coherenceGroup, field, "复振幅/相位需要选择一个相干组。");
        ControlAvailability.Set(_coherentMode, field && psf == 0, "两个互不相干的 Jones 模态不能相加为一个相位。");
        if (psf > 0 && _coherentMode.SelectedIndex != 0) _coherentMode.SelectedIndex = 0;
        ControlAvailability.Set(_fieldComponent, field, "分量使用探测器的局部 X/Y/Z 轴。");
        if (field && (_wavelength.SelectedItem as WavelengthChoice)?.Number == 0 && _wavelength.ItemCount > 1) _wavelength.SelectedIndex = 1;
        if (field && psf > 0 && (_wavelength.SelectedItem as WavelengthChoice)?.Number != psf)
            _wavelength.SelectedItem = _wavelength.Items.Cast<WavelengthChoice>().FirstOrDefault(w => w.Number == psf);
        var domain = NonSequentialDetectorDisplay.Domain(type);
        var choices = domain == DetectorDisplayDomain.Phase ? new[] { DetectorDisplayNormalization.Absolute }
            : domain == DetectorDisplayDomain.Signed ? new[] { DetectorDisplayNormalization.Absolute, DetectorDisplayNormalization.Peak }
            : Enum.GetValues<DetectorDisplayNormalization>();
        var selected = _normalization.SelectedItem is DetectorDisplayNormalization n && choices.Contains(n) ? n : DetectorDisplayNormalization.Absolute;
        _normalization.ItemsSource = choices; _normalization.SelectedItem = selected;
        ControlAvailability.Set(_normalization, domain != DetectorDisplayDomain.Phase, "相位保留原始角度，不进行强度归一化。");
        ControlAvailability.Set(_smoothing, domain != DetectorDisplayDomain.Phase, "包裹相位不能跨越 ±180° 做线性平滑。");
        ControlAvailability.Set(_logarithmic, domain == DetectorDisplayDomain.Scalar, "相位和有符号分量不使用对数显示。");
        if (domain != DetectorDisplayDomain.Scalar) _logarithmic.IsChecked = false;
        if (domain == DetectorDisplayDomain.Phase) _smoothing.Value = 0;
    }

    private void UpdateDataTypeChoices()
    {
        var selected = _dataType.SelectedItem is NonSequentialDetectorDataType value ? value : (NonSequentialDetectorDataType?)null;
        var angle = _space.SelectedItem is NonSequentialDetectorSpace.Angle;
        var choices = _slice.IsVisible ? new[] { NonSequentialDetectorDataType.PixelPower, NonSequentialDetectorDataType.VolumeAbsorption, NonSequentialDetectorDataType.HitCount }
            : angle
            ? new[]
            {
                NonSequentialDetectorDataType.PixelPower,
                NonSequentialDetectorDataType.RadiantIntensity,
                NonSequentialDetectorDataType.HitCount
            }
            : new[]
            {
                NonSequentialDetectorDataType.PixelPower,
                NonSequentialDetectorDataType.IncoherentIrradiance,
                NonSequentialDetectorDataType.HitCount,
                NonSequentialDetectorDataType.CoherentPower,
                NonSequentialDetectorDataType.RawCoherentPower,
                NonSequentialDetectorDataType.StokesI,
                NonSequentialDetectorDataType.StokesQ,
                NonSequentialDetectorDataType.StokesU,
                NonSequentialDetectorDataType.StokesV,
                NonSequentialDetectorDataType.LongitudinalPower,
                NonSequentialDetectorDataType.FieldReal, NonSequentialDetectorDataType.FieldImaginary,
                NonSequentialDetectorDataType.FieldMagnitude, NonSequentialDetectorDataType.FieldPhase
            };
        _dataType.ItemsSource = choices;
        _dataType.SelectedItem = selected is { } current && choices.Contains(current)
            ? current
            : _slice.IsVisible ? NonSequentialDetectorDataType.PixelPower : angle
                ? NonSequentialDetectorDataType.RadiantIntensity
                : NonSequentialDetectorDataType.IncoherentIrradiance;
    }

    internal async Task RefreshViewAsync()
    {
        try
        {
            ReloadChoices();
            if (_detector.SelectedItem is not DetectorChoice detector)
            {
                _statistics.Text = "场景没有启用的矩形探测器。";
                _plot.Series = Array.Empty<AnalysisSeriesDto>();
                return;
            }
            _refreshCancellation?.Cancel();
            _refreshCancellation?.Dispose();
            _refreshCancellation = new CancellationTokenSource();
            var cancellationToken = _refreshCancellation.Token;
            var selectionVersion = _selectionVersion;
            _lastView = null; _displayFrame = null;
            _statistics.Text = "正在重建探测器结果…";
            var request = new NonSequentialDetectorViewRequestDto(
                detector.Id,
                (NonSequentialDetectorSpace)(_space.SelectedItem ?? NonSequentialDetectorSpace.Position),
                (NonSequentialDetectorDataType)(_dataType.SelectedItem ?? NonSequentialDetectorDataType.IncoherentIrradiance),
                (_wavelength.SelectedItem as WavelengthChoice)?.Number ?? 0,
                string.IsNullOrWhiteSpace(_filter.Text) ? null : _filter.Text,
                CoherenceGroup: (_coherenceGroup.SelectedItem as CoherenceChoice)?.Id,
                CoherentMode: _coherentMode.SelectedIndex,
                FieldComponent: (Core.NonSequential.NonSequentialFieldComponent)(_fieldComponent.SelectedItem ?? Core.NonSequential.NonSequentialFieldComponent.X))
                { VolumeSlice = _slice.IsVisible ? (int)(_slice.Value ?? 0) : 0 };
            var view = await Task.Run(
                () => _service.GetDetectorView(request, cancellationToken),
                cancellationToken);
            if (_disposed || cancellationToken.IsCancellationRequested || selectionVersion != _selectionVersion) return;
            _lastView = view;
            UpdateInspectionBounds();
            RenderView(view);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _statistics.Text = $"探测器结果不可用：{exception.Message}";
            _lastView = null; _displayFrame = null;
            _trueColor.IsVisible = false;
            _plot.Series = Array.Empty<AnalysisSeriesDto>();
            _profilePlot.Series = Array.Empty<AnalysisSeriesDto>();
        }
    }

    private void RenderLastView()
    {
        if (_lastView is null || _disposed)
        {
            return;
        }

        try
        {
            RenderView(_lastView);
        }
        catch (Exception exception) when (exception is ArgumentException or OverflowException)
        {
            _statistics.Text = $"探测器显示设置无效：{exception.Message}";
        }
    }

    private void RenderView(NonSequentialDetectorViewDto view)
    {
        _trueColor.IsVisible = view.Rgb is not null;
        var trueColor = view.Rgb is not null && _trueColor.IsChecked == true;
        const string colorReason = "真彩色使用实际光谱与统一曝光。关闭真彩色可调整标量显示。";
        var domain = NonSequentialDetectorDisplay.Domain(view.DataType);
        ControlAvailability.Set(_colorMap, !trueColor, colorReason);
        ControlAvailability.Set(_normalization, !trueColor && domain != DetectorDisplayDomain.Phase,
            trueColor ? colorReason : "相位保留原始角度，不进行强度归一化。");
        ControlAvailability.Set(_smoothing, !trueColor && domain != DetectorDisplayDomain.Phase,
            trueColor ? colorReason : "包裹相位不能跨越 ±180° 做线性平滑。");
        ControlAvailability.Set(_autoRange, !trueColor, colorReason);
        ControlAvailability.Set(_logarithmic, !trueColor && NonSequentialDetectorDisplay.Domain(view.DataType) == DetectorDisplayDomain.Scalar,
            trueColor ? colorReason : "相位和有符号分量不使用对数显示。");
        var rangeReason = trueColor ? colorReason : "自动显示范围";
        ControlAvailability.Set(_rangeMinimum, !trueColor && _autoRange.IsChecked != true, rangeReason);
        ControlAvailability.Set(_rangeMaximum, !trueColor && _autoRange.IsChecked != true, rangeReason);
        double? manualMinimum = trueColor || _autoRange.IsChecked == true
            ? null
            : _rangeMinimum.Value is { } minimum ? decimal.ToDouble(minimum) : 0;
        double? manualMaximum = trueColor || _autoRange.IsChecked == true
            ? null
            : _rangeMaximum.Value is { } maximum ? decimal.ToDouble(maximum) : 1;
        var normalization = !trueColor && _normalization.SelectedItem is DetectorDisplayNormalization selectedNormalization
            ? selectedNormalization
            : DetectorDisplayNormalization.Absolute;
        var display = NonSequentialDetectorDisplay.Transform(
            view.Values,
            view.PixelsX,
            view.PixelsY,
            view.ValueUnit,
            normalization,
            !trueColor && _smoothing.Value is { } smoothing ? decimal.ToInt32(smoothing) : 0,
            !trueColor && _logarithmic.IsChecked == true,
            manualMinimum,
            manualMaximum, NonSequentialDetectorDisplay.Domain(view.DataType));
        _displayFrame = display;

        var points = new AnalysisPointDto[view.PixelsX * view.PixelsY];
        for (var y = 0; y < view.PixelsY; y++)
        {
            for (var x = 0; x < view.PixelsX; x++)
            {
                var index = y * view.PixelsX + x;
                points[index] = new AnalysisPointDto(
                    view.XCoordinate(x),
                    view.YCoordinate(y),
                    Value: display.Values[index],
                    Red: trueColor ? view.Rgb![3 * index] : null,
                    Green: trueColor ? view.Rgb![3 * index + 1] : null,
                    Blue: trueColor ? view.Rgb![3 * index + 2] : null);
            }
        }

        var angle = view.Space == NonSequentialDetectorSpace.Angle;
        var dataType = view.DataType;
        var transformed = !trueColor && (normalization != DetectorDisplayNormalization.Absolute
            || _logarithmic.IsChecked == true);
        var (valueQuantity, valueUnit) = NonSequentialDetectorDisplay.ValueAxis(dataType, transformed);
        var dataLabel = dataType >= NonSequentialDetectorDataType.CoherentPower ? UiLocalization.Text(NonSequentialDetectorDisplay.DataLabel(dataType)) : "";
        var valueLabel = dataLabel.Length > 0 ? dataLabel + (transformed ? $"（{display.ValueUnit}）" : "") : display.ValueUnit;
        var axisQuantity = angle ? AnalysisAxisQuantity.IncidentAngle : AnalysisAxisQuantity.Coordinate;
        var axisUnit = angle ? AnalysisAxisUnit.Degree : AnalysisAxisUnit.Millimeter;
        _plot.UseSeriesColorMap = _colorMap.SelectedItem is AnalysisColorMap;
        var series = new AnalysisSeriesDto(
            view.PolarGrid ? UiLocalization.Text("极角 (°)") : $"X ({view.XUnit})",
            view.PolarGrid ? UiLocalization.Text("方位角 (°)") : $"Y ({view.YUnit})",
            points,
            trueColor ? AnalysisSeriesKind.Raster : AnalysisSeriesKind.Heatmap,
            view.DetectorName,
            ValueLabel: valueLabel,
            ColorMap: _colorMap.SelectedItem is AnalysisColorMap colorMap
                ? colorMap
                : AnalysisColorMap.Inferno,
            ValueMinimum: display.ValueMinimum,
            ValueMaximum: display.ValueMaximum,
            XQuantity: axisQuantity,
            XUnit: axisUnit,
            YQuantity: axisQuantity,
            YUnit: axisUnit,
            ValueQuantity: valueQuantity,
            ValueUnit: valueUnit);
        var fieldLabel = view.FieldSelection is { } f ? UiLocalization.Format(" · λ{0} / {1} / 模态 {2} / {3}",
            f.WavelengthNumber, f.CoherenceGroup, f.Mode + 1,
            f.Component == Core.NonSequential.NonSequentialFieldComponent.Scalar ? UiLocalization.Text("标量") : f.Component.ToString()) : "";
        _plot.PlotOptions = new AnalysisPlotOptionsDto(
            UiLocalization.Format("探测器：{0}{1}{2}", view.DetectorName, dataLabel.Length > 0 ? " · " + UiLocalization.Text(dataLabel) : "", fieldLabel),
            EqualAspect: true,
            XMinimum: view.XMinimum,
            XMaximum: view.XMaximum,
            YMinimum: view.YMinimum,
            YMaximum: view.YMaximum,
            DefaultSquareViewport: true);
        _plot.Series = new[] { series };

        var profileAxis = _profileAxis.SelectedItem is DetectorProfileAxis selectedAxis
            ? selectedAxis
            : DetectorProfileAxis.X;
        var profileIndex = _profileIndex.Value is { } selectedIndex
            ? decimal.ToInt32(selectedIndex)
            : 0;
        var profile = NonSequentialDetectorDisplay.Profile(
            view,
            display.Values,
            profileAxis,
            profileIndex);
        _profilePlot.PlotOptions = new AnalysisPlotOptionsDto(
            profileAxis == DetectorProfileAxis.X
                ? UiLocalization.Format("X 剖面，行 {0}", profileIndex)
                : UiLocalization.Format("Y 剖面，列 {0}", profileIndex),
            XMinimum: profileAxis == DetectorProfileAxis.X ? view.XMinimum : view.YMinimum,
            XMaximum: profileAxis == DetectorProfileAxis.X ? view.XMaximum : view.YMaximum,
            YMinimum: display.ValueMinimum,
            YMaximum: display.ValueMaximum);
        _profilePlot.Series = new[]
        {
            new AnalysisSeriesDto(
                view.PolarGrid ? UiLocalization.Text(profileAxis == DetectorProfileAxis.X ? "极角 (°)" : "方位角 (°)")
                    : profileAxis == DetectorProfileAxis.X ? $"X ({view.XUnit})" : $"Y ({view.YUnit})",
                valueLabel,
                profile,
                AnalysisSeriesKind.Line,
                UiLocalization.Text("剖面"),
                XQuantity: axisQuantity,
                XUnit: axisUnit,
                YQuantity: valueQuantity,
                YUnit: valueUnit)
        };

        var stats = view.Statistics;
        var validLabel = view.ValidPixels is { } valid ? UiLocalization.Format(" · 有效像素 {0}/{1}", valid.Count(v => v), valid.Count) : "";
        var fieldNote = view.FieldSelection is { Kind: Core.NonSequential.NonSequentialFieldViewKind.PhaseDegrees }
            ? UiLocalization.Text("包裹相位（−180°…180°）；零幅值/数值抵消处留空。")
            : view.FieldSelection is not null ? UiLocalization.Text("原始射线复幅和（√W，随采样变化），不是 V/m 电场。") : "";
        var peak = view.ValidPixels is { } mask && !mask.Any(v => v) ? UiLocalization.Text("数据峰值无定义")
            : UiLocalization.Format("数据峰值 {0} {1}", stats.PeakValue.ToString("G6"), view.ValueUnit);
        var statisticsLabel = view.Mirroring != Core.NonSequential.NonSequentialDetectorMirroring.None
            ? UiLocalization.Format("镜像探测器统计（{0}）：", UiLocalization.Text(NonSequentialDetectorDisplay.MirroringLabel(view.Mirroring)))
            : UiLocalization.Text(fieldNote.Length > 0 ? "\n全部匹配路径的非相干统计：" : "原始物理统计：");
        _statistics.Text = UiLocalization.Format("{0}{1}{2}{3}总功率 {4} W · 命中 {5} · {6} · 质心 ({7}, {8}) {9} · RMS ({10}, {11}) {12} · 均匀度 {13}{14}",
            fieldNote, fieldLabel, validLabel, statisticsLabel,
            stats.TotalPowerWatts.ToString("G6"), stats.TotalHits.ToString("N0"), peak,
            stats.CentroidX.ToString("G5"), stats.CentroidY.ToString("G5"), view.XUnit,
            stats.RmsX.ToString("G5"), stats.RmsY.ToString("G5"), view.XUnit, stats.Uniformity.ToString("P2"),
            view.IsStale ? UiLocalization.Text(" · 结果已过期") : string.Empty);
        UpdateCursorValue();
    }

    private void UpdateInspectionBounds()
    {
        if (_lastView is null)
        {
            return;
        }

        _cursorX.Maximum = Math.Max(0, _lastView.PixelsX - 1);
        _cursorY.Maximum = Math.Max(0, _lastView.PixelsY - 1);
        _profileIndex.Maximum = _profileAxis.SelectedItem is DetectorProfileAxis.Y
            ? Math.Max(0, _lastView.PixelsX - 1)
            : Math.Max(0, _lastView.PixelsY - 1);
    }

    private void UpdateCursorValue()
    {
        if (_lastView is null || _displayFrame is null)
        {
            _cursorValue.Text = string.Empty;
            return;
        }

        var x = Math.Clamp(
            _cursorX.Value is { } xValue ? decimal.ToInt32(xValue) : 0,
            0,
            _lastView.PixelsX - 1);
        var y = Math.Clamp(
            _cursorY.Value is { } yValue ? decimal.ToInt32(yValue) : 0,
            0,
            _lastView.PixelsY - 1);
        var value = _displayFrame.Values[(y * _lastView.PixelsX) + x];
        _cursorValue.Text = $"像素 ({x}, {y}) = {(double.IsFinite(value) ? value.ToString("G7", CultureInfo.InvariantCulture) : "无数据")} {_displayFrame.ValueUnit}";
    }

    private async Task ExportCsvAsync()
    {
        if (_lastView is null) return;
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            _statistics.Text = "当前工作区无法访问文件保存功能。";
            return;
        }

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出探测器数据",
            SuggestedFileName = "detector.csv",
            DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType("CSV 数据") { Patterns = new[] { "*.csv" } } }
        });
        if (file is null) return;
        await BoundedApplicationFile.WriteAllTextAtomicAsync(
            file.Path.LocalPath,
            NonSequentialDetectorDisplay.ExportCsv(_lastView),
            BoundedApplicationFile.MaximumExportBytes,
            "Non-sequential ray database export");
    }

    private async Task ExportPngAsync()
    {
        if (_lastView is null || _plot.Bounds.Width <= 0 || _plot.Bounds.Height <= 0)
        {
            _statistics.Text = "当前没有可导出的探测器图像。";
            return;
        }

        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            _statistics.Text = "当前工作区无法访问文件保存功能。";
            return;
        }

        try
        {
            using var bitmap = ExportImageFrame.CaptureConfigured(_plot, this);
            var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出探测器图像",
                SuggestedFileName = "detector.png",
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG 图像") { Patterns = new[] { "*.png" } } }
            });
            if (file is null) return;
            AnalysisPanel.SavePlotImage(bitmap, file.Path.LocalPath);
            _statistics.Text = $"探测器 PNG 已导出：{file.Path.LocalPath}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            _statistics.Text = "探测器图片导出失败：" + error.Message;
        }
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Margin = new Avalonia.Thickness(10, 0, 4, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    private void SetAutomationNames()
    {
        AutomationProperties.SetName(_detector, "探测器");
        AutomationProperties.SetName(_space, "探测器坐标空间");
        AutomationProperties.SetName(_dataType, "探测器数据类型");
        AutomationProperties.SetName(_slice, "Z 层（0 为全部）");
        AutomationProperties.SetAutomationId(_slice, "nsc-detector-volume-layer");
        AutomationProperties.SetName(_wavelength, "探测器波长");
        AutomationProperties.SetName(_coherenceGroup, "探测器相干组");
        AutomationProperties.SetName(_coherentMode, "探测器偏振模态");
        AutomationProperties.SetName(_fieldComponent, "探测器复场分量");
        AutomationProperties.SetName(_filter, "探测器路径筛选");
        AutomationProperties.SetName(_logarithmic, "对数显示");
        AutomationProperties.SetName(_trueColor, "真彩色");
        AutomationProperties.SetAutomationId(_trueColor, "nsc-detector-true-color");
        AutomationProperties.SetName(_colorMap, "热图颜色表");
        AutomationProperties.SetName(_normalization, "显示归一化");
        AutomationProperties.SetName(_smoothing, "平滑半径");
        AutomationProperties.SetName(_autoRange, "自动显示范围");
        AutomationProperties.SetName(_rangeMinimum, "显示范围最小值");
        AutomationProperties.SetName(_rangeMaximum, "显示范围最大值");
        AutomationProperties.SetName(_profileAxis, "剖面方向");
        AutomationProperties.SetName(_profileIndex, "剖面行列索引");
        AutomationProperties.SetName(_cursorX, "像素X索引");
        AutomationProperties.SetName(_cursorY, "像素Y索引");
        AutomationProperties.SetName(_plot, "非序列探测器热图");
        AutomationProperties.SetName(_profilePlot, "非序列探测器剖面图");
    }
    private sealed record CoherenceChoice(string? Id, string Label) { public override string ToString() => Label; }

    private static Control Dock(Control control, Avalonia.Controls.Dock side)
    {
        control.Margin = new Avalonia.Thickness(0, 0, 0, 8);
        DockPanel.SetDock(control, side);
        return control;
    }

    private sealed record DetectorChoice(Guid Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record WavelengthChoice(int Number, string Label)
    {
        public override string ToString() => Label;
    }
}
