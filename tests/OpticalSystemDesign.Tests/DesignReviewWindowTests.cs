using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class DesignReviewWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => MultiConfigurationPanelTests.BuildAvaloniaApp();

    [Theory]
    [InlineData(false, "Light", 1080)]
    [InlineData(true, "Dark", 1200)]
    [InlineData(true, "Light", 680)]
    public async Task PreviewSelectionInvalidationAndApply(bool glass, string theme, int width)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(DesignAdvisorTests.PathToLens);
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(DesignReviewWindowTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(global::Avalonia.Application.Current!, theme);
            var revision = app.Events.Revision;
            var window = new DesignReviewWindow(app.Optimization, glass) { Width = width, Height = 680 };
            T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task Ready()
            {
                for (int i = 0; i < 6000 && !Find<Button>("DesignRun").IsEnabled; i++) await Task.Delay(10);
                Tick();
                Assert.True(Find<Button>("DesignRun").IsEnabled, Find<TextBlock>("DesignMessage").Text);
            }
            try
            {
                window.Show(); Tick();
                await Ready();
                Assert.Equal(revision, app.Events.Revision);
                Assert.True(Find<Button>("DesignApply").IsEnabled, Find<TextBlock>("DesignMessage").Text);
                Assert.NotEmpty(Find<DataGrid>("DesignResults").ItemsSource.Cast<object>());
                var directory = Environment.GetEnvironmentVariable("OPTICAL_DESIGN_REVIEW_CAPTURE");
                if (directory is not null)
                {
                    await Task.Delay(250);
                    Tick();
                    Directory.CreateDirectory(directory);
                    using var image = window.CaptureRenderedFrame();
                    Assert.NotNull(image);
                    image.Save(Path.Combine(directory, $"design-{width}.png"), PngBitmapEncoderOptions.Default);
                }
                Find<TextBox>("DesignIterations").Text = "0"; Tick();
                Assert.False(Find<Button>("DesignApply").IsEnabled);
                Click("DesignRun"); await Ready();
                Assert.Equal(revision, app.Events.Revision);
                Assert.False(Find<Button>("DesignApply").IsEnabled);
                Find<TextBox>("DesignIterations").Text = "6";
                Click("DesignRun"); await Ready();
                Click("DesignApply");
                Assert.True(app.Events.Revision > revision);
                Assert.True(app.Documents.Undo());
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }
}
