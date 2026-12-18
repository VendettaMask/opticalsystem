using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.StrayLight;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class StrayLightWindow : Window
{
    private readonly IWorkbenchApplication _app;
    private readonly Dictionary<string, TextBox> _values = [];
    private readonly ComboBox _source = new() { Name = "stray-source", SelectedIndex = -1 };
    private readonly ComboBox _finish = new() { Name = "stray-finish" };
    private readonly ComboBox _loading = new() { Name = "stray-loading" };
    private readonly ComboBox _stopStyle = new() { Name = "stray-stop-style" };
    private readonly CheckBox _fitRays = new() { Name = "stray-refit", Content = "重估无光阑面的口径（仅副本）" };
    private readonly DataGrid _stations = Table("stray-stations");
    private readonly DataGrid _gaps = Table("stray-gaps");
    private readonly DataGrid _apertures = Table("stray-apertures");
    private readonly CheckBox _gapBaffles = new() { Name = "stray-gap-baffles", Content = "在无独立光阑的组间增设挡光环" };
    private readonly CheckBox _bareGlass = new() { Content = "无膜对照（仅本次副本）" };
    private readonly CheckBox _refine = new() { Content = "峰值附近加密扫描" };
    private readonly CheckBox _full = new() { Name = "stray-full", Content = "显示像面与完整光路" };
    private readonly TextBlock _status = Info("stray-status");
    private readonly TextBlock _summary = Info("stray-summary");
    private readonly TextBlock _details = Info("stray-details");
    private readonly Button _generate = new() { Name = "stray-build", Content = "生成光机结构", Classes = { "accent" } };
    private readonly Button _run = new() { Name = "stray-run", Content = "开始扫描" };
    private readonly Button _stop = new() { Name = "stray-stop", Content = "取消", IsEnabled = false };
    private readonly Button _save = new() { Name = "stray-save", Content = "导出", IsEnabled = false };
    private readonly ComboBox _format = new() { Name = "stray-format" };
    private readonly TabControl _tabs = new() { Name = "stray-tabs" };
    private readonly OperationStatusBar _progress = new(null, indicatorOnly: true) { IsVisible = false };
    private readonly StackPanel _inputs = new();
    private readonly StrayLightPlot _section = new(false) { Name = "stray-section", MinHeight = 145 };
    private readonly StrayLightPlot _curve;
    private readonly DataGrid _parts = Table("stray-parts"), _mounts = Table("stray-mounts"), _rows = Table("stray-results");
    private ScanPlan? _plan;
    private ClearanceCheck[] _clearance = [];
    private CancellationTokenSource? _cancel;
    private bool _closed, _ready;
    private long _revision;
    internal Housing? Model { get; private set; }
    internal IReadOnlyList<DirectionResult> Results { get; private set; } = [];
    private DirectionResult? Selected { get; set; }

    internal StrayLightWindow(IWorkbenchApplication app)
    {
        _app = app;
        _curve = new(true) { Name = "stray-curve", MinHeight = 145, Pick = r => { _rows.SelectedItem = r; _rows.ScrollIntoView(r, null); } };
        Title = "光机与杂散光（实验室）";
        Width = 1280; Height = 850; MinWidth = 740; MinHeight = 550;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _section.BindThemeResource(ForegroundProperty, ThemeResourceBindings.TextPrimary);
        _section.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        _curve.BindThemeResource(ForegroundProperty, ThemeResourceBindings.TextPrimary);
        Choices(_source, 0, "当前顺序镜头", "三片式示例");
        Choices(_finish, 2, "裸镜组", "完全吸收", "朗伯散射", "理想镜面");
        Choices(_format, 0, "扫描数据 CSV", "非序列工程 STAROPT", "机械结构 STL", "联合图像 PNG", "像面数据 CSV", "装配计算书 JSON", "杂散光来源 CSV");
        Choices(_loading, 0, "自动选择装入方向", "物侧装入", "像侧装入", "双向装入");
        Choices(_stopStyle, 0, "原有结构", "定光圈 · 双喇叭口", "可变光圈 · 等效叶片");
        BuildSettings();
        AddPartColumn(); Column(_parts, "定位面", "Support");
        Column(_parts, "Z₁ (mm)", "Z0"); Column(_parts, "Z₂ (mm)", "Z1");
        Column(_parts, "最小内径 (mm)", "MinId"); Column(_parts, "最大外径 (mm)", "MaxOd");
        Column(_parts, "遮挡样本数", "Blocked");
        Column(_mounts, "装入顺序", "Name");
        Column(_mounts, "前接触 R / Z", "Front"); Column(_mounts, "后接触 R / Z", "Back");
        Column(_mounts, "原外径 (mm)", "Original"); Column(_mounts, "副本外径 (mm)", "Diameter");
        Column(_mounts, "边厚 (mm)", "Edge");
        Column(_mounts, "径向定位", "Support");
        Column(_mounts, "筒孔直径", "Bore");
        Column(_stations, "面号", "Name"); Column(_stations, "光束半径", "Beam"); Column(_stations, "原通光半径", "Original");
        Column(_stations, "副本通光半径", "Clear"); Column(_stations, "曲面截止半径", "Cap");
        Column(_stations, "机械半径", "Blank"); Column(_stations, "后续玻璃边厚", "Edge");
        Column(_stations, "轴上位置", "Z"); Column(_stations, "遮挡样本数", "Blocked");
        Column(_gaps, "定位面", "Span"); Column(_gaps, "零件", "Part"); Column(_gaps, "接触面间距", "Distance");
        Column(_gaps, "物侧退让", "Front"); Column(_gaps, "像侧退让", "Back");
        Column(_gaps, "实体厚度", "Web"); Column(_gaps, "厚度余量", "Reserve");
        Column(_apertures, "面号", "Name"); Column(_apertures, "类型", "Role"); Column(_apertures, "安装方式", "Mount");
        Column(_apertures, "通光直径", "Diameter"); Column(_apertures, "孔缘 Z", "Z"); Column(_apertures, "片厚", "Thickness");
        Column(_apertures, "径向余量", "Margin"); Column(_apertures, "定位面", "Support");
        Column(_apertures, "夹持宽度", "Clamp");
        Column(_apertures, "零件", "Part"); Column(_apertures, "光阑片外径", "Outer");
        Column(_apertures, "前隔圈厚度", "Front"); Column(_apertures, "后隔圈厚度", "Rear");
        Column(_apertures, "光阑压圈", "Retainer");
        Column(_rows, "θ (°)", "Theta"); Column(_rows, "φ (°)", "Phi"); Column(_rows, "PST", "Pst");
        Column(_rows, "杂散光 (W)", "StrayWatts"); Column(_rows, "峰值 (W/m²)", "PeakStray");
        Column(_rows, "机械 (W)", "MechanicalWatts"); Column(_rows, "鬼像 (W)", "GhostWatts");
        Column(_rows, "视场外或旁路 (W)", "BypassWatts"); Column(_rows, "正常光路 (W)", "DirectWatts");
        Column(_rows, "杂散命中数", "StrayHits"); Column(_rows, "截断 (W)", "Truncated");
        _rows.SelectionChanged += (_, _) =>
        {
            if (!_rows.IsLoaded || _tabs.SelectedIndex != 1 || _rows.SelectedItem is not DirectionResult row ||
                ReferenceEquals(Selected, row)) return;
            Selected = row;
            ShowSelected();
        };
        _rows.Loaded += (_, _) =>
        {
            if (Selected is not { } row) return;
            _rows.SelectedItem = row;
            _rows.ScrollIntoView(row, null);
        };
        var tables = new TabControl
        {
            Name = "stray-tables",
            Items ={
            new TabItem{Header="镜片支承",Content=_mounts},
            new TabItem{Header="逐面核算",Content=_stations},
            new TabItem{Header="组间定位",Content=_gaps},
            new TabItem{Header="机械光阑",Content=_apertures},
            new TabItem{Header="机械零件",Content=_parts}}
        };
        _apertures.DoubleTapped += (_, _) =>
        {
            int i = _apertures.SelectedIndex;
            if (Model is { } m && i >= 0 && i < m.Diaphragms.Count) _section.Inspect(m.Diaphragms[i]);
        };
        _full.IsCheckedChanged += (_, _) => { _section.Full = _full.IsChecked == true; _section.Fit(); };
        _mounts.DoubleTapped += (_, _) =>
        {
            int i = _mounts.SelectedIndex;
            if (Model is { } m && i >= 0 && i < m.Mounts.Count)
            {
                var mount = m.Mounts[m.InsertionOrder.ElementAt(i)];
                _section.Inspect(mount.Front, mount.Back);
            }
        };
        _tabs.Items.Add(new TabItem { Header = "光机剖面", Content = BuildSection(tables) });
        _tabs.Items.Add(new TabItem { Header = "PST 与光路贡献", Content = BuildScanView() });
        _tabs.Items.Add(new TabItem { Header = "杂散光溯源", Content = BuildOrigins() });
        _tabs.Items.Add(new TabItem { Header = "像面与联合成像", Content = BuildImages() });
        Content = MainWindowTitleBar.Wrap(this, BuildWorkspace());
        _generate.Click += async (_, _) => await Compute(false);
        _run.Click += async (_, _) => await Compute(true);
        _stop.Click += (_, _) => _cancel?.Cancel();
        _save.Click += async (_, _) => await Export();
        _source.SelectionChanged += (_, _) => InvalidateResult();
        _finish.SelectionChanged += (_, _) =>
        {
            _values["rho"].IsEnabled = _finish.SelectedIndex == 2;
            _stopStyle.IsEnabled = _gapBaffles.IsEnabled = _values["diaphragm"].IsEnabled = _finish.SelectedIndex != 0;
            _values["iris"].IsEnabled = _stopStyle.IsEnabled && _stopStyle.SelectedIndex == (int)StopStyle.Iris;
            InvalidateResult();
        };
        _stopStyle.SelectionChanged += (_, _) =>
        {
            _values["iris"].IsEnabled = _stopStyle.IsEnabled && _stopStyle.SelectedIndex == (int)StopStyle.Iris;
            InvalidateResult();
        };
        _bareGlass.IsCheckedChanged += (_, _) => InvalidateResult();
        _loading.SelectionChanged += (_, _) => InvalidateResult();
        _fitRays.IsCheckedChanged += (_, _) => InvalidateResult();
        _gapBaffles.IsCheckedChanged += (_, _) => InvalidateResult();
        _refine.IsCheckedChanged += (_, _) => InvalidateResult();
        foreach (var input in _values.Values)
            input.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) InvalidateResult(); };
        BindLanguage(this, () => { RefreshParts(); ShowSelected(); RefreshStatus(); });
        ThemeChrome.ApplyDialogDecoration(this);
        LaboratoryPresentation.Apply(this);
        Opened += async (_, _) => { _app.Events.Changed += Changed; _ready = true; await Compute(false); };
        Closed += (_, _) => { _closed = true; _app.Events.Changed -= Changed; _cancel?.Cancel(); _progress.Dispose(); ReleaseImages(); };
    }

    private static void Choices(ComboBox box, int index, params string[] labels)
    {
        foreach (var label in labels) box.Items.Add(new ComboBoxItem { Content = label });
        box.SelectedIndex = index;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    private static DataGrid Table(string name)
    {
        var table = new DataGrid
        {
            Name = name,
            AutoGenerateColumns = false,
            CanUserSortColumns = false,
            CanUserResizeColumns = true,
            SelectionMode = DataGridSelectionMode.Single,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            FrozenColumnCount = 1,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeight = UiDensity.CompactTableRowHeight,
            ColumnHeaderHeight = UiDensity.TableHeaderHeight
        };
        table.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        table.BindThemeResource(DataGrid.BorderBrushProperty, ThemeResourceBindings.Border);
        return table;
    }

    private static void Column(DataGrid grid, string caption, string key)
    {
        var column = new DataGridTextColumn
        {
            Binding = new Binding(key)
            {
                Mode = BindingMode.OneWay,
                StringFormat = key == "Name" ? null : "{0:G6}"
            },
            IsReadOnly = true,
            Width = DataGridLength.Auto
        };
        BindLanguage(column, () => column.Header = Text(caption));
        grid.Columns.Add(column);
    }

    private static Grid Stack(Control label, Control graph, Control table)
    {
        var grid = new Grid { RowDefinitions = new("Auto,*,*"), RowSpacing = 8, Margin = new Thickness(8) };
        Grid.SetRow(graph, 1); Grid.SetRow(table, 2);
        grid.Children.Add(new ScrollViewer { Content = label, MaxHeight = 94 }); grid.Children.Add(graph); grid.Children.Add(table);
        return grid;
    }

    private static TextBlock Info(string name) => Preserve(new TextBlock { Name = name, TextWrapping = TextWrapping.Wrap });
    private Grid Field(string key, string caption, string value)
    {
        var box = new TextBox { Name = "stray-" + key, Text = value, MinWidth = 0, HorizontalContentAlignment = HorizontalAlignment.Right };
        _values.Add(key, box);
        var label = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetName(box, caption);
        Grid.SetColumn(box, 1);
        return new Grid { ColumnDefinitions = new("*,88"), ColumnSpacing = 8, Children = { label, box } };
    }

    private void Changed(object? sender, WorkspaceChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() => { if (!_closed && _revision != _app.Events.Revision) InvalidateResult(); });
    }

    private void InvalidateResult()
    {
        if (!_ready || _closed) return;
        _cancel?.Cancel(); _save.IsEnabled = false;
        Selected = null; Results = []; Model = null; _plan = null; _parts.ItemsSource = null; _mounts.ItemsSource = null; _stations.ItemsSource = null; _rows.ItemsSource = null;
        _gaps.ItemsSource = null; _apertures.ItemsSource = null; _clearance = [];
        _run.IsEnabled = _cancel == null;
        ClearSection(); _details.Text = ""; ShowSelected();
        SetStatus("参数或工程已更改，请重新生成或扫描。");
    }

    private double Number(string key)
    {
        var input = _values[key];
        if (double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x)) return x;
        throw new ArgumentException(Text(Avalonia.Automation.AutomationProperties.GetName(input) ?? key) + " · " + Text("请输入有限数值。"));
    }
    private int Integer(string key)
    {
        var x = Number(key);
        return x == Math.Truncate(x) && x >= int.MinValue && x <= int.MaxValue ? (int)x : throw new ArgumentException(Text("数量与种子必须是整数。"));
    }

    internal async Task Compute(bool scan)
    {
        if (_closed || _cancel != null) return;
        using var cancel = new CancellationTokenSource();
        _cancel = cancel; _revision = _app.Events.Revision;
        _inputs.IsEnabled = _run.IsEnabled = _generate.IsEnabled = _save.IsEnabled = false;
        _progress.IsVisible = _stop.IsEnabled = true; _progress.Start("", null);
        SetStatus("正在构建独立光机场景…");
        try
        {
            var lens = _source.SelectedIndex == 1 ? Optic.CreateCookeTriplet() : _app.NonSequential.CaptureStrayLightLens();
            if (_bareGlass.IsChecked == true)
                foreach (var surface in lens.SurfaceGroup.Items) surface.CoatingModel = new Core.Coatings.NoneCoatingModel();
            var settings = new HousingSettings(Number("wall"), Number("gap"), Number("margin"), Number("hood"),
                Integer("baffles"), _finish.SelectedIndex == 2 ? Number("rho") : 0, (Finish)_finish.SelectedIndex,
                string.IsNullOrWhiteSpace(_values["fov"].Text) ? null : Number("fov"), Integer("pixels"), Number("ring"), Number("land"),
                (Loading)_loading.SelectedIndex, _fitRays.IsChecked == true, Number("edge"), Number("web"),
                Number("diaphragm"), _gapBaffles.IsEnabled && _gapBaffles.IsChecked == true,
                _stopStyle.IsEnabled ? (StopStyle)_stopStyle.SelectedIndex : StopStyle.Original,
                _values["iris"].IsEnabled ? Number("iris") : 100);
            var plan = scan ? new ScanPlan(Number("start"), Number("end"), Number("step"), Number("phi"), Integer("az"),
                Number("e"), Integer("rays"), Number("cut"), Integer("seed"), _refine.IsChecked == true) : null;
            var progress = new Progress<(int Done, int Total)>(p =>
            {
                if (_closed || _cancel != cancel || cancel.IsCancellationRequested) return;
                _progress.ReportProgress(p.Done, p.Total, "");
                SetStatus("已扫描方向", suffix: $"  {p.Done} / {p.Total}");
            });
            var (model, checks, rows, issue) = await Task.Run(() =>
            {
                using var scope = Core.Services.ComputationCancellation.Push(cancel.Token);
                var m = new Housing(lens, settings);
                ClearanceCheck[] checks = [];
                DirectionResult[] rows = [];
                string? issue = m.ScanIssue;
                if (issue == null)
                {
                    try
                    {
                        checks = ExternalScan.CheckClearance(m);
                        if (plan != null) rows = ExternalScan.Run(m, plan, progress, cancel.Token).ToArray();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
                    { issue = ex.Message; }
                }
                return (m, checks, rows, issue);
            }, cancel.Token);
            if (_closed || _revision != _app.Events.Revision || cancel.IsCancellationRequested)
                throw new OperationCanceledException();
            Model = model; Results = rows; _plan = plan; _clearance = checks;
            RefreshParts();
            _rows.ItemsSource = Results;
            Selected = Results.MaxBy(r => r.Pst);
            _rows.SelectedItem = Selected;
            _tabs.SelectedIndex = Results.Count > 0 ? 1 : 0;
            ShowSelected();
            SetStatus(scan ? "扫描完成，已选中采样点中 PST 最大的位置。" : "光机结构已生成，可调整参数或开始扫描。");
            if (scan && Results.All(r => r.StrayHits == 0)) SetStatus("未采到杂散光，请增加光线数并检查截断功率。");
            if (issue != null)
            {
                SetStatus("追迹未完成，保留剖面。", issue);
                if (model.Parts.Count > 0) _format.SelectedIndex = 2;
            }
            else if (!scan && (model.BlockedRays > 0 || model.IrisChecks.Any(c => c.Blocked > 0) || checks.Any(c => c.Loss > 1e-8)))
                SetStatus("检测到遮挡，请检查支承和通光余量。");
            else if (!model.BundleComplete && !scan)
                SetStatus("成像光束不完整，无法确认全视场通光。", model.BundleIssue);
        }
        catch (OperationCanceledException) { if (!_closed) SetStatus("计算已取消"); }
        catch (Exception ex) { if (!_closed) SetStatus(ex.Message); }
        finally
        {
            _cancel = null;
            if (!_closed)
            {
                _progress.MarkIdle(""); _progress.IsVisible = _stop.IsEnabled = false;
                _inputs.IsEnabled = _generate.IsEnabled = true;
                _run.IsEnabled = Model?.ScanIssue == null;
                _save.IsEnabled = Model != null;
            }
        }
    }

    internal static string PartName(PartKind kind) => Text(kind switch
    {
        PartKind.Barrel => "镜筒与定位肩",
        PartKind.Retainer => "前压圈",
        PartKind.Spacer => "隔圈",
        PartKind.RearRetainer => "后压圈",
        PartKind.Hood => "遮光罩",
        PartKind.Baffle => "罩内挡光环",
        PartKind.Diaphragm => "固定光阑片",
        PartKind.GapBaffle => "组间挡光环",
        PartKind.StopRetainer => "光阑压圈",
        PartKind.Iris => "等效光圈叶片",
        _ => "定位套"
    });
    internal static string ApertureName(Diaphragm d) => Text(d.Mount switch
    {
        _ when d.Style == StopStyle.FixedFlare => "定光圈 · 双喇叭口",
        _ when d.Style == StopStyle.Iris => "可变光圈 · 等效叶片",
        ApertureMount.Surface => "镜面光阑",
        ApertureMount.Reference => "光阑参考面",
        ApertureMount.Plate when d.Role == ApertureRole.GapBaffle => "组间挡光环",
        ApertureMount.Plate when d.RetainerNumber != null => "筒肩定位光阑片",
        ApertureMount.Plate => "固定光阑片",
        _ when d.Role == ApertureRole.GapBaffle => "一体式挡光环",
        _ => "一体式光阑"
    });
    private void RefreshParts()
    {
        if (Model is not { } m) return;
        var direction = m.Mounts.Count == 0 ? "裸镜组" : m.FrontCount == 0 ? "像侧装入" : m.FrontCount == m.Mounts.Count ? "物侧装入" : "双向装入";
        var field = m.FieldResolved ? m.HalfField.ToString("G5") : "—";
        var entry = m.Parts.Count > 0 ? Text("机械入口直径") : Text("入口直径");
        UpdateSection(m, direction, field, entry);
        _verification.Text = $"{m.Lens.Name}   ·   {Text("有效半视场 (°)")}  {field}   ·   {entry}  {2 * m.EntryRadius:G5} mm   ·   {Text(direction)}" +
            Environment.NewLine + $"{Text("顺序光线遮挡")}  {m.BlockedRays} / {m.BundleRays}     {Text("光阑外")}  {m.OutsideStop}     {Text("无有效光束的视场波长组合")}  {m.MissingBundles}" +
            (m.Refit ? "   ·   " + Text("副本口径已重估") : "");
        if (m.Section.HasLands && m.ScanIssue == null)
            _verification.Text += Environment.NewLine + Text("平面安装边按完全吸收处理。");
        if (_clearance.Length > 0)
            _verification.Text += Environment.NewLine + Text("抽样直达光损失（每角 512 条）") + "    " +
                string.Join("      ", _clearance.Select(c => $"{c.Angle:G4}°  " + (c.Loss is double v ? v.ToString("P2") : Text("无参考光"))));
        if (!m.BundleComplete) _verification.Text += Environment.NewLine + Text("成像光束不完整，无法确认全视场通光。");
        if (m.Settings.StopStyle == StopStyle.FixedFlare && m.Diaphragms.All(d => d.Style != StopStyle.FixedFlare))
            _verification.Text += Environment.NewLine + Text("当前光阑不适合双喇叭口，已保留原有结构。");
        if (m.IrisChecks.Count > 0)
        {
            var blocked = m.IrisChecks.Where(c => c.Blocked > 0).Select(c => $"{c.DiameterPercent:G5}%").ToArray();
            int incomplete = m.IrisChecks.Count(c => !c.Complete);
            _verification.Text += Environment.NewLine + Text("开度抽检（通过 / 总数）") +
                $"  {m.IrisChecks.Count(c => c.Complete && c.Blocked == 0)} / {m.IrisChecks.Count}";
            if (blocked.Length > 0) _verification.Text += "   ·   " + Text("有遮挡的开度") + "  " + string.Join(", ", blocked);
            if (incomplete > 0) _verification.Text += "   ·   " + Text("未完成核对的开度数") + "  " + incomplete;
            if (m.IrisFitIssue != null) _verification.Text += Environment.NewLine + Text("多开度装配受限，保留全开结构。") + " " + Text(m.IrisFitIssue);
        }
        if (m.FlareIssue != null) _verification.Text += Environment.NewLine + Text("扩口校核未完成。") + " " + Text(m.FlareIssue);
        else if (m.FlareReferenceRays > 0) _verification.Text += Environment.NewLine + Text("扩口参考直达光线") +
            $"  {m.FlareReferenceRays}   ·   " + Text("最大径向退让增量") + $"  {m.FlareRelief:G5} mm";
        if (m.Settings.GapBaffles) _verification.Text += "   ·   " + (m.BaffleReferenceRays == 0 ? Text("挡光环仅按顺序光束定孔") :
            Text("挡光环参考直达光线") + " " + m.BaffleReferenceRays);
        _apertures.ItemsSource = m.Diaphragms.Select(d => new
        {
            Name = d.Surface is int n ? $"S{n}" : "—",
            Role = Text(d.Role switch { ApertureRole.SystemStop => "孔径光阑", ApertureRole.PrescribedMask => "处方遮光孔", _ => "辅助挡光" }),
            Mount = ApertureName(d),
            Diameter = d.Radius * 2,
            d.Z,
            Thickness = d.Thickness > 0 ? (double?)d.Thickness : null,
            Margin = d.RadialMargin is double margin && Math.Abs(margin) < 1e-9 ? 0 : d.RadialMargin,
            d.Support,
            Part = d.PartNumber is int num ? $"{num}  {PartName(m.Parts[num - 1].Kind)}" : "—",
            Retainer = d.RetainerNumber is int ret ? $"{ret}  {Text(d.InstalledFrom == Loading.Front ? "物侧" : "像侧")}" : "—",
            Clamp = d.ClampWidth,
            Outer = d.OuterRadius * 2,
            Front = d.FrontWeb,
            Rear = d.RearWeb
        }).ToArray();
        string Features(HousingPart p) => string.Concat(m.Diaphragms.Where(d => d.PartNumber == p.Number && d.Mount == ApertureMount.Integral)
            .Select(d => " · " + ApertureName(d) + (d.Surface is int n ? $" S{n}" : "")));
        var colors = SectionPartColors.Assign(m.Parts);
        _parts.ItemsSource = m.Parts.Select(p => new PartRow($"{p.Number}  {PartName(p.Kind)}" + Features(p), colors[p.Number],
            p.Support, p.Z0, p.Z1, p.MinRadius * 2, p.MaxRadius * 2, m.Obstructions.GetValueOrDefault(p.Id))).ToArray();
        _gaps.ItemsSource = m.Gaps.Select(g =>
        {
            var plate = m.Diaphragms.FirstOrDefault(d => d.Mount == ApertureMount.Plate && d.Support == g.Span);
            return new
            {
                g.Span,
                Part = plate == null ? PartName(g.Integral ? PartKind.Barrel : PartKind.Spacer) :
                    plate.RetainerNumber != null ? ApertureName(plate) : Text("隔圈夹持"),
                Distance = g.ContactDistance,
                Front = g.FrontRelief,
                Back = g.RearRelief,
                g.Web,
                Reserve = plate?.RetainerNumber != null ? (double?)null :
                    (plate == null ? g.Web : Math.Min(plate.FrontWeb!.Value, plate.RearWeb!.Value)) - g.MinimumWeb
            };
        }).ToArray();
        static string SeatText(Seat s) => s.BearingWidth > 0
            ? $"{s.Inner:F3}–{s.Outer:F3} / {s.Z:F3}" : $"{s.Radius:F3} / {s.Z:F3}";
        _stations.ItemsSource = m.Section.Interfaces.Select(f => new
        {
            Name = $"S{f.SourceSurfaceNumber}" + (f.IsStop ? " *" : ""),
            Beam = m.BundleRays > 0 ? (double?)m.RayRadii[f.SourceSurfaceNumber] : null,
            Original = m.OriginalRadii[f.SourceSurfaceNumber],
            Clear = f.SemiDiameterMillimeters,
            Cap = f.Profile?.CapRadius,
            Blank = f.MechanicalSemiDiameterMillimeters,
            Edge = m.Section.EdgeAfter(f.SourceSurfaceNumber - 1),
            Z = f.VertexZMillimeters,
            Blocked = m.Obstructions.GetValueOrDefault($"S{f.SourceSurfaceNumber}")
        }).ToArray();
        _mounts.ItemsSource = m.InsertionOrder.Select(k => (x: m.Mounts[k], side: Text(k < m.FrontCount ? "物侧" : "像侧")))
            .Select((item, i) =>
            {
                var x = item.x; return new
                {
                    Name = $"{i + 1}  {item.side} {x.Span}",
                    Original = 2 * x.OriginalRadius,
                    Diameter = 2 * x.Radius,
                    Edge = x.EdgeThickness,
                    Front = SeatText(x.Front),
                    Back = SeatText(x.Back),
                    Support = Text(x.HasSleeve ? "定位套" : "筒孔"),
                    Bore = 2 * x.Bore
                };
            }).ToArray();
    }
    private void ShowSelected()
    {
        var r = Selected;
        _section.Update(Model, Results, r); _curve.Update(Model, Results, r);
        RefreshOrigins(r);
        _details.Text = r == null ? "" : $"θ {r.Theta:G6}°   φ {r.Phi:G6}°     PST {r.Pst:G6}     {Text("峰值 (W/m²)")}  {r.PeakStray:G6}     {Text("截断 (W)")}  {r.Truncated:G5}" +
            (r.Sources.FirstOrDefault() is { } top ? Environment.NewLine + Text("主要来源") + "  " + SourceName(top) + $"   {top.Fraction:P2}" : "") +
            (r.StrayHits == 0 ? Environment.NewLine + Text("未采到杂散光，请增加光线数并检查截断功率。") : "");
        PresentImages();
    }
}
