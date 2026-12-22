using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.App.Panels;

internal sealed class ComputeSettingsWindow : Window
{
    internal ComputeSettingsWindow(AppSettings settings, IPrescriptionService? prescription)
    {
        Name = "compute-settings-window";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeChrome.ApplyDialogDecoration(this);
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        SettingsPanelChrome.ApplyInputStyles(this);
        UiLocalization.BindLanguage(this, () => Title = UiLocalization.Text("计算设置"));

        var form = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 20, RowSpacing = 12 };
        void AddRow(string caption, Control input)
        {
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            UiLocalization.BindLanguage(label, () => label.Text = UiLocalization.Text(caption));
            AutomationProperties.SetLabeledBy(input, label);
            Grid.SetRow(label, form.RowDefinitions.Count);
            Grid.SetRow(input, form.RowDefinitions.Count);
            Grid.SetColumn(input, 1);
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            form.Children.Add(label);
            form.Children.Add(input);
        }

        // The backend belongs to the sequential prescription. GPU acceleration is an app preference.
        if (prescription is not null)
        {
            var backend = new ComboBox
            {
                Name = "ComputeBackend",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = prescription.GetOptions().Backends,
                SelectedItem = prescription.GetSystemSettings().Backend
            };
            UiLocalization.BindChoices(backend);
            backend.SelectionChanged += (_, _) =>
            {
                if (backend.SelectedItem is not string name) return;
                var current = prescription.GetSystemSettings();
                if (name != current.Backend)
                    prescription.UpdateSystemSettings(current with { Backend = name });
            };
            AddRow("计算后端", backend);
        }

        var toggle = new CheckBox
        {
            Name = "UseGpuAcceleration",
            Content = "自动使用 GPU",
            IsChecked = settings.UseGpuAcceleration
        };
        var device = new TextBlock { Name = "DetectedAnalysisGpu", TextWrapping = TextWrapping.Wrap };
        AddRow("硬件加速", toggle);
        AddRow("计算设备", device);

        var hint = new TextBlock
        {
            Text = "分析计算从下次运行起生效，窗口绘图在重启后生效。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = DisplayTypography.BodySmall
        };
        hint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        var error = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap };
        error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        var close = new Button
        {
            Content = "关闭",
            IsCancel = true,
            MinWidth = 88,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        close.Click += (_, _) => Close();
        var footer = new Border { Padding = new Thickness(20, 10), BorderThickness = new Thickness(0, 1, 0, 0), Child = close };
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Workspace);
        Content = new StackPanel
        {
            Children =
            {
                new StackPanel { Margin = new Thickness(20, 18), Spacing = 16, Children = { form, hint, error } },
                footer
            }
        };

        async void RefreshDevice(object? sender, EventArgs args)
        {
            error.IsVisible = false;
            toggle.IsChecked = settings.UseGpuAcceleration;
            if (!settings.UseGpuAcceleration)
            {
                device.Text = "CPU";
                return;
            }

            device.Text = UiLocalization.Text("正在检测 GPU…");
            var name = await Task.Run(() => AnalysisGpuSession.AvailableDevice);
            if (IsVisible && settings.UseGpuAcceleration)
                device.Text = name ?? UiLocalization.Text("GPU 不可用，自动模式使用 CPU。");
        }

        Opened += (_, _) =>
        {
            settings.GpuAccelerationChanged += RefreshDevice;
            RefreshDevice(null, EventArgs.Empty);
        };
        Closed += (_, _) => settings.GpuAccelerationChanged -= RefreshDevice;
        toggle.IsCheckedChanged += (_, _) =>
        {
            var enabled = toggle.IsChecked == true;
            if (enabled != settings.UseGpuAcceleration && !settings.TrySetGpuAcceleration(enabled, out var reason))
            {
                toggle.IsChecked = settings.UseGpuAcceleration;
                error.Text = UiLocalization.Text("保存设置失败：") + reason;
                error.IsVisible = true;
            }
        };
    }
}
