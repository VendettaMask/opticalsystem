using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialMeritWindowTests
{
    [Fact]
    public async Task ReadOnlyEvaluationUsesTheCurrentSceneAndSurvivesUndoAndReopen()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.NonSequential.EvaluateOriginalMeritAsync());
        var bytes = Encoding.UTF8.GetBytes("""
            MODE NSC
            UNIT MM X W X
            SURF 1
            POPS 0
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 1 0 0 0 0 0 0 0 0
            NSDD 1 2 0 0 0 0 1 1 0 0
            TOL TOFF
            """);
        var archive = new ZemaxNscOriginalDesign("merit.zmx", Convert.ToBase64String(bytes),
            Convert.ToHexString(SHA256.HashData(bytes)));
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { Parameters = new SourceRayParameters(2, LocalOrigin: new(0, 0, -5)) };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { Parameters = new DetectorRectangleParameters(2, 2, 2, 2) };
        var scene = new NonSequentialDocument("merit", [new("green", 555, 1, true)], [source, detector], originalDesign: archive);
        var path = files.Path("merit.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), path);
        await app.Documents.OpenAsync(path);
        async Task Check(double expected)
        {
            var revision = app.Events.Revision;
            var identity = app.NonSequential.GetDesignSceneIdentity();
            var result = await app.NonSequential.EvaluateOriginalMeritAsync();
            Assert.True(result.Complete);
            Assert.Equal(1, result.TraceCount);
            Assert.Equal(expected, result.Rows[2].Value);
            Assert.Equal("W", result.Rows[2].Unit);
            Assert.Equal(archive.Sha256, app.NonSequential.GetDocument().OriginalDesign!.Sha256);
            Assert.Equal(revision, app.Events.Revision);
            Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
        }
        await Check(2);
        var row = app.NonSequential.GetDocument().Objects[1];
        var pending = app.NonSequential.EvaluateOriginalMeritAsync();
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(row) with { X = 3 });
        Assert.Equal(2, (await pending).Rows[2].Value);
        await Check(0);
        Assert.True(app.Documents.Undo());
        await Check(2);
        Assert.True(app.Documents.Redo());
        await app.Documents.SaveAsync(path);
        await app.Documents.OpenAsync(path);
        await Check(0);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            app.NonSequential.EvaluateOriginalMeritAsync(new CancellationToken(true)));
    }

    [Fact]
    public async Task EditorShowsOnlyArchivedRowsAndLocalizesDependencyFailuresWithoutChangingTheScene()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialSceneWorkspaceTests));
        await session.Dispatch(async () =>
        {
            var language = UiLocalization.CurrentLanguage;
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var owner = new Window { Width = 1180, Height = 900, Content = panel };
            try
            {
                owner.Show();
                Tick(owner);
                var statusLine = panel.GetVisualDescendants().OfType<Grid>().Single(grid => grid.Name == "nsc-status");
                var footer = Assert.IsType<Border>(statusLine.Parent);
                var height = footer.Bounds.Height;
                var more = panel.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "nsc-more-menu");
                var flyout = Assert.IsType<Flyout>(more.Flyout);
                var menu = Assert.IsType<StackPanel>(flyout.Content);
                var command = menu.Children.OfType<Button>().Single(button => button.Name == "nsc-evaluate-original-merit");
                var export = menu.Children.OfType<Button>().Single(button => button.Name == "nsc-export-original-design");
                Assert.False(command.IsVisible);
                Assert.False(export.IsVisible);
                await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
                    "LightningTrace", "Lightning Trace Optimization Demonstration.ZMX"));
                Tick(owner);
                await panel.SceneRefresh;
                Tick(owner);
                Assert.True(height > 0);
                Assert.Equal(height, footer.Bounds.Height);
                Assert.Empty(footer.GetVisualDescendants().OfType<Button>());
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(), button => button == command || button == export);
                Capture(owner, "nsc-import-footer");
                flyout.ShowAt(more);
                Tick(owner);
                Assert.True(command.IsEffectivelyVisible);
                Assert.True(export.IsEffectivelyVisible);
                var revision = app.Events.Revision;
                command.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick(owner);
                Assert.False(flyout.IsOpen);
                var dialog = Assert.Single(owner.OwnedWindows.OfType<NonSequentialMeritWindow>());
                var grid = dialog.GetVisualDescendants().OfType<DataGrid>().Single(control => control.Name == "nsc-merit-rows");
                var status = dialog.GetVisualDescendants().OfType<OperationStatusBar>().Single();
                for (var attempt = 0; attempt < 300 && grid.ItemsSource is null; attempt++) { await Task.Delay(10); Tick(dialog); }
                Assert.Equal(OperationStatusKind.Stale, status.Kind);
                Assert.True(grid.IsReadOnly);
                Assert.False(grid.CanUserSortColumns);
                Assert.Equal(7, grid.ItemsSource!.Cast<object>().Count());
                var detail = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Single(text => text.Name == "nsc-merit-detail");
                foreach (var (theme, locale, width, expected) in new[]
                {
                    ("Light", "zh-CN", 980, "依赖的第 5 行没有可用数值。"),
                    ("Dark", "en-US", 470, "Required row 5 has no available value."),
                    ("Light", "ja-JP", 780, "参照先の 5 行目に使用可能な値がありません。")
                })
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                    UiLocalization.Apply(locale);
                    dialog.Width = width;
                    grid.SelectedIndex = 5;
                    Tick(dialog);
                    Assert.Equal(expected, detail.Text);
                    Assert.Contains(UiLocalization.Text("原始评价函数（只读）"), dialog.Title);
                    Assert.True(grid.Columns[2].ActualWidth >= (locale == "en-US" ? 90 : 52));
                    Assert.All(grid.Columns.Skip(3).Take(5), column => Assert.True(column.ActualWidth >= 35));
                    var labels = grid.GetVisualDescendants().OfType<TextBlock>().Select(label => label.Text).ToArray();
                    Assert.Contains(UiLocalization.Text("未支持"), labels);
                    Assert.Contains(UiLocalization.Text("已阻断"), labels);
                    Capture(dialog, locale);
                    grid.SelectedIndex = 1;
                    Assert.Equal("Non-sequential merit function: Spot Radius", detail.Text);
                }
                Assert.Equal(revision, app.Events.Revision);
                var sensor = app.NonSequential.GetDocument().Objects.Last();
                app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(sensor) with { X = sensor.X + .1 });
                Tick(dialog);
                Assert.Null(grid.ItemsSource);
                Assert.True(string.IsNullOrEmpty(detail.Text));
                dialog.Close();
            }
            finally
            {
                owner.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(language);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OriginalFreeformEvaluationDisplaysTheComputedUnitsAndFullTraceCount()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialSceneWorkspaceTests));
        await session.Dispatch(async () =>
        {
            var language = UiLocalization.CurrentLanguage;
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var path = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Miscellaneous", "Freeform optimization.zmx");
            await app.Documents.OpenAsync(path);
            var revision = app.Events.Revision;
            var dialog = new NonSequentialMeritWindow(app.NonSequential.EvaluateOriginalMeritAsync, app.Events, Path.GetFileName(path));
            try
            {
                UiLocalization.Apply("en-US");
                dialog.Width = 1080;
                dialog.Height = 840;
                dialog.Show();
                Tick(dialog);
                var status = dialog.GetVisualDescendants().OfType<OperationStatusBar>().Single();
                var grid = dialog.GetVisualDescendants().OfType<DataGrid>().Single();
                var timeout = System.Diagnostics.Stopwatch.StartNew();
                while (status.Kind == OperationStatusKind.Running && timeout.Elapsed < TimeSpan.FromMinutes(2))
                {
                    await Task.Delay(40);
                    Dispatcher.UIThread.RunJobs();
                }
                Tick(dialog);
                Assert.Equal(OperationStatusKind.Synced, status.Kind);
                Assert.Equal(17, grid.ItemsSource!.Cast<object>().Count());
                grid.SelectedIndex = 3;
                Tick(dialog);
                var detail = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Single(text => text.Name == "nsc-merit-detail");
                Assert.Contains("100000 analysis rays", detail.Text);
                var labels = grid.GetVisualDescendants().OfType<TextBlock>().Select(label => label.Text).ToArray();
                Assert.Contains("°", labels);
                Assert.Contains("lm", labels);
                Assert.Contains("mm", labels);
                Assert.Equal(revision, app.Events.Revision);
                Capture(dialog, "freeform-en-US");
            }
            finally { dialog.Close(); UiLocalization.Apply(language); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelAndCloseBothStopInFlightEvaluation(bool close)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialSceneWorkspaceTests));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            CancellationToken pending = default;
            async Task<ZemaxNscMeritResult> Wait(CancellationToken token)
            {
                pending = token;
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException();
            }
            var dialog = new NonSequentialMeritWindow(Wait, app.Events, "control.zmx");
            try
            {
                dialog.Show();
                Tick(dialog);
                Assert.True(pending.CanBeCanceled);
                if (close) dialog.Close();
                else
                {
                    var overlay = dialog.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "AnalysisProgressOverlay");
                    for (var attempt = 0; attempt < 200 && !overlay.IsEffectivelyVisible; attempt++) { await Task.Delay(10); Tick(dialog); }
                    var button = overlay.GetVisualDescendants().OfType<Button>().Single(control => control.Name == "CancelAnalysis");
                    Assert.True(button.IsEffectivelyVisible);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Yield();
                    Tick(dialog);
                    Assert.Null(dialog.GetVisualDescendants().OfType<DataGrid>().Single().ItemsSource);
                }
                Assert.True(pending.IsCancellationRequested);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void Capture(Window window, string locale)
    {
        var directory = Environment.GetEnvironmentVariable("NSC_MERIT_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        bitmap.Save(Path.Combine(directory, locale + ".png"), PngBitmapEncoderOptions.Default);
    }
}
