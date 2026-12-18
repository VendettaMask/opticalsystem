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
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SeparatedConfigurationLayoutTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "ja-JP")]
    [InlineData("Pixel", "en-US")]
    [InlineData("Lumen", "en-US")]
    [InlineData("Isekai", "en-US")]
    public async Task FiveMirrorZoomConfigurationsShareScaleWithoutMovingAnyPhysicalPoint(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SeparatedConfigurationLayoutTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
                "src/OpticalSystemDesign.App/Assets/SequentialExamples/Zoom systems/Mirror zoom.zmx"));
            var revision = app.Events.Revision;
            var initial = new Dictionary<string, string>
            {
                ["FirstSurface"] = "2",
                ["LastSurface"] = "7",
                ["RayCount"] = "13",
                ["FieldNumber"] = "0",
                ["WavelengthNumber"] = "1",
                ["RayPattern"] = "YFan",
                ["ColorMode"] = "Field",
                ["ViewPreset"] = "Front",
                ["ConfigurationArrangement"] = "Rows"
            };
            using var viewer = new ViewerPanel(app.Visualization, app.Events, new SurfaceSelectionService(),
                SceneDimension.ThreeDimensional, layoutSettings: initial);
            var window = new Window { Width = 1100, Height = 1000, Content = viewer };
            try
            {
                window.Show(); Tick(window);
                var picker = viewer.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "Viewer3DConfigurationPicker");
                picker.SelectedIndex = 5;
                var model = viewer.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                for (var attempt = 0; attempt < 300 && model.Scene?.Configuration?.IncludesAll != true; attempt++)
                { await Task.Delay(20); Tick(window); }
                Assert.True(model.Scene?.Configuration?.IncludesAll);
                Assert.Equal(OpticSceneConfigurationArrangement.Rows, model.ConfigurationArrangement);
                Assert.Equal(OpticSceneRayColorMode.Field, model.RayColorMode);
                var source = model.Scene!.ThreeDimensional!;
                var rows = model.ConfigurationRows(source);
                Assert.Equal(Enumerable.Range(1, 5), rows.Select(r => r.Number));
                var layout = model.ConfigurationRowLayout(source)!.Value;
                Assert.True(layout.Fit.Scale > 0);
                var alignedLefts = new List<double>();
                foreach (var row in rows)
                {
                    Assert.NotEmpty(row.Scene.Rays); Assert.NotEmpty(row.Scene.Surfaces);
                    Assert.Equal(source.ZMin, row.Scene.ZMin); Assert.Equal(source.ZMax, row.Scene.ZMax);
                    foreach (var ray in row.Scene.Rays)
                        Assert.Same(source.Rays.Single(r => r.ConfigurationNumber == row.Number && r.RayNumber == ray.RayNumber), ray);
                    foreach (var surface in row.Scene.Surfaces)
                        Assert.Same(source.Surfaces.Single(s => s.ConfigurationNumber == row.Number && s.SurfaceNumber == surface.SurfaceNumber), surface);
                    var projected = row.Scene.Rays.SelectMany(r => r.Segments.SelectMany(s => new[] { s.Start, s.End }))
                        .Select(p => model.ProjectDirectionToView(new(p.X - layout.Fit.Center.X, p.Y - layout.Fit.Center.Y, p.Z - layout.Fit.Center.Z))).ToArray();
                    Assert.True((projected.Max(p => p.Y) - projected.Min(p => p.Y)) * layout.Fit.Scale < layout.Height);
                    var left = row.Scene.Surfaces.SelectMany(s => s.Rim.Concat(s.MeridianX).Concat(s.MeridianY)
                            .Concat(s.Faces.SelectMany(f => f.Points)))
                        .Concat(row.Scene.LensElements.SelectMany(e => e.FrontRim.Concat(e.BackRim)
                            .Concat(e.FrontFaces.Concat(e.BackFaces).SelectMany(f => f.Points))))
                        .Concat(row.Scene.Rays.SelectMany(r => r.Segments.SelectMany(s => new[] { s.Start, s.End })))
                        .Select(p => model.ProjectDirectionToView(new(p.X - layout.Fit.Center.X,
                            (p.Y - layout.Fit.Center.Y) * model.VerticalStretch, p.Z - layout.Fit.Center.Z)).X).Min();
                    alignedLefts.Add(left * layout.Fit.Scale + layout.LeftOffsets[row.Number - 1]);
                }
                Assert.InRange(alignedLefts.Max() - alignedLefts.Min(), 0, 1e-9);
                Assert.Equal(revision, app.Events.Revision); Assert.Equal(0, app.MultiConfiguration.GetNavigationState().ActiveIndex);
                Capture(window, theme + "-five-rows");
                var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_CONFIGURATION_ROWS_CAPTURE_DIR");
                using (var image = viewer.CaptureViewerImage(1))
                    if (!string.IsNullOrEmpty(directory)) image.Save(Path.Combine(directory, theme + "-export.png"), PngBitmapEncoderOptions.Default);
                var fit = model.ConfigurationRowLayout(source)!.Value.Fit;
                model.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right }); Tick(window);
                Assert.Equal(fit, model.ConfigurationRowLayout(source)!.Value.Fit);
                model.SetViewPreset(OpticSceneViewPreset.Front);
                model.ConfigurationArrangement = OpticSceneConfigurationArrangement.Overlay; Tick(window);
                Assert.Same(source, model.Scene.ThreeDimensional);
                Capture(window, theme + "-overlay");
                model.ConfigurationArrangement = OpticSceneConfigurationArrangement.Rows; Tick(window);
                window.Width = 500; window.Height = 700; Tick(window); Capture(window, theme + "-narrow-rows");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Capture(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_CONFIGURATION_ROWS_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory); using var image = window.CaptureRenderedFrame();
        image!.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
