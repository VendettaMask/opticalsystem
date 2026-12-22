using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Services;

internal static class SequentialLensConversion
{
    internal static async Task<NonSequentialConversionResultDto?> RunAsync(Window owner,
        INonSequentialDocumentService service, IWorkspaceEventStream events,
        IOpticalDocumentService? documents, Func<Task>? saveSession = null)
    {
        if (WindowLoadingOperations.IsRunning(owner)) return null;
        var snapshot = documents?.GetSnapshot();
        var revision = snapshot?.Revision ?? events.Revision;
        var scene = snapshot?.NonSequential ?? Summarize(service.GetDocument());
        if (scene.HasScene && !await ReplacementDialog(scene).ShowDialog<bool>(owner))
            return null;

        // Keep the confirmed revision through session persistence and the worker handoff.
        // The service checks it under the workspace lock before replacing the scene.
        NonSequentialConversionResultDto? result = null;
        await WindowLoadingOperations.RunAsync(owner, UiLocalization.Text("正在将镜头转换为非序列场景…"), async () =>
        {
            if (saveSession is not null) await saveSession();
            if (!owner.IsVisible) return;
            result = await Task.Run(() => service.ConvertFromSequential(revision));
        });
        return result;
    }

    private static NonSequentialSceneSummary Summarize(NonSequentialDocumentDto scene) =>
        new(scene.Name, scene.Objects.Count, scene.Wavelengths.Count, scene.ZemaxSource is not null);

    private static Window ReplacementDialog(NonSequentialSceneSummary scene)
    {
        var dialog = new Window
        {
            Title = UiLocalization.Text("替换非序列场景"),
            Width = 520,
            MinWidth = 340,
            MaxHeight = 600,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        AutomationProperties.SetAutomationId(dialog, "nsc-conversion-confirmation");
        var cancel = new Button { Content = UiLocalization.Text("取消"), IsCancel = true, MinWidth = 88 };
        var replace = new Button { Content = UiLocalization.Text("替换并转换"), MinWidth = 104 };
        AutomationProperties.SetAutomationId(cancel, "nsc-conversion-cancel");
        AutomationProperties.SetAutomationId(replace, "nsc-conversion-replace");
        cancel.Click += (_, _) => dialog.Close(false);
        replace.Click += (_, _) => dialog.Close(true);
        var buttons = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            ItemSpacing = 10,
            LineSpacing = 8,
            Children = { cancel, replace }
        };
        var message = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                UiLocalization.Preserve(new TextBlock
                {
                    Text = $"{scene.Name}  ·  {UiLocalization.Count(scene.ObjectCount, "对象")}",
                    FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap
                }),
                new TextBlock
                {
                    Text = UiLocalization.Text("转换将替换现有非序列场景及其中的光源和探测器。顺序镜头保持不变，替换后可撤销。"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        var grid = new Grid { Margin = new Thickness(22), RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 18 };
        grid.Children.Add(new ScrollViewer { Content = message, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Grid.SetRow(buttons, 1);
        grid.Children.Add(buttons);
        dialog.Content = grid;
        ThemeChrome.ApplyDialogDecoration(dialog);
        return dialog;
    }
}
