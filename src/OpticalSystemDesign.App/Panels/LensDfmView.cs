using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using T = OpticalSystemDesign.App.Services.ThemeResourceBindings;
using L = OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class LensDfmView : UserControl, IDisposable
{
    private static readonly string[] Profiles = ["PrecisionGlass", "SmallDiameter", "LargeDiameter", "FusedSilica", "CaF2"];
    private readonly IPrescriptionService _prescription;
    private readonly Dictionary<int, double> _diameters = [];
    private readonly Dictionary<int, decimal?> _drafts = [];
    private readonly OperationStatusBar _status = new();
    private readonly ComboBox _profile = new() { Name = "DfmProfile", MinWidth = 138 };
    private readonly ComboBox _compact = new() { Name = "DfmCompactSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _list = new() { Name = "DfmLensList", BorderThickness = default, Padding = new Thickness(5) };
    private readonly NumericUpDown _diameter = Numeric("DfmDiameter", 0, 100000);
    private readonly NumericUpDown _allowance = Numeric("DfmAllowance", 0, 1000);
    private readonly Button _export = Command("DfmCsv", "file-export", "导出 CSV");
    private readonly Button _run = Command("DfmReassess", "manufacturability-review", "重新评估");
    private readonly TextBlock _title = Label("", T.TextPrimary, true);
    private readonly TextBlock _badge = Label("", T.TextAccent, true);
    private readonly TextBlock _count = Label("", T.TextSecondary);
    private readonly TextBlock _hint = Label("", T.TextSecondary);
    private readonly TextBlock _readout = Label("", T.TextAccent, true);
    private readonly TextBlock _empty = Label("", T.TextSecondary);
    private readonly TextBlock _noPlot = Label("", T.TextSecondary);
    private readonly Grid _workspace = new();
    private readonly Grid _plots = new();
    private readonly Grid _body = new();
    private readonly UniformGrid _stats = new() { Columns = 4 };
    private readonly LensDfmPlot _section = new(false) { Name = "DfmSection" };
    private readonly LensDfmPlot _curve = new(true) { Name = "DfmThickness" };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly DataGrid _table = new() { Name = "DfmResults" };
    private readonly ComboBox _filter = new() { Name = "DfmFilter", MinWidth = 135 };
    private readonly TextBlock _tableNote = Label("", T.TextSecondary);
    private Border _rail = null!;
    private Border _chart = null!;
    private Border _cross = null!;
    private LensDfmReportDto? _report;
    private CancellationTokenSource? _pending;
    private int _selected;
    private bool _binding;
    private bool _disposed;
    private bool _dirty;
    internal Task CurrentAssessment { get; private set; } = Task.CompletedTask;

    internal LensDfmView(IPrescriptionService prescription)
    {
        _prescription = prescription;
        Name = "LensDfmView";
        _allowance.Value = 1;
        _profile.ItemsSource = ProfileLabels();
        _profile.SelectedIndex = 0;
        _run.Classes.Add("accent");
        _run.Click += (_, _) => Reassess();
        _export.Click += Export;
        _list.SelectionChanged += (_, _) => Select(_list.SelectedIndex);
        _compact.SelectionChanged += (_, _) => Select(_compact.SelectedIndex);
        _filter.SelectionChanged += (_, _) => { if (!_binding) PopulateTable(); };
        _profile.SelectionChanged += (_, _) => { if (!_binding) Reassess(); };
        _diameter.ValueChanged += (_, _) =>
        {
            if (!_binding && Current is { } lens) _drafts[lens.Front] = _diameter.Value;
            MarkDirty();
        };
        _allowance.ValueChanged += (_, _) => MarkDirty();
        _diameter.KeyDown += Enter;
        _allowance.KeyDown += Enter;
        _section.Hover += FollowPointer;
        _curve.Hover += FollowPointer;
        Content = Build();
        SizeChanged += (_, _) => ArrangePage();
        L.LanguageChanged += Translate;
        ArrangePage();
    }

    private static string[] ProfileLabels() =>
        [L.Text("精密玻璃"), L.Text("小口径透镜"), L.Text("大口径透镜"), L.Text("熔融石英"), L.Text("氟化钙晶体")];

    private Control Build()
    {
        var toolbar = new WrapPanel { Margin = new Thickness(12, 5, 6, 1) };
        toolbar.Children.Add(Field("工艺模板", _profile));
        toolbar.Children.Add(Field("直径余量 (mm)", _allowance));
        toolbar.Children.Add(Field("成品外径 (mm)", _diameter));
        toolbar.Children.Add(_run);
        toolbar.Children.Add(_export);
        ToolTip.SetTip(_diameter, L.Text("临时外径仅用于本次分析，清空可恢复处方值。"));
        ToolTip.SetTip(_allowance, L.Text("直径总余量，单边取一半。"));
        var rail = new DockPanel();
        var railTitle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(14, 12) };
        railTitle.Children.Add(Label("镜片列表", T.TextPrimary, true));
        Put(railTitle, _count, 0, 1);
        AddDock(rail, railTitle, Avalonia.Controls.Dock.Top);
        rail.Children.Add(_list);
        _rail = Surface(rail);
        _workspace.Children.Add(_rail);

        var identity = new WrapPanel { Margin = new Thickness(14, 9, 8, 5) };
        _title.FontSize = DisplayTypography.SectionTitle;
        _badge.Name = "DfmGrade";
        _title.Margin = _badge.Margin = new Thickness(0, 0, 16, 4);
        _hint.Margin = new Thickness(0, 0, 0, 4);
        identity.Children.Add(_title);
        identity.Children.Add(_badge);
        identity.Children.Add(_hint);
        _stats.Margin = new Thickness(3, 0, 3, 10);
        _cross = PlotPanel("镜片剖面", _section);
        _chart = PlotPanel("径向厚度 (mm)", _curve, _readout);
        _plots.Children.Add(_cross);
        _plots.Children.Add(_chart);
        _noPlot.HorizontalAlignment = HorizontalAlignment.Center;
        _noPlot.Margin = new Thickness(20);
        var area = new Grid();
        area.Children.Add(_plots);
        area.Children.Add(_noPlot);
        var detail = new DockPanel();
        AddDock(detail, identity, Avalonia.Controls.Dock.Top);
        AddDock(detail, _stats, Avalonia.Controls.Dock.Top);
        detail.Children.Add(area);

        var findings = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(12, 6, 8, 4) };
        bar.Children.Add(Field("检查结果", _filter));
        _tableNote.Margin = new Thickness(0, 0, 0, 4);
        bar.Children.Add(_tableNote);
        AddDock(findings, bar, Avalonia.Controls.Dock.Top);
        BuildTable();
        findings.Children.Add(_table);
        _body.Children.Add(Surface(detail));
        Put(_body, Surface(findings), 2);
        _scroll.Content = _body;
        _scroll.Name = "DfmDetailScroll";
        var right = new DockPanel();
        _compact.Margin = new Thickness(0, 0, 0, 8);
        AddDock(right, _compact, Avalonia.Controls.Dock.Top);
        right.Children.Add(_scroll);
        Put(_workspace, right, 0, 2);
        _workspace.Margin = new Thickness(10, 6, 10, 5);
        _workspace.IsVisible = false;
        _empty.Name = "DfmEmpty";
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Margin = new Thickness(24);
        _empty.FontSize = DisplayTypography.SectionTitle;
        var host = new Grid();
        host.Children.Add(_workspace);
        host.Children.Add(_empty);
        var root = new DockPanel();
        root.BindThemeResource(BackgroundProperty, T.SubtleSurface);
        var commands = Surface(toolbar);
        commands.Margin = new Thickness(10, 5, 10, 0);
        AddDock(root, commands, Avalonia.Controls.Dock.Top);
        _status.Margin = new Thickness(14, 2, 14, 6);
        AddDock(root, _status, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(_status.WithProgress(host, "单片分析"));
        _scroll.SizeChanged += (_, _) => ArrangePage();
        return root;
    }

    private void ArrangePage()
    {
        var stacked = Bounds.Width < 990 * Math.Max(1, DisplayTypography.FontSize / 15);
        _rail.IsVisible = _list.IsVisible = !stacked;
        _compact.IsVisible = stacked;
        _workspace.ColumnDefinitions = new ColumnDefinitions(stacked ? "0,0,*" : "244,10,*");
        var thin = Bounds.Width < 720 * Math.Max(1, DisplayTypography.FontSize / 14);
        _stats.Columns = thin ? 2 : 4;
        _plots.ColumnDefinitions = new ColumnDefinitions(thin ? "*" : "1*,1.35*");
        _plots.RowDefinitions = new RowDefinitions(thin ? "*,*" : "*");
        Grid.SetColumn(_chart, thin ? 0 : 1);
        Grid.SetRow(_chart, thin ? 1 : 0);
        _chart.BorderThickness = thin ? new Thickness(0, 1, 0, 0) : new Thickness(1, 1, 0, 0);
        var h = Math.Max(thin ? 1000 : 640, _scroll.Bounds.Height);
        _body.Height = h;
        _body.RowDefinitions = new RowDefinitions(thin ? "2.1*,10,1*" :
            Current?.Preview == true ? "*,10,182" : "1.22*,10,1*");
    }

    private void Enter(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter) { Reassess(); args.Handled = true; }
    }

    private void MarkDirty()
    {
        if (_binding || _disposed) return;
        _dirty = true;
        _export.IsEnabled = false;
        _status.MarkStale(L.Text("参数已更改，请重新评估。"));
    }

    internal void Reassess(bool reset = false)
    {
        if (_disposed) return;
        if (reset)
        {
            _diameters.Clear();
            _selected = 0;
            _dirty = false;
        }
        else
        {
            foreach (var (front, value) in _drafts)
            {
                if (value is > 0) _diameters[front] = (double)value.Value;
                else _diameters.Remove(front);
            }
        }
        _drafts.Clear();
        _pending?.Cancel();
        _pending = new CancellationTokenSource();
        CurrentAssessment = RunAsync(_pending);
    }

    private async Task RunAsync(CancellationTokenSource request)
    {
        _report = null;
        _dirty = false;
        _workspace.IsVisible = _export.IsEnabled = _diameter.IsEnabled = _allowance.IsEnabled = false;
        _empty.Text = "";
        _empty.IsVisible = true;
        _status.Start(L.Text("正在评估镜片"), request.Cancel);
        try
        {
            var options = new LensDfmRequestDto(Profiles[Math.Max(0, _profile.SelectedIndex)],
                _allowance.Value is decimal d ? (double)d : null, _diameters);
            var report = await _prescription.AnalyzeLensDfmAsync(options, request.Token);
            if (_disposed || _pending != request) return;
            request.Token.ThrowIfCancellationRequested();
            _report = report;
            Present();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!_disposed && _pending == request) _status.MarkIdle(L.Text("已取消"));
        }
        catch (Exception error)
        {
            if (_disposed || _pending != request) return;
            _empty.Text = error.Message;
            _status.MarkFailed(L.Text("无法评估"));
        }
        finally
        {
            if (_pending == request)
            {
                _pending = null;
                _allowance.IsEnabled = true;
            }
            request.Dispose();
        }
    }

    private LensDfmElementDto? Current => _report?.Elements.ElementAtOrDefault(_selected);

    private void Present()
    {
        if (_report == null) return;
        var lenses = _report.Elements;
        _binding = true;
        _list.ItemsSource = lenses.Select(Item).ToArray();
        _compact.ItemsSource = lenses.Select(Identity).ToArray();
        _count.Text = lenses.Count.ToString(CultureInfo.CurrentCulture);
        _workspace.IsVisible = _diameter.IsEnabled = lenses.Count > 0;
        _export.IsEnabled = lenses.Count > 0 && !_dirty;
        _empty.IsVisible = lenses.Count == 0;
        if (lenses.Count == 0)
        {
            _diameter.Value = null;
            _table.ItemsSource = null;
        }
        _empty.Text = L.Text("没有识别到可评估的玻璃元件");
        _binding = false;
        Select(Math.Min(_selected, lenses.Count - 1));
        if (_dirty) _status.MarkStale(L.Text("参数已更改，请重新评估。"));
        else if (lenses.Count > 0) _status.MarkIdle(L.Text("仅用于工艺初筛，临时尺寸不会修改处方。"));
        else _status.MarkIdle("");
    }

    private void FollowPointer(LensDfmPointDto? point)
    {
        if (point == null && _table.SelectedItem is Row row) HighlightAt(row.Radius);
        else Highlight(point);
    }

    private void Select(int index)
    {
        if (_binding || index < 0 || _report == null || index >= _report.Elements.Count) return;
        _binding = true;
        _selected = index;
        _list.SelectedIndex = _compact.SelectedIndex = index;
        _list.ScrollIntoView(index);
        var lens = _report.Elements[index];
        _title.Text = Identity(lens);
        _badge.Text = lens.Grade == null ? L.Text("待确认") : L.Format("初评 {0}", lens.Grade);
        _badge.BindThemeResource(TextBlock.ForegroundProperty, GradeColor(lens));
        _diameter.Value = _drafts.TryGetValue(lens.Front, out var draft) ? draft :
            lens.Diameter is > 0 and <= 100000 ? (decimal)lens.Diameter : null;
        _hint.Text = lens.Preview ? L.Text("净口径预览，请补录成品外径。")
            : _diameters.ContainsKey(lens.Front) ? L.Text("使用临时外径") : lens.EstimatedDiameter ? L.Text("外径为估算值") : "";
        _stats.Children.Clear();
        Stat("中心厚度", lens.Center);
        if (lens.Preview && lens.Profile.Count > 0)
        {
            Stat("共同通光直径", lens.ClearRadius * 2);
            Stat("净口径边厚", lens.Profile[^1].Thickness);
            Stat("净口径最小厚度（采样）", lens.Profile.Min(p => p.Thickness));
        }
        else
        {
            Stat("成品边厚", lens.Edge, "EdgeThickness");
            Stat("加工边厚", lens.ProcessEdge, "ProcessEdge");
            Stat("最小厚度", lens.Minimum, "FinishedIntersection");
        }
        ArrangePage();
        _section.SetLens(lens);
        _curve.SetLens(lens);
        _plots.IsVisible = lens.Profile.Count > 1;
        _noPlot.IsVisible = !_plots.IsVisible;
        _noPlot.Text = lens.Checks.Any(c => c.State == LensDfmState.Unsupported)
            ? L.Text("当前面型不支持径向分析。") : L.Text("无法绘制剖面，请检查下方结果。");
        Highlight(null);
        var previous = _filter.SelectedIndex;
        var review = lens.Checks.Count(IsRisk);
        var pending = lens.Checks.Count(IsMissing);
        _filter.ItemsSource = new[] { L.Format("需复核 ({0})", review), L.Format("待补充 ({0})", pending),
            L.Format("全部 ({0})", lens.Checks.Count) };
        _filter.SelectedIndex = previous == 2 ? 2 : review > 0 ? 0 : pending > 0 ? 1 : 2;
        _scroll.Offset = default;
        _binding = false;
        PopulateTable();
    }

    private void Highlight(LensDfmPointDto? point)
    {
        _section.Mark(point);
        _curve.Mark(point);
        _readout.Text = point.HasValue ? $"r {Format(point.Value.Radius)} · t {Format(point.Value.Thickness)} mm"
            : Current?.Preview == true ? L.Text("净口径范围") : Current?.ProcessDiameter > Current?.Diameter ? L.Text("阴影区为加工余量") : "";
    }

    private void Translate(object? sender, EventArgs args)
    {
        _binding = true;
        var index = _profile.SelectedIndex;
        _profile.ItemsSource = ProfileLabels();
        _profile.SelectedIndex = index;
        _binding = false;
        Present();
    }

    private async void Export(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (_report is not { } report || TopLevel.GetTopLevel(this) is not { } host || _dirty) return;
        try
        {
            var file = await host.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = L.Text("导出 CSV"),
                SuggestedFileName = "Lens-DFM.csv",
                DefaultExtension = "csv",
                ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
            });
            if (file == null || _disposed || report != _report || _dirty) return;
            var csv = await Task.Run(report.ExportCsv);
            await using var output = await file.OpenWriteAsync();
            if (output.CanSeek) output.SetLength(0);
            await using var writer = new StreamWriter(output, new UTF8Encoding(true));
            await writer.WriteAsync(csv);
            if (!_disposed && report == _report) _status.MarkSynced(L.Format("已导出：{0}", file.Name));
        }
        catch (Exception ex) { if (!_disposed) _status.MarkFailed(L.Format("导出失败：{0}", ex.Message)); }
    }

    public void Dispose()
    {
        _disposed = true;
        L.LanguageChanged -= Translate;
        _pending?.Cancel();
        _status.Dispose();
    }
}
