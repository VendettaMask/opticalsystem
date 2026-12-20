using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.CoatingDesign.Engine;

namespace OpticalSystemDesign.App.Laboratories.CoatingDesign;

public sealed partial class MainWindow
{
    private Border BuildCommandBar()
    {
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        commands.Children.Add(ToolCommand("打开", "打开实验", "file-open", OpenAsync, "O"));
        commands.Children.Add(ToolCommand("保存", "保存实验", "file-save", SaveAsync, "S"));
        commands.Children.Add(ToolCommand("导出", "导出结果", "file-export", ExportAsync));
        commands.Children.Add(ToolCommand("恢复草稿", "检查恢复草稿", "recover-unsaved-project", OfferRecoveryAsync));
        commands.Children.Add(CommandDivider());

        var examples = new MenuFlyout();
        foreach (var preset in ReferenceExamples.Presets)
        {
            var item = UiLocalization.BindMenuItem(new MenuItem { Tag = preset.MenuLabel, Icon = DropDownIcons.Create("coating-stack") }, preset.MenuLabel);
            AutomationProperties.SetName(item, "示例：" + preset.Id);
            item.Click += (_, _) => TrackOperation(() => LoadReferenceExampleAsync(preset.Id));
            examples.Items.Add(item);
        }
        examples.Items.Add(new Separator());
        foreach (var (name, automation, kind) in new[]
                 {
                     ("减反膜", "示例：减反", DesignKind.Antireflection),
                     ("高反膜", "示例：高反", DesignKind.HighReflector),
                     ("窄带滤光片", "示例：窄带", DesignKind.NarrowBand)
                 })
        {
            var item = UiLocalization.BindMenuItem(new MenuItem { Tag = name, Icon = DropDownIcons.Create("coating-design") }, name);
            AutomationProperties.SetName(item, automation);
            item.Click += (_, _) => TrackOperation(async () =>
            {
                if (await ConfirmUnsavedChangesAsync("切换镀膜示例")) Load(WorkspaceExample(Examples.Create(kind)), markDirty: false);
            });
            examples.Items.Add(item);
        }
        var exampleButton = new DropDownButton { Content = ToolContent("optical-examples", "示例"), Flyout = examples };
        exampleButton.Classes.Add("coating-tool");
        AutomationProperties.SetName(exampleButton, "镀膜示例");
        CommandTip(exampleButton, "选择镀膜示例");
        commands.Children.Add(exampleButton);
        commands.Children.Add(SettingsMenu("设计", "设计选项", "settings-general",
            [("设计目标设置", 0, "coating-target"), ("介质与膜料设置", 1, "coating-materials")],
            [("生成膜系", "generate", "coating-stack"), ("计算 / 复验", "evaluate", "action-recalculate")]));
        commands.Children.Add(SettingsMenu("优化", "优化选项", "optimization-wizard",
            [("优化设置", 2, "optimization-wizard"), ("公差设置", 3, "coating-tolerance-metrics")],
            [("优化", "optimize", "optimization-adjust"), ("结构搜索", "search", "search-strategy")]));
        commands.Children.Add(CommandDivider());
        commands.Children.Add(ToolCommand("材料", "材料管理", "materials-library", ManageMaterialsAsync));
        commands.Children.Add(ToolCommand("堆栈几何", "堆栈几何分析", "coating-stack", ShowStackGeometryAsync));
        commands.Children.Add(ToolCommand("结果", "查看镀膜结果", "coating-spectrum", ShowDesignResultsAsync));
        commands.Children.Add(BuildWindowMenu());

        var row = new ScrollViewer
        {
            Content = commands,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var bar = new Border
        {
            Name = "LaboratoryHeader",
            Child = row,
            Padding = new Thickness(10, 5),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        bar.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.RibbonPageBackground);
        bar.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        var tools = new Style(s => s.Is<Button>().Class("coating-tool"));
        tools.Setters.Add(new Setter(MinHeightProperty, 32d));
        tools.Setters.Add(new Setter(PaddingProperty, new Thickness(9, 5)));
        tools.Setters.Add(new Setter(CornerRadiusProperty, new CornerRadius(4)));
        bar.Styles.Add(tools);
        // Retain the native hover, pressed, open, disabled and keyboard-focus states.
        var idle = new Style(s => s.Is<Button>().Class("coating-tool")
            .Not(x => x.Class(":pointerover")).Not(x => x.Class(":pressed"))
            .Not(x => x.Class(":flyout-open")).Not(x => x.Class(":focus-visible")));
        idle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        idle.Setters.Add(new Setter(BorderBrushProperty, Brushes.Transparent));
        bar.Styles.Add(idle);
        return bar;
    }

    private Button ToolCommand(string text, string name, string icon, Func<Task> action, string? shortcut = null)
    {
        var button = new Button { Content = ToolContent(icon, text) };
        button.Classes.Add("coating-tool");
        AutomationProperties.SetName(button, name);
        CommandTip(button, shortcut is null ? name : name + " · " + (OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+") + shortcut);
        button.Click += (_, _) => TrackOperation(action);
        return button;
    }

    private DropDownButton SettingsMenu(string text, string name, string icon, (string Label, int Page, string Icon)[] pages,
        (string Label, string Action, string Icon)[] computations)
    {
        var menu = new MenuFlyout();
        foreach (var (label, action, glyph) in computations)
        {
            var item = UiLocalization.BindMenuItem(new MenuItem
            {
                Name = "CoatingCompute_" + action,
                Icon = DropDownIcons.Create(glyph),
                Tag = label
            }, label);
            AutomationProperties.SetName(item, label);
            item.Click += (_, _) => TrackOperation(() => RunAsync(action));
            _computeControls.Add(item);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        foreach (var (label, page, glyph) in pages)
        {
            var item = UiLocalization.BindMenuItem(new MenuItem { Tag = label, Icon = DropDownIcons.Create(glyph) }, label);
            AutomationProperties.SetName(item, label);
            item.Click += async (_, _) => await Guard(() => ShowSettingsAsync(page));
            menu.Items.Add(item);
        }
        var button = new DropDownButton { Content = ToolContent(icon, text), Flyout = menu };
        button.Classes.Add("coating-tool"); AutomationProperties.SetName(button, name); CommandTip(button, name);
        return button;
    }

    private static void CommandTip(Control control, string text) => ToolTip.SetTip(control,
        new ToolTip { Content = text, IsHitTestVisible = false });

    private static Control ToolContent(string icon, string text)
    {
        var glyph = new LocalIcon { IconName = icon, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        glyph.BindThemeResource(LocalIcon.StrokeProperty, ThemeResourceBindings.TextSecondary);
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        UiLocalization.LocalizeChoiceLabel(label);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { glyph, label }
        };
    }

    private static Border CommandDivider()
    {
        var divider = new Border { Width = 1, Height = 18, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center };
        divider.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
        return divider;
    }
}
