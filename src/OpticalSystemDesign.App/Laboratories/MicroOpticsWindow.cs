using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow : Window
{
    private readonly Dictionary<string, TextBox> _inputs = [];
    private readonly Dictionary<string, double> _exactValues = [];
    private readonly ComboBox _mode = Choices("mode", "透射光栅", "反射光栅");
    private readonly ComboBox _axis = Choices("axis", "波长扫描", "槽深扫描");
    private readonly Button _save = Command("save", "保存设计", "file-save");
    private readonly Button _export = Command("export", "导出 CSV", "file-export-text");
    private readonly Button _solve = Command("solve", "反算周期", "calculator");
    private readonly TextBlock _summary = Label("");
    private readonly TextBlock _limit = Label("");
    private readonly TextBlock _notice = Label("");
    private readonly TextBlock _scanNote = Label("");
    private readonly GratingPlot _section = new(false) { Name = "grating-section" };
    private readonly GratingPlot _sweep = new(true) { Name = "grating-sweep" };
    private readonly DataGrid _orders = Table("orders", false);
    private readonly DataGrid _scan = Table("samples", true);
    private bool _updating = true;
    private bool _closed;
    internal GratingSimulation? Result { get; private set; }

    internal MicroOpticsWindow()
    {
        Width = 1586; Height = 992; MinWidth = 810; MinHeight = 590;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        LaboratoryPresentation.Apply(this);
        Content = Theming.MainWindowTitleBar.Wrap(this, BuildStudio());
        ShowGrating(false);
        Opened += (_, _) =>
        {
            if (_fields.TryGetValue("radius", out var radius))
            {
                radius.Focus();
                radius.CaretIndex = radius.Text?.Length ?? 0;
            }
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
                if (area.Width < Width || area.Height < Height) WindowState = WindowState.Maximized;
            }
        };
        _mode.SelectionChanged += (_, _) => Recalculate();
        _axis.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            _updating = true;
            bool depth = _axis.SelectedIndex == 1;
            Set("start", depth ? 0 : 400); Set("end", depth ? 1000 : 700); Set("count", depth ? 101 : 151);
            _updating = false;
            Recalculate();
        };
        _solve.Click += (_, _) => Recalculate(inverse: true);
        _save.Click += async (_, _) => await PickFileAsync("save");
        _export.Click += async (_, _) => await PickFileAsync("export");
        Closed += (_, _) =>
        {
            _closed = true;
            _fieldPlot.Dispose();
            _exportCancellation?.Cancel();
            _spectrumCancellation?.Cancel();
        };
        LoadDesign(new());
        BindLanguage(this, () => { Recalculate(); ShowGrating(_inGrating); });
        ResetSpectrum();
    }

    // Compact display never rounds the authoritative value of an untouched field.
    private void Set(string id, double value)
    {
        _exactValues[id] = value;
        _inputs[id].Text = value.ToString("G10", CultureInfo.InvariantCulture);
    }

    private double Number(string id)
    {
        var input = _inputs[id];
        if (_exactValues.TryGetValue(id, out var exact)) return exact;
        if ((!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
             && !double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) || !double.IsFinite(value))
            throw new InvalidDataException(AutomationProperties.GetName(input) + " · " + Text("请输入有效数值。"));
        return value;
    }

    private int Integer(string id)
    {
        var value = Number(id);
        if (value != Math.Truncate(value) || value < int.MinValue || value > int.MaxValue)
            throw new InvalidDataException(AutomationProperties.GetName(_inputs[id]) + " · " + Text("请输入整数。"));
        return (int)value;
    }

    internal void LoadDesign(GratingDesign d, GratingSimulation? saved = null)
    {
        var result = saved ?? d.Simulate();
        _updating = true;
        _mode.SelectedIndex = d.Reflective ? 1 : 0;
        _axis.SelectedIndex = (int)d.Scan;
        Set("period", d.PeriodUm); Set("density", 1000 / d.PeriodUm);
        Set("lambda", d.WavelengthNm); Set("angle", d.IncidenceDeg);
        Set("n1", d.InputIndex); Set("n2", d.OutputIndex);
        Set("height", d.DepthNm); Set("duty", d.DutyPercent); Set("delta", d.DeltaIndex);
        Set("order", d.Order); Set("limit", d.OrderLimit); Set("target", result.Target.AngleDeg ?? 30);
        Set("start", d.Start); Set("end", d.End); Set("count", d.Samples);
        _updating = false;
        Recalculate(saved: saved);
    }

    private void Recalculate(string? changed = null, bool inverse = false, GratingSimulation? saved = null)
    {
        if (_updating || _closed) return;
        _updating = true;
        try
        {
            _notice.Text = "";
            if (changed != null) _exactValues.Remove(changed);
            bool reflect = _mode.SelectedIndex == 1;
            ControlAvailability.Set(_inputs["n2"], !reflect, Text("反射时出射光回到入射介质。"));
            if (changed is "period" or "density")
            {
                var paired = changed == "period" ? "density" : "period";
                _exactValues.Remove(paired);
                _inputs[paired].Text = "";
                var value = Number(changed);
                if (value <= 0 || !double.IsFinite(1000 / value)) throw new InvalidDataException("周期和线密度必须为正数。");
                Set(paired, 1000 / value);
            }
            var design = new GratingDesign(inverse ? 1 : Number("period"), Number("lambda"), Number("angle"),
                Number("n1"), Number("n2"), reflect, Number("height"), Number("duty"), Number("delta"),
                Integer("order"), Integer("limit"), (GratingScan)_axis.SelectedIndex, Number("start"), Number("end"), Integer("count"));
            if (inverse)
            {
                design = design with { PeriodUm = design.SolvePeriod(Number("target")) };
                Set("period", design.PeriodUm);
                Set("density", 1000 / design.PeriodUm);
            }
            Result = saved?.Design == design ? saved : design.Simulate();
            Present(Result);
        }
        catch (InvalidDataException e)
        {
            Result = null;
            _orders.ItemsSource = _scan.ItemsSource = null;
            _summary.Text = _limit.Text = _scanNote.Text = "";
            _notice.Text = Text(e.Message);
        }
        finally
        {
            ControlAvailability.Set(_save, Result != null, _notice.Text ?? "");
            ControlAvailability.Set(_export, Result != null, _notice.Text ?? "");
            _section.Display(Result); _sweep.Display(Result);
            _updating = false;
        }
    }

    private static string State(OrderState state) => Text(state switch
    {
        OrderState.Propagating => "传播",
        OrderState.Grazing => "掠射",
        _ => "倏逝（不可传播）"
    });

    private static string F(double? value) => value?.ToString("0.######", CultureInfo.InvariantCulture) ?? "—";
    private static string Signed(int order) => order.ToString("+0;-0;0", CultureInfo.InvariantCulture);
    private sealed record Row(string M, string Lambda, string Depth, string Status, string Angle, string Efficiency, string Y, string Z);
    private static Row ToRow(GratingOrder r) => new(Signed(r.Order), F(r.WavelengthNm), F(r.DepthNm), State(r.State),
        F(r.AngleDeg), F(r.EfficiencyPercent), F(r.Y), F(r.Z));

    private void Present(GratingSimulation result)
    {
        var r = result.Target;
        string beta = r.AngleDeg == null ? "—" : F(r.AngleDeg) + "°";
        string eta = r.EfficiencyPercent == null ? "—" : F(r.EfficiencyPercent) + "%";
        _summary.Text = $"m = {Signed(r.Order)}    ·    {State(r.State)}    ·    β = {beta}    ·    η = {eta}";
        _limit.Text = Text(r.Limit switch
        {
            PhaseScreenLimit.Reflection => "反射光栅仅计算方向，效率需用反射结构模型。",
            PhaseScreenLimit.Incidence => "斜入射仅计算方向，标量效率限正入射。",
            PhaseScreenLimit.Media => "两侧介质不同，仅计算方向。",
            PhaseScreenLimit.Pitch => "周期小于介质中波长的 10 倍，仅计算方向。全波效率待开发。",
            _ => "理想二元相位屏 · 未计界面损耗和偏振。仅列选定级次，效率未重新归一化。"
        });
        _orders.ItemsSource = result.Orders.Select(ToRow).ToArray();
        _orders.SelectedIndex = r.Order + result.Design.OrderLimit;
        if (_orders.IsLoaded) _orders.ScrollIntoView(_orders.SelectedItem, null);
        _scan.ItemsSource = result.Sweep.Select(ToRow).ToArray();
        _scanNote.Text = $"m = {Signed(r.Order)}    ·    " + Text("蓝线为衍射角，橙线为标量效率。空白处无适用结果。");
    }

    private async Task PickFileAsync(string operation)
    {
        bool export = operation == "export", open = operation == "open";
        var format = new FilePickerFileType(export ? "CSV" : "Grating JSON") { Patterns = [export ? "*.csv" : "*.json"] };
        try
        {
            if (open)
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = Text("打开设计"), FileTypeFilter = [format], AllowMultiple = false });
                if (files.Count == 0 || _closed) return;
                var imported = await GratingFiles.LoadAsync(files[0].Path.LocalPath);
                if (!_closed) LoadDesign(imported.Design);
                return;
            }
            if (Result is not { } current) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Text(export ? "导出 CSV" : "保存设计"),
                FileTypeChoices = [format],
                DefaultExtension = export ? "csv" : "json",
                SuggestedFileName = export ? "grating.csv" : "design.grating.json"
            });
            if (file is null || _closed || !ReferenceEquals(current, Result)) return;
            if (export) await GratingFiles.ExportAsync(file.Path.LocalPath, current);
            else await GratingFiles.SaveAsync(file.Path.LocalPath, current.Design);
            if (!_closed && ReferenceEquals(current, Result)) _notice.Text = Text("已保存") + "  " + file.Name;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (!_closed) _notice.Text = Text(ex.Message);
        }
    }
}
