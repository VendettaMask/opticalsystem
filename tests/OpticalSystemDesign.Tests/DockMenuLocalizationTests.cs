using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class DockMenuLocalizationTests
{
    [Fact]
    public async Task NativeDocumentMenuAndSubmenusFollowLanguageWhileOpenAndAfterReopening()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var app = Avalonia.Application.Current!;
            ThemeApplicationService.Apply(app, "Light");
            UiLocalization.Apply(UiLocalization.Chinese);
            using var application = WorkbenchApplication.Create();
            using var panels = new PanelManager(application, new AppSettings(),
                new WorkspaceSessionStore(Path.Combine(Path.GetTempPath(), "dock-menu-language", Guid.NewGuid().ToString("N"))));
            var window = new Window { Width = 1200, Height = 800, Content = panels.WorkspaceControl };
            NativeMenu? menu = null;
            try
            {
                window.Show(); Tick(window);
                var tab = window.GetVisualDescendants().OfType<DocumentTabStripItem>().First();
                menu = new NativeMenu(tab.FindResource("DocumentTabStripItemContextMenu"), attached: true);
                menu.Open(tab); Tick(window);
                var items = MenuItems(menu.Items).ToArray();
                Assert.Equal(18, items.Length);
                var commands = items.Select(item => (item.Command, item.CommandParameter)).ToArray();
                var revision = application.Events.Revision;
                var documentIds = panels.Factory.PrimaryDocumentDock!.VisibleDockables!.Select(item => item.Id).ToArray();

                // Covers closed submenus as well as their first actual popup realization.
                AssertHeaders(menu, UiLocalization.Chinese);
                foreach (var language in new[] { UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese })
                {
                    foreach (var parent in menu.Items.OfType<MenuItem>().Where(item => item.Items.Count > 0))
                    {
                        parent.IsSubMenuOpen = true; Tick(window);
                        UiLocalization.Apply(language); Tick(window);
                        Assert.True(menu.IsOpen);
                        Assert.True(parent.IsSubMenuOpen);
                        AssertHeaders(menu, language);
                        Assert.Equal(commands, items.Select(item => (item.Command, item.CommandParameter)).ToArray());
                        parent.IsSubMenuOpen = false;
                    }
                    menu.Close();
                    UiLocalization.Apply(language); Tick(window);
                    menu.Open(tab); Tick(window);
                    AssertHeaders(menu, language);
                }

                // The existing fixed-English theme policy also applies to these native resources.
                ThemeApplicationService.Apply(app, "Isekai"); Tick(window);
                UiLocalization.Apply(UiLocalization.Chinese); Tick(window);
                AssertHeaders(menu, UiLocalization.English);
                ThemeApplicationService.Apply(app, "Light");
                UiLocalization.Apply(UiLocalization.Japanese); Tick(window);
                menu.Close();
                Assert.Equal(documentIds, panels.Factory.PrimaryDocumentDock.VisibleDockables!.Select(item => item.Id));
                var existingTabs = window.GetVisualDescendants().OfType<DocumentTabStripItem>().ToHashSet();
                panels.ShowMaterialLibrary(); Tick(window);
                var laterTab = window.GetVisualDescendants().OfType<DocumentTabStripItem>().First(item => !existingTabs.Contains(item));
                menu = new NativeMenu(laterTab.FindResource("DocumentTabStripItemContextMenu"), attached: true);
                menu.Open(laterTab); Tick(window);
                AssertHeaders(menu, UiLocalization.Japanese);
                Assert.Equal(revision, application.Events.Revision);
            }
            finally
            {
                menu?.Close(); window.Close();
                ThemeApplicationService.Apply(app, "Light"); UiLocalization.Apply(UiLocalization.Chinese);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeToolMenuResourcesFollowAllSupportedLanguages()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var app = Avalonia.Application.Current!;
            ThemeApplicationService.Apply(app, "Light");
            var owner = new Button();
            var window = new Window { Content = owner };
            try
            {
                window.Show(); Tick(window);
                foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese })
                {
                    UiLocalization.Apply(language); Tick(window);
                    // Load the vendor's real menus, rather than recreating equivalent MenuItems.
                    foreach (var resource in new[] { "ToolTabStripItemContextMenu", "ToolChromeControlContextMenu", "ToolPinItemControlContextMenu" })
                    {
                        var menu = new NativeMenu(window.FindResource(resource));
                        menu.Open(owner); Tick(window);
                        try
                        {
                            var headers = MenuItems(menu.Items).Select(item => Assert.IsType<string>(item.Header)).ToArray();
                            Assert.NotEmpty(headers);
                            Assert.Contains(UiLocalization.Text("浮动"), headers);
                            Assert.Contains(UiLocalization.Text("关闭"), headers);
                            Assert.All(headers, header => Assert.Contains(header, new[]
                            {
                                UiLocalization.Text("浮动"), UiLocalization.Text("全部浮动"), UiLocalization.Text("停靠"),
                                UiLocalization.Text("自动隐藏"), UiLocalization.Text("停靠为文档"), UiLocalization.Text("关闭"), UiLocalization.Text("显示")
                            }));
                        }
                        finally { menu.Close(); }
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    private static void AssertHeaders(NativeMenu menu, string language)
    {
        string[] expected = language switch
        {
            UiLocalization.English => ["Float", "Float all", "Close", "Close other tabs", "Close all tabs",
                "Close tabs to the left", "Close tabs above", "Close tabs to the right", "Close tabs below",
                "New Horizontal Document Dock", "New Vertical Document Dock", "Tab Layout", "Left", "Top", "Right",
                "Layout Mode", "Tabbed", "Multiple documents (MDI)"],
            UiLocalization.Japanese => ["フローティング", "すべてフローティング", "閉じる", "他のタブを閉じる", "すべてのタブを閉じる",
                "左側のタブを閉じる", "上のタブを閉じる", "右側のタブを閉じる", "下のタブを閉じる",
                "新しい水平ドキュメントドック", "新しい垂直ドキュメントドック", "タブの配置", "左", "上", "右",
                "レイアウトモード", "タブ形式", "マルチドキュメント（MDI）"],
            _ => ["浮动", "全部浮动", "关闭", "关闭其他标签页", "关闭所有标签页",
                "关闭左侧标签页", "关闭上方标签页", "关闭右侧标签页", "关闭下方标签页",
                "新建水平文档停靠组", "新建垂直文档停靠组", "标签页位置", "左侧", "顶部", "右侧",
                "布局模式", "标签页模式", "多文档窗口（MDI）"]
        };
        Assert.Equal(expected, MenuItems(menu.Items).Select(item => item.Header));
    }

    private static IEnumerable<MenuItem> MenuItems(IEnumerable<object?> items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            yield return item;
            foreach (var child in MenuItems(item.Items)) yield return child;
        }
    }

    // Dock uses ContextMenu for document/pinned menus and MenuFlyout for tool tabs.
    private sealed class NativeMenu(object? value, bool attached = false)
    {
        internal IEnumerable<object?> Items => value switch
        {
            ContextMenu menu => menu.Items,
            MenuFlyout menu => menu.Items,
            _ => throw new Xunit.Sdk.XunitException($"Unexpected native Dock menu: {value?.GetType().Name ?? "null"}")
        };
        internal bool IsOpen => value switch { ContextMenu menu => menu.IsOpen, MenuFlyout menu => menu.IsOpen, _ => false };
        internal void Open(Control owner)
        {
            if (value is ContextMenu context)
            {
                if (attached) context.Open();
                else context.Open(owner);
            }
            else if (value is MenuFlyout flyout) flyout.ShowAt(owner);
            else throw new Xunit.Sdk.XunitException("The native Dock menu resource is missing.");
        }
        internal void Close()
        {
            if (value is ContextMenu context) context.Close();
            else if (value is MenuFlyout flyout) flyout.Hide();
        }
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }
}
