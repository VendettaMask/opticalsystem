using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using SkiaSharp;

namespace OpticalSystemDesign.Tests;

public sealed partial class ScientificIconTests
{
    // Distinct SVG roles can still paint over one another. Check the final ink, including
    // translucent reference marks, with enough resolution for 12-DIP chevrons.
    internal static void AssertVisibleInks(Control icon, string name)
    {
        Assert.True(icon.Bounds.Width > 0 && icon.Bounds.Height > 0, name);
        using var image = SKBitmap.Decode(Render(icon, 3));
        SKColor? first = null;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var colour = image.GetPixel(x, y);
                if (colour.Alpha < 80) continue;
                first ??= colour;
                var start = first.Value;
                if (Math.Abs(start.Red - colour.Red) + Math.Abs(start.Green - colour.Green) +
                    Math.Abs(start.Blue - colour.Blue) >= 24) return;
            }
        Assert.Fail($"{icon.ActualThemeVariant}/{name} painted in a single ink ({first}).");
    }

    internal static void CheckPopup(Control popup, string name)
    {
        var icons = popup.GetVisualDescendants().OfType<LocalIcon>()
            .Where(i => i.IsEffectivelyVisible && i.IsEffectivelyEnabled).ToArray();
        Assert.NotEmpty(icons);
        foreach (var icon in icons) AssertVisibleInks(icon, icon.IconName);
        CaptureSecondary(popup, name);
    }

    internal static void CaptureSecondary(Control surface, string name, bool crop = false)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_SECONDARY_ICON_CAPTURE") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var root = TopLevel.GetTopLevel(surface)!;
        using var frame = root.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var path = Path.Combine(folder, $"{surface.ActualThemeVariant}-{name}.png");
        Control? menu = crop || surface is ContextMenu ? surface :
            (Control?)surface.FindAncestorOfType<MenuFlyoutPresenter>() ?? surface.FindAncestorOfType<FlyoutPresenter>();
        if (menu is null)
        {
            frame.Save(path, PngBitmapEncoderOptions.Default);
            return;
        }
        var origin = PixelPoint.FromPoint(menu.TranslatePoint(default, root)!.Value, root.RenderScaling);
        var bounds = new PixelRect(origin, PixelSize.FromSize(menu.Bounds.Size, root.RenderScaling))
            .Intersect(new PixelRect(frame.PixelSize));
        using var region = new WriteableBitmap(bounds.Size, frame.Dpi, frame.Format, frame.AlphaFormat);
        using (var target = region.Lock())
            frame.CopyPixels(bounds, target.Address, target.RowBytes * bounds.Height, target.RowBytes);
        region.Save(path, PngBitmapEncoderOptions.Default);
    }

    private static void CheckDropDowns(Window window, Control host, ThemeDefinition theme)
    {
        foreach (var button in host.GetVisualDescendants().OfType<Button>()
                     .Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled && b.Flyout is MenuFlyout).ToArray())
        {
            var flyout = (MenuFlyout)button.Flyout!;
            button.BringIntoView(); Tick(window);
            flyout.ShowAt(button); Tick(window);
            try
            {
                Assert.True(flyout.IsOpen);
                var items = flyout.Items.OfType<MenuItem>().ToArray();
                Assert.NotEmpty(items);
                foreach (var item in items)
                {
                    var icon = Assert.Single(item.GetVisualDescendants().OfType<LocalIcon>());
                    Assert.Equal(theme.RequestedVariant, icon.ActualThemeVariant);
                    if (item.IsEffectivelyEnabled) AssertVisibleInks(icon, icon.IconName);
                }
                CaptureSecondary(items[0], AutomationProperties.GetAutomationId(button) ?? button.Name ?? AutomationProperties.GetName(button) ?? "dropdown");
            }
            finally { flyout.Hide(); Tick(window); }
        }
    }

    [Fact]
    public async Task LineWidthAndLayerMenusKeepIconsSeparateFromChecksAndRightClickCommands()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var width = AnalysisPanel.CreateCurveWidthButton(new Border());
            width.IsVisible = true;
            var row = new StackPanel { Children = { width } };
            var window = new Window { Width = 450, Height = 280, Content = row };
            try
            {
                window.Show();
                foreach (var theme in ThemeRegistry.ConcreteThemes)
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme.SettingsValue); Tick(window);
                    CheckDropDowns(window, row, theme);
                    Assert.Single(Assert.IsType<MenuFlyout>(width.Flyout).Items.OfType<MenuItem>(), m => m.IsChecked);
                }
            }
            finally { window.Close(); }

            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            var lab = new global::OpticalSystemDesign.App.Laboratories.CoatingDesign.MainWindow { Width = 1400, Height = 900 };
            try
            {
                lab.Show(); Tick(lab);
                var header = lab.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "CoatingCompactEditorHeader");
                var tools = Assert.Single(header.GetVisualDescendants().OfType<DropDownButton>());
                var commands = Assert.IsType<MenuFlyout>(tools.Flyout).Items.OfType<MenuItem>().ToArray();
                var grid = lab.GetVisualDescendants().OfType<DataGrid>().Single(g => g.ContextMenu != null);
                var rightClick = grid.ContextMenu!.Items.OfType<MenuItem>().ToArray();
                Assert.Equal(17, commands.Length);
                Assert.Equal(commands.Select(i => i.Header), rightClick.Select(i => i.Header));
                Assert.All(commands, item => Assert.IsType<LocalIcon>(item.Icon));
                Assert.All(rightClick, item => Assert.Null(item.Icon));
                foreach (var button in lab.GetVisualDescendants().OfType<DropDownButton>())
                    if (button.Flyout is MenuFlyout menu)
                        Assert.All(menu.Items.OfType<MenuItem>(), item => Assert.IsType<LocalIcon>(item.Icon));
                CheckDropDowns(lab, lab, ThemeRegistry.FromSettings("Light"));
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    internal static void CheckActionFlyout(Button button, int count, string name)
    {
        var popup = Assert.IsAssignableFrom<Control>(Assert.IsType<Flyout>(button.Flyout).Content);
        var actions = popup.GetVisualDescendants().OfType<Button>().Where(b => b.GetType() == typeof(Button)).ToArray();
        Assert.Equal(count, actions.Length);
        foreach (var action in actions)
        {
            var icon = Assert.Single(action.GetVisualDescendants().OfType<LocalIcon>());
            if (action.IsEffectivelyEnabled) AssertVisibleInks(icon, icon.IconName);
        }
        CaptureSecondary(popup, name);
    }

    [Fact]
    public async Task LaboratoryFileAndDesignMenusShowAnIconPerAction()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create();
            Check(new CameraImagingWindow(app), ("camera-file-menu", 4));
            Check(new global::OpticalSystemDesign.App.Laboratories.InitialStructure.MainWindow(), ("RunRecords", 2), ("DesignTools", 1));

            static void Check(Window window, params (string Name, int Count)[] menus)
            {
                try
                {
                    window.Show(); Tick(window);
                    foreach (var (name, count) in menus)
                    {
                        var button = window.GetVisualDescendants().OfType<DropDownButton>().Single(b => b.Name == name);
                        Assert.Single(button.GetVisualDescendants().OfType<LocalIcon>());
                        button.Flyout!.ShowAt(button); Tick(window);
                        CheckActionFlyout(button, count, name);
                        button.Flyout.Hide(); Tick(window);
                    }
                }
                finally { window.Close(); }
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NonSequentialMenusAndExampleSubmenusUseTheActiveTheme()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var actions = new ActionManager();
            var invoked = 0;
            foreach (var command in WorkbenchAnalysisCatalog.NonSequentialRibbonCommands)
                actions.Register(command.Id, command.Label, command.Group, () => { invoked++; });
            var examples = MainWindow.CreateNonSequentialExamplesButton(_ => { invoked++; return Task.CompletedTask; });
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            foreach (var menu in WorkbenchAnalysisCatalog.NonSequentialRibbonMenus)
                row.Children.Add(MainWindow.BuildAnalysisMenuButton(menu, actions));
            row.Children.Add(examples);
            var window = new Window { Content = row, Width = 1200, Height = 760 };
            try
            {
                window.Show();
                foreach (var theme in ThemeRegistry.ConcreteThemes)
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme.SettingsValue); Tick(window);
                    CheckDropDowns(window, row, theme);
                    var flyout = Assert.IsType<MenuFlyout>(examples.Flyout);
                    flyout.ShowAt(examples); Tick(window);
                    var group = flyout.Items.OfType<MenuItem>().First();
                    group.IsSubMenuOpen = true; Tick(window);
                    CheckPopup(group.Items.OfType<MenuItem>().First(), "nonsequential-examples");
                    flyout.Hide(); Tick(window);
                    Assert.Equal(0, invoked);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AllSemanticDrawingsAndWindowActionsKeepTwoVisibleInks()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(HeadlessTestApplication));
        await session.Dispatch(() =>
        {
            string[] commands = ["activity", "blend", "box", "chevron-down", "chevron-right", "folder",
                "layers", "move", "ruler", "sliders-horizontal", "x", "zap", "calculator", "chart-line",
                "clipboard-paste", "columns-2", "copy", "list-checks", "rows-2", "scissors",
                "blocks", "circle-pause", "file-code", "gauge", "scaling"];
            var names = ScientificIconLibrary.ThemeNames("Isekai").Concat(commands).ToArray();
            Assert.Equal(261, names.Length);
            var icon = new LocalIcon { Width = 24, Height = 24 };
            var scope = new ThemeVariantScope { Width = 24, Height = 24, Child = icon };
            scope.Measure(new Size(24, 24)); scope.Arrange(new Rect(0, 0, 24, 24));
            foreach (var theme in ThemeRegistry.ConcreteThemes)
            {
                scope.RequestedThemeVariant = theme.RequestedVariant;
                foreach (var name in names)
                {
                    icon.IconName = name;
                    var artwork = ScientificIconLibrary.Resolve(name, theme.SettingsValue).Artwork!;
                    Assert.True(artwork.Roles.Count >= 2, name);
                    AssertVisibleInks(icon, name);
                }
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PrimaryDialogActionsRemainTwoToneThroughHoverAndPress()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var label = new LocalIconLabel("action-accept", "Apply");
            var button = new Button { Classes = { "accent" }, Content = label, Width = 108, Height = 36 };
            var icon = label.Children.OfType<LocalIcon>().Single();
            var window = new Window { Width = 224, Height = 96, Content = button };
            try
            {
                window.Show(); Tick(window);
                foreach (var theme in ThemeRegistry.ConcreteThemes)
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme.SettingsValue);
                    window.MouseMove(new Point(210, 90)); Tick(window);
                    var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                    Check("idle");
                    window.MouseMove(center); Tick(window); Check("hover");
                    window.MouseDown(center, MouseButton.Left); Tick(window); Check("pressed");
                    window.MouseUp(center, MouseButton.Left); Tick(window);
                    button.IsEnabled = false; Tick(window);
                    using var disabled = SKBitmap.Decode(Render(icon, 3));
                    Assert.True(HasColour(disabled, theme.Palette!.TextDisabled));
                    button.IsEnabled = true; Tick(window); Check("enabled");

                    void Check(string state)
                    {
                        var presenter = button.GetVisualDescendants().OfType<ContentPresenter>()
                            .Single(c => c.Name == "PART_ContentPresenter");
                        if (presenter.Background is ISolidColorBrush { Color.A: 255 } background)
                            Assert.True(theme.OnAccentIconPalette!.IsReadableOn(background.Color),
                                $"{theme.SettingsValue}/{state} on {background.Color}");
                        AssertVisibleInks(icon, state);
                    }
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsToolsAndInspectorKeepTheirSeparateInks()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            var window = new MicroOpticsWindow();
            try
            {
                window.Show(); Tick(window);
                var ribbon = window.GetVisualDescendants().OfType<TabControl>()
                    .Single(t => t.Items.OfType<TabItem>().Any(item => item.Name == "nano-menu-0"));
                var seen = new HashSet<string>();
                foreach (var tab in ribbon.Items.OfType<TabItem>())
                {
                    ribbon.SelectedItem = tab; Tick(window);
                    foreach (var icon in window.GetVisualDescendants().OfType<LocalIcon>()
                                 .Where(i => i.IsEffectivelyVisible && i.IsEffectivelyEnabled))
                    {
                        Assert.True(ScientificIconLibrary.Contains(icon.IconName), icon.IconName);
                        AssertVisibleInks(icon, icon.IconName);
                        seen.Add(icon.IconName);
                    }
                    CheckDropDowns(window, ribbon, ThemeRegistry.FromSettings("Light"));
                    if (tab.Name == "nano-menu-1") CaptureSecondary(window, "micro-optics");
                }
                window.ShowGrating(true); Tick(window);
                var examples = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "grating-examples");
                Assert.IsType<MenuFlyout>(examples.Flyout);
                CheckDropDowns(window, Assert.IsAssignableFrom<Control>(examples.Parent), ThemeRegistry.FromSettings("Light"));
                Assert.Contains("box", seen);
                Assert.Contains("sliders-horizontal", seen);
                Assert.Contains("zap", seen);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
