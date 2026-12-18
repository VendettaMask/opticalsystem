using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialOriginalPictureTests
{
    [Fact]
    public async Task EveryApplicableOriginalProducesItsOwnNativeLayoutAndRealRenderedPicture()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential");
        var applicable = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(p => Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).Select(p => (Path: p, Import: ZemaxNonSequentialReader.Read(p))).Where(p => p.Import.Mode == "NSC" && p.Import.CanApply).ToArray();
        // The packaged catalogue has 59 self-contained scenes plus native
        // scatter profiles and coatings that may live in the user's external data directory.
        var zemax = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Zemax");
        var fiber = Path.Combine(root, "Fibers", "grating-grin-fiber.ZMX");
        var waveshift = Path.Combine(root, "Phosphors and Fluorescence", "Fluorescence Example using Waveshift.ZMX");
        bool HasCoatings(string design) => File.Exists(Path.Combine(Path.GetDirectoryName(design)!, "COATING.DAT"))
            || File.Exists(Path.Combine(zemax, "Coatings", "COATING.DAT"));
        foreach (var design in new[] { fiber, waveshift })
        {
            if (HasCoatings(design))
                Assert.True(applicable.Any(item => item.Path.Equals(design, StringComparison.OrdinalIgnoreCase)), design);
            else
                Assert.False(applicable.Any(item => item.Path.Equals(design, StringComparison.OrdinalIgnoreCase)), design);
        }
        Assert.Contains(applicable, item => Path.GetFileName(item.Path).Equals("Gradium NSC.ZMX", StringComparison.OrdinalIgnoreCase));
        foreach (var name in new[] { "Example 4 An Array of White LEDs Illuminates a Wineglass.ZMX",
            "GRIN prism.ZMX", "Freeform optimization.zmx", "Voxel detector for flash lamp pumping.ZMX", "White LED Phosphor.zmx" })
            Assert.True(applicable.Any(item => Path.GetFileName(item.Path).Equals(name, StringComparison.OrdinalIgnoreCase)), name);
        var expectedCount = 59 + (HasCoatings(fiber) ? 1 : 0) + (HasCoatings(waveshift) ? 1 : 0)
            + (File.Exists(Path.Combine(zemax, "ABg_Data", "ABG_DATA.DAT")) ? 1 : 0)
            + (File.Exists(Path.Combine(zemax, "ScatterData", "BrownVinyl.bsdf")) ? 2 : 0);
        Assert.Equal(expectedCount, applicable.Length);
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.Chinese);
            using var app = WorkbenchApplication.Create("blank"); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var model = new OpticSceneControl
            {
                ViewMode = OpticSceneViewMode.ThreeDimensional,
                RenderMode = OpticSceneRenderMode.Transparent,
                FitObjectBounds = true,
                IncludeRayPathsInObjectFit = true,
                RayColorMode = OpticSceneRayColorMode.Wavelength,
                ShowRays = true
            };
            var caption = new TextBlock { Margin = new Thickness(12), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var panel = new DockPanel(); DockPanel.SetDock(caption, Avalonia.Controls.Dock.Top); panel.Children.Add(caption); panel.Children.Add(model);
            panel.BindThemeResource(Panel.BackgroundProperty, ThemeResourceBindings.Surface);
            var window = new Window { Width = 1000, Height = 700, Content = panel }; window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            var rows = new List<object>(); var failures = new List<string>(); var index = 0;
            var folder = Environment.GetEnvironmentVariable("OPTICAL_NSC_PICTURE_EVIDENCE");
            try
            {
                window.Show();
                foreach (var original in applicable)
                {
                    var relative = Path.GetRelativePath(root, original.Path).Replace('\\', '/'); index++;
                    try
                    {
                        await app.Documents.OpenAsync(original.Path); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
                        var source = app.NonSequential.GetDocument(); var expected = NonSequentialDocumentTracer.SourceRayCount(original.Import.Document!, new(NonSequentialTracePurpose.Layout));
                        var sources = source.Objects.Where(o => o.Enabled && o.Parameters is Dto.SourceParameters p && p.LayoutRayCount > 0).Select(o => o.Id).ToHashSet();
                        var session = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync(); var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                        Assert.False(session.IsStale); Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
                        Assert.NotEmpty(scene.ThreeDimensional!.Surfaces); var data = scene.NonSequentialLayoutResult!;
                        if (expected > 0)
                        {
                            Assert.NotEmpty(scene.ThreeDimensional.Rays); Assert.Equal(sources.Count, data.DisplayedSourceCount);
                            Assert.True(sources.SetEquals(scene.ThreeDimensional.Rays.Select(r => r.NonSequentialSourceObjectId!.Value)));
                        }
                        else Assert.Empty(scene.ThreeDimensional.Rays);
                        Assert.Equal(session.BranchCount, data.MatchedBranchCount);
                        model.Scene = scene; model.ResetView(); model.ClearObjectPicking(); model.InvalidateVisual();
                        caption.Text = $"{relative}\n原保存布局光线 {expected} · 显示光路 {data.DisplayedBranchCount}/{data.MatchedBranchCount}";
                        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        var image = $"original-{index:00}.png";
                        if (folder is not null)
                        {
                            Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 700), new Vector(96, 96));
                            bitmap.Render(panel); bitmap.Save(Path.Combine(folder, image), PngBitmapEncoderOptions.Default);
                        }
                        rows.Add(new
                        {
                            File = relative,
                            original.Import.SourceSha256,
                            SavedLayoutSourceRays = expected,
                            session.BranchCount,
                            session.SegmentCount,
                            data.DisplayedBranchCount,
                            data.SourceCount,
                            data.DisplayedSourceCount,
                            session.SourcePowerWatts,
                            session.DetectorPowerWatts,
                            GeometryOnly = expected == 0,
                            Image = image,
                            State = "Passed"
                        });
                    }
                    catch (Exception e) { failures.Add(relative + ": " + e.Message); rows.Add(new { File = relative, State = "Failed", Error = e.ToString() }); }
                }
                if (folder is not null) File.WriteAllText(Path.Combine(folder, "original-layout-catalog.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
                Assert.True(failures.Count == 0, string.Join('\n', failures));
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}
