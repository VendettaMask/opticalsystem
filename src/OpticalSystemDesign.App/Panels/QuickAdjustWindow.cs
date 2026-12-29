using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using static OpticalSystemDesign.App.Services.UiLocalization;
using Parameter = OpticalSystemDesign.Application.Contracts.OptimizationVariableKind;

namespace OpticalSystemDesign.App.Panels;

internal sealed class QuickAdjustWindow : Window
{
    private readonly IWorkbenchApplication _app;
    private readonly ComboBox _surface = Picker("AdjustSurface");
    private readonly ComboBox _parameter = Picker("AdjustParameter");
    private readonly ComboBox _evaluation = Picker("EvaluationSurface");
    private readonly ComboBox _criterion = Picker("AdjustCriterion");
    private readonly TextBox _min = new() { Name = "AdjustMinimum" };
    private readonly TextBox _max = new() { Name = "AdjustMaximum" };
    private readonly TextBlock _valueCaption = new();
    private readonly TextBlock _scoreCaption = new();
    private readonly TextBlock _before = Reading("InitialValue");
    private readonly TextBlock _after = Reading("FinalValue");
    private readonly TextBlock _beforeRms = Reading("InitialRms");
    private readonly TextBlock _afterRms = Reading("FinalRms");
    private readonly TextBlock _message = new() { Name = "AdjustmentMessage", TextWrapping = TextWrapping.Wrap };
    private readonly Button _run = Command("PreviewAdjustment", "试算", "action-run");
    private readonly Button _apply = Command("ApplyAdjustment", "应用", "action-accept");
    private readonly OperationStatusBar _progress = new();
    private readonly StackPanel _inputs = new() { Spacing = 12 };
    private readonly IDisposable _language;
    private IReadOnlyList<SurfaceRowDto> _surfaces = [];
    private CancellationTokenSource? _running;
    private QuickAdjustResultDto? _preview;
    private long _revision;
    private bool _loading, _closed;

    internal QuickAdjustWindow(IWorkbenchApplication app)
    {
        _app = app;
        Title = Text("快速调整");
        Width = 580; Height = 490; MinWidth = 410; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeChrome.ApplyDialogDecoration(this);
        _surface.ItemTemplate = _evaluation.ItemTemplate = new FuncDataTemplate<SurfaceRowDto>((s, _) =>
        {
            var label = Preserve(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis });
            BindLanguage(label, () => label.Text = s is null ? "" : $"{Format("面 {0}", s.Number)}   {s.Label}".TrimEnd());
            return label;
        });
        BindChoices<Parameter>(_parameter, ParameterLabel);
        BindChoices<QuickAdjustCriterion>(_criterion, value => value switch
        {
            QuickAdjustCriterion.Spot => "光斑 RMS",
            QuickAdjustCriterion.SpotX => "光斑 RMS · X",
            QuickAdjustCriterion.SpotY => "光斑 RMS · Y",
            QuickAdjustCriterion.Angular => "出射角 RMS",
            QuickAdjustCriterion.AngularX => "出射角 RMS · X",
            _ => "出射角 RMS · Y"
        });
        _criterion.ItemsSource = Enum.GetValues<QuickAdjustCriterion>();
        _criterion.SelectedIndex = 0;
        _inputs.Children.Add(Pair("调整面", _surface, "调整参数", _parameter));
        _inputs.Children.Add(Pair("评价面", _evaluation, "评价标准", _criterion));
        _inputs.Children.Add(Pair("下限", _min, "上限", _max));
        _surface.SelectionChanged += (_, _) => { if (!_loading) SelectSurface(); };
        _parameter.SelectionChanged += (_, _) => { if (!_loading) ResetRange(); };
        _evaluation.SelectionChanged += (_, _) => ClearResult();
        _criterion.SelectionChanged += (_, _) => ClearResult();
        foreach (var box in new[] { _min, _max })
        {
            box.Classes.Add(ProductFonts.NumericClass);
            box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) ClearResult(); };
        }
        _run.Classes.Add("accent");
        var caption = new Style(s => s.OfType<Button>().Class("accent").Not(x => x.Class(":disabled"))
            .Descendant().OfType<TextBlock>());
        caption.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(ThemeResourceBindings.TextOnAccent)));
        Styles.Add(caption);
        _run.IsDefault = true;
        _run.Click += async (_, _) => await PreviewAsync();
        _apply.Click += (_, _) => Apply();
        var close = Command("CloseAdjustment", "关闭", "x");
        close.Click += (_, _) => Close();
        var actions = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 4,
            Children = { _run, _apply, close }
        };
        var hint = new TextBlock { Text = "按视场和波长权重计算，各视场以质心为参考。", TextWrapping = TextWrapping.Wrap };
        hint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        var body = new StackPanel { Spacing = 12, Children = { _inputs, Results(), hint, _message } };
        var footer = new StackPanel { Spacing = 6, Children = { _progress, actions } };
        Grid.SetRow(footer, 1);
        Content = new Grid
        {
            Margin = new Thickness(18, 14), RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { new ScrollViewer { Content = body }, footer }
        };
        _language = BindLanguage(this, Captions);
        _app.Events.Changed += Changed;
        _app.Modes.ModeChanged += ModeChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _app.Events.Changed -= Changed;
            _app.Modes.ModeChanged -= ModeChanged;
            _running?.Cancel();
            _progress.Dispose();
            _language.Dispose();
        };
        Reload();
    }

    private Control Results()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            ColumnSpacing = 8, RowSpacing = 6 };
        void Cell(int row, int col, TextBlock text)
        {
            text.TextWrapping = TextWrapping.Wrap;
            if (col != 0) text.TextAlignment = TextAlignment.Right;
            if (row == 0) text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            else if (col == 2) text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
            Grid.SetColumn(text, col); Grid.SetRow(text, row);
            grid.Children.Add(text);
        }
        Cell(0, 1, new() { Text = "当前值" }); Cell(0, 2, new() { Text = "试算值" });
        Cell(1, 0, _valueCaption); Cell(1, 1, _before); Cell(1, 2, _after);
        Cell(2, 0, _scoreCaption); Cell(2, 1, _beforeRms); Cell(2, 2, _afterRms);
        var panel = new Border { Padding = new Thickness(12, 9), Child = grid };
        panel.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        return panel;
    }

    private static Grid Pair(string first, Control left, string second, Control right)
    {
        static Control Input(string label, Control input)
        {
            BindLanguage(input, () => AutomationProperties.SetName(input, Text(label)));
            return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label }, input } };
        }
        var secondInput = Input(second, right);
        Grid.SetColumn(secondInput, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 16,
            Children = { Input(first, left), secondInput } };
    }

    private static ComboBox Picker(string name) => new() { Name = name, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static Button Command(string name, string label, string icon) =>
        new() { Name = name, Content = label, ContentTemplate = LocalIconLabel.Template(icon), MinWidth = 92 };
    private static TextBlock Reading(string name)
    {
        var text = Preserve(new TextBlock { Name = name, Text = "—" });
        text.Classes.Add(ProductFonts.NumericClass);
        return text;
    }

    private static string ParameterLabel(Parameter parameter) => parameter switch
    {
        Parameter.Radius => "半径 (mm)",
        Parameter.Curvature => "曲率 (1/mm)",
        _ => "厚度 (mm)"
    };

    private void Captions()
    {
        _valueCaption.Text = _parameter.SelectedItem is Parameter p ? Text(ParameterLabel(p)) : "—";
        _scoreCaption.Text = _criterion.SelectedItem is QuickAdjustCriterion.Angular or QuickAdjustCriterion.AngularX
            or QuickAdjustCriterion.AngularY ? "RMS (mrad)" : "RMS (µm)";
    }

    private void Changed(object? sender, WorkspaceChangedEventArgs args) => Dispatcher.UIThread.Post(() =>
    {
        if (_closed || _revision == _app.Events.Revision) return;
        _running?.Cancel();
        Reload();
        _message.Text = Text("工程已变化，请重新试算。");
    });

    private void ModeChanged(object? sender, WorkbenchModeChangedEventArgs args)
    {
        if (args.CurrentMode != OpticalWorkbenchMode.Sequential) Close();
    }

    private void Reload()
    {
        _loading = true;
        _revision = _app.Events.Revision;
        _surfaces = _app.Prescription.GetSurfaces();
        var old = (_surface.SelectedItem as SurfaceRowDto)?.Number;
        var options = _surfaces.Skip(1).SkipLast(1).ToArray();
        _surface.ItemsSource = options;
        _surface.SelectedItem = options.FirstOrDefault(s => s.Number == old) ?? options.LastOrDefault();
        SelectSurface();
    }

    private void SelectSurface()
    {
        _loading = true;
        var surface = _surface.SelectedItem as SurfaceRowDto;
        var old = (_evaluation.SelectedItem as SurfaceRowDto)?.Number;
        var targets = _surfaces.Where(s => surface != null && s.Number > surface.Number).ToArray();
        _evaluation.ItemsSource = targets;
        _evaluation.SelectedItem = targets.FirstOrDefault(s => s.Number == old) ?? targets.LastOrDefault();
        var parameters = new List<Parameter>();
        if (surface != null)
        {
            if (double.IsFinite(surface.Thickness) && surface.ThicknessSolve?.Kind != ThicknessSolveKind.Pickup)
                parameters.Add(Parameter.Thickness);
            if (surface.RadiusSolve?.Kind != RadiusSolveKind.Pickup)
            {
                if (double.IsFinite(surface.Radius) && surface.Radius != 0) parameters.Add(Parameter.Radius);
                parameters.Add(Parameter.Curvature);
            }
        }
        var previous = _parameter.SelectedItem;
        _parameter.ItemsSource = parameters;
        _parameter.SelectedIndex = previous is Parameter p && parameters.Contains(p) ? parameters.IndexOf(p) :
            parameters.Count == 0 ? -1 : 0;
        ResetRange();
    }

    private void ResetRange()
    {
        _loading = true;
        if (_surface.SelectedItem is SurfaceRowDto s && _parameter.SelectedItem is Parameter kind)
        {
            var value = kind switch { Parameter.Thickness => s.Thickness, Parameter.Radius => s.Radius,
                _ => s.Radius == 0 ? 0 : 1 / s.Radius };
            var span = kind switch { Parameter.Thickness => Math.Max(1, Math.Abs(value) * .5),
                Parameter.Curvature => Math.Max(.01, Math.Abs(value) * .5), _ => Math.Abs(value) * .5 };
            var min = value - span;
            var max = value + span;
            if (kind == Parameter.Thickness && value > 0) min = Math.Max(min, 0);
            if (kind == Parameter.Thickness && value < 0) max = Math.Min(max, 0);
            _min.Text = Display(min);
            _max.Text = Display(max);
            _before.Text = Display(value);
        }
        else
        {
            _min.Text = _max.Text = "";
            _before.Text = "—";
        }
        _loading = false;
        ClearResult();
    }

    private static string Display(double value) => value.ToString("G10", CultureInfo.CurrentCulture);
    private static double Read(TextBox box)
    {
        if ((!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) &&
             !double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) || !double.IsFinite(value))
            throw new ArgumentException("请为上下限输入有限数值。");
        return value;
    }

    private void ClearResult()
    {
        if (_loading) return;
        Captions();
        _preview = null;
        _after.Text = _beforeRms.Text = _afterRms.Text = "—";
        _message.Text = "";
        _progress.MarkIdle("");
        ControlAvailability.Set(_apply, false, Text("请先试算并确认 RMS 降低。"));
        var reason = _surface.SelectedItem == null ? "请先添加一个中间面。" : "此参数受拾取控制，请选择其他参数。";
        ControlAvailability.Set(_run, _parameter.SelectedItem != null && _running == null, Text(reason));
        if (_parameter.SelectedItem == null) _message.Text = Text(reason);
    }

    private async Task PreviewAsync()
    {
        if (_running != null || _surface.SelectedItem is not SurfaceRowDto s ||
            _parameter.SelectedItem is not Parameter kind || _evaluation.SelectedItem is not SurfaceRowDto target ||
            _criterion.SelectedItem is not QuickAdjustCriterion criterion) return;
        ClearResult();
        var revision = _revision;
        using var source = new CancellationTokenSource();
        _running = source;
        _inputs.IsEnabled = _run.IsEnabled = false;
        _progress.Start("正在试算…", source.Cancel, Title);
        try
        {
            var request = new QuickAdjustRequestDto(s.Number, kind, target.Number, criterion, Read(_min), Read(_max), revision);
            var preview = await _app.Optimization.PreviewQuickAdjustAsync(request, source.Token);
            if (_closed || source.IsCancellationRequested || request.Revision != _app.Events.Revision) return;
            _preview = preview;
            _after.Text = Display(preview.FinalValue);
            _beforeRms.Text = Display(preview.InitialRms);
            _afterRms.Text = Display(preview.FinalRms);
            _progress.MarkIdle("");
            _message.Text = !preview.Improved ? Text("当前范围内未找到更小的 RMS。") :
                Format("RMS 降低 {0}%。", ((1 - preview.FinalRms / preview.InitialRms) * 100).ToString("0.###"))
                + (preview.AtLimit ? " " + Text("试算值位于边界，可扩大范围后再试。") : "");
            ControlAvailability.Set(_apply, preview.Improved, Text("当前范围内未找到更小的 RMS。"));
        }
        catch (OperationCanceledException)
        {
            if (!_closed && _revision == revision) _progress.MarkStale(Text("已取消计算"));
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or ArithmeticException)
        {
            if (!_closed) { _progress.MarkIdle(""); _message.Text = Text(e.Message); }
        }
        finally
        {
            _running = null;
            if (!_closed)
            {
                _inputs.IsEnabled = true;
                _run.IsEnabled = _parameter.SelectedItem != null;
            }
        }
    }

    private void Apply()
    {
        if (_preview is not { Improved: true } preview) return;
        try
        {
            _app.Optimization.ApplyQuickAdjust(preview);
            Reload();
            _message.Text = Text("已应用快速调整。");
        }
        catch (InvalidOperationException e)
        {
            Reload();
            _message.Text = Text(e.Message);
        }
    }
}
