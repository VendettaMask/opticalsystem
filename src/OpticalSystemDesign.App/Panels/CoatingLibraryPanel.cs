using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Laboratories.CoatingDesign;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.CoatingDesign.Engine;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Modules;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class CoatingLibraryPanel : UserControl, IDisposable
{
    private sealed record Choice(CoatingEntry Entry)
    {
        public override string ToString() => Entry.Source == CoatingSource.Project
            ? $"{Entry.Name} · {Entry.Location}" : Entry.Name;
        public string Subtitle => Entry.Source switch
        {
            CoatingSource.Project => $"{T("当前工程")} · {Entry.Location}",
            CoatingSource.ProjectFile => T("工程文件"),
            CoatingSource.Personal => T("我的膜层"),
            CoatingSource.Example => T("内置膜系"),
            _ => T("镀膜实验室")
        };
    }

    private readonly IWorkbenchApplication _app;
    private readonly CoatingLibrary _library;
    private readonly OperationStatusBar _status = new();
    private readonly TextBox _search = new() { Name = "CoatingSearch", PlaceholderText = T("搜索膜系或表面") };
    private readonly ComboBox _source = new() { Name = "CoatingSource", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _list = new() { Name = "CoatingEntries" };
    private readonly ComboBox _picker = new() { Name = "CoatingSelector", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _title = new() { FontSize = DisplayTypography.SectionTitle, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _description = Label("", true);
    private readonly TextBlock _notice = Label("", true);
    private readonly TextBlock _message = new() { Name = "CoatingMessage", TextWrapping = TextWrapping.Wrap, Margin = new(12) };
    private readonly TextBox _start = Input("CoatingStart");
    private readonly TextBox _end = Input("CoatingEnd");
    private readonly TextBox _step = Input("CoatingStep");
    private readonly TextBox _angle = Input("CoatingAngle");
    private readonly TextBox _probe = Input("CoatingProbe");
    private readonly ComboBox _system = new() { Name = "CoatingWavelengths", PlaceholderText = T("系统波长"), MinWidth = 112, MaxWidth = 180 };
    private readonly ComboBox _pol = new() { Name = "CoatingPolarization", ItemsSource = new[] { T("平均"), "S", "P" }, SelectedIndex = 0 };
    private readonly Button _calculate = new() { Name = "CoatingCalculate", Content = T("查询") };
    private readonly Button _export = new() { Name = "CoatingExport", Content = T("导出 CSV") };
    private readonly CheckBox[] _curves = [Curve("透过率", CoatingQuantity.T), Curve("反射率", CoatingQuantity.R), Curve("吸收率", CoatingQuantity.A)];
    private readonly TextBlock[] _metrics = [Metric("T"), Metric("R"), Metric("A")];
    private readonly SpectrumPlot _plot = new() { Name = "CoatingLibraryPlot", MinHeight = 185 };
    private readonly DataGrid _data = Table("CoatingData");
    private readonly DataGrid _layers = Table("CoatingFilms");
    private readonly TabItem _layerTab = new() { Header = T("膜层结构") };
    private readonly TabControl _tabs = new() { MinHeight = 235 };
    private readonly StackPanel _settings = new() { Spacing = 6 };
    private readonly Grid _results = new() { RowDefinitions = new("Auto,*"), RowSpacing = 4 };
    private IReadOnlyList<CoatingEntry> _catalog = [];
    private CoatingDefinition? _definition;
    private CoatingPolarizedPlotData? _spectrum;
    private CoatingResultSnapshot? _table;
    private double _queryNm;
    private double[] _systemNm = [];
    private double _primary;
    private CancellationTokenSource? _request;
    private bool _updating, _disposed;
    private string? _selection;
    internal Task Pending { get; private set; } = Task.CompletedTask;
    internal SpectrumPlot Plot => _plot;

    internal CoatingLibraryPanel(IWorkbenchApplication app, CoatingLibrary? library = null)
    {
        _app = app;
        _library = library ?? new(CoatingLibrary.DefaultDirectory, Path.Combine(ExampleDirectories.Sequential, "Coatings"));
        Content = BuildLayout();
        _list.SelectionChanged += (_, _) => Select(_list.SelectedItem as Choice);
        _picker.SelectionChanged += (_, _) => Select(_picker.SelectedItem as Choice);
        _search.TextChanged += (_, _) => Filter();
        _source.SelectionChanged += (_, _) => Filter();
        _system.SelectionChanged += (_, _) =>
        {
            if (_updating || _system.SelectedIndex < 0) return;
            _probe.Text = Number(_systemNm[_system.SelectedIndex]);
            _system.SelectedIndex = -1;
            Calculate();
        };
        foreach (var box in new[] { _start, _end, _step, _angle, _probe })
        {
            box.TextChanging += (_, _) =>
            {
                if (!_updating && _definition is not null)
                {
                    Cancel();
                    ClearResults(T("按 Enter 或点击查询以更新光谱。"));
                    _status.MarkStale(T("参数已更改"));
                }
            };
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Calculate(); } };
        }
        _calculate.Click += (_, _) => Calculate();
        _export.Click += async (_, _) => await ExportAsync();
        foreach (var curve in _curves) curve.IsCheckedChanged += (_, _) => UpdateCurves();
        _pol.SelectionChanged += (_, _) => UpdateCurves();
        _data.SelectionChanged += (_, _) =>
        {
            if (_updating || _data.SelectedItem is not CoatingResultRow row) return;
            _updating = true;
            _probe.Text = Number(_queryNm = row.Values[0]);
            _updating = false;
            UpdateMetrics();
        };
        _app.Events.Changed += Changed;
        _app.Modes.ModeChanged += ModeChanged;
        Reload();
    }

    private void Changed(object? sender, WorkspaceChangedEventArgs e)
    {
        if (e.Category is WorkspaceChangeCategory.Field or WorkspaceChangeCategory.Tolerancing) return;
        Dispatcher.UIThread.Post(() => Reload(reset: e.FileSwitched));
    }

    private void ModeChanged(object? sender, WorkbenchModeChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => Reload(reset: true));

    private void Reload(bool reset = false, string? select = null)
    {
        if (_disposed) return;
        if (reset || select is not null)
        {
            _selection = select;
            _updating = true;
            _source.SelectedIndex = 0;
            _search.Text = "";
            _updating = false;
        }
        _catalog = [];
        _updating = true;
        _picker.ItemsSource = _list.ItemsSource = null;
        _updating = false;
        ClearDefinition();
        Pending = RunAsync(T("正在读取膜层库…"), async token =>
        {
            var mode = _app.Modes.CurrentMode;
            var project = _app.Prescription.CaptureCoatings(mode);
            var path = _app.Documents.CurrentPath;
            _systemNm = project.WavelengthsNm;
            _primary = project.PrimaryNm;
            _system.ItemsSource = _systemNm.Select(nm => Number(nm) + " nm").ToArray();
            _system.IsVisible = _systemNm.Length > 0;
            var entries = await Task.Run(() => _library.Catalog(path, project.Entries, project.WavelengthsNm, token), token);
            token.ThrowIfCancellationRequested();
            _catalog = entries;
            Filter();
        });
    }

    private void Filter()
    {
        if (_updating || _disposed || _catalog.Count == 0) return;
        var text = _search.Text?.Trim() ?? "";
        var choices = _catalog.Where(e => _source.SelectedIndex switch
            {
                1 => e.Source is CoatingSource.Project or CoatingSource.ProjectFile,
                2 => e.Source == CoatingSource.Personal,
                3 => e.Source is CoatingSource.Laboratory or CoatingSource.Example,
                _ => true
            }).Where(e => e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                || e.Location.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(e => new Choice(e)).ToArray();
        _updating = true;
        _picker.ItemsSource = _list.ItemsSource = choices;
        _updating = false;
        Select(choices.FirstOrDefault(c => c.Entry.Id == _selection) ?? choices.FirstOrDefault());
    }

    private void Select(Choice? choice)
    {
        if (_updating || _disposed) return;
        _updating = true;
        _picker.SelectedItem = _list.SelectedItem = choice;
        _updating = false;
        _selection = choice?.Entry.Id;
        Cancel();
        ClearDefinition();
        if (choice is null)
        {
            ClearResults(T("没有匹配的膜系。"));
            _status.MarkIdle(T("没有匹配的膜系。"));
            return;
        }
        _title.Text = choice.ToString();
        _description.Text = choice.Subtitle;
        ToolTip.SetTip(_title, choice.Entry.Location);
        Pending = RunAsync(T("正在读取膜系…"), async token =>
        {
            var definition = await Task.Run(choice.Entry.Open, token);
            token.ThrowIfCancellationRequested();
            SetDefinition(choice, definition);
            await SampleAsync(definition, definition.Defaults, _queryNm, token);
        });
    }

    private void SetDefinition(Choice choice, CoatingDefinition d)
    {
        _definition = d;
        var options = d.Defaults;
        _updating = true;
        _settings.IsVisible = true;
        _description.Text = string.Join("  ·  ", new[] { choice.Subtitle, d.Name == choice.Entry.Name ? "" : d.Name,
            T(d.Description) }.Where(s => s.Length != 0));
        ToolTip.SetTip(_description, _description.Text + Environment.NewLine + choice.Entry.Location);
        _notice.Text = Notice(d);
        _start.Text = Number(d.NativeNm?[0] ?? options.MinimumNm);
        _end.Text = Number(d.NativeNm?[^1] ?? options.MaximumNm);
        _step.Text = d.NativeNm is null ? Number(options.StepNm) : "—";
        _angle.Text = d.ConstantPower || d.Discrete ? "—" : Number(options.AnglesDegrees[0]);
        _angle.IsEnabled = d.AngleEnabled;
        _start.IsEnabled = _end.IsEnabled = _step.IsEnabled = d.NativeNm is null;
        _queryNm = (d.Discrete ? d.NativeNm!.Contains(_primary) : _primary >= options.MinimumNm && _primary <= options.MaximumNm)
            ? _primary : d.CenterNm;
        _probe.Text = Number(_queryNm);
        _layerTab.IsVisible = d.Films.Length > 0;
        _layerTab.Header = $"{T("膜层结构")} ({d.Films.Length})";
        _layers.ItemsSource = d.Films;
        if (!_layerTab.IsVisible && _tabs.SelectedIndex == 2) _tabs.SelectedIndex = 0;
        _updating = false;
    }

    private static string Notice(CoatingDefinition d) => T(d.Discrete ? "只显示工程中的离散波长，未定义的波长不插值。" :
        d.OpaqueMirror ? "不透明反射镜，未反射的功率计入吸收。" :
        d.NativeNm is not null ? "入射角固定，表内按波长线性插值。" :
        d.ConstantPower ? "该模型的功率与波长、角度无关。" :
        d.Design?.Duplex?.Evaluate == CoatingEvaluationSurface.WholePlate ||
        d.Design?.Duplex is null && d.Design?.StackGeometry?.IncludeBackSurface == true
            ? "整片响应，包含背面。" : "T 为进入基底的功率，A 为有限膜层的吸收。");

    private void Calculate()
    {
        if (_definition is not { } d || _disposed) return;
        Pending = RunAsync(T("正在计算光谱…"), token =>
        {
            var options = d.Defaults;
            if (d.NativeNm is null) options = new(Read(_start), Read(_end), Read(_step), [d.AngleEnabled ? Read(_angle) : 0]);
            return SampleAsync(d, options, Read(_probe), token);
        });
    }

    private async Task SampleAsync(CoatingDefinition d, AnalysisSpectrumOptions options, double probe, CancellationToken token)
    {
        var system = _systemNm;
        var (data, table) = await Task.Run(() =>
        {
            var data = CoatingPresentation.AnalysisPlot([d.Sample(options, probe, system, token)]);
            token.ThrowIfCancellationRequested();
            return (data, BuildTable(data, d, token));
        }, token);
        token.ThrowIfCancellationRequested();
        _spectrum = data;
        _queryNm = probe;
        _table = table;
        _plot.SetLibrarySpectrum(data, options, d.Design, d.Discrete);
        _data.Columns[^1].IsVisible = d.NativeNm is not null;
        _data.ItemsSource = table.Rows;
        var probeIndex = Array.FindIndex(table.Rows, row => row.Values[0] == probe);
        if (probeIndex >= 0)
        {
            _updating = true;
            _data.SelectedIndex = probeIndex;
            _updating = false;
        }
        _results.IsVisible = _export.IsEnabled = true;
        _message.IsVisible = false;
        UpdateCurves();
        var summary = $"{table.Rows.Length:N0} {T("个波长")}  ·  {data.Average[0].WavelengthNanometers:G9}–{data.Average[^1].WavelengthNanometers:G9} nm";
        if (d.Design is { } design)
        {
            var bands = CoatingPresentation.ExtrapolatedBands(design, options.MinimumNm, options.MaximumNm);
            _notice.Text = Notice(d);
            if (bands.Length > 0)
                _notice.Text += "  ·  " + T("阴影区沿用材料表端点值") + " " +
                    string.Join(", ", bands.Select(b => $"{b.MinimumNm:G7}–{b.MaximumNm:G7} nm"));
        }
        _status.MarkSynced(summary);
    }

    private void UpdateCurves()
    {
        if (_pol.SelectedIndex < 0) return;
        if (!_curves.Any(c => c.IsChecked == true))
        {
            _curves[0].IsChecked = true;
            return;
        }
        foreach (var pol in Enum.GetValues<CoatingCurvePolarization>())
            foreach (var q in Enum.GetValues<CoatingQuantity>())
                _plot.SetCurveVisible(q, pol, _curves[(int)q].IsChecked == true && _pol.SelectedIndex == (int)pol);
        _plot.ResetView();
        if (_spectrum is { } data && _curves.Count(c => c.IsChecked == true) == 1 && _definition?.Discrete == false)
        {
            var samples = _pol.SelectedIndex switch { 1 => data.S, 2 => data.P, _ => data.Average };
            double Percent(CoatingSample s) => 100 * (_curves[0].IsChecked == true ? s.Power.Transmittance :
                _curves[1].IsChecked == true ? s.Power.Reflectance : s.Power.Absorptance);
            var lo = samples.Min(Percent);
            var hi = samples.Max(Percent);
            var margin = Math.Max(.05, (hi - lo) * .1);
            if (hi - lo > 1e-6)
                _plot.ApplyRange(_plot.Range with { MinimumY = Math.Max(0, lo - margin), MaximumY = Math.Min(100, hi + margin) });
        }
        UpdateMetrics();
    }

    private void UpdateMetrics()
    {
        if (_spectrum is not { } data) return;
        var samples = _pol.SelectedIndex switch { 1 => data.S, 2 => data.P, _ => data.Average };
        var sample = samples.MinBy(s => Math.Abs(s.WavelengthNanometers - _queryNm))!;
        _plot.MarkProbe(sample.WavelengthNanometers);
        var power = sample.Power;
        _metrics[0].Text = $"T  {Percent(power.Transmittance)}";
        _metrics[1].Text = $"R  {Percent(power.Reflectance)}";
        _metrics[2].Text = $"A  {Percent(power.Absorptance)}";
        static string Percent(double value) => (Math.Max(0, value) * 100).ToString(value is > 0 and < .000001 ? "G5" : "0.0000") + "%";
    }

    private void ClearDefinition()
    {
        _definition = null;
        _settings.IsVisible = false;
        _title.Text = _description.Text = "";
        _layers.ItemsSource = null;
        ClearResults("");
    }

    private void ClearResults(string message)
    {
        _spectrum = null;
        _table = null;
        _plot.SetLibrarySpectrum(null, AnalysisSpectrumOptions.Default, null, false);
        _results.IsVisible = _export.IsEnabled = false;
        _message.IsVisible = true;
        _message.Text = message;
        _data.ItemsSource = null;
    }

    private async Task RunAsync(string operation, Func<CancellationToken, Task> action)
    {
        Cancel();
        using var request = new CancellationTokenSource();
        _request = request;
        var token = request.Token;
        _status.Start(operation, request.Cancel);
        try { await action(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (_request == request) _status.MarkIdle(T("已取消"));
        }
        catch (Exception error)
        {
            if (_request != request) return;
            ClearResults(error.Message);
            _status.MarkFailed(error.Message);
        }
        finally { if (_request == request) _request = null; }
    }

    private void Cancel()
    {
        _request?.Cancel();
        _request = null;
    }

    private async Task ImportAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } owner) return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = T("导入膜系"), AllowMultiple = false,
            FileTypeFilter = [new("Coating Lab") { Patterns = ["*.coating.json"] }]
        });
        if (_disposed || files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        await RunAsync(T("正在导入膜系…"), async token =>
        {
            var id = await Task.Run(() => _library.Import(path, token), token);
            if (!token.IsCancellationRequested) Reload(select: id);
        });
    }

    private async Task ExportAsync()
    {
        if (_table is not { } snapshot || TopLevel.GetTopLevel(this) is not { } owner) return;
        var file = await owner.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = T("导出 CSV"), SuggestedFileName = "coating-spectrum.csv", DefaultExtension = "csv"
        });
        if (_disposed || file?.TryGetLocalPath() is not { } path) return;
        await RunAsync(T("正在导出光谱…"), async token =>
        {
            var text = await Task.Run(() => snapshot.Delimited(','), token);
            token.ThrowIfCancellationRequested();
            await BoundedFile.WriteAllTextAtomicAsync(path, text, BoundedFile.MaximumExportBytes, "膜层光谱", token);
            if (!token.IsCancellationRequested) _status.MarkSynced(path);
        });
    }

    private static string T(string text) => UiLocalization.Text(text);
    private static string Number(double value) => value.ToString("R", CultureInfo.CurrentCulture);
    private static double Read(TextBox box) =>
        double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
        || double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            ? value : throw new ArgumentException(T("请填写有效的数值。"));

    public void Dispose()
    {
        _disposed = true;
        _app.Events.Changed -= Changed;
        _app.Modes.ModeChanged -= ModeChanged;
        Cancel();
        _status.Dispose();
        _plot.Dispose();
    }
}
