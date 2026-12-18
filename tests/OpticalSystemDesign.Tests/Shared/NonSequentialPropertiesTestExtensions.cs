using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;

namespace OpticalSystemDesign.Tests;

internal static class NonSequentialPropertiesTestExtensions
{
    internal static void OpenDetectorSettings(this NonSequentialDetectorViewerPanel viewer)
    {
        var button = viewer.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "DetectorSettingsButton");
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        viewer.UpdateLayout();
        Assert.True(viewer.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "DetectorSettings").IsEffectivelyVisible);
    }

    // Inspector tests may switch files. Always resolve the editor owned by the current document.
    internal static IEnumerable<Visual> OpenPropertyControls(this NonSequentialObjectEditorPanel panel)
    {
        var window = panel.PropertiesWindow ?? Assert.IsAssignableFrom<Window>(panel.OpenObjectProperties());
        window.UpdateLayout();
        return window.GetVisualDescendants();
    }

    internal static ToggleButton[] Tabs(Control parent) => parent.GetVisualDescendants().OfType<ToggleButton>()
        .Where(t => t.Name?.StartsWith("nsc-tab-", StringComparison.Ordinal) == true).ToArray();

    internal static void SelectPropertyTab(this NonSequentialObjectEditorPanel editor, string page)
    {
        var window = editor.PropertiesWindow ?? Assert.IsAssignableFrom<Window>(editor.OpenObjectProperties());
        window.UpdateLayout();
        ClickTab(window, Tabs(window).Single(t => t.Name == "nsc-tab-" + page));
    }

    internal static void ClickTab(Control parent, ToggleButton tab)
    {
        tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TopLevel.GetTopLevel(parent)!.UpdateLayout();
        Assert.True(tab.IsChecked);
    }
}
