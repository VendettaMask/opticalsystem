using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
public sealed class NonSequentialObjectInspectorCoverageTests
{
    [Theory]
    [InlineData("Light", "zh-CN", 320, 13, 2, false)]
    [InlineData("Dark", "ja-JP", 240, 13, 1.5, false)]
    [InlineData("Isekai", "en-US", 320, 13, 2, false)]
    [InlineData("Lumen", "en-US", 360, 15, 1, false)]
    [InlineData("Pixel", "zh-CN", 280, 13, 1, false)]
    [InlineData("Light", "ja-JP", 240, 18, 1.75, false)]
    [InlineData("Light", "en-US", 320, 13, 1, true)]
    public async Task EverySupportedObjectHasReachableGroupsAndUncoveredEditors(string theme, string language, int width, int fontSize, double scale, bool stacked)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previousLanguage = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            DisplayTypography.Configure(new AppSettings { Theme = theme, FontSize = fontSize }); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = await AllObjects(files);
            var identity = app.NonSequential.GetDesignSceneIdentity(); var revision = app.Events.Revision;
            var objects = app.NonSequential.GetDocument().Objects.GroupBy(o => o.Kind).Select(g => g.First()).ToArray();
            Assert.Equal(Enum.GetValues<Dto.NonSequentialObjectKind>().Order(), objects.Select(o => o.Kind).Order());
            var window = new Window { Width = stacked ? 950 : 1500, Height = stacked ? 600 : 900 };
            var report = new List<object>();
            try
            {
                window.Show(); Tick(window);
                foreach (var obj in objects)
                {
                    using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
                    window.Content = panel; Tick(window); panel.SelectObjects([obj.Id]); Tick(window);
                    var properties = Assert.IsAssignableFrom<Window>(panel.OpenObjectProperties());
                    properties.Width = stacked ? 760 : width;
                    Tick(properties);
                    var inspector = Find<Border>(panel, "nsc-object-inspector");
                    var scroll = Find<ScrollViewer>(panel, "nsc-inspector-scroll");
                    var footer = Find<Border>(panel, "nsc-inspector-footer");
                    Assert.True(Bounds(scroll, inspector).Bottom <= Bounds(footer, inspector).Top + .01);
                    Assert.InRange(Bounds(footer, inspector).Bottom, 0, inspector.Bounds.Height);
                    foreach (var name in new[] { "nsc-apply", "nsc-revert" })
                    {
                        var button = Bounds(Find<Button>(footer, name), footer);
                        Assert.True(button.Left >= 0 && button.Right <= footer.Bounds.Width && button.Bottom <= footer.Bounds.Height);
                    }
                    Assert.Equal(ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
                    var stem = $"{theme}-{language}-{width}-{fontSize}-{obj.Kind}";
                    var capture = theme == "Light" && language == "zh-CN" || obj.Kind == Dto.NonSequentialObjectKind.DetectorRectangle;
                    if (capture) { await Task.Delay(180); Tick(window); Capture(inspector, stem + "-default", scale); }
                    var tabs = NonSequentialPropertiesTestExtensions.Tabs(inspector);
                    Assert.Contains(tabs, t => t.Name == "nsc-tab-basic");
                    Assert.Contains(tabs, t => t.Name == "nsc-tab-display");
                    var editors = new HashSet<Control>();
                    foreach (var tab in tabs)
                    {
                        NonSequentialPropertiesTestExtensions.ClickTab(properties, tab);
                        properties.UpdateLayout();
                        ExpandAll(inspector, properties);
                        if (obj.Kind == Dto.NonSequentialObjectKind.SourceEllipse && tab.Name == "nsc-tab-geometry")
                            NonSequentialInspectorLayoutTests.EnableHexagonalArray(inspector, properties);
                        var bar = scroll.GetVisualDescendants().OfType<ScrollBar>().FirstOrDefault(b => b.Name == "PART_VerticalScrollBar" && b.IsEffectivelyVisible && b.Bounds.Width > 0);
                        var right = bar is null ? scroll.Viewport.Width : Math.Min(scroll.Viewport.Width, Bounds(bar, scroll).Left);
                        var visible = scroll.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible &&
                            c.Name?.StartsWith("nsc-", StringComparison.Ordinal) == true && c is TextBox or ComboBox or CheckBox or Button).ToArray();
                        foreach (var editor in visible)
                        {
                            Assert.True(editors.Add(editor), $"{editor.Name} appears on multiple tabs.");
                            var bounds = Bounds(editor, scroll);
                            Assert.True(bounds.Left >= -.01 && bounds.Right <= right + .01, $"{obj.Kind}/{editor.Name}: {bounds}, right edge {right}");
                            Assert.True(editor.Bounds.Width >= 40, $"{obj.Kind}/{editor.Name}: insufficient editor width {editor.Bounds.Width}");
                        }
                        var last = visible.LastOrDefault(c => c is TextBox or ComboBox);
                        if (last is not null)
                        {
                            last.BringIntoView(); Dispatcher.UIThread.RunJobs(); properties.UpdateLayout();
                            Assert.True(Bounds(last, scroll).Top >= -.01 && Bounds(last, scroll).Bottom <= scroll.Viewport.Height + 1,
                                $"{obj.Kind}/{tab.Name}/{last.Name}: last editor must remain above the apply area.");
                        }
                    }
                    Assert.NotEmpty(editors);
                    Assert.DoesNotContain(editors, e => e.Name == "nsc-field-objectX");
                    AssertTypedGroups(obj, inspector);
                    if (capture && obj.Kind is Dto.NonSequentialObjectKind.Mesh or Dto.NonSequentialObjectKind.PlaneRectangle or Dto.NonSequentialObjectKind.DetectorRectangle)
                    { await Task.Delay(180); Tick(window); Capture(inspector, stem + "-expanded-bottom", scale); }
                    report.Add(new
                    {
                        Kind = obj.Kind.ToString(),
                        Editors = editors.Count,
                        ViewportWidth = scroll.Viewport.Width,
                        ViewportHeight = scroll.Viewport.Height,
                        Sections = inspector.GetVisualDescendants().OfType<Expander>().Select(e => e.Name).ToArray()
                    });
                    Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity()); Assert.Equal(revision, app.Events.Revision);
                    window.Content = null;
                }
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_OBJECTS_EVIDENCE") is { } directory)
                    File.WriteAllText(Path.Combine(directory, $"{theme}-{language}-{width}-{fontSize}-{stacked}-coverage.json"), JsonSerializer.Serialize(report, JsonOptions));
            }
            finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); DisplayTypography.Configure(new AppSettings()); UiLocalization.Apply(previousLanguage); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NonSourceObjectsKeepParametersAndOneStepUndoWhenCommonFieldsChange()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = await AllObjects(files);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1450, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(window);
                foreach (var original in app.NonSequential.GetDocument().Objects.Where(o => o.Parameters is not Dto.SourceParameters))
                {
                    panel.SelectObjects([original.Id]); Tick(window);
                    var before = app.NonSequential.GetDesignSceneIdentity();
                    panel.SelectPropertyTab("basic");
                    Find<TextBox>(panel, "nsc-field-objectName").Text = original.Name + " edited";
                    Find<Button>(panel, "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    var changed = app.NonSequential.GetDocument().Objects.Single(o => o.Id == original.Id);
                    Assert.Equal(original.Name + " edited", changed.Name);
                    Assert.Equal(original.X, changed.X);
                    Assert.Equal(JsonSerializer.Serialize(original.Parameters, JsonOptions), JsonSerializer.Serialize(changed.Parameters, JsonOptions));
                    Assert.True(app.Documents.Undo()); Tick(window); Assert.Equal(before, app.NonSequential.GetDesignSceneIdentity());
                }
                var sphere = app.NonSequential.GetDocument().Objects.First(o => o.Kind == Dto.NonSequentialObjectKind.Sphere);
                panel.SelectObjects([sphere.Id]); Tick(window);
                var identity = app.NonSequential.GetDesignSceneIdentity();
                Find<TextBox>(panel, "nsc-field-radius").Text = "NaN";
                Find<Button>(panel, "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity()); Assert.Equal("NaN", Find<TextBox>(panel, "nsc-field-radius").Text);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static async Task<WorkbenchApplication> AllObjects(CameraSensorFileTests.TemporaryFiles files)
    {
        var app = WorkbenchApplication.Create("cooke"); app.NonSequential.ConvertFromSequential();
        var existing = app.NonSequential.GetDocument().Objects.Select(o => o.Kind).ToHashSet();
        foreach (var kind in app.NonSequential.GetObjectKinds().Where(k => !existing.Contains(k))) app.NonSequential.AddObject(kind);
        // These objects need real, earlier geometry references and have no standalone menu default.
        var parents = app.NonSequential.GetDocument().Objects;
        var lens = parents.First(o => o.Kind == Dto.NonSequentialObjectKind.StandardLens);
        var diameter = 2 * Assert.IsType<Dto.StandardLensParameters>(lens.Parameters).SemiDiameterMillimeters;
        var sphere = parents.First(o => o.Kind == Dto.NonSequentialObjectKind.Sphere);
        var cylinder = parents.First(o => o.Kind == Dto.NonSequentialObjectKind.Cylinder);
        Append(Dto.NonSequentialObjectKind.LensArray, new Dto.LensArrayParameters(new(lens.Id, 2, 1, 1,
            new(diameter + 1, 1, 1), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default)));
        Append(Dto.NonSequentialObjectKind.BooleanSolid, new Dto.BooleanSolidParameters(new("A&B", [sphere.Id, cylinder.Id], "BK7")));
        Append(Dto.NonSequentialObjectKind.SweptObject, new Dto.SweptObjectParameters(new(lens.Id,
            new(0, diameter, 0), new(0, 0, 1), new(0, 1, 0), 180, "BK7")));

        void Append(Dto.NonSequentialObjectKind kind, Dto.NonSequentialObjectParameters parameters) =>
            app.NonSequential.PasteObject(new(Guid.NewGuid(), true, true, kind, kind.ToString(), null, null,
                0, 0, 0, 0, 0, 0, parameters), app.NonSequential.GetDocument().Objects.Count);

        var path = files.Path("mesh original reference data 0123456789.stl");
        File.WriteAllText(path, "solid inspector\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid inspector\n");
        await app.NonSequential.ImportStlAsync(path, new());
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential); return app;
    }
    private static void AssertTypedGroups(Dto.NonSequentialObjectRowDto obj, Control inspector)
    {
        if (obj.Parameters is Dto.SourceParameters) Assert.NotNull(Find<StackPanel>(inspector, "nsc-section-source"));
        if (obj.Kind == Dto.NonSequentialObjectKind.DetectorRectangle)
        { Assert.NotNull(Find<StackPanel>(inspector, "nsc-section-detector-sampling")); Assert.NotNull(Find<StackPanel>(inspector, "nsc-section-detector-behavior")); }
        if (obj.Kind == Dto.NonSequentialObjectKind.Mesh) Assert.NotNull(Find<Expander>(inspector, "nsc-section-mesh-info"));
        if (obj.Kind == Dto.NonSequentialObjectKind.LensArray) Assert.NotNull(Find<TextBox>(inspector, "nsc-field-arrayTemplate"));
        if (obj.Kind == Dto.NonSequentialObjectKind.BooleanSolid) Assert.NotNull(Find<TextBox>(inspector, "nsc-field-booleanExpression"));
        if (obj.Kind == Dto.NonSequentialObjectKind.SweptObject) Assert.NotNull(Find<TextBox>(inspector, "nsc-field-sweepAngle"));
        if (obj.Parameters is Dto.OpticalAssemblyParameters assembly)
            Assert.Equal(assembly.Assembly.Interfaces.Count, inspector.GetVisualDescendants().OfType<Expander>().Count(e => e.Name?.StartsWith("nsc-section-assembly-face-", StringComparison.Ordinal) == true));
    }
    internal static void ExpandAll(Control inspector, Window window)
    {
        if (inspector is NonSequentialObjectEditorPanel editor)
        {
            window = Assert.IsAssignableFrom<Window>(editor.OpenObjectProperties());
            inspector = window;
            Tick(window);
        }
        for (var pass = 0; pass < 8; pass++)
        {
            var closed = inspector.GetVisualDescendants().OfType<Expander>().Where(e => !e.IsExpanded).ToArray();
            if (closed.Length == 0) return;
            foreach (var section in closed) section.IsExpanded = true; Tick(window);
        }
        throw new InvalidOperationException("Property sections did not expand.");
    }
    private static T Find<T>(Control panel, string name) where T : Control =>
        (panel is NonSequentialObjectEditorPanel editor ? editor.OpenPropertyControls() : panel.GetVisualDescendants()).OfType<T>().Single(c => c.Name == name);
    private static Rect Bounds(Control child, Visual parent) => new(child.TranslatePoint(default, parent)!.Value, child.Bounds.Size);
    private static void Tick(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private static void Capture(Control inspector, string name, double scale)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_OBJECTS_EVIDENCE") is not { } directory) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(inspector.Bounds.Width * scale), (int)Math.Ceiling(inspector.Bounds.Height * scale)), new Vector(96 * scale, 96 * scale));
        bitmap.Render(inspector); bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
