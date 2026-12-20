using Avalonia.Controls;
using Avalonia.Layout;

namespace OpticalSystemDesign.App.Controls;

/// <summary>Use the native menu icon column so headers, selection marks and gestures stay independent.</summary>
internal static class DropDownIcons
{
    internal static LocalIcon Create(string name) => new()
    {
        IconName = name,
        Width = 18,
        Height = 18,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    internal static LocalIcon LineWidth(double width)
    {
        var icon = Create("chart-line");
        // Scientific SVGs are drawn on a 32-unit grid. Preview the line width in DIPs.
        icon.StrokeWidth = width * 32 / icon.Width;
        return icon;
    }

    // Some menus host real buttons whose strings change while the flyout is open.
    internal static void Decorate(Button button, string name) =>
        button.ContentTemplate = LocalIconLabel.Template(name);
}
