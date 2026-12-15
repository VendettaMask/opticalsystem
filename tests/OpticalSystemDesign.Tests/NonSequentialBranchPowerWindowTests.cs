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
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialBranchPowerWindowTests
{
    [Fact]
    public async Task DatabaseBranchPowerIsReadOnlyLocalizedAndInvalidatedWithItsScene()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialExecutionWindowTests));
        await session.Dispatch(async () =>
        {
            var language = UiLocalization.CurrentLanguage;
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            var input = files.Path("power.staropt");
            var scene = NonSequentialPowerComparisonTests.ComponentScene(4, 3);
            await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), input);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(input);
            var run = await app.NonSequentialAnalysis.TraceAsync(new(SplittingMode: Dto.NonSequentialSplittingMode.None));
            var path = Assert.IsType<string>(run.RayDatabasePath);
            var page = app.NonSequentialAnalysis.GetRayDatabasePage(path);
            var id = Assert.Single(page.Branches).Id;
            var report = app.NonSequentialAnalysis.GetRayDatabaseBranchPower(path, id).Readings;
            Assert.Equal(4, report.Pixels.Count);
            Assert.True(Math.Abs(report.PhysicalPowerWatts - report.ComparisonPowerWatts) > 1e-12);
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            Assert.Throws<OperationCanceledException>(() => app.NonSequentialAnalysis.GetRayDatabaseBranchPower(path, id, canceled.Token));
            var window = new NonSequentialRayDatabaseWindow(app.NonSequentialAnalysis, path);
            try
            {
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                T Find<T>(string name) where T : Control =>
                    window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
                window.Show();
                await window.InitialLoad;
                Tick();
                var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
                tabs.SelectedIndex = 2;
                Tick();
                var box = Find<TextBox>("nsc-power-id");
                box.Text = id.ToString();
                var table = Find<DataGrid>("nsc-power-table");
                var summary = Find<TextBlock>("nsc-power-summary");
                Find<Button>("nsc-power-run").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => table.ItemsSource != null);
                Tick();
                Assert.Equal(6, table.ItemsSource.Cast<object>().Count());
                foreach (var (locale, theme, width) in new[]
                {
                    ("zh-CN", "Light", 1050), ("en-US", "Dark", 540), ("ja-JP", "Light", 990)
                })
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                    UiLocalization.Apply(locale);
                    window.Width = width;
                    Tick();
                    Assert.Equal(locale, UiLocalization.CurrentLanguage);
                    if (width < 600)
                    {
                        var detail = Find<SelectableTextBlock>("nsc-power-selection");
                        Assert.True(detail.IsVisible);
                        Assert.Contains("E-12", detail.Text);
                    }
                    Assert.Contains("550", summary.Text);
                    Assert.Equal(UiLocalization.Text("物理功率 (W)"), table.Columns[2].Header);
                    Assert.All(table.Columns, col => Assert.True(col.ActualWidth >= 40));
                    if (Environment.GetEnvironmentVariable("NSC_BRANCH_POWER_EVIDENCE") is { Length: > 0 } folder)
                    {
                        Directory.CreateDirectory(folder);
                        using var image = window.CaptureRenderedFrame();
                        Assert.NotNull(image);
                        image.Save(Path.Combine(folder, locale + ".png"), PngBitmapEncoderOptions.Default);
                    }
                }
                Assert.Equal(path, app.NonSequentialAnalysis.GetCurrentSession()!.RayDatabasePath);
                box.Text = "0";
                await window.ReadPowerAsync();
                Assert.Null(table.ItemsSource);
                Assert.Equal(UiLocalization.Text("请输入有效分支 ID。"), summary.Text);
                box.Text = id.ToString();
                await window.ReadPowerAsync();
                Assert.NotNull(table.ItemsSource);
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
                Tick();
                Assert.Null(table.ItemsSource);
                Assert.Throws<InvalidOperationException>(() => app.NonSequentialAnalysis.GetRayDatabaseBranchPower(path, id));
            }
            finally
            {
                window.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(language);
            }
        }, CancellationToken.None);
    }
}
