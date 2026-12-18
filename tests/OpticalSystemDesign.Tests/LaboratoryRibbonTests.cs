using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class LaboratoryRibbonTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData(OpticalWorkbenchMode.Sequential, "zh-CN")]
    [InlineData(OpticalWorkbenchMode.NonSequential, "en-US")]
    [InlineData(OpticalWorkbenchMode.Sequential, "ja-JP")]
    public async Task MicroOpticsOpensOneIsolatedGratingDesigner(OpticalWorkbenchMode mode, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(() =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank", files.Path("glass"));
            var settings = new AppSettings { WorkbenchMode = mode.ToString(), Language = language, Theme = "Light" };
            var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("layouts")));
            try
            {
                main.Show();
                var ribbon = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedItem = ribbon.Items.OfType<TabItem>().Single(t =>
                    AutomationProperties.GetName(t) is "实验室" || AutomationProperties.GetName(t) == UiLocalization.Text("实验室"));
                Dispatcher.UIThread.RunJobs();
                main.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var buttons = ribbon.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-command")).ToArray();
                var entry = Assert.Single(buttons, b => AutomationProperties.GetAutomationId(b) == "ribbon-micro-optics-lab");
                Assert.True(entry.IsEffectivelyVisible && entry.Bounds.Width > 0);
                Assert.True(entry.IsEnabled);
                Assert.Equal(UiLocalization.Text("微纳光学设计"), AutomationProperties.GetName(entry));
                Assert.True(buttons.Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-open-stray-light-lab").IsEnabled);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } folder)
                {
                    using var frame = main.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var area = new Rect(ribbon.TranslatePoint(default, main)!.Value, ribbon.Bounds.Size);
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(area.Size, 1), new Vector(96, 96));
                    using (var drawing = image.CreateDrawingContext()) drawing.DrawImage(frame, area, new Rect(area.Size));
                    image.Save(Path.Combine(folder, $"{mode}-{language}.png"), PngBitmapEncoderOptions.Default);
                }
                var before = app.Documents.GetSnapshot();
                entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var lab = Assert.Single(main.OwnedWindows.OfType<MicroOpticsWindow>());
                try
                {
                    Assert.Same(main, lab.Owner);
                    void Render(string? view = null)
                    {
                        Dispatcher.UIThread.RunJobs();
                        lab.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        if (view == null || Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } dir) return;
                        using var frame = lab.CaptureRenderedFrame();
                        Assert.NotNull(frame);
                        frame.Save(Path.Combine(dir, $"{view}-{language}.png"), PngBitmapEncoderOptions.Default);
                    }
                    T Find<T>(string name) where T : Control => lab.GetVisualDescendants().OfType<T>()
                        .Single(c => c.Name == "grating-" + name);
                    lab.WindowState = WindowState.Normal;
                    lab.Width = 1586; lab.Height = 992;
                    Render("studio");
                    if (language == "zh-CN")
                    {
                        try
                        {
                            foreach (var theme in new[] { "Dark", "Lumen", "Pixel", "Isekai" })
                            {
                                ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                                Render("studio-" + theme);
                                Assert.Equal(main.ActualThemeVariant, lab.ActualThemeVariant);
                                Assert.Equal(4, lab.GetVisualDescendants().OfType<NanoViewport>().Count());
                                if (theme is "Dark" or "Lumen")
                                {
                                    using var frame = lab.CaptureRenderedFrame();
                                    Assert.NotNull(frame);
                                    using var bytes = new MemoryStream();
                                    frame.Save(bytes, PngBitmapEncoderOptions.Default);
                                    using var pixels = SkiaSharp.SKBitmap.Decode(bytes.ToArray());
                                    foreach (var plot in lab.GetVisualDescendants().OfType<NanoDrawing>())
                                    {
                                        var probe = plot.TranslatePoint(new Point(5, 5), lab)!.Value;
                                        var color = pixels.GetPixel((int)probe.X, (int)probe.Y);
                                        Assert.True(color.Red < 128 && color.Green < 128 && color.Blue < 128,
                                            $"{theme} {plot.Name} retained a light background after switching themes.");
                                    }
                                }
                            }
                        }
                        finally
                        {
                            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                            Render();
                        }
                    }
                    var first = Assert.Single(lab.Scene.Structures);
                    Assert.Equal(7, first.CountX);
                    Assert.Equal(95, first.Radius);
                    Assert.Equal(4, lab.GetVisualDescendants().OfType<NanoViewport>().Count());
                    T Studio<T>(string name) where T : Control => lab.GetVisualDescendants().OfType<T>()
                        .Single(c => c.Name == "nano-" + name);
                    void Click(string name) => Studio<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.False(Studio<Button>("view-tab-1").IsEnabled);
                    Click("nx-up");
                    Assert.Equal("8", Studio<TextBox>("nx").Text);
                    Click("nx-down");
                    Studio<TextBox>("radius").Text = "200";
                    Click("apply");
                    Assert.Same(first, lab.Scene.Structures[0]);
                    Studio<TextBox>("radius").Text = "80";
                    Studio<TextBox>("nx").Text = "5";
                    Click("apply");
                    Assert.Equal(80, lab.Scene.Structures[0].Radius);
                    Assert.Equal(5, lab.Scene.Structures[0].CountX);
                    Assert.Single(lab.GetVisualDescendants().OfType<Border>(), b => b.Name == "MainWindowTitleBar");
                    var tools = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                    Assert.Contains("ribbon-command", Studio<Button>("tool-scan").Classes);
                    tools.SelectedIndex = 4; Render();
                    Assert.False(Studio<Button>("tool-solver").IsEnabled);
                    Assert.False(Studio<Button>("tool-rcwa").IsEnabled);
                    tools.SelectedIndex = 0; Render();
                    Click("tool-undo");
                    Assert.Equal(7, lab.Scene.Structures[0].CountX);
                    Click("tool-redo");
                    Assert.Equal(5, lab.Scene.Structures[0].CountX);
                    tools.SelectedIndex = 1; Render();
                    lab.Width = 1280; lab.Height = 800;
                    Render("edited");
                    var apply = Studio<Button>("apply");
                    Assert.True(apply.TranslatePoint(new Point(0, apply.Bounds.Height), lab)!.Value.Y <= lab.Bounds.Height - 30);
                    var z = Studio<TextBox>("z");
                    Assert.True(z.TranslatePoint(new Point(0, z.Bounds.Height), lab)!.Value.Y <= apply.TranslatePoint(default, lab)!.Value.Y);
                    if (language == "zh-CN")
                    {
                        var scan = Studio<Button>("tool-scan");
                        Assert.True(scan.TranslatePoint(new Point(scan.Bounds.Width, 0), lab)!.Value.X <= lab.Bounds.Width);
                    }
                    Click("output-tab-1");
                    Render();
                    Assert.Equal(301, Studio<DataGrid>("preview-table").ItemsSource.Cast<object>().Count());
                    Click("output-tab-0"); Click("node-base");
                    Render();
                    Assert.Equal("300", Studio<TextBox>("thickness").Text);
                    Click("node-obj-0");
                    tools.SelectedIndex = 6;
                    Render();
                    Click("tool-source");
                    lab.Width = 1220; lab.Height = 846;
                    Render("grating");
                    Assert.Equal(40.528473, lab.Result!.Target.EfficiencyPercent!.Value, 6);
                    Assert.Equal(7, Find<DataGrid>("orders").ItemsSource.Cast<object>().Count());
                    Find<TextBox>("target").Text = "30";
                    Find<Button>("solve").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, lab.Result!.Design.PeriodUm, 12);
                    Assert.Null(lab.Result.Target.EfficiencyPercent);
                    Find<TextBox>("density").Text = "100";
                    Assert.Equal(10, lab.Result!.Design.PeriodUm);
                    Find<TextBox>("period").Text = "0";
                    Assert.Null(lab.Result);
                    Assert.False(Find<Button>("export").IsEnabled);
                    Assert.False(Find<Button>("save").IsEnabled);
                    Assert.Null(Find<DataGrid>("orders").ItemsSource);
                    Find<TextBox>("period").Text = "10";
                    Assert.True(Find<Button>("export").IsEnabled);
                    Find<ComboBox>("mode").SelectedIndex = 1;
                    Assert.False(Find<TextBox>("n2").IsEnabled);
                    Assert.True(lab.Result!.Target.Z < 0);
                    Find<ComboBox>("mode").SelectedIndex = 0;
                    Find<TabControl>("tabs").SelectedIndex = 1;
                    Render();
                    Find<ComboBox>("axis").SelectedIndex = 1;
                    Render("depth");
                    Assert.Equal(101, lab.Result!.Sweep.Count);
                    Assert.Equal(40.528473, lab.Result.Sweep[50].EfficiencyPercent!.Value, 6);
                    Find<TextBox>("count").Text = "1";
                    Assert.Null(lab.Result);
                    Find<TextBox>("count").Text = "51";
                    Assert.Equal(51, lab.Result!.Sweep.Count);
                    lab.Width = 840; lab.Height = 610;
                    Render("compact");
                }
                finally { lab.Close(); }
                Assert.Equal(before, app.Documents.GetSnapshot());
            }
            finally { main.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }
}
