using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.App;

public sealed partial class DisplaySettingsWindow
{
    private readonly Border _computePage = new();
    private readonly IPrescriptionService? _prescription;
    private readonly CheckBox _useGpu = new() { Name = "UseGpuAcceleration", Content = "自动使用 GPU" };
    private ComboBox? _backend;
    private string? _initialBackend;

    private Control BuildComputePage()
    {
        var rows = new List<Control>();
        if (_prescription is not null)
        {
            _initialBackend = _prescription.GetSystemSettings().Backend;
            _backend = new ComboBox
            {
                Name = "ComputeBackend", HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = _prescription.GetOptions().Backends, SelectedItem = _initialBackend
            };
            UiLocalization.BindChoices(_backend);
            AutomationProperties.SetName(_backend, UiLocalization.Text("计算后端"));
            rows.Add(SettingRow("计算后端", _backend));
        }

        var device = UiLocalization.Preserve(new TextBlock
        {
            Name = "DetectedAnalysisGpu", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        });
        var hint = new TextBlock
        {
            Text = "分析计算从下次运行起生效，窗口绘图在重启后生效。",
            TextWrapping = TextWrapping.Wrap, FontSize = DisplayTypography.BodySmall
        };
        hint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        rows.Add(SettingRow("硬件加速", _useGpu));
        rows.Add(PreviewBox(new Border
        {
            Padding = new Thickness(16), Child = new StackPanel
            {
                Spacing = 10,
                Children = { new TextBlock { Text = "计算设备", FontWeight = FontWeight.SemiBold }, device, hint }
            }
        }));

        // Probe on first use only. Never let a late device result replace a newer CPU selection.
        var generation = 0;
        async Task RefreshDeviceAsync()
        {
            var request = ++generation;
            if (_useGpu.IsChecked != true)
            {
                device.Text = "CPU";
                return;
            }
            device.Text = UiLocalization.Text("正在检测 GPU…");
            var name = await Task.Run(() => AnalysisGpuSession.AvailableDevice);
            if (request == generation)
                device.Text = name ?? UiLocalization.Text("GPU 不可用，自动模式使用 CPU。");
        }
        Closed += (_, _) => generation++;
        _useGpu.IsCheckedChanged += async (_, _) => await RefreshDeviceAsync();
        _ = RefreshDeviceAsync();
        return Section("计算设置", rows.ToArray());
    }

    private void ApplyBackend()
    {
        // This is a project setting. Saving GPU or display preferences must not edit the prescription.
        if (_prescription is null || _backend?.SelectedItem is not string selected || selected == _initialBackend)
            return;
        var current = _prescription.GetSystemSettings();
        if (selected != current.Backend)
            _prescription.UpdateSystemSettings(current with { Backend = selected });
    }
}
