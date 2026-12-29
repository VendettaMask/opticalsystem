using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class RibbonAlignmentTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Pixel", "zh-CN")]
    [InlineData("Lumen", "ja-JP")]
    [InlineData("Isekai", "en-US")]
    public async Task EveryTabStartsOnTheSameColumn(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(RibbonAlignmentTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            const string root = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
            var previous = Environment.GetEnvironmentVariable(root);
            Environment.SetEnvironmentVariable(root, files.Path("settings"));
            try
            {
                foreach (var mode in new[] { OpticalWorkbenchMode.Sequential, OpticalWorkbenchMode.NonSequential })
                {
                    using var app = WorkbenchApplication.Create("blank", files.Path("glass"));
                    var settings = new AppSettings { Theme = theme, Language = language, WorkbenchMode = mode.ToString(),
                        WindowWidth = 1600, WindowHeight = 720 };
                    var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path(mode.ToString())));
                    try
                    {
                        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        main.StartupCompleted += (_, _) => ready.TrySetResult();
                        main.Show();
                        await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        Assert.Equal(mode, app.Modes.CurrentMode);
                        CheckTabs(main, $"{theme}-{mode}", 720);
                    }
                    finally { main.Close(); }
                }

                var lab = new MicroOpticsWindow();
                try
                {
                    lab.Show();
                    await lab.SpectrumCalculation;
                    lab.WindowState = WindowState.Normal;
                    CheckTabs(lab, $"{theme}-MicroOptics", 810);
                }
                finally { lab.Close(); }
            }
            finally
            {
                Environment.SetEnvironmentVariable(root, previous);
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(UiLocalization.Chinese);
                DisplayTypography.Configure(new AppSettings());
            }
        }, CancellationToken.None);
    }

    private static void CheckTabs(Window window, string name, int narrowWidth)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
        void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        double Left(Visual visual) => visual.TranslatePoint(default, tabs)!.Value.X;
        double? column = null, iconColumn = null;
        var folder = Environment.GetEnvironmentVariable("OPTICAL_RIBBON_ALIGNMENT_CAPTURE");
        foreach (var width in new[] { 1600, narrowWidth })
        {
            window.Width = width;
            Layout();
            Assert.Equal(width, window.ClientSize.Width);
            if (folder is null)
            {
                VisitTabs(null);
                continue;
            }

            // Stack the actual strips from the same window without changing their horizontal origin.
            var size = new PixelSize((int)Math.Ceiling(tabs.Bounds.Width), (int)Math.Ceiling(tabs.Bounds.Height) * tabs.ItemCount);
            using var sheet = new RenderTargetBitmap(size, new Vector(96, 96));
            using (var dc = sheet.CreateDrawingContext()) VisitTabs(dc);
            sheet.Save(Path.Combine(folder, $"{name}-{width}.png"), PngBitmapEncoderOptions.Default);
        }

        void VisitTabs(Avalonia.Media.DrawingContext? dc)
        {
            for (var i = 0; i < tabs.ItemCount; i++)
            {
                tabs.SelectedIndex = i;
                Layout();
                var tab = Assert.IsType<TabItem>(tabs.SelectedItem);
                var page = Assert.IsType<ScrollViewer>(tab.Content);
                var commands = page.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-command")).ToArray();
                var command = commands.First();
                var icon = command.GetVisualDescendants().First(v => v is LocalIcon or AnalysisCategoryIcon);
                var label = $"{name} {window.ClientSize.Width} {AutomationProperties.GetName(tab)}";
                Assert.True(command.IsEffectivelyVisible && icon.IsEffectivelyVisible, label);
                Assert.Equal(ScrollBarVisibility.Hidden, page.HorizontalScrollBarVisibility);
                Assert.Equal(0, page.Offset.X);
                column ??= Left(command);
                iconColumn ??= Left(icon);
                Assert.True(Left(command) == column, $"{label}: command at {Left(command)}, expected {column}");
                Assert.True(Math.Abs(Left(icon) - iconColumn.Value) <= 1, $"{label}: icon at {Left(icon)}, expected {iconColumn}");
                if (dc is not null)
                {
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var bounds = new Rect(tabs.TranslatePoint(default, window)!.Value, tabs.Bounds.Size);
                    dc.DrawImage(frame, bounds, new Rect(0, i * Math.Ceiling(bounds.Height), bounds.Width, bounds.Height));
                }
                if (page.Extent.Width <= page.Viewport.Width) continue;
                page.Offset = new Vector(page.Extent.Width, 0);
                Layout();
                Assert.True(page.Offset.X > 0, label);
                var last = commands[^1];
                Assert.InRange(last.TranslatePoint(default, page)!.Value.X, 0, page.Bounds.Width - last.Bounds.Width + 1);
                page.Offset = default;
                Layout();
                Assert.Equal(column.Value, Left(command));
                Assert.InRange(Math.Abs(Left(icon) - iconColumn.Value), 0, 1);
            }
        }
    }
}
