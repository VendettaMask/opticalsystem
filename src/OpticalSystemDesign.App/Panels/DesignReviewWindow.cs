using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class DesignReviewWindow : Window
{
    private readonly IOptimizationService _service;
    private readonly bool _glass;
    private readonly StackPanel _settings = new() { Spacing = 8 };
    private readonly ComboBox _target = new() { Name = "DesignTarget", MinWidth = 160, MaxWidth = 270 };
    private readonly TextBox _count = Number("DesignLimit", "10");
    private readonly TextBox _iterations = Number("DesignIterations", "12");
    private readonly TextBox _focus = Number("DesignFocus", "0.5");
    private readonly TextBox _removal = Number("DesignRemoval", "80");
    private readonly TextBox _focalLimit = Number("DesignEfl", "2");
    private readonly TextBox _cost = Number("DesignCost", "");
    private readonly TextBox _transmission = Number("DesignTransmission", "");
    private readonly CheckBox _preferred = new() { Content = Text("仅标准和首选玻璃"), IsChecked = true };
    private readonly CheckBox _thermal = new() { Content = Text("需要热光及膨胀数据") };
    private readonly CheckBox _bend = new() { Content = Text("允许调整两面曲率（±5%）"), IsChecked = true };
    private readonly TextBox _offers = new()
    {
        Name = "DesignOffers", AcceptsReturn = true, MinHeight = 64, MaxHeight = 100,
        PlaceholderText = "SCHOTT:N-BK7HT,25,86.50"
    };
    private readonly Button _start = Command("DesignRun", "开始比较", "action-run");
    private readonly Button _cancel = Command("DesignStop", "停止", "action-stop");
    private readonly Button _apply = Command("DesignApply", "应用选中方案", "action-accept");
    private readonly TextBlock _baseline = Readout("DesignBaseline");
    private readonly TextBlock _message = Readout("DesignMessage");
    private readonly TextBlock _details = Readout("DesignDetails");
    private readonly TextBlock _excluded = Readout("DesignExclusions");
    private readonly TabControl _pages = new();
    private readonly OperationStatusBar _operation = new();
    private CancellationTokenSource? _running;
    private DesignReviewDto? _review;
    private bool _closed;

    public DesignReviewWindow(IOptimizationService service, bool glass)
    {
        _service = service;
        _glass = glass;
        Title = Text(glass ? "智能玻璃替换" : "非球面位置推荐");
        Width = glass ? 1180 : 1060;
        Height = 690;
        MinWidth = 640; MinHeight = 490;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _apply.Classes.Add("accent");
        _apply.IsEnabled = _cancel.IsEnabled = false;
        _baseline.FontWeight = FontWeight.SemiBold;
        _baseline.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        _message.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        _start.Click += async (_, _) => await CompareAsync();
        _cancel.Click += (_, _) => _running?.Cancel();
        _apply.Click += (_, _) => Apply();
        var close = Command("DesignClose", "关闭", "x");
        close.Click += (_, _) => Close(false);

        var controls = Line();
        if (glass)
        {
            _target.ItemsSource = service.GetDesignGlassTargets();
            _target.SelectedIndex = _target.ItemCount > 0 ? 0 : -1;
            Field(controls, "玻璃面", _target);
            Field(controls, "试算上限", _count);
        }
        else Field(controls, "最大去除量 (µm)", _removal);
        Field(controls, "迭代次数", _iterations);
        Field(controls, "调焦范围 ±mm", _focus);
        if (!glass) Field(controls, "焦距变化上限 (%)", _focalLimit);
        _settings.Children.Add(controls);
        if (glass)
        {
            var limits = Line();
            Field(limits, "焦距变化上限 (%)", _focalLimit);
            Field(limits, "最高相对成本", _cost);
            Field(limits, "最低内透过率 (%)", _transmission);
            var choices = Line();
            choices.Children.Add(_preferred); choices.Children.Add(_thermal); choices.Children.Add(_bend);
            _settings.Children.Add(choices);
            _settings.Children.Add(new Expander
            {
                Header = Text("筛选条件与供货清单"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel
                {
                    Spacing = 6, Children = { limits, Note("可粘贴厂商:牌号、库存数量、单价，列间用逗号或制表符分隔。填写后只试算清单中有货的玻璃，单价须同币种、同单位。"), _offers }
                }
            });
        }
        BuildColumns();
        _grid.SelectionChanged += (_, _) => ShowDetails();
        _pages.Items.Add(new TabItem { Header = Text("候选对比"), Content = _grid });
        _pages.Items.Add(new TabItem { Header = Text("排除记录"), Content = new ScrollViewer { Content = _excluded } });
        _pages.Items.Add(new TabItem { Header = Text("评估方法"), Content = new ScrollViewer { Content = Method() } });
        _pages.SelectedIndex = 0;
        _pages.SelectionChanged += (_, _) => ShowDetails();

        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto,Auto"), RowSpacing = 10, Margin = new Thickness(16, 14) };
        Place(body, new ScrollViewer { MaxHeight = 218, Content = _settings }, 0);
        Place(body, _baseline, 1);
        Place(body, _pages, 2);
        var inspector = new Border { Padding = new Thickness(12, 8), Child = new ScrollViewer { MaxHeight = 101, Content = _details } };
        inspector.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        _details.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) inspector.IsVisible = !string.IsNullOrEmpty(_details.Text);
        };
        inspector.IsVisible = false;
        Place(body, inspector, 3);
        var commands = Line();
        commands.Children.Add(_start); commands.Children.Add(_cancel);
        commands.Children.Add(_apply); commands.Children.Add(close);
        Place(body, new StackPanel { Spacing = 6, Children = { _message, commands } }, 4);
        Content = _operation.WithProgress(body, Title!);
        foreach (var box in new[] { _count, _iterations, _focus, _removal, _focalLimit, _cost, _transmission, _offers })
            box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) InvalidateResults(); };
        _target.SelectionChanged += (_, _) => InvalidateResults();
        foreach (var check in new[] { _thermal, _preferred, _bend }) check.IsCheckedChanged += (_, _) => InvalidateResults();
        Opened += async (_, _) => await CompareAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _running?.Cancel();
            _operation.Dispose();
            _review = null;
        };
    }

    private void InvalidateResults()
    {
        if (_review is null) return;
        ClearResults();
        _message.Text = Text("条件已变化，请重新比较。");
    }

    private void ClearResults()
    {
        _review = null;
        _grid.ItemsSource = null;
        _apply.IsEnabled = false;
        _details.Text = _excluded.Text = _baseline.Text = "";
    }

    private DesignRequestDto Request()
    {
        int Integer(TextBox box) => int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v : throw new ArgumentException(Text("请输入整数。"));
        double Value(TextBox box) => double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            && double.IsFinite(v) ? v : throw new ArgumentException(Text("请输入有限数值。"));
        double? Optional(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : Value(box);
        int? surface = _glass ? (_target.SelectedItem as DesignGlassTargetDto)?.Surface
            ?? throw new InvalidOperationException(Text("没有可替换的目录玻璃。")) : null;
        return new(surface, Integer(_count), Integer(_iterations), Value(_focus), Value(_removal), Value(_focalLimit),
            _preferred.IsChecked == true, Optional(_cost), Optional(_transmission), _thermal.IsChecked == true,
            _bend.IsChecked == true, _offers.Text);
    }

    private async Task CompareAsync()
    {
        if (_running is not null || _closed) return;
        ClearResults();
        using var source = new CancellationTokenSource();
        _running = source;
        _start.IsEnabled = _settings.IsEnabled = false;
        _cancel.IsEnabled = true;
        _message.Text = Text("正在比较处方副本…");
        _operation.Start(_message.Text, source.Cancel, Title);
        try
        {
            var request = Request();
            var progress = new Progress<(int Done, int Total)>(p => Dispatcher.UIThread.Post(() =>
            {
                if (_closed || _running != source) return;
                _message.Text = Format("已比较 {0} / {1}", p.Done, p.Total);
                _operation.ReportProgress(p.Done, p.Total, _message.Text);
            }));
            var result = await _service.CompareDesignsAsync(request, progress, source.Token);
            if (_closed) return;
            source.Token.ThrowIfCancellationRequested();
            Present(result);
            _operation.MarkSynced(Text("比较完成"));
        }
        catch (OperationCanceledException)
        {
            if (_closed) return;
            _message.Text = Text("已取消计算");
            _operation.MarkStale(_message.Text);
        }
        catch (Exception error)
        {
            if (_closed) return;
            ClearResults();
            _message.Text = Text(error.Message);
            _operation.MarkFailed(_message.Text);
        }
        finally
        {
            _running = null;
            _start.IsEnabled = _settings.IsEnabled = true;
            _cancel.IsEnabled = false;
        }
    }

    private void Apply()
    {
        if (_review is null || _grid.SelectedItem is not Entry row || _running is not null) return;
        try { _service.ApplyDesign(_review, row.Index); Close(true); }
        catch (Exception error) { ClearResults(); _message.Text = Text(error.Message); }
    }

    private static void Place(Grid grid, Control child, int row) { Grid.SetRow(child, row); grid.Children.Add(child); }
    private static WrapPanel Line() => new() { ItemSpacing = 12, LineSpacing = 6 };
    private static Button Command(string name, string caption, string icon) => new()
    {
        Name = name, Content = Text(caption), ContentTemplate = LocalIconLabel.Template(icon), MinWidth = 78
    };
    private static TextBlock Readout(string name) => new() { Name = name, TextWrapping = TextWrapping.Wrap };
    private static TextBlock Note(string text) => new() { Text = Text(text), TextWrapping = TextWrapping.Wrap };
    private static TextBox Number(string name, string value) => new() { Name = name, Width = 72, Text = value };
    private static void Field(WrapPanel line, string caption, Control input)
    {
        AutomationProperties.SetName(input, Text(caption));
        line.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { new TextBlock { Text = Text(caption), VerticalAlignment = VerticalAlignment.Center }, input }
        });
    }
}
