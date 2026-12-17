using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialInspectorLayoutTests
{
    [Theory]
    [InlineData("Light", "zh-CN", 320, 13, 2)]
    [InlineData("Dark", "ja-JP", 240, 13, 1.5)]
    [InlineData("Isekai", "en-US", 320, 13, 2)]
    [InlineData("Lumen", "en-US", 360, 15, 1)]
    [InlineData("Pixel", "zh-CN", 280, 13, 1)]
    [InlineData("Light", "ja-JP", 240, 18, 1.75)]
    public async Task InspectorFitsEditorsAndKeepsFooterOutsideScrollableParameters(string theme, string language, int width, int fontSize, double scale)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            var previousLanguage = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            DisplayTypography.Configure(new AppSettings { FontSize = fontSize, Theme = theme }); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("blank");
            app.NonSequential.ApplyZemaxNscImport(NonSequentialColorFringesTests.Import(), app.NonSequential.GetDesignSceneIdentity());
            var identity = app.NonSequential.GetDesignSceneIdentity();
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1500, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(window);
                var properties = Assert.IsAssignableFrom<Window>(panel.OpenObjectProperties());
                properties.Width = width; Tick(properties);
                var inspector = Find<Border>(panel, "nsc-object-inspector");
                var scroll = Find<ScrollViewer>(panel, "nsc-inspector-scroll");
                var footer = Find<Border>(panel, "nsc-inspector-footer");
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_INSPECTOR_EVIDENCE") is { } evidence)
                    File.WriteAllText(Path.Combine(evidence, $"{theme}-{language}-{width}-{fontSize}-layout.json"), System.Text.Json.JsonSerializer.Serialize(new
                    {
                        Scroll = new { Width = scroll.Bounds.Width, ViewportWidth = scroll.Viewport.Width, ExtentWidth = scroll.Extent.Width },
                        Parts = scroll.GetVisualDescendants().OfType<Control>().Where(c => c is TextBox or ComboBox or Expander || c is Avalonia.Controls.Primitives.ScrollBar && c.Name == "PART_VerticalScrollBar" && c.Bounds.Width > 0)
                            .Select(c => new { c.Name, Type = c.GetType().Name, Left = Bounds(c, scroll).Left, Right = Bounds(c, scroll).Right, c.Bounds.Width }).ToArray()
                    }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
                Assert.True(scroll.ClipToBounds);
                Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
                Assert.True(Bounds(scroll, inspector).Bottom <= Bounds(footer, inspector).Top + .01);
                Assert.InRange(Bounds(footer, inspector).Bottom, 0, inspector.Bounds.Height);
                var physics = Find<StackPanel>(panel, "nsc-section-source-physics");
                var angular = Find<StackPanel>(panel, "nsc-section-source-angular");
                Assert.False(physics.IsEffectivelyVisible); Assert.False(angular.IsEffectivelyVisible);
                Assert.True(Find<StackPanel>(panel, "nsc-section-source").IsEffectivelyVisible);
                panel.SelectPropertyTab("basic"); Tick(properties);
                var combos = new[] { Find<ComboBox>(panel, "nsc-object-kind"), Find<ComboBox>(panel, "nsc-object-reference"), Find<ComboBox>(panel, "nsc-object-container") };
                Assert.All(combos, combo => Assert.InRange(Math.Abs(Bounds(combo, inspector).Right - Bounds(combos[0], inspector).Right), 0, .01));
                Assert.All(combos, combo => Assert.InRange(Math.Abs(combo.Bounds.Width - combos[0].Bounds.Width), 0, .01));
                Capture(inspector, $"{theme}-{language}-{width}-{fontSize}-default", scale);
                foreach (var section in inspector.GetVisualDescendants().OfType<Expander>()) section.IsExpanded = true;
                Tick(window);
                panel.SelectPropertyTab("geometry"); Tick(properties);
                EnableHexagonalArray(inspector, properties);
                var scrollbar = scroll.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().FirstOrDefault(b => b.Name == "PART_VerticalScrollBar" && b.IsEffectivelyVisible && b.Bounds.Width > 0);
                foreach (var editor in inspector.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Name?.StartsWith("nsc-field-") == true))
                {
                    var bounds = Bounds(editor, scroll);
                    Assert.InRange(bounds.Left, 0, scroll.Bounds.Width);
                    Assert.InRange(bounds.Right, 0, scroll.Viewport.Width);
                    Assert.True(scrollbar is null || bounds.Right <= Bounds(scrollbar, scroll).Left + .01, $"{editor.Name} must not be covered by the scrollbar.");
                    Assert.True(editor.Bounds.Width >= 50, $"{editor.Name} is too narrow: {editor.Bounds.Width}");
                }
                panel.SelectPropertyTab("polarization"); Tick(properties);
                var last = Find<TextBox>(panel, "nsc-field-sourcePhase"); last.BringIntoView(); Tick(window);
                Assert.True(Bounds(last, scroll).Bottom <= scroll.Viewport.Height + 1);
                Assert.True(Bounds(last, scroll).Top >= -1);
                Assert.True(Bounds(scroll, inspector).Bottom <= Bounds(footer, inspector).Top + .01);
                Capture(inspector, $"{theme}-{language}-{width}-{fontSize}-scrolled", scale);
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
            }
            finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); DisplayTypography.Configure(new AppSettings()); UiLocalization.Apply(previousLanguage); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RegroupedSourceRetainsDraftsExpansionPhysicsAndAtomicUndo()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.NonSequential.ApplyZemaxNscImport(NonSequentialColorFringesTests.Import(), app.NonSequential.GetDesignSceneIdentity());
            var source = app.NonSequential.GetDocument().Objects[0];
            var original = Assert.IsType<Dto.SourceEllipseParameters>(source.Parameters);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1450, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(window);
                panel.SelectPropertyTab("source");
                Find<TextBox>(panel, "nsc-field-power").Text = "2.5";
                Find<TextBox>(panel, "nsc-field-layout").Text = "37";
                panel.SelectPropertyTab("polarization");
                Find<Button>(panel, "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                var changedRow = app.NonSequential.GetDocument().Objects[0];
                var changed = Assert.IsType<Dto.SourceEllipseParameters>(changedRow.Parameters);
                Assert.Equal(2.5, changed.PowerWatts); Assert.Equal(37, changed.LayoutRayCount); Assert.Equal(source.X, changedRow.X);
                Assert.Equal(System.Text.Json.JsonSerializer.Serialize(original.Physics), System.Text.Json.JsonSerializer.Serialize(changed.Physics)); Assert.Equal(original.AnalysisRayCount, changed.AnalysisRayCount);
                Assert.True(Find<StackPanel>(panel, "nsc-section-source-physics").IsEffectivelyVisible);
                Assert.True(app.Documents.Undo()); Tick(window);
                Assert.Equal(System.Text.Json.JsonSerializer.Serialize(source), System.Text.Json.JsonSerializer.Serialize(app.NonSequential.GetDocument().Objects[0]));
                var identity = app.NonSequential.GetDesignSceneIdentity();
                Find<TextBox>(panel, "nsc-field-power").Text = "NaN";
                Find<Button>(panel, "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                Assert.Equal("NaN", Find<TextBox>(panel, "nsc-field-power").Text);
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
                foreach (var language in new[] { UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese })
                {
                    UiLocalization.Apply(language);
                    Assert.Equal(UiLocalization.Text("偏振与相干"), Find<TextBlock>(panel, "nsc-heading-source-physics").Text);
                    Assert.Equal("NaN", Find<TextBox>(panel, "nsc-field-power").Text);
                }
            }
            finally { window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    internal static void EnableHexagonalArray(Control inspector, Window window)
    {
        var toggle = Find<CheckBox>(inspector, "nsc-field-hexArray");
        var rings = Find<TextBox>(inspector, "nsc-field-hexRings");
        var pitch = Find<TextBox>(inspector, "nsc-field-hexPitch");
        Assert.True(toggle.IsEffectivelyVisible && toggle.IsEnabled);
        Assert.False(toggle.IsChecked);
        Assert.False(rings.IsEffectivelyVisible);
        Assert.False(pitch.IsEffectivelyVisible);
        toggle.IsChecked = true;
        Tick(window);
        var scroll = Find<ScrollViewer>(inspector, "nsc-inspector-scroll");
        foreach (var field in new[] { rings, pitch })
        {
            Assert.True(field.IsEffectivelyVisible && field.IsEnabled, field.Name);
            field.BringIntoView(); Tick(window);
            Assert.InRange(Bounds(field, scroll).Top, -1, scroll.Viewport.Height);
            Assert.InRange(Bounds(field, scroll).Bottom, 0, scroll.Viewport.Height + 1);
        }
    }

    private static T Find<T>(Control panel, string name) where T : Control =>
        (panel is NonSequentialObjectEditorPanel editor ? editor.OpenPropertyControls() : panel.GetVisualDescendants()).OfType<T>().Single(c => c.Name == name);
    private static Rect Bounds(Control child, Visual parent) => new(child.TranslatePoint(default, parent)!.Value, child.Bounds.Size);
    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }
    private static void Capture(Control inspector, string name, double scale)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_INSPECTOR_EVIDENCE") is not { } directory) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(inspector.Bounds.Width * scale), (int)Math.Ceiling(inspector.Bounds.Height * scale)), new Vector(96 * scale, 96 * scale));
        bitmap.Render(inspector); bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
