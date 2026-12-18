using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class AnalysisPanel
{
    private static Control BuildSurfaceDataPlot(AnalysisViewDto view)
    {
        var series = view.Series.FirstOrDefault();
        var plot = new WavefrontSurfaceControl
        {
            Series = series,
            DisplayAs = view.SurfaceDisplay switch
            {
                ScalarMapDisplay.Gray or ScalarMapDisplay.InverseGray => "灰度",
                ScalarMapDisplay.Contour => "等高线",
                ScalarMapDisplay.Surface => "表面",
                _ => "伪彩色"
            },
            ColorBarTitle = series?.ValueLabel ?? "",
            ColorBarUnit = AnalysisAxisFormatting.UnitSymbol(series?.ValueUnit ?? AnalysisAxisUnit.Unspecified),
            XAxisLabel = AnalysisAxisFormatting.FormatLabel(series?.XAxisLabel, series?.XQuantity ?? AnalysisAxisQuantity.Unspecified,
                series?.XUnit ?? AnalysisAxisUnit.Unspecified),
            YAxisLabel = AnalysisAxisFormatting.FormatLabel(series?.YAxisLabel, series?.YQuantity ?? AnalysisAxisQuantity.Unspecified,
                series?.YUnit ?? AnalysisAxisUnit.Unspecified),
            ValueMinimum = series?.ValueMinimum,
            ValueMaximum = series?.ValueMaximum,
            MinHeight = DisplayTypography.Scale(280),
            MinWidth = DisplayTypography.Scale(300)
        };
        AutomationProperties.SetName(plot, view.Name);
        return plot;
    }

    private static Control BuildPolarizationPupilPlot(AnalysisViewDto view)
    {
        var plot = view.SurfaceDisplay.HasValue ? BuildSurfaceDataPlot(view) : BuildSinglePlot(view);
        if (view.PolarizationInput is not { } input) return plot;
        // A reserved footer keeps the input key clear of the pupil, axes and masked/blocked samples, also in PNG/report.
        var content = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        content.Children.Add(plot);
        var label = new TextBlock { Text = "输入偏振态", FontSize = DisplayTypography.Scale(11) };
        UiLocalization.BindLanguage(label, () => label.Text = UiLocalization.Text("输入偏振态"));
        var glyph = new PolarizationInputControl { Name = "PolarizationInputDiagram", Points = input.Points, Width = 64, Height = 64 };
        AutomationProperties.SetName(glyph, UiLocalization.Text("输入偏振态"));
        var key = new StackPanel
        {
            Name = "PolarizationInputKey",
            Spacing = 4,
            Margin = new Thickness(24, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Children = { label, glyph }
        };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Children = { key } };
        if (view.Series.FirstOrDefault()?.ValueQuantity == AnalysisAxisQuantity.Angle)
        {
            var note = new TextBlock
            {
                FontSize = DisplayTypography.Scale(11),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 360
            };
            UiLocalization.BindLanguage(note, () => note.Text = UiLocalization.Text("圆偏振、零电场和无效光线的方位未定义，图中留空。"));
            footer.Children.Add(note);
        }
        Grid.SetRow(footer, 1); content.Children.Add(footer);
        return content;
    }
}
