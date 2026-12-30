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

internal sealed partial class NonSequentialTraceControlWindow : Window
{
    private readonly INonSequentialAnalysisService _service;
    private readonly INonSequentialDocumentService _documentService;
    private static readonly Avalonia.Controls.Templates.FuncDataTemplate<string> PauseIcon = LocalIconLabel.Template("circle-pause");
    private static readonly Avalonia.Controls.Templates.FuncDataTemplate<string> ResumeIcon = LocalIconLabel.Template("action-run");
    private readonly Button _pause = new() { ContentTemplate = PauseIcon, Content = "暂停", IsEnabled = false, Name = "nsc-trace-pause" };
    private readonly OperationStatusBar _progress = new("nsc-trace-progress", indicatorOnly: true) { IsVisible = false };
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly CheckBox _polarization = new() { Name = "nsc-trace-polarization", Content = "偏振追迹" };
    private readonly CheckBox _coherent = new() { Name = "nsc-trace-coherent", Content = "相干探测" };
    private readonly ComboBox _source = new() { Name = "nsc-trace-source", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _splitting = new()
    {
        Name = "nsc-trace-splitting",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        ItemsSource = Enum.GetValues<NonSequentialSplittingMode>()
    };
    private readonly CheckBox _saveDatabase = new() { Name = "nsc-trace-save-database", Content = "保存光线数据库" };
    private readonly RayDatabaseFiles _files;
    private readonly TextBox _path = new() { Name = "nsc-trace-path", PlaceholderText = "自动保存到光线数据库文件夹" };
    private readonly TextBox _filter = new() { Name = "nsc-trace-filter", PlaceholderText = "例如 SEQ(Q1,H3,R3,D8)" };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Name = "nsc-trace-status" };
    private readonly Button _clear = new() { ContentTemplate = LocalIconLabel.Template("detector-clear"), Content = "清空", Name = "nsc-trace-clear" };
    private readonly Button _append = new() { ContentTemplate = LocalIconLabel.Template("ray-path-analysis"), Content = "追加追迹", Name = "nsc-trace-append" };
    private readonly Button _start = new() { ContentTemplate = LocalIconLabel.Template("action-run"), Content = "清空并追迹", Name = "nsc-trace-start", Classes = { "accent" } };
    private readonly Button _close = new() { ContentTemplate = LocalIconLabel.Template("x"), Content = "关闭" };
    private readonly Button _cancel = new() { ContentTemplate = LocalIconLabel.Template("action-stop"), Content = "取消", Name = "nsc-trace-cancel" };
    private readonly StackPanel _fields = new() { Spacing = 8 };
    private readonly Grid _pathGrid = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
    private CancellationTokenSource? _cancellation;

    public NonSequentialTraceControlWindow(
        INonSequentialDocumentService documentService,
        INonSequentialAnalysisService service,
        RayDatabaseFiles? files = null)
    {
        _files = files ?? new RayDatabaseFiles();
        ToolTip.SetTip(_path, _files.Folder);
        _service = service;
        _documentService = documentService;
        var document = documentService.GetDocument();
        var physics = document.TraceSettings;
        UiLocalization.BindChoices<NonSequentialSplittingMode>(_splitting, mode => mode switch
        {
            NonSequentialSplittingMode.None => "无",
            NonSequentialSplittingMode.FullFresnel => "完整菲涅耳分裂",
            NonSequentialSplittingMode.SimpleStochastic => "简单随机分裂",
            _ => mode.ToString()
        });
        _splitting.SelectedItem = physics.SplitFresnelRays ? NonSequentialSplittingMode.FullFresnel : NonSequentialSplittingMode.None;
        _polarization.IsChecked = physics.UsePolarization;
        _coherent.IsChecked = physics.CoherentDetection;
        Title = "非序列追迹控制";
        Width = 480;
        MinWidth = 360;
        MinHeight = 240;
        MaxHeight = 600;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _source.ItemsSource = document.Objects
            .Where(item => item.Enabled && item.Parameters is SourceParameters)
            .Select(item => new SourceChoice(item.Id, $"{item.ObjectNumber} - {item.Name}"))
            .Prepend(new SourceChoice(null, "全部启用光源"))
            .ToArray();
        _source.SelectedIndex = 0;
        ToolTip.SetTip(_source, "光线数取自各光源的分析射线数，追迹限制和随机种子取自场景设置。");
        ToolTip.SetTip(_polarization, "偏振追迹（Jones / Stokes）");
        ToolTip.SetTip(_coherent, "相干探测（同波长、同相干组）");
        ToolTip.SetTip(_saveDatabase, "取消勾选只保留探测器结果。追加追迹、路径分析和相机分析需要光线数据库。");
        var browse = new Button { ContentTemplate = LocalIconLabel.Template("folder"), Content = "浏览…" };
        browse.Click += async (_, _) => await BrowseAsync();
        Grid.SetColumn(browse, 1);
        _pathGrid.Children.Add(_path);
        _pathGrid.Children.Add(browse);
        _saveDatabase.IsChecked = _service.GetCurrentSession() is not { HasRayDatabase: false };
        _saveDatabase.IsCheckedChanged += (_, _) => RefreshControls();

        _fields.Children.Add(Row("光源", _source));
        _fields.Children.Add(Row("分裂模式", _splitting));
        _fields.Children.Add(new WrapPanel
        {
            ItemSpacing = 20,
            LineSpacing = 4,
            Children = { _polarization, _coherent }
        });
        _fields.Children.Add(_saveDatabase);
        _fields.Children.Add(_pathGrid);
        var advanced = new Expander
        {
            Name = "nsc-trace-advanced",
            ContentTransition = null,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Avalonia.Thickness(8),
            Content = Row("路径筛选", _filter)
        };
        void UpdateHeader() => advanced.Header = UiLocalization.Text(
            string.IsNullOrWhiteSpace(_filter.Text) ? "高级设置" : "高级设置（已启用路径筛选）");
        UiLocalization.BindLanguage(advanced, UpdateHeader);
        _filter.TextChanged += (_, _) => UpdateHeader();
        AddConvergenceControls(advanced);
        _fields.Children.Add(advanced);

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
            _progress.Dispose();
        };
        _start.Click += async (_, _) => await RunAsync(_converge.IsChecked == true ? NonSequentialTraceCommand.Converge : NonSequentialTraceCommand.ClearAndTrace);
        _append.Click += async (_, _) => await RunAsync(NonSequentialTraceCommand.TraceOnly);
        _clear.Click += async (_, _) => await RunAsync(NonSequentialTraceCommand.ClearOnly);
        _cancel.Click += (_, _) => _cancellation?.Cancel();
        _close.Click += (_, _) => Close();

        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 6 };
        foreach (var button in new[] { _clear, _append, _start, _close, _pause, _cancel })
        {
            button.MinWidth = 74;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            commands.Children.Add(button);
        }
        var summary = new ScrollViewer
        {
            MaxHeight = 100,
            Content = _status,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        var footer = new StackPanel
        {
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 10, 0, 0),
            Children = { summary, _progress, commands }
        };
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(14),
            Children = { footer, new ScrollViewer { Content = _fields, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } }
        };
        RefreshControls();
        ThemeChrome.ApplyDialogDecoration(this);
        ShowSession();
    }

    private void RefreshControls()
    {
        var idle = _cancellation is null;
        var database = _saveDatabase.IsChecked == true;
        _fields.IsEnabled = idle;
        _pathGrid.IsVisible = database;
        _clear.IsVisible = _append.IsVisible = _start.IsVisible = _close.IsVisible = idle;
        _clear.IsEnabled = _start.IsEnabled = idle;
        _append.IsVisible = idle && _converge.IsChecked != true;
        _balance.IsEnabled = idle && _service.GetCurrentSession() is not null;
        _append.IsEnabled = idle && database && _service.GetCurrentSession()?.Convergence is null
            && _service.GetCurrentSession() is { HasRayDatabase: true, IsStale: false, TraceConfigurationFingerprint: not null };
        _pause.IsEnabled = _pause.IsVisible = _cancel.IsVisible = _progress.IsVisible = !idle;
        if (idle) _progress.MarkIdle("");
    }

    private async Task BrowseAsync()
    {
        var path = await _files.SaveAsync(StorageProvider, _documentService.GetDocument().Name);
        if (path is not null) _path.Text = path;
    }

    private async Task RunAsync(NonSequentialTraceCommand command)
    {
        if (_cancellation is not null) return;
        var saveDatabase = _saveDatabase.IsChecked == true;
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        if (command != NonSequentialTraceCommand.ClearOnly)
        {
            RefreshControls();
            _status.Text = UiLocalization.Text("正在追迹…");
            ToolTip.SetTip(_status, null);
            _progress.Start("", null);
            _progressTimer.Start();
        }
        try
        {
            if (command != NonSequentialTraceCommand.ClearOnly)
            {
                var current = _documentService.GetDocument().TraceSettings;
                var polarized = _polarization.IsChecked == true;
                var coherent = _coherent.IsChecked == true;
                if (current.UsePolarization != polarized || current.CoherentDetection != coherent)
                {
                    if (command == NonSequentialTraceCommand.TraceOnly)
                        throw new InvalidOperationException(UiLocalization.Text("偏振或相干设置已改变，请使用“清空并追迹”。"));
                    _documentService.UpdatePhysicsSettings(polarized, coherent);
                }
            }
            var convergence = command == NonSequentialTraceCommand.Converge
                ? new Core.NonSequential.ConvergenceOptions(Targets.ToArray(), (long)(_budget.Value ?? 0)) : null;
            var outputPath = !saveDatabase || command == NonSequentialTraceCommand.ClearOnly ? null
                : _files.ResolveOutput(_path.Text, _documentService.GetDocument().Name);
            var result = await _service.TraceAsync(new NonSequentialTraceRunRequestDto(
                saveDatabase ? NonSequentialTraceOutputMode.RayDatabase : NonSequentialTraceOutputMode.DetectorOnly,
                SourceObjectId: (_source.SelectedItem as SourceChoice)?.Id,
                AnalysisRays: true,
                PathFilterExpression: convergence is not null || string.IsNullOrWhiteSpace(_filter.Text) ? null : _filter.Text,
                RayDatabasePath: outputPath,
                Command: command,
                SplittingMode: (NonSequentialSplittingMode)_splitting.SelectedItem!, Convergence: convergence), cancellation.Token);
            if (command == NonSequentialTraceCommand.ClearOnly)
            {
                _status.Text = UiLocalization.Text("探测器和当前追迹结果已清空。");
                ToolTip.SetTip(_status, null);
            }
            else
            {
                ShowResult(result);
            }
        }
        catch (OperationCanceledException) { _status.Text = UiLocalization.Text("追迹已取消，上一份有效结果保持不变。"); }
        catch (Exception exception)
        {
            _status.Text = UiLocalization.Format("追迹失败：{0}", exception.Message);
        }
        finally
        {
            _progressTimer.Stop();
            _pause.ContentTemplate = PauseIcon;
            _pause.Content = UiLocalization.Text("暂停");
            _cancellation = null;
            cancellation.Dispose();
            RefreshControls();
        }
    }

    private void ShowResult(NonSequentialTraceRunResultDto result)
    {
        var state = UiLocalization.Text(result.SessionState == NonSequentialTraceSessionState.Warning ? "完成并有警告" : "完成");
        var elapsed = result.Elapsed.GetValueOrDefault();
        var duration = elapsed.TotalSeconds >= 1 ? $"{elapsed.TotalSeconds:0.###} s" : $"{elapsed.TotalMilliseconds:0.###} ms";
        var summary = UiLocalization.Format("{0} · 本次 {1:N0} 个分支 · {2}", state, result.TotalBranchCount, duration);
        if (result.Convergence is null && !string.IsNullOrWhiteSpace(_filter.Text))
            summary += UiLocalization.Format(" · 筛选命中 {0:N0}", result.MatchedBranchCount);
        var lines = new List<string>
        {
            summary,
            UiLocalization.Format("探测 {0:G6} W · 吸收 {1:G6} W · 逃逸 {2:G6} W",
                result.DetectorPowerWatts, result.AbsorbedPowerWatts, result.EscapedPowerWatts)
        };
        if (result.TruncatedPowerWatts > 0)
            lines[^1] += UiLocalization.Format(" · 截断 {0:G6} W", result.TruncatedPowerWatts);
        if (result.BsdfStatistics is { } stats)
            lines.Add(UiLocalization.Format("BSDF · {0:N0} 次采样 · 平均 |cosθ| {1:G5} · 反射 {2:G6} W · 透射 {3:G6} W",
                stats.SampleCount, stats.MeanCosine, stats.ReflectedPowerWatts, stats.TransmittedPowerWatts));
        if (result.RayDatabasePath is { } path)
        {
            lines.Add(UiLocalization.Format("已保存 {0}", Path.GetFileName(path)));
            ToolTip.SetTip(_status, UiLocalization.Format("{0} · {1:N0} 字节", path, result.RayDatabaseBytes));
        }
        else
        {
            lines.Add(UiLocalization.Text("仅探测器结果可用，未保存光路。"));
        }
        if (result.Convergence is { } report)
        {
            if (report.Converged) lines.Insert(0, report.StopReason);
            _checks.Text = Describe(report.History[^1], report.Targets);
        }
        if (result.Warnings is { Count: > 0 }) lines.AddRange(result.Warnings);
        _status.Text = string.Join("\n", lines);
    }

    private void UpdateTraceProgress()
    {
        if (_service.GetTraceProgress() is not { } progress) return;
        _pause.ContentTemplate = progress.IsPaused ? ResumeIcon : PauseIcon;
        _pause.Content = UiLocalization.Text(progress.IsPaused ? "继续" : "暂停");
        if (progress.Check is { } check && check.Estimates.Count == Targets.Count) _checks.Text = Describe(check, Targets);
        _progress.ReportProgress(progress.LaunchedRays, progress.TotalSourceRays, "");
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
        if (session?.Convergence is { } report)
            _status.Text += " · " + UiLocalization.Text(report.StopReason);
    }

    private static Control Row(string label, Control editor)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), ColumnSpacing = 8 };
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
    private readonly RayDatabaseFiles _files;
    private string _path = string.Empty;
    private readonly DockPanel _results;
    private readonly StackPanel _empty;
    private readonly TextBlock _emptyMessage = new() { Name = "nsc-database-empty", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBox _filter = new() { PlaceholderText = "Q/H/R/S/B/T/D/M/W、A/E/X、! & |、SEQ(...)" };
    private readonly TextBlock _header = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private NonSequentialRayDatabaseDto? _inspected;
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true };
    private readonly DataGrid _branchGrid = new() { AutoGenerateColumns = false, IsReadOnly = true, Name = "nsc-branch-grid" };
    private readonly TextBox _page = new() { Text = "1", Width = 64 };
    private readonly TextBox _branchId = new() { PlaceholderText = "分支 ID", Width = 100, Name = "nsc-branch-id" };
    private readonly WrapPanel _pageBar;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _pageCancellation;
    private bool _closed;
    private int _loadGeneration;
    private int _pageGeneration;

    public NonSequentialRayDatabaseWindow(
        INonSequentialAnalysisService service,
        string? path = null,
        bool showPathAnalysis = false,
        INonSequentialDocumentService? documentService = null,
        RayDatabaseFiles? files = null)
    {
        _service = service;
        _files = files ?? new RayDatabaseFiles();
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
        var apply = new Button { ContentTemplate = LocalIconLabel.Template("action-search"), Content = "应用筛选" };
        apply.Click += async (_, _) => await LoadAsync(_path);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { _filter, apply } };
        Grid.SetColumn(apply, 1);
        _branchGrid.Columns.Add(Column("分支", nameof(BranchRow.Id), 75));
        _branchGrid.Columns.Add(Column("父分支", nameof(BranchRow.ParentId), 75));
        _branchGrid.Columns.Add(Column("层级", nameof(BranchRow.Level), 55));
        _branchGrid.Columns.Add(Column("终止", nameof(BranchRow.Termination), 120));
        _branchGrid.Columns.Add(Column("波长 (nm)", nameof(BranchRow.Wavelength), 100));
        _branchGrid.Columns.Add(Column("功率 (W)", nameof(BranchRow.Power), 100));
        _branchGrid.Columns.Add(Column("逐段对象/交互", nameof(BranchRow.Segments), 600));
        var previous = new Button { ContentTemplate = LocalIconLabel.Template("action-previous"), Content = "上一页" };
        previous.Click += (_, _) => ChangePage(-1);
        var next = new Button { ContentTemplate = LocalIconLabel.Template("action-next"), Content = "下一页" };
        next.Click += (_, _) => ChangePage(1);
        var locate = new Button { ContentTemplate = LocalIconLabel.Template("action-search"), Content = "定位分支", Name = "nsc-branch-locate" };
        locate.Click += async (_, _) => await LocateBranchAsync();
        var parent = new Button { ContentTemplate = LocalIconLabel.Template("action-move-up"), Content = "父分支", Name = "nsc-branch-parent" };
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
        var pageBar = _pageBar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 4,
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
        var open = new Button { ContentTemplate = LocalIconLabel.Template("file-open"), Name = "nsc-database-open", Content = "打开其他文件…" };
        open.Click += async (_, _) =>
        {
            var selected = await _files.OpenAsync(StorageProvider);
            if (!_closed && selected is not null) await LoadAsync(selected, reset: true);
        };
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        Grid.SetColumn(open, 1);
        toolbar.Children.Add(_header);
        toolbar.Children.Add(open);
        _results = new DockPanel { Children = { Dock(top, Avalonia.Controls.Dock.Top), tabs }, IsVisible = false };
        var location = UiLocalization.Preserve(new SelectableTextBlock
        {
            Text = _files.Folder,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        });
        _empty = new StackPanel
        {
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 520,
            Spacing = 12,
            Children = { _emptyMessage, new TextBlock { Text = "默认文件夹" }, location }
        };
        if (documentService is not null)
        {
            var trace = new Button { ContentTemplate = LocalIconLabel.Template("trace-control"), Name = "nsc-database-trace", Content = "追迹控制", Classes = { "accent" } };
            trace.Click += async (_, _) =>
            {
                await new NonSequentialTraceControlWindow(documentService, _service, _files).ShowDialog(this);
                if (!_closed) await LoadAsync(null, reset: true);
            };
            _empty.Children.Add(trace);
        }
        Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(12),
            Children = { Dock(toolbar, Avalonia.Controls.Dock.Top), new Grid { Children = { _results, _empty } } }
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
        InitialLoad = LoadAsync(path, reset: true);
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

    private async Task LoadAsync(string? path, bool reset = false)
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
            _empty.IsVisible = false;
            ToolTip.SetTip(_header, null);
            _header.Text = UiLocalization.Text("正在读取光线数据库…");
            var automatic = path is null;
            var session = automatic ? _service.GetCurrentSession() : null;
            if (reset)
            {
                ResetPower();
                _results.IsVisible = false;
                _page.Text = "1";
                _branchId.Text = "";
                _powerId.Text = "1";
                _filter.Text = session is { IsStale: false, HasRayDatabase: true } ? session.FilterExpression : null;
            }
            if (session is { IsStale: false, HasRayDatabase: false })
            {
                ShowEmpty("本次只保留了探测器结果。请勾选“保存光线数据库”后重新追迹。");
                return;
            }
            if (session is { IsStale: false, HasRayDatabase: true }) path = session.RayDatabasePath;
            var filter = _filter.Text;
            var token = cancellation.Token;
            var database = await Task.Run(() => path is null
                ? _service.InspectLatestRayDatabase(_files.Folder, token)
                : _service.InspectRayDatabase(path, filter, token), token);
            if (_closed || token.IsCancellationRequested || generation != _loadGeneration) return;
            if (automatic && _service.GetCurrentSession()?.Id != session?.Id)
            {
                await LoadAsync(null, reset: true);
                return;
            }
            if (database is null || (automatic && database.IsStale))
            {
                ShowEmpty("当前场景没有可用的光线数据库。请先运行追迹，或打开其他文件。");
                return;
            }
            _path = database.Path;
            _service.SelectRayDatabase(_path, filter);
            _results.IsVisible = true;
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
            _header.Text = UiLocalization.Format("数据库读取失败：{0}", exception.Message);
            if (reset)
            {
                _emptyMessage.Text = UiLocalization.Text("请选择其他光线数据库，或重新追迹。");
                _empty.IsVisible = true;
            }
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

    private void ShowEmpty(string message)
    {
        _header.Text = UiLocalization.Text("光线数据库");
        _emptyMessage.Text = UiLocalization.Text(message);
        _results.IsVisible = false;
        _empty.IsVisible = true;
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

internal sealed partial class NonSequentialDetectorViewerPanel : UserControl, IDisposable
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
    private string _cursorValue = "";
    private string _statistics = "";
    private string _documentName = "";
    private readonly AnalysisPlotControl _plot = new() { SampledHeatmap = true };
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
        INonSequentialAnalysisService service,
        IOpticalDocumentService? documents = null)
    {
        _documentService = documentService;
        _service = service;
        _documents = documents;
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
        _filter.TextChanging += (_, _) => InvalidateSelection();
        UpdateFieldControls();
        Content = BuildViewer();
        _defaults = _applied = ReadSettings();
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
        _cursorX.ValueChanged += (_, _) => InspectPixel();
        _cursorY.ValueChanged += (_, _) => InspectPixel();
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
        ClearPaths();
        _applyTimer.Stop();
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
                if (session is { IsStale: true } && _session?.Id == session.Id && _lastView is { } previous &&
                    SelectedDatabase is null && _documentService.GetDocument().Objects.Any(o => o.Id == previous.DetectorId))
                {
                    _refreshCancellation?.Cancel();
                    ResetRegion();
                    _session = session;
                    _lastView = previous with { IsStale = true };
                    ShowNotice(UiLocalization.Text("结果已过期"));
                    RenderView(_lastView);
                    return;
                }
                if (EditingManually && ReadSettings() != _applied)
                {
                    _refreshCancellation?.Cancel();
                    ClearResult(UiLocalization.Text("选择已改变，请刷新结果。"));
                }
                else _ = RefreshViewAsync();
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
            _documentName = document.Name;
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
        _reloadingChoices = true;
        try { UpdateFieldControls(); }
        finally { _reloadingChoices = false; }
        if (EditingManually) return;
        _selectionVersion++;
        _refreshCancellation?.Cancel();
        ClearResult(UiLocalization.Text("正在重建探测器结果…"), loading: true);
        _applyTimer.Stop();
        _applyTimer.Start();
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
        if (_disposed) return;
        _applyTimer.Stop();
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _refreshCancellation = new CancellationTokenSource();
        var cancellationToken = _refreshCancellation.Token;
        var selectionVersion = ++_selectionVersion;
        try
        {
            ReloadChoices();
            UpdateDetectorSpace();
            _reloadingChoices = true;
            try { UpdateFieldControls(); }
            finally { _reloadingChoices = false; }
            UpdateDatabase();
            _applied = ReadSettings();
            if (_detector.SelectedItem is not DetectorChoice detector)
            {
                ClearResult(UiLocalization.Text("没有可用的探测器。"));
                return;
            }
            ClearResult(UiLocalization.Text("正在重建探测器结果…"), loading: true);
            var request = new NonSequentialDetectorViewRequestDto(
                detector.Id,
                (NonSequentialDetectorSpace)(_space.SelectedItem ?? NonSequentialDetectorSpace.Position),
                (NonSequentialDetectorDataType)(_dataType.SelectedItem ?? NonSequentialDetectorDataType.IncoherentIrradiance),
                (_wavelength.SelectedItem as WavelengthChoice)?.Number ?? 0,
                string.IsNullOrWhiteSpace(_filter.Text) ? null : _filter.Text,
                RayDatabasePath: SelectedDatabase,
                CoherenceGroup: (_coherenceGroup.SelectedItem as CoherenceChoice)?.Id,
                CoherentMode: _coherentMode.SelectedIndex,
                FieldComponent: (Core.NonSequential.NonSequentialFieldComponent)(_fieldComponent.SelectedItem ?? Core.NonSequential.NonSequentialFieldComponent.X))
            { VolumeSlice = _slice.IsVisible ? (int)(_slice.Value ?? 0) : 0 };
            var view = await Task.Run(
                () => _service.GetDetectorView(request, cancellationToken),
                cancellationToken);
            if (_disposed || cancellationToken.IsCancellationRequested || selectionVersion != _selectionVersion) return;
            if (EditingManually && ReadSettings() != _applied)
            {
                ClearResult(UiLocalization.Text("选择已改变，请刷新结果。"));
                return;
            }
            _regionRequest = view.RegionRequest ?? request;
            _lastView = view;
            UpdateInspectionBounds();
            RenderView(view);
            if (_regions.IsChecked == true && Shape == Core.NonSequential.DetectorRegionShape.Entire)
                ShowRegionPower();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (_disposed || cancellationToken.IsCancellationRequested || selectionVersion != _selectionVersion) return;
            ClearResult(_session is null && SelectedDatabase is null
                ? UiLocalization.Text("请先运行光线追迹，再查看探测器结果。")
                : UiLocalization.Format("探测器结果不可用：{0}", UiLocalization.Text(exception.Message)));
        }
    }

    private void RenderLastView()
    {
        if (_lastView is null || _disposed || _reloadingChoices || EditingManually)
        {
            return;
        }

        try
        {
            RenderView(_lastView);
        }
        catch (Exception exception) when (exception is ArgumentException or OverflowException)
        {
            ShowNotice(UiLocalization.Format("探测器显示设置无效：{0}", UiLocalization.Text(exception.Message)));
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
            DefaultSquareViewport: true, GridOpacity: 0, ShowHorizontalZeroLine: false, ShowVerticalZeroLine: false);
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
        _statistics = UiLocalization.Format("{0}{1}{2}{3}总功率 {4} W · 命中 {5} · {6} · 质心 ({7}, {8}) {9} · RMS ({10}, {11}) {12} · 均匀度 {13}{14}",
            fieldNote, fieldLabel, validLabel, statisticsLabel,
            stats.TotalPowerWatts.ToString("G6"), stats.TotalHits.ToString("N0"), peak,
            stats.CentroidX.ToString("G5"), stats.CentroidY.ToString("G5"), view.XUnit,
            stats.RmsX.ToString("G5"), stats.RmsY.ToString("G5"), view.XUnit, stats.Uniformity.ToString("P2"),
            view.IsStale ? UiLocalization.Text(" · 结果已过期") : string.Empty);
        UpdateCursorValue();
        Present(view);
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
            _cursorValue = string.Empty;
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
        _cursorValue = UiLocalization.Format("像素 ({0}, {1}) = {2} {3}", x, y,
            double.IsFinite(value) ? value.ToString("G7", CultureInfo.InvariantCulture) : "—", _displayFrame.ValueUnit);
    }

    private async Task ExportCsvAsync()
    {
        if (_lastView is not { } view) return;
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            ShowNotice("当前工作区无法访问文件保存功能。");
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
            NonSequentialDetectorDisplay.ExportCsv(view),
            BoundedApplicationFile.MaximumExportBytes,
            "Non-sequential ray database export");
    }

    private async Task ExportPngAsync()
    {
        if (_lastView is null || CurrentSheet is not { } sheet || sheet.Bounds.Width <= 0 || sheet.Bounds.Height <= 0)
        {
            ShowNotice("当前没有可导出的探测器图像。");
            return;
        }

        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            ShowNotice("当前工作区无法访问文件保存功能。");
            return;
        }

        try
        {
            sheet.ValidateForExport();
            using var bitmap = ExportImageFrame.CaptureConfigured(sheet, this);
            var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出探测器图像",
                SuggestedFileName = "detector.png",
                DefaultExtension = "png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG 图像") { Patterns = new[] { "*.png" } } }
            });
            if (file is null) return;
            AnalysisPanel.SavePlotImage(bitmap, file.Path.LocalPath);
            ShowNotice($"探测器 PNG 已导出：{file.Path.LocalPath}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            ShowNotice("探测器图片导出失败：" + error.Message);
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


    private sealed record DetectorChoice(Guid Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record WavelengthChoice(int Number, string Label)
    {
        public override string ToString() => Label;
    }
}
