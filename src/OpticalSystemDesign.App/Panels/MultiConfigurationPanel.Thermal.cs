using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class MultiConfigurationPanel
{
    private readonly StackPanel _thermalEditor = new()
    {
        Name = "ThermalEditor", IsVisible = false, Spacing = 4, Margin = new Thickness(4, 0, 4, 8)
    };

    private Control BuildThermalEditor()
    {
        var range = new WrapPanel();
        TextBox Input(string caption, string text, string name)
        {
            var input = new TextBox { Name = name, Text = text, Width = 78 };
            AutomationProperties.SetName(input, caption);
            input.TextChanged += (_, _) => { if (_thermalEditor.IsVisible) _operandMessage.Text = string.Empty; };
            range.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 8, 2),
                Children = { Label(caption), input }
            });
            return input;
        }
        var count = Input("新增温度点", "2", "ThermalCount");
        var minimum = Input("最低温度（°C）", "-40", "ThermalMinimum");
        var maximum = Input("最高温度（°C）", "80", "ThermalMaximum");
        var retain = new CheckBox { Name = "RetainThermalBases", Content = "保留所有配置作为基准", IsChecked = true };
        var sort = new CheckBox { Name = "ThermalSortBySurface", Content = "按表面排序", Margin = new Thickness(12, 0) };
        static double Temperature(TextBox input) =>
            double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? value : throw new ArgumentException("请填写有效温度。");
        var generate = ActionButton("生成热结构", "action-accept", "MakeThermal", () =>
        {
            _configurations.MakeThermal(PositiveInteger(count.Text, "新增温度点"), Temperature(minimum), Temperature(maximum),
                retain.IsChecked == true, sort.IsChecked == true, _operandRevision);
            _thermalEditor.IsVisible = false;
        });
        generate.Classes.Add("accent");
        _thermalEditor.Children.Add(range);
        _thermalEditor.Children.Add(new WrapPanel { Children = { retain, sort, generate } });
        _thermalEditor.Children.Add(new TextBlock
        {
            Text = "取消保留会用当前配置重建整张表。空气间隔按镜筒或隔圈 TCE 计算。热光修正由系统选项中的折射率环境匹配控制。",
            TextWrapping = TextWrapping.Wrap
        });
        return _thermalEditor;
    }
}
