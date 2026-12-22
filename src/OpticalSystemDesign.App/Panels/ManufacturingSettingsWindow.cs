using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Manufacturing;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App.Panels;

internal sealed class ManufacturingSettingsWindow : Window
{
    internal ManufacturingSettingsWindow(ManufacturabilitySettings current)
    {
        Name = "ManufacturingSettingsWindow";
        Title = UiLocalization.Text("几何筛查设置");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = false;
        Width = Math.Clamp(DisplayTypography.Scale(420), 400, 560);
        SizeToContent = SizeToContent.Height;
        DisplayTypography.Apply(this);
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        SettingsPanelChrome.ApplyInputStyles(this);

        var form = new Grid { ColumnDefinitions = new("1.55*,*"), ColumnSpacing = 16, RowSpacing = 10 };
        NumericUpDown Field(string name, string caption, decimal min, decimal max, decimal step)
        {
            var label = new TextBlock
            {
                Text = UiLocalization.Text(caption),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            var input = new NumericUpDown
            {
                Name = name,
                Minimum = min,
                Maximum = max,
                Increment = step,
                FormatString = "0.###",
                ParsingNumberStyle = NumberStyles.Float,
                MinHeight = UiDensity.StandardControlHeight,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetLabeledBy(input, label);
            Grid.SetRow(label, form.RowDefinitions.Count);
            Grid.SetRow(input, form.RowDefinitions.Count);
            Grid.SetColumn(input, 1);
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            form.Children.Add(label);
            form.Children.Add(input);
            return input;
        }

        var center = Field("MinimumCenterThickness", "最小中心厚度 (mm)", 0.1m, 20, 0.1m);
        var edge = Field("MinimumEdgeThickness", "最小边厚 (mm)", 0.1m, 20, 0.1m);
        var aspect = Field("MaximumDiameterThicknessRatio", "最大 D/CT", 5, 200, 1);
        var radius = Field("MinimumRadiusDiameterRatio", "最小 |R|/D", 0.05m, 5, 0.05m);
        var slope = Field("MaximumEdgeSlope", "最大边缘斜率 (°)", 1, 89, 1);
        var error = new TextBlock { Name = "ManufacturingInputError", IsVisible = false, TextWrapping = TextWrapping.Wrap };
        error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        void LoadDraft(ManufacturabilitySettings settings)
        {
            center.Value = (decimal)settings.MinimumCenterThickness;
            edge.Value = (decimal)settings.MinimumEdgeThickness;
            aspect.Value = (decimal)settings.MaximumDiameterThicknessRatio;
            radius.Value = (decimal)settings.MinimumRadiusDiameterRatio;
            slope.Value = (decimal)settings.MaximumEdgeSlopeDegrees;
            error.IsVisible = false;
        }
        LoadDraft(current);

        var reset = new Button { Name = "ManufacturingDefaults", Content = "恢复默认" };
        var accept = new Button { Name = "ManufacturingAccept", Content = "确定", IsDefault = true, Classes = { "accent" } };
        var cancel = new Button { Name = "ManufacturingCancel", Content = "取消", IsCancel = true };
        foreach (var button in new[] { reset, accept, cancel })
        {
            button.MinWidth = 78;
            button.MinHeight = UiDensity.StandardControlHeight;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        reset.Click += (_, _) => LoadDraft(new());
        cancel.Click += (_, _) => Close();
        accept.Click += (_, _) =>
        {
            foreach (var input in new[] { center, edge, aspect, radius, slope })
            {
                if (decimal.TryParse(input.Text, input.ParsingNumberStyle, input.NumberFormat, out var value)
                    && value >= input.Minimum && value <= input.Maximum)
                {
                    input.Value = value;
                    continue;
                }
                error.Text = $"{UiLocalization.Text("请输入有效数值。")}  {input.Minimum} – {input.Maximum}";
                error.IsVisible = true;
                input.Focus();
                return;
            }
            Close(new ManufacturabilitySettings((double)center.Value!.Value, (double)edge.Value!.Value,
                (double)aspect.Value!.Value, (double)radius.Value!.Value, (double)slope.Value!.Value));
        };

        var actions = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 8, Children = { reset, accept, cancel } };
        Grid.SetColumn(accept, 1);
        Grid.SetColumn(cancel, 2);
        var footer = new Border { Padding = new Thickness(18, 12), BorderThickness = new Thickness(0, 1, 0, 0), Child = actions };
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        Content = new StackPanel
        {
            Children =
            {
                new StackPanel { Margin = new Thickness(18), Spacing = 10, Children = { form, error } },
                footer
            }
        };
        ThemeChrome.ApplyDialogDecoration(this);
    }
}
