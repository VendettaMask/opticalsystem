using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialCompletePictureEditorTests
{
    [Fact]
    public async Task EscapedPathsFitInTheViewportAndRayVisibilityInvalidatesOnlyTheFit()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("blank"); app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(); await panel.SceneRefresh; Tick(); await panel.SceneRefresh; Tick();
                var model = panel.GetVisualDescendants().OfType<OpticSceneControl>().Single(); var scene = model.Scene!.ThreeDimensional!;
                var all = scene.Surfaces.SelectMany(s => s.Faces.SelectMany(f => f.Points)).Concat(scene.Rays.SelectMany(r => r.Points)).ToArray();
                var cx = (all.Min(p => p.X) + all.Max(p => p.X)) / 2; var cy = (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2; var cz = (all.Min(p => p.Z) + all.Max(p => p.Z)) / 2;
                var field = typeof(OpticSceneControl).GetField("_objectFitScale", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                var scale = (double)field.GetValue(model)!; Assert.NotEmpty(scene.Rays);
                foreach (var point in scene.Rays.SelectMany(r => r.Points))
                {
                    var projected = model.ProjectDirectionToView(new(point.X - cx, point.Y - cy, point.Z - cz));
                    Assert.InRange(Math.Abs(projected.X * scale), 0, model.Bounds.Width / 2 - 20); Assert.InRange(Math.Abs(projected.Y * scale), 0, model.Bounds.Height / 2 - 20);
                }
                var session = app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id;
                model.ShowRays = false; model.InvalidateVisual(); Tick(); Assert.True((double)field.GetValue(model)! > scale);
                model.ShowRays = true; model.InvalidateVisual(); Tick(); Assert.Equal(scale, (double)field.GetValue(model)!, 10);
                Assert.Equal(session, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id); Assert.False(new OpticSceneControl().IncludeRayPathsInObjectFit);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_PICTURE_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize((int)model.Bounds.Width, (int)model.Bounds.Height), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(folder, "source-only-complete-escape.png"), PngBitmapEncoderOptions.Default);
                }
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task ActualModelShowsAllSourcesAndTheDisplayLimitChangesWithoutRetracing(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("three.staropt");
            await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: NonSequentialDisplaySampleTests.MultiSourceScene()), path);
            using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(path); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1500, Height = 1000, Content = panel }; window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show(); Tick(); await panel.SceneRefresh; Tick(); await panel.SceneRefresh; Tick();
                var model = panel.GetVisualDescendants().OfType<OpticSceneControl>().Single(); var initial = app.NonSequentialAnalysis.GetCurrentLayoutSession()!;
                Assert.True(model.IncludeRayPathsInObjectFit); Assert.Equal(OpticSceneRayColorMode.Wavelength, model.RayColorMode);
                var revision = app.Events.Revision; Assert.Equal(800, model.Scene!.ThreeDimensional!.Rays.Count); CheckSources();
                Assert.Contains(UiLocalization.Format("显示 {0}/{1} 条光路", 800, 1350), Scope().Text);
                Capture("800"); var settings = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "nsc-view-settings");
                var flyout = Assert.IsType<Flyout>(settings.Flyout); flyout.ShowAt(settings); Tick();
                var content = Assert.IsAssignableFrom<Control>(flyout.Content);
                var limit = content.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "nsc-display-branches");
                Assert.Equal("800", limit.Text);
                var caption = content.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Text == UiLocalization.Text("光路显示上限"));
                Assert.True(caption.Bounds.Right < limit.Bounds.Left);
                Assert.All(content.GetVisualDescendants().OfType<ComboBox>(), picker => Assert.Equal(limit.Bounds.Left, picker.Bounds.Left));
                model.SetViewPreset(OpticSceneViewPreset.Front);
                void Enter(string value)
                {
                    limit.Text = value;
                    limit.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                }
                Enter("137"); await panel.SceneRefresh; Tick();
                Assert.Equal(137, model.Scene!.ThreeDimensional!.Rays.Count); CheckSources();
                Assert.Contains(UiLocalization.Format("显示 {0}/{1} 条光路", 137, 1350), Scope().Text);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_PICTURE_EVIDENCE") is { } folder)
                {
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(content.Bounds.Width * 2),
                        (int)Math.Ceiling(content.Bounds.Height * 2)), new Vector(192, 192));
                    bitmap.Render(content);
                    bitmap.Save(Path.Combine(folder, $"{theme}-{language}-limit.png"), PngBitmapEncoderOptions.Default);
                }
                var previousRefresh = panel.SceneRefresh;
                foreach (var invalid in new[] { "", "0", "-1", "3.5", "abc", "1000001", "999999999999" })
                {
                    Enter(invalid);
                    Assert.True(DataValidationErrors.GetHasErrors(limit));
                    Assert.Same(previousRefresh, panel.SceneRefresh);
                }
                flyout.Hide(); Tick();
                Assert.Equal("137", limit.Text);
                Assert.False(DataValidationErrors.GetHasErrors(limit));
                flyout.ShowAt(settings); Tick();
                Enter("1"); await panel.SceneRefresh; Tick();
                Assert.Single(model.Scene!.ThreeDimensional!.Rays);
                Assert.True(limit.Focus());
                limit.Text = "1000000";
                Assert.True(content.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "nsc-show-layout-rays").Focus());
                await panel.SceneRefresh; Tick();
                Assert.Equal(1350, model.Scene!.ThreeDimensional!.Rays.Count);
                limit.Text = "2000"; flyout.Hide(); Tick(); await panel.SceneRefresh; Tick();
                Assert.Equal("2000", limit.Text);
                Assert.Equal(1350, model.Scene!.ThreeDimensional!.Rays.Count); CheckSources(); Assert.Equal(OpticSceneViewPreset.Front, model.ActiveViewPreset);
                Assert.Equal(initial.Id, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id); Assert.Equal(revision, app.Events.Revision); Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
                Assert.Contains(UiLocalization.Format("显示 {0}/{1} 条光路", 1350, 1350), Scope().Text); Capture("2000");
                foreach (var lang in new[] { UiLocalization.Japanese, UiLocalization.English, UiLocalization.Chinese })
                { UiLocalization.Apply(lang); Assert.Contains(UiLocalization.Format("显示 {0}/{1} 条光路", 1350, 1350), Scope().Text); }
                var source = app.NonSequential.GetDocument().Objects[2]; panel.SelectObjects([source.Id]); panel.IsolateSelection(); panel.ShowAllObjects(); Tick();
                Assert.Equal(1350, model.Scene!.ThreeDimensional!.Rays.Count);
                void CheckSources() => Assert.Equal(3, model.Scene!.ThreeDimensional!.Rays.Select(r => r.NonSequentialSourceObjectId).Distinct().Count());
                TextBlock Scope() => panel.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "nsc-display-scope");
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                void Capture(string suffix)
                {
                    if (Environment.GetEnvironmentVariable("OPTICAL_NSC_PICTURE_EVIDENCE") is not { } folder) return;
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1500, 1000), new Vector(96, 96));
                    bitmap.Render(panel); bitmap.Save(Path.Combine(folder, $"{theme}-{language}-{suffix}.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}
