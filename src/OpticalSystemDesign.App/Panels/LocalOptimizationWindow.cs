using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Panels;

internal sealed class LocalOptimizationWindow : Window
{
    private readonly IOptimizationService _service;
    private readonly ComboBox _algorithm = Picker("LocalAlgorithm");
    private readonly ComboBox _cores = Picker("LocalCores");
    private readonly ComboBox _iterations = Picker("LocalIterations");
    private readonly TextBlock _targets = Value("LocalTargets");
    private readonly TextBlock _variables = Value("LocalVariables");
    private readonly TextBlock _initial = Value("LocalInitialMerit");
    private readonly TextBlock _current = Value("LocalCurrentMerit");
    private readonly TextBlock _state = Value("LocalStatus");
    private readonly TextBlock _time = Value("LocalElapsed");
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly CheckBox _update = new() { Name = "LocalAutoUpdate", Content = Text("自动更新") };
    private readonly Button _start = Command("LocalStart", "开始", "action-run");
    private readonly Button _stop = Command("LocalStop", "停止", "action-stop");
    private readonly Button _load = Command("LocalLoad", "载入", "file-open");
    private readonly Button _reset = Command("LocalReset", "重置", "action-reset-view");
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Stopwatch _elapsed = new();
    private readonly OperationStatusBar _operationStatus = new();
    private readonly CancellationTokenSource _preview = new();
    private CancellationTokenSource? _run;
    private bool _ready, _closing, _closed;
    private double _latest, _baseline;

    internal OptimizationRunResultDto? Result { get; private set; }
    internal OptimizationArchiveInput Settings => new(1, _service.OptimizerNames[_algorithm.SelectedIndex],
        _iterations.SelectedIndex == 0 ? OptimizationArchiveInput.Default.Iterations : _iterations.SelectedIndex,
        _cores.SelectedIndex + 1, _iterations.SelectedIndex == 0, _update.IsChecked == true);

    public LocalOptimizationWindow(IOptimizationService service, OptimizationArchiveInput settings)
    {
        _service = service;
        Title = Text("局部优化");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Max(692, 51 * DisplayTypography.Body);
        MinWidth = 530;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 680;
        _algorithm.ItemsSource = service.OptimizerNames.Select(AlgorithmName).ToArray();
        _cores.ItemsSource = Enumerable.Range(1, Environment.ProcessorCount).ToArray();
        _iterations.ItemsSource = new[] { Text("自动") }.Concat(
            Enumerable.Range(1, 1000).Select(i => i.ToString(CultureInfo.InvariantCulture))).ToArray();
        ApplySettings(settings);
        _current.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        _current.FontWeight = FontWeight.SemiBold;
        _state.Text = Text("计算初始值…");
        _time.Text = "00:00:00";
        _start.Classes.Add("accent");
        _start.IsDefault = true;
        _start.IsEnabled = _stop.IsEnabled = false;
        _start.Click += async (_, _) => await StartAsync();
        _stop.Click += (_, _) => _operationStatus.RequestCancellation();
        _reset.Click += (_, _) => ApplySettings(OptimizationArchiveInput.Default);
        _load.Click += async (_, _) => await SettingsFileAsync(false);
        var save = Command("LocalSave", "保存", "file-save");
        save.Click += async (_, _) => await SettingsFileAsync(true);
        var exit = Command("LocalExit", "退出", "x");
        exit.Click += (_, _) => Close();
        var help = new Button
        {
            Content = new LocalIcon { IconName = "help-topic", Width = 18, Height = 18 },
            MinWidth = 32,
            Padding = new Thickness(6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(help, Text("帮助"));
        AutomationProperties.SetName(help, Text("帮助"));
        help.Flyout = new Flyout
        {
            Content = new TextBlock
            {
                MaxWidth = 370,
                TextWrapping = TextWrapping.Wrap,
                Text = Text("自动迭代会根据收敛情况停止，安全上限为 1000 次。内核数目限制并行计算。自动更新显示运行中的评价值。停止会丢弃本次试算。保存和载入仅处理优化设置。")
            }
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,1.5*,Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 6
        };
        foreach (var row in grid.RowDefinitions) row.MinHeight = 24;
        Field(0, 0, "算法", _algorithm);
        Field(0, 2, "内核数目", _cores);
        Field(1, 0, "目标", _targets);
        Field(1, 2, "迭代", _iterations);
        Field(2, 0, "变量", _variables);
        Field(2, 2, "状态", _state);
        Field(3, 0, "初始评价函数", _initial);
        Field(3, 2, "执行时间", _time);
        Field(4, 0, "当前评价函数", _current);
        var line = new Border { Height = 1 };
        line.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
        var actions = new WrapPanel
        {
            ItemSpacing = 6,
            LineSpacing = 6,
            Children = { _update, _start, _stop, exit, save, _load, _reset, help }
        };
        save.Margin = new Thickness(12, 0, 0, 0);
        Content = _operationStatus.WithProgress(new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(18, 14),
                Spacing = 12,
                Children = { grid, _note, line, actions }
            }
        }, "局部优化");
        _clock.Tick += (_, _) => UpdateReadout();
        Opened += async (_, _) => await PreviewAsync();
        Closing += (_, args) =>
        {
            if (_run is null) return;
            args.Cancel = true;
            _closing = true;
            _operationStatus.RequestCancellation();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _preview.Cancel();
            _preview.Dispose();
            _clock.Stop();
            _operationStatus.Dispose();
        };

        void Field(int row, int column, string name, Control value)
        {
            var label = new TextBlock
            {
                Text = Text(name),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(column == 0 ? 0 : 10, 0, 0, 0)
            };
            label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            Grid.SetColumn(label, column);
            Grid.SetRow(label, row);
            Grid.SetColumn(value, column + 1);
            Grid.SetRow(value, row);
            AutomationProperties.SetLabeledBy(value, label);
            grid.Children.Add(label);
            grid.Children.Add(value);
        }
    }

    private async Task PreviewAsync()
    {
        try
        {
            var preview = await _service.PreviewLocalOptimizationAsync(_preview.Token);
            if (_closed) return;
            _targets.Text = preview.TargetCount.ToString();
            _variables.Text = preview.VariableCount.ToString();
            _baseline = preview.Merit;
            _initial.Text = _current.Text = Format(_baseline);
            _state.Text = Text("空闲");
            _ready = _start.IsEnabled = preview.VariableCount > 0 && preview.TargetCount > 0;
            if (!_ready) Note(Text("请先设置优化变量和评价函数。"));
            else if (preview.UsesDefault) Note(Text("开始时将使用默认的 RMS 光斑评价函数。"));
        }
        catch (Exception error) { if (!_closed) Fail(error); }
    }

    private async Task StartAsync()
    {
        if (!_ready || _run is not null) return;
        var options = Settings;
        using var source = new CancellationTokenSource();
        _run = source;
        _latest = _baseline;
        _initial.Text = _current.Text = Format(_baseline);
        Note(null);
        SetRunning(true);
        _state.Text = Text("正在优化…");
        _operationStatus.Start(_state.Text, Stop);
        _elapsed.Restart();
        _clock.Start();
        try
        {
            var result = await _service.RunLocalOptimizationAsync(options.Algorithm, options.AutoIterations ? null : options.Iterations,
                options.ProcessorCount, value => Interlocked.Exchange(ref _latest, value), source.Token);
            Result = result;
            _initial.Text = Format(result.InitialMerit);
            _latest = _baseline = result.FinalMerit;
            _state.Text = Text("优化完成");
            _operationStatus.MarkSynced(_state.Text);
            var reason = result.StopReason switch
            {
                "GradientTolerance" => Text("梯度已达到容差"),
                "MeritTolerance" => Text("评价值已达到目标"),
                "MeritStagnation" => Text("评价值持续无明显改善"),
                "StepOrMeritStagnation" => Text("步长过小或评价值持续无明显改善"),
                "MaximumIterations" when options.AutoIterations => Text("已达到自动迭代安全上限"),
                "MaximumIterations" => Text("已达到设定迭代次数"),
                "NoVariables" => Text("没有可调变量"),
                _ => result.Message
            };
            var seed = result.RandomSeed is int value ? $"   ·   {Text("随机种子")} {value}" : "";
            Note($"{Text("迭代")} {result.Iterations}   ·   {reason}{seed}");
        }
        catch (OperationCanceledException)
        {
            _latest = _baseline;
            _state.Text = Text("已停止");
            _operationStatus.MarkStale(_state.Text);
        }
        catch (Exception error)
        {
            _latest = _baseline;
            _operationStatus.MarkFailed(error.Message);
            Fail(error);
        }
        finally
        {
            _elapsed.Stop();
            _clock.Stop();
            _run = null;
            UpdateReadout();
            SetRunning(false);
            if (_closing) Close();
        }
    }

    private void UpdateReadout()
    {
        _time.Text = _elapsed.Elapsed.ToString(@"hh\:mm\:ss\.f", CultureInfo.InvariantCulture);
        if (_run is null || _update.IsChecked == true)
            _current.Text = Format(Volatile.Read(ref _latest));
        if (_run is not null)
            _operationStatus.ReportProgress(0, 0, _update.IsChecked == true
                ? $"{Text("当前评价函数")}  {_current.Text}" : Text("正在优化…"));
    }

    private void Stop()
    {
        if (_run is null || _run.IsCancellationRequested) return;
        _stop.IsEnabled = false;
        _state.Text = Text("正在停止…");
        _run.Cancel();
    }

    private void SetRunning(bool running)
    {
        _algorithm.IsEnabled = _cores.IsEnabled = _iterations.IsEnabled = !running;
        _load.IsEnabled = _reset.IsEnabled = !running;
        _stop.IsEnabled = running;
        _start.IsEnabled = !running && _ready;
    }

    private void ApplySettings(OptimizationArchiveInput value)
    {
        var options = value.Validate(_service);
        _algorithm.SelectedIndex = _service.OptimizerNames.ToList().IndexOf(options.Algorithm);
        _cores.SelectedIndex = (options.ProcessorCount == 0 ? Environment.ProcessorCount : options.ProcessorCount) - 1;
        _iterations.SelectedIndex = options.AutoIterations ? 0 : options.Iterations;
        _update.IsChecked = options.AutoUpdate;
    }

    private async Task SettingsFileAsync(bool save)
    {
        try
        {
            var type = new FilePickerFileType("JSON") { Patterns = ["*.json"] };
            if (save)
            {
                using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Text("保存优化设置"),
                    SuggestedFileName = "optimization.json",
                    DefaultExtension = "json",
                    ShowOverwritePrompt = true,
                    FileTypeChoices = [type]
                });
                if (file is null) return;
                await SaveSettingsAsync(file.Path.LocalPath);
            }
            else
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = Text("载入优化设置"), AllowMultiple = false, FileTypeFilter = [type] });
                using var file = files.FirstOrDefault();
                if (file is not null) await LoadSettingsAsync(file.Path.LocalPath);
            }
        }
        catch (Exception error) { Note(error.Message); }
    }

    internal Task SaveSettingsAsync(string path)
    {
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Text("优化设置无效。"));
        return BoundedApplicationFile.WriteAllTextAtomicAsync(path, JsonSerializer.Serialize(Settings),
            BoundedApplicationFile.MaximumSettingsBytes, Text("保存优化设置"), CancellationToken.None);
    }

    internal async Task LoadSettingsAsync(string path)
    {
        var json = await BoundedApplicationFile.ReadAllTextAsync(path, BoundedApplicationFile.MaximumSettingsBytes,
            Text("载入优化设置"), CancellationToken.None);
        ApplySettings(JsonSerializer.Deserialize<OptimizationArchiveInput>(json)
            ?? throw new InvalidDataException(Text("优化设置无效。")));
    }

    private void Fail(Exception error) { _state.Text = Text("失败"); Note(error.Message); }
    private void Note(string? text) { _note.Text = text; _note.IsVisible = !string.IsNullOrEmpty(text); }
    private static string Format(double value) => value.ToString("G10", CultureInfo.InvariantCulture);
    private static TextBlock Value(string name) => new()
    {
        Name = name,
        Text = "—",
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };
    private static ComboBox Picker(string name) => new()
    {
        Name = name,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        MaxDropDownHeight = 300
    };
    private static Button Command(string name, string caption, string icon) => new()
    {
        Name = name,
        ContentTemplate = LocalIconLabel.Template(icon),
        Content = Text(caption),
        MinWidth = 66,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };
    private static string AlgorithmName(string name) => name switch
    {
        "Damped Least Squares" => Text("阻尼最小二乘法"),
        "Nelder-Mead" => "Nelder-Mead",
        "Coordinate Pattern Search" => Text("坐标模式搜索"),
        "Momentum Gradient Descent" => Text("动量梯度下降"),
        "Greedy Random Perturbation" => Text("贪心随机扰动搜索"),
        _ => name
    };
}
