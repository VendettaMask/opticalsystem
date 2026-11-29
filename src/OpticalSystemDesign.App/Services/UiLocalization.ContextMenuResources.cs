using Avalonia.Controls;

namespace OpticalSystemDesign.App.Services;

internal static partial class UiLocalization
{
    /// <summary>Keep fixed menu labels canonical even when created in another language or closed.</summary>
    internal static MenuItem BindMenuItem(MenuItem item, string source)
    {
        BindLanguage(item, () => item.Header = Text(source));
        return item;
    }

    // Native editing and scrollbar menus are supplied by Avalonia, outside App source extraction.
    // Keep their original commands and bind the shared resource strings, including closed menus.
    internal static void InstallContextMenuResources(global::Avalonia.Application application) =>
        BindLanguage(application, () =>
        {
            foreach (var (key, source) in ContextMenuResources)
                application.Resources[key] = Text(source);
        });

    private static readonly (string Key, string Source)[] ContextMenuResources =
    [
        ("StringTextFlyoutCutText", "剪切"),
        ("StringTextFlyoutCopyText", "复制"),
        ("StringTextFlyoutPasteText", "粘贴"),
        ("StringScrollBarScrollHere", "滚动到此处"),
        ("StringScrollBarTop", "滚动到顶部"),
        ("StringScrollBarBottom", "滚动到底部"),
        ("StringScrollBarPageUp", "向上翻页"),
        ("StringScrollBarPageDown", "向下翻页"),
        ("StringScrollBarScrollUp", "向上滚动"),
        ("StringScrollBarScrollDown", "向下滚动"),
        ("StringScrollBarLeftEdge", "滚动到最左侧"),
        ("StringScrollBarRightEdge", "滚动到最右侧"),
        ("StringScrollBarPageLeft", "向左翻页"),
        ("StringScrollBarPageRight", "向右翻页"),
        ("StringScrollBarScrollLeft", "向左滚动"),
        ("StringScrollBarScrollRight", "向右滚动")
    ];
}
