namespace OpticalSystemDesign.App.Services;

internal static partial class UiLocalization
{
    // Dock's native menus use DynamicResource headers, including unopened submenus.
    // Override only their text resources so commands, parameters and visibility stay native.
    internal static void InstallDockResources(global::Avalonia.Application application) =>
        BindLanguage(application, () =>
        {
            foreach (var (key, source) in DockMenuResources)
                application.Resources[key] = Text(source);
        });

    private static readonly (string Key, string Source)[] DockMenuResources =
    [
        ("DocumentTabStripItemFloatString", "浮动"),
        ("DocumentTabStripItemFloatAllString", "全部浮动"),
        ("DocumentTabStripItemCloseString", "关闭"),
        ("DocumentTabStripItemCloseOtherTabsString", "关闭其他标签页"),
        ("DocumentTabStripItemCloseAllTabsString", "关闭所有标签页"),
        ("DocumentTabStripItemCloseTabsLeftString", "关闭左侧标签页"),
        ("DocumentTabStripItemCloseTabsRightString", "关闭右侧标签页"),
        ("DocumentTabStripItemCloseTabsAboveString", "关闭上方标签页"),
        ("DocumentTabStripItemCloseTabsBelowString", "关闭下方标签页"),
        ("DocumentTabStripItemNewHorizontalDockString", "新建水平文档停靠组"),
        ("DocumentTabStripItemNewVerticalDockString", "新建垂直文档停靠组"),
        ("DocumentTabStripItemTabLayoutString", "标签页位置"),
        ("DocumentTabStripItemTabLayoutLeftString", "左侧"),
        ("DocumentTabStripItemTabLayoutTopString", "顶部"),
        ("DocumentTabStripItemTabLayoutRightString", "右侧"),
        ("DocumentTabStripItemLayoutModeString", "布局模式"),
        ("DocumentTabStripItemLayoutModeTabbedString", "标签页模式"),
        ("DocumentTabStripItemLayoutModeMdiString", "多文档窗口（MDI）"),
        ("ToolPinItemControlFloatString", "浮动"),
        ("ToolPinItemControlShowString", "显示"),
        ("ToolPinItemControlDockAsDocumentString", "停靠为文档"),
        ("ToolPinItemControlCloseString", "关闭"),
        ("ToolChromeControlFloatString", "浮动"),
        ("ToolChromeControlDockString", "停靠"),
        ("ToolChromeControlAutoHideString", "自动隐藏"),
        ("ToolChromeControlDockAsDocumentString", "停靠为文档"),
        ("ToolChromeControlCloseString", "关闭"),
        ("ToolTabStripItemFloatString", "浮动"),
        ("ToolTabStripItemFloatAllString", "全部浮动"),
        ("ToolTabStripItemDockString", "停靠"),
        ("ToolTabStripItemAutoHideString", "自动隐藏"),
        ("ToolTabStripItemDockAsDocumentString", "停靠为文档"),
        ("ToolTabStripItemCloseString", "关闭")
    ];
}
