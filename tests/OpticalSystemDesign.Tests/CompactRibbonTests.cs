using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using SkiaSharp;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class CompactRibbonTests
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var capture = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_TOOLBAR_CAPTURE_DIR"))
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPTICAL_RIBBON_PAN_CAPTURE"));
        var builder = AppBuilder.Configure<global::OpticalSystemDesign.App.App>();
        if (capture) builder.UseSkia();
        return builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = !capture }).UseHarfBuzz();
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("Lumen")]
    [InlineData("Pixel")]
    [InlineData("Isekai")]
    public async Task RibbonTabLabelsFollowTheConfiguredFontShape(string theme)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            var reference = new TextBlock { Text = "文件(F)" };
            var items = new[] { "文件", "设置" }.Select(title =>
                (TabItem)Invoke("RibbonTab", title, new Border())).ToArray();
            var tabs = new TabControl { ItemsSource = items, SelectedIndex = 0 };
            var window = new Window
            {
                Width = 600,
                Height = 250,
                Content = new StackPanel { Children = { MainWindow.BuildRibbonFrame(tabs), reference } }
            };
            try
            {
                window.Show();
                foreach (var shape in new[] { "Bold", "Italic", "BoldItalic", "Regular" })
                {
                    DisplayTypography.Configure(new AppSettings { Theme = theme, FontShape = shape });
                    DisplayTypography.ApplyRecursively(window, AppSettings.DefaultFontSize);
                    tabs.SelectedIndex = 1 - tabs.SelectedIndex;
                    Tick(window);
                    foreach (var item in items)
                    {
                        var label = Assert.IsType<Avalonia.Controls.Primitives.AccessText>(item.Header);
                        reference.Text = label.Text!.Replace("_", "");
                        Assert.Equal(window.FontWeight, label.FontWeight);
                        Assert.Equal(window.FontStyle, label.FontStyle);
                        Assert.Equal(Faces(reference), Faces(label));
                    }
                }
            }
            finally { window.Close(); DisplayTypography.Configure(new AppSettings()); }
        }, CancellationToken.None);

        static (string, FontWeight, FontSimulations)[] Faces(TextBlock text) =>
            text.TextLayout.TextLines.SelectMany(line => line.TextRuns)
                .OfType<Avalonia.Media.TextFormatting.ShapedTextRun>()
                .Select(run => run.GlyphRun.GlyphTypeface)
                .Select(face => (face.FamilyName, face.Weight, face.FontSimulations)).ToArray();
    }

    [Theory]
    [InlineData("Light", 736, 13)]
    [InlineData("Light", 640, 13)]
    [InlineData("Light", 640, 18)]
    [InlineData("Dark", 736, 13)]
    [InlineData("Pixel", 736, 13)]
    [InlineData("Isekai", 736, 13)]
    public async Task CommandsStayHorizontalWithShortSeparatorsAndNativeOverflow(string theme, double width, double fontSize)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            DisplayTypography.Configure(new AppSettings { FontSize = fontSize });
            var buttons = new[]
            {
                Button("file-plus", "新建"), Button("folder-open", "打开"), Button("save", "保存"),
                Button("download", "导入", true), Button("upload", "导出", true), Button("aperture", "示例", true),
                Button("undo", "撤销"), Button("redo", "重做")
            };
            MainWindow.UpdateHistoryButtons(buttons[6], buttons[7], true, false);
            var groups = new[]
            {
                Group("文件", true, buttons[..3]), Group("交换与示例", true, buttons[3..6]), Group("编辑", false, buttons[6..])
            };
            var page = (ScrollViewer)Invoke("BuildRibbonPage", new object[] { groups });
            var tabs = new TabControl
            {
                SelectedIndex = 0,
                ItemsSource = new[] { (TabItem)Invoke("RibbonTab", "文件", page) }
            };
            var ribbon = MainWindow.BuildRibbonFrame(tabs);
            var workspace = new Border();
            var layout = MainWindow.BuildShellLayout(ribbon, workspace, new Border { Height = 0 });
            var window = new Window { Width = width, Height = 150, Content = layout };
            DisplayTypography.Apply(window);
            window.Show();
            try
            {
                Tick(window);
                // Resolve the shell's resource binding before replacing the
                // fixture backdrop, so glass and cutouts remain distinguishable.
                layout.ClearValue(Panel.BackgroundProperty);
                layout.Background = new SolidColorBrush(Color.Parse("#9ACBFA"));
                Tick(window);
                Assert.Equal(Color.Parse("#9ACBFA"), Assert.IsAssignableFrom<ISolidColorBrush>(layout.Background).Color);
                AssertFrame(ribbon, workspace, window, theme);
                Assert.Equal(8, buttons.Length);
                Assert.Equal(2, groups.SelectMany(g => g.GetVisualDescendants()).OfType<Border>().Count(b => b.Name == "RibbonGroupDivider"));
                Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, page.HorizontalScrollBarVisibility);
                Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, page.VerticalScrollBarVisibility);
                Assert.False(page.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
                    .Single(bar => bar.Name == "PART_HorizontalScrollBar"
                        && bar.GetVisualAncestors().OfType<ScrollViewer>().First() == page).IsVisible);
                Assert.All(buttons, button =>
                {
                    var content = Assert.IsType<Grid>(button.Content);
                    var icon = Assert.Single(content.Children.OfType<LocalIcon>());
                    var label = Assert.Single(content.Children.OfType<TextBlock>());
                    Assert.Equal(18, icon.Width);
                    Assert.Equal(18, icon.Height);
                    Assert.Equal(6, content.ColumnSpacing);
                    Assert.Equal(0, Grid.GetColumn(icon));
                    Assert.Equal(1, Grid.GetColumn(label));
                    Assert.Equal(TextWrapping.NoWrap, label.TextWrapping);
                    Assert.True(button.Bounds.Width >= 56 && button.Bounds.Height >= 36);
                    Assert.True(icon.Bounds.Right <= label.Bounds.Left);
                    Assert.InRange(Math.Abs(icon.Bounds.Center.Y - label.Bounds.Center.Y), 0, 0.5);
                    if (theme == "Light" && button.IsEnabled)
                        Assert.Equal(BlueThemeTokens.Accent, Assert.IsAssignableFrom<ISolidColorBrush>(icon.Stroke).Color);
                });
                Assert.True(page.Bounds.Height <= (fontSize == 13 ? 52 : 60), $"Toolbar too tall: {page.Bounds.Height}");
                foreach (var group in groups)
                {
                    Assert.Equal(new Thickness(0), group.BorderThickness);
                    var divider = group.GetVisualDescendants().OfType<Border>().SingleOrDefault(b => b.Name == "RibbonGroupDivider");
                    if (divider is null) continue;
                    Assert.Equal(22, divider.Bounds.Height);
                    Assert.False(divider.IsHitTestVisible);
                    Assert.Equal(VerticalAlignment.Center, divider.VerticalAlignment);
                }
                Assert.Equal(1, buttons[3].Content is Grid import ? import.Children.OfType<Polygon>().Count() : 0);
                Assert.Equal(1, buttons[4].Content is Grid export ? export.Children.OfType<Polygon>().Count() : 0);
                Assert.Equal(1, buttons[5].Content is Grid example ? example.Children.OfType<Polygon>().Count() : 0);
                if (theme == "Light" && width == 736 && fontSize == 13)
                    Assert.True(page.Extent.Width <= page.Viewport.Width + 1);
                var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_TOOLBAR_CAPTURE_DIR");
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)width * 2, 300), new Vector(192, 192));
                    bitmap.Render(window);
                    var path = System.IO.Path.Combine(directory, $"toolbar-{theme}-{width:0}-{fontSize:0}.png");
                    bitmap.Save(path, PngBitmapEncoderOptions.Default);
                    if (theme is "Light" or "Dark") AssertRenderedCorners(path, ribbon, layout);
                }
            }
            finally { window.Close(); DisplayTypography.Configure(new AppSettings()); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("Pixel")]
    [InlineData("Isekai")]
    public async Task FrameResourcesSurviveThemePageAndSizeChanges(string initialTheme)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(() =>
        {
            var application = Avalonia.Application.Current!;
            ThemeApplicationService.Apply(application, initialTheme);
            var tabs = new TabControl
            {
                SelectedIndex = 0,
                ItemsSource = new[]
                {
                    (TabItem)Invoke("RibbonTab", "文件", new Border { Height = 48 }),
                    (TabItem)Invoke("RibbonTab", "设置", new Border { Height = 60 })
                }
            };
            var ribbon = MainWindow.BuildRibbonFrame(tabs);
            var workspace = new Border();
            var layout = MainWindow.BuildShellLayout(ribbon, workspace, new Border { Height = 20 });
            var window = new Window { Width = 736, Height = 180, Content = layout };
            window.Show();
            try
            {
                foreach (var theme in new[] { initialTheme, "Pixel", "Isekai", "Dark", "Light", initialTheme })
                {
                    ThemeApplicationService.Apply(application, theme);
                    tabs.SelectedIndex = 1 - tabs.SelectedIndex;
                    window.Width = window.Width == 736 ? 480 : 736;
                    Tick(window);
                    AssertFrame(ribbon, workspace, window, theme);
                    Assert.Equal(theme == "Light" ? Colors.Transparent : ThemeRegistry.FromSettings(theme).Palette!.Workspace,
                        Assert.IsAssignableFrom<ISolidColorBrush>(layout.Background).Color);
                    Assert.Equal(window.ClientSize.Width, ribbon.Bounds.Width);
                    Assert.True(workspace.Bounds.Height > 0);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void AssertFrame(Border ribbon, Control workspace, Window window, string theme)
    {
        var radius = theme is "Light" or "Dark" ? new CornerRadius(0, 0, 8, 8) : new CornerRadius(0);
        Assert.Equal(radius, ribbon.CornerRadius);
        Assert.True(ribbon.ClipToBounds);
        Assert.Equal(new Thickness(0, 0, 0, 8), ribbon.Margin);
        var ribbonTop = ribbon.TranslatePoint(default, window)!.Value;
        var workspaceTop = workspace.TranslatePoint(default, window)!.Value;
        Assert.Equal(0, ribbonTop.X);
        Assert.Equal(0, ribbonTop.Y);
        Assert.Equal(8, workspaceTop.Y - ribbonTop.Y - ribbon.Bounds.Height);
    }

    private static void AssertRenderedCorners(string path, Border ribbon, DockPanel layout)
    {
        using var image = SKBitmap.Decode(path);
        var expected = Assert.IsAssignableFrom<ISolidColorBrush>(layout.Background).Color;
        var y = (int)(ribbon.Bounds.Bottom * 2) - 3;
        foreach (var x in new[] { 1, image.Width - 2 })
        {
            var corner = image.GetPixel(x, y);
            Assert.InRange(Math.Abs(corner.Red - expected.R), 0, 2);
            Assert.InRange(Math.Abs(corner.Green - expected.G), 0, 2);
            Assert.InRange(Math.Abs(corner.Blue - expected.B), 0, 2);
        }
        // The middle remains the command-page fill, not an entirely missing row.
        Assert.NotEqual(image.GetPixel(1, y), image.GetPixel(image.Width / 2, y));
    }

    [Theory]
    [InlineData("Light", 1462, 1.75)]
    [InlineData("Dark", 840, 1.5)]
    [InlineData("Pixel", 665, 2)]
    [InlineData("Lumen", 840, 1)]
    [InlineData("Isekai", 665, 1)]
    public async Task AnalysisStartsAtTheSameLeftEdgeAsViewEvenWhenItOverflows(string theme, double width, double scale)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            var actions = new ActionManager();
            foreach (var command in WorkbenchAnalysisCatalog.AllRibbonCommands)
                actions.Register(command.Id, command.Label, command.Group, () => { });
            var analysis = Assert.IsType<ScrollViewer>(MainWindow.BuildSequentialAnalysisRibbonPage(actions));
            var view = MainWindow.BuildRibbonPage(Group("系统布局", true, [
                Button("layout-2d", "2D视图"), Button("layout-3d", "3D视图"), Button("solid-model", "实体模型")]));
            var tabs = new TabControl { SelectedIndex = 0, ItemsSource = new[]
                { MainWindow.RibbonTab("视图", view), MainWindow.RibbonTab("分析", analysis) } };
            var ribbon = MainWindow.BuildRibbonFrame(tabs);
            var window = new Window { Width = width, Height = 104,
                Content = MainWindow.BuildShellLayout(ribbon, new Border(), new Border { Height = 0 }) };
            DisplayTypography.Apply(window);
            int LeftPixel(Visual visual) => (int)Math.Round(visual.TranslatePoint(default, window)!.Value.X * scale);
            static Button FirstCommand(ScrollViewer page) => page.GetVisualDescendants().OfType<Button>()
                .First(b => b.Classes.Contains("ribbon-command"));
            try
            {
                window.Show(); window.SetRenderScaling(scale); Tick(window);
                Assert.True(view.Extent.Width <= view.Viewport.Width);
                var first = FirstCommand(view);
                var commandLeft = LeftPixel(first);
                var iconLeft = LeftPixel(first.GetVisualDescendants().OfType<LocalIcon>().Single());
                CaptureRibbon(window, theme + "-view");
                tabs.SelectedIndex = 1; Tick(window);
                Assert.True(analysis.Extent.Width > analysis.Viewport.Width);
                CaptureRibbon(window, theme + "-analysis");
                var menu = FirstCommand(analysis);
                Assert.Equal(commandLeft, LeftPixel(menu));
                // The 18 and 22 DIP icons can round differently at fractional scales.
                var icon = menu.GetVisualDescendants().OfType<AnalysisCategoryIcon>().Single();
                Assert.InRange(Math.Abs(LeftPixel(icon) - iconLeft), 0, 1);
                analysis.Offset = new Vector(37, 0); Tick(window);
                Assert.Equal(37, analysis.Offset.X);
                var scrollPixels = (int)Math.Round(analysis.Offset.X * scale);
                Assert.InRange(Math.Abs(commandLeft - LeftPixel(menu) - scrollPixels), 0, 1);
                analysis.Offset = default; Tick(window);
                Assert.Equal(commandLeft, LeftPixel(menu));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public async Task OverflowArrowsAndMoreReachCommandsAndRestoreVisibleTabs(double scale)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(async () =>
        {
            var buttons = Enumerable.Range(0, 14).Select(_ => Button("file-open", "打开")).ToArray();
            var page = MainWindow.BuildRibbonPage(Group("文件", false, buttons));
            string[] titles = ["文件", "设置", "视图", "分析", "优化", "公差", "加工与图纸", "数据库", "实验室", "窗口", "帮助"];
            var items = titles.Select((title, i) => MainWindow.RibbonTab(title, i == 0 ? page : new Border())).ToArray();
            var tabs = new TabControl { ItemsSource = items, SelectedIndex = 0 };
            var ribbon = MainWindow.BuildRibbonFrame(tabs);
            var window = new Window { Width = 540, Height = 240, Content = new StackPanel { Children = { ribbon } } };
            Button Find(string name) => ribbon.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
            try
            {
                window.Show();
                window.SetRenderScaling(scale);
                Tick(window);
                var next = Find("RibbonNext");
                var previous = Find("RibbonPrevious");
                Assert.True(next.IsVisible);
                Assert.False(previous.IsVisible);
                next.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Task.Delay(230);
                Tick(window);
                Assert.True(page.Offset.X > 0 && previous.IsVisible);
                Assert.True(page.Offset.X <= buttons[0].Bounds.Width + 12);
                previous.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Task.Delay(230);
                Tick(window);
                Assert.InRange(page.Offset.X, 0, 1);

                // A command can be obscured by the back arrow while still inside the viewport.
                var second = buttons[1].TranslatePoint(default, page)!.Value.X;
                page.Offset = new Vector(second - 12, 0); Tick(window);
                Assert.True(previous.IsVisible);
                previous.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Task.Delay(230); Tick(window);
                Assert.True(buttons[1].TranslatePoint(default, window)!.Value.X >= previous.Bounds.Right);

                var more = Assert.IsType<DropDownButton>(Find("RibbonMoreTabs"));
                var menu = Assert.IsType<MenuFlyout>(more.Flyout);
                Assert.True(more.IsVisible);
                Assert.Equal(0, items[^1].Bounds.Width);
                menu.ShowAt(more);
                Tick(window);
                var links = menu.Items.OfType<MenuItem>().Where(i => i.IsVisible).ToArray();
                Assert.Equal(items.Count(i => i.Bounds.Width == 0), links.Length);
                Assert.All(links, i => Assert.True(i.Bounds.Width > 0));
                links[^1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.Hide();
                Tick(window);
                Assert.Same(items[^1], tabs.SelectedItem);
                Assert.True(items[^1].Bounds.Width > 0);
                Assert.False(next.IsVisible || previous.IsVisible);
                window.Width = 1800;
                Tick(window);
                Assert.False(more.IsVisible);
                Assert.All(items, i => Assert.True(i.Bounds.Width > 0));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", 1)]
    [InlineData("Dark", 1.5)]
    [InlineData("Pixel", 2)]
    [InlineData("Isekai", 1)]
    [InlineData("Lumen", 1.5)]
    public async Task OverflowDragLeavesTheExactOffsetAndNeverInvokesThePressedCommand(string theme, double scale)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            var commands = new[]
            {
                Button("optimization-focus", "快速聚焦"), Button("optimization-adjust", "快速调整"),
                Button("settings-general", "滑块"), Button("optimization-visual", "可视化优化器"),
                Button("merit-function-editor", "评价函数编辑器"), Button("optimization-wizard", "优化向导"),
                Button("action-run", "执行优化"),
                Button("optimization-variables-clear", "移除所有变量"),
                Button("radius-variables", "设全部半径变量"), Button("thickness-variables", "设全部厚度变量"),
                Button("optimization-random-search", "随机扰动搜索")
            };
            int clicks = 0;
            foreach (var command in commands) command.Click += (_, _) => clicks++;
            var page = MainWindow.BuildRibbonPage(Group("手动调整", true, commands[..4]),
                Group("自动优化", true, commands[4..7]), Group("变量", false, commands[7..10]),
                Group("搜索算法", false, commands[10..]));
            var fitting = MainWindow.BuildRibbonPage(Group("公差分析", false, [Button("tolerance-wizard", "公差向导")]));
            var tabs = new TabControl { SelectedIndex = 0, ItemsSource = new[]
                { MainWindow.RibbonTab("优化", page), MainWindow.RibbonTab("公差", fitting) } };
            var ribbon = MainWindow.BuildRibbonFrame(tabs);
            var layout = MainWindow.BuildShellLayout(ribbon, new Border(), new Border { Height = 0 });
            var window = new Window { Width = 665, Height = 104, Content = layout };
            DisplayTypography.Apply(window);
            Button Find(string name) => ribbon.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
            Point Center(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;
            try
            {
                window.Show(); window.SetRenderScaling(scale); Tick(window);
                var next = Find("RibbonNext");
                var previous = Find("RibbonPrevious");
                Assert.True(next.IsVisible);
                Assert.False(previous.IsVisible);
                var start = Center(commands[3]);
                var end = start - new Vector(37, 0);
                window.MouseMove(start); window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton); Tick(window);
                var dragged = page.Offset.X;
                Assert.InRange(dragged, 36, 38);
                Assert.InRange(Math.Abs(Center(commands[3]).X - end.X), 0, 1);
                window.MouseUp(end, MouseButton.Left); Tick(window);
                await Task.Delay(220); Tick(window);
                Assert.Equal(0, clicks);
                Assert.Equal(dragged, page.Offset.X);
                Assert.True(previous.IsVisible);
                CaptureRibbon(window, theme);
                // The narrow blank strip beside the arrow has a masked command underneath.
                var masked = previous.TranslatePoint(new Point(previous.Bounds.Width + 1, previous.Bounds.Height / 2), window)!.Value;
                window.MouseMove(masked); window.MouseDown(masked, MouseButton.Left);
                window.MouseUp(masked, MouseButton.Left); Tick(window);
                Assert.Equal(0, clicks);
                Assert.Equal(dragged, page.Offset.X);
                var point = Center(commands[2]);
                window.MouseMove(point); window.MouseDown(point, MouseButton.Left);
                window.MouseMove(point + new Vector(2, 0), RawInputModifiers.LeftMouseButton);
                window.MouseUp(point, MouseButton.Left); Tick(window);
                Assert.Equal(1, clicks);
                window.MouseWheel(point, new Vector(0, -1)); Tick(window);
                Assert.InRange(page.Offset.X - dragged, 71, 73);
                window.MouseWheel(point, new Vector(0, 1)); Tick(window);
                Assert.Equal(dragged, page.Offset.X);
                var arrow = Center(next);
                window.MouseMove(arrow); window.MouseDown(arrow, MouseButton.Left);
                await Task.Delay(240); Tick(window);
                var once = page.Offset.X;
                Assert.InRange(once - dragged, 1, 185);
                await Task.Delay(560); Tick(window);
                window.MouseUp(arrow, MouseButton.Left); await Task.Delay(230); Tick(window);
                Assert.True(page.Offset.X > once);
                Assert.Equal(1, clicks);
                var space = page.TranslatePoint(new Point(12, 2), window)!.Value;
                var offset = page.Offset.X;
                window.MouseMove(space); window.MouseDown(space, MouseButton.Left);
                var shifted = space + new Vector(19, 0);
                window.MouseMove(shifted, RawInputModifiers.LeftMouseButton); Tick(window);
                window.MouseUp(shifted, MouseButton.Left); Tick(window);
                Assert.InRange(offset - page.Offset.X, 18, 20);
                Assert.Equal(1, clicks);
                tabs.SelectedIndex = 1; Tick(window);
                Assert.False(next.IsVisible || previous.IsVisible);
                Assert.Equal(0, fitting.Offset.X);
                tabs.SelectedIndex = 0; Tick(window);
                window.Width = 2400; Tick(window);
                Assert.False(next.IsVisible || previous.IsVisible);
                Assert.Equal(0, page.Offset.X);
                Assert.Equal(default, page.Margin);
                Assert.Null(page.OpacityMask);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HistoryAvailabilityExplainsDisabledCommandsAndClearsStaleReasons()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CompactRibbonTests));
        await session.Dispatch(() =>
        {
            var undo = Button("undo", "撤销");
            var redo = Button("redo", "重做");
            MainWindow.UpdateHistoryButtons(undo, redo, false, false);
            Assert.False(undo.IsEnabled); Assert.False(redo.IsEnabled);
            Assert.Equal("当前没有可撤销的操作", ToolTip.GetTip(undo));
            Assert.Equal("当前没有可重做的操作", AutomationProperties.GetHelpText(redo));
            Assert.True(ToolTip.GetShowOnDisabled(undo));
            MainWindow.UpdateHistoryButtons(undo, redo, true, true);
            Assert.True(undo.IsEnabled); Assert.True(redo.IsEnabled);
            Assert.Null(AutomationProperties.GetHelpText(undo));
            Assert.Null(AutomationProperties.GetHelpText(redo));
            Assert.Equal("撤销", ToolTip.GetTip(undo));
            Assert.Equal("重做", ToolTip.GetTip(redo));
            MainWindow.UpdateHistoryButtons(null, null, false, false);
        }, CancellationToken.None);
    }

    private static Button Button(string icon, string label, bool dropdown = false)
    {
        var content = (Control)Invoke(dropdown ? "RibbonDropDownCommandContent" : "RibbonCommandContent", icon, label);
        var button = dropdown ? new DropDownButton() : new Button();
        button.Content = content;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Classes.Add("ribbon-command");
        if (dropdown) button.Classes.Add("ribbon-dropdown");
        AutomationProperties.SetName(button, label);
        Invoke("BindRibbonCommandLayout", button);
        Invoke("BindRibbonCommandChrome", button);
        Invoke("AttachRibbonCommandHover", button, content);
        return button;
    }

    private static Border Group(string title, bool divider, Button[] buttons) =>
        (Border)Invoke("RibbonGroup", title, divider, buttons.Cast<Control>().ToArray());

    private static object Invoke(string name, params object[] arguments) =>
        typeof(MainWindow).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == name && method.GetParameters().Length == arguments.Length)
            .Invoke(null, arguments)!;

    private static void CaptureRibbon(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_RIBBON_PAN_CAPTURE") is not { } directory) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(System.IO.Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
