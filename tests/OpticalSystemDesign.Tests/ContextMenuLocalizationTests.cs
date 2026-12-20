using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Localization;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class ContextMenuLocalizationTests
{
    [Fact]
    public void MenuBindingLabelsRemainVisibleToTheLocalizationExtractor()
    {
        var occurrences = LocalizationExtractor.Extract("""
            class View {
              void Build() {
                UiLocalization.BindMenuItem(new MenuItem(), "固定菜单标签");
                other.BindMenuItem(model, "用户数据");
              }
            }
            """, "Menu.cs");
        Assert.Contains(occurrences, item => item.Source == "固定菜单标签");
        Assert.DoesNotContain(occurrences, item => item.Source == "用户数据");
    }

    [Theory]
    [InlineData("DefaultTextBoxContextFlyout")]
    [InlineData("HorizontalTextBoxContextFlyout")]
    [InlineData("SelectableTextBlockContextFlyout")]
    [InlineData("VerticalScrollBarContextFlyout")]
    [InlineData("HorizontalScrollBarContextFlyout")]
    public async Task NativeEditingAndScrollingMenusFollowLanguageAndPreserveData(string resource)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var app = Avalonia.Application.Current!;
            ThemeApplicationService.Apply(app, "Light"); UiLocalization.Apply(UiLocalization.Chinese);
            var text = UiLocalization.Preserve(new TextBox { Text = "Copy 001 N-BK7 用户输入", Width = 300 });
            text.SelectionStart = 0; text.SelectionEnd = 8;
            var selectable = UiLocalization.Preserve(new SelectableTextBlock { Text = "Copy 001 N-BK7 用户输入" });
            var scroll = new ScrollBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 27,
                Orientation = resource.StartsWith("Horizontal", StringComparison.Ordinal) ? Orientation.Horizontal : Orientation.Vertical
            };
            Control owner = resource.Contains("ScrollBar", StringComparison.Ordinal) ? scroll
                : resource.StartsWith("Selectable", StringComparison.Ordinal) ? selectable : text;
            var window = new Window { Width = 700, Height = 500, Content = new StackPanel { Children = { text, selectable, scroll } } };
            FlyoutBase? flyout = null;
            try
            {
                window.Show(); Tick(window);
                flyout = Assert.IsAssignableFrom<FlyoutBase>(owner.FindResource(resource));
                var sources = resource.Contains("ScrollBar", StringComparison.Ordinal)
                    ? resource.StartsWith("Vertical", StringComparison.Ordinal)
                        ? new[] { "滚动到此处", "滚动到顶部", "滚动到底部", "向上翻页", "向下翻页", "向上滚动", "向下滚动" }
                        : new[] { "滚动到此处", "滚动到最左侧", "滚动到最右侧", "向左翻页", "向右翻页", "向左滚动", "向右滚动" }
                    : resource.StartsWith("Selectable", StringComparison.Ordinal) ? new[] { "复制" } : new[] { "剪切", "复制", "粘贴" };
                flyout.ShowAt(owner); Tick(window);
                foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese })
                {
                    UiLocalization.Apply(language); Tick(window);
                    Assert.True(flyout.IsOpen);
                    Assert.Equal(sources.Select(UiLocalization.Text).Order(), FlyoutLabels(flyout).Order());
                    Assert.Equal("Copy 001 N-BK7 用户输入", text.Text);
                    Assert.Equal("Copy 001 N-BK7 用户输入", selectable.Text);
                    Assert.Equal(27, scroll.Value);
                    Assert.Equal((0, 8), (text.SelectionStart, text.SelectionEnd));
                    flyout.Hide(); flyout.ShowAt(owner); Tick(window);
                    Assert.Equal(sources.Select(UiLocalization.Text).Order(), FlyoutLabels(flyout).Order());
                }
                ThemeApplicationService.Apply(app, "Isekai"); Tick(window);
                Assert.Equal(UiLocalization.English, UiLocalization.CurrentLanguage);
                Assert.Equal(sources.Select(UiLocalization.Text).Order(), FlyoutLabels(flyout).Order());
            }
            finally { flyout?.Hide(); window.Close(); ThemeApplicationService.Apply(app, "Light"); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LensAndCoatingEditorContextMenusRoundTripWithoutEditingTheirModels()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.English);
            using var application = WorkbenchApplication.Create("cooke");
            using var lens = new LensEditorPanel(application.Prescription, application.Events, new SurfaceSelectionService());
            var window = new Window { Width = 1100, Height = 700, Content = lens };
            var coating = new global::OpticalSystemDesign.App.Laboratories.CoatingDesign.MainWindow();
            var lensMenu = Field<ContextMenu>(lens, "_surfaceContextMenu");
            var layerTable = Field<DataGrid>(coating, "_table");
            var layerMenu = Assert.IsType<ContextMenu>(layerTable.ContextMenu);
            try
            {
                window.Show(); coating.Show(); Tick(window); Tick(coating);
                var revision = application.Events.Revision;
                var layerRows = layerTable.ItemsSource!.Cast<object>().ToArray();
                var flyouts = coating.GetVisualDescendants().OfType<DropDownButton>()
                    .Select(button => button.Flyout).OfType<MenuFlyout>().Distinct().ToArray();
                Assert.True(flyouts.Length >= 5);
                foreach (var language in new[] { UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese })
                {
                    lensMenu.Open(Field<DataGrid>(lens, "_grid")); layerMenu.Open(); Tick(window); Tick(coating);
                    UiLocalization.Apply(language); Tick(window); Tick(coating);
                    AssertMenu(lensMenu, "下插入", "上插入", "下插入坐标间断", "上插入坐标间断", "复制", "粘贴", "删除");
                    AssertMenu(layerMenu, "撤销", "重做", "复制", "删除", "所选上移", "所选下移", "复制到剪贴板", "剪切膜层", "粘贴膜层",
                        "全选", "反转层序", "固定所选", "释放所选", "批量厚度", "批量替换材料", "堆栈公式", "表面与评价设置");
                    lensMenu.Close(); layerMenu.Close();
                    foreach (var flyout in flyouts)
                    {
                        // Canonical Tag values stay unchanged; closed labels must already be current.
                        foreach (var item in flyout.Items.OfType<MenuItem>().Where(item => item.Tag is string))
                            Assert.Equal(UiLocalization.Text((string)item.Tag!), item.Header);
                        flyout.ShowAt(layerTable); Tick(coating);
                        foreach (var item in flyout.Items.OfType<MenuItem>().Where(item => item.Tag is string))
                            Assert.Equal(UiLocalization.Text((string)item.Tag!), item.Header);
                        if (flyout.Items.OfType<MenuItem>().FirstOrDefault()?.Header is "CSV")
                            Assert.Equal(new[] { "CSV", "TSV", UiLocalization.Text("复制全部") }, flyout.Items.OfType<MenuItem>().Select(item => item.Header));
                        flyout.Hide();
                    }
                    Assert.Equal(revision, application.Events.Revision);
                    Assert.Equal(layerRows, layerTable.ItemsSource.Cast<object>());
                }
            }
            finally { lensMenu.Close(); layerMenu.Close(); window.Close(); coating.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PlotMenusAndNestedSampleMenusRoundTripWithoutChangingSelectionsOrCommands()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.English);
            var host = new Border();
            var curve = AnalysisPanel.CreateCurveWidthButton(host); curve.IsVisible = true;
            var calls = 0;
            var examples = global::OpticalSystemDesign.App.MainWindow.CreateSequentialExamplesButton(_ => { calls++; return Task.CompletedTask; });
            var window = new Window { Width = 1000, Height = 700, Content = new StackPanel { Children = { curve, examples } } };
            var curveMenu = Assert.IsType<MenuFlyout>(curve.Flyout);
            var exampleMenu = Assert.IsType<MenuFlyout>(examples.Flyout);
            try
            {
                window.Show(); Tick(window);
                var selection = curveMenu.Items.OfType<MenuItem>().Single(item => item.IsChecked).Tag;
                var categories = exampleMenu.Items.OfType<MenuItem>().ToArray();
                var groups = SequentialExampleCatalog.Groups.ToArray();
                Assert.Equal(groups.Length, categories.Length);
                foreach (var language in new[] { UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese, UiLocalization.English })
                {
                    curveMenu.ShowAt(curve); Tick(window);
                    UiLocalization.Apply(language); Tick(window);
                    Assert.Equal(new[] { "细", "标准", "粗" }.Select(UiLocalization.Text), curveMenu.Items.OfType<MenuItem>().Select(item => item.Header));
                    Assert.Equal(selection, curveMenu.Items.OfType<MenuItem>().Single(item => item.IsChecked).Tag);
                    curveMenu.Hide();
                    exampleMenu.ShowAt(examples); Tick(window);
                    for (var index = 0; index < categories.Length; index++)
                    {
                        var category = categories[index]; category.IsSubMenuOpen = true; Tick(window);
                        Assert.Equal(UiLocalization.Text(groups[index].DisplayName), category.Header);
                        Assert.Equal(groups[index].Examples.Select(example => UiLocalization.Text(example.Name)),
                            category.Items.OfType<MenuItem>().Select(item => Assert.Single(Assert.IsType<LocalIconLabel>(item.Header).Children.OfType<TextBlock>()).Text));
                        category.IsSubMenuOpen = false;
                    }
                    exampleMenu.Hide();
                }
                Assert.Equal(0, calls);
            }
            finally { curveMenu.Hide(); exampleMenu.Hide(); window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GuidePdfContextMenuUpdatesWhileOpenAndWhenCreatedInAnotherLanguage()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.Chinese);
            var guide = new UserGuidePanel([]);
            var window = new Window { Width = 1100, Height = 800, Content = guide };
            ContextMenu? opened = null;
            using var subscription = ContextMenu.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) => opened = menu);
            try
            {
                window.Show(); Tick(window);
                var button = Field<Button>(guide, "_pdfExport");
                foreach (var initial in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                {
                    UiLocalization.Apply(initial); Tick(window);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    Assert.NotNull(opened);
                    Assert.All(opened.Items.OfType<MenuItem>(), item => Assert.IsType<LocalIcon>(item.Icon));
                    ScientificIconTests.CheckPopup(opened, $"guide-export-{initial}");
                    var enabled = opened.Items.OfType<MenuItem>().Select(item => item.IsEnabled).ToArray();
                    foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                    {
                        UiLocalization.Apply(language); Tick(window);
                        string[] expected = language switch
                        {
                            UiLocalization.English => ["Export current chapter", "Export all calculation chapters", "Export the complete guide"],
                            UiLocalization.Japanese => ["現在の章を出力", "計算原理をすべて出力", "ガイド全体を出力"],
                            _ => ["导出当前章节", "导出全部计算原理", "导出完整指南"]
                        };
                        Assert.True(opened.IsOpen);
                        Assert.Equal(expected, opened.Items.OfType<MenuItem>().Select(item => item.Header));
                        Assert.Equal(enabled, opened.Items.OfType<MenuItem>().Select(item => item.IsEnabled));
                    }
                    opened.Close();
                }
            }
            finally { opened?.Close(); window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    private static string[] FlyoutLabels(FlyoutBase flyout) => flyout switch
    {
        MenuFlyout menu => menu.Items.OfType<MenuItem>().Select(item => Assert.IsType<string>(item.Header)).ToArray(),
        Flyout { Content: Control content } => content.GetVisualDescendants().Prepend(content).OfType<TextBlock>()
            .Select(text => text.Text).OfType<string>().Where(text => !string.IsNullOrWhiteSpace(text)).Distinct().ToArray(),
        _ => throw new Xunit.Sdk.XunitException($"Unexpected native flyout: {flyout.GetType().FullName}")
    };
    private static void AssertMenu(ContextMenu menu, params string[] sources) =>
        Assert.Equal(sources.Select(UiLocalization.Text), menu.Items.OfType<MenuItem>().Select(item => item.Header));
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }
}
