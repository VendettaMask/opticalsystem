using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.NonSequential;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialExecutionWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Fact]
    public async Task DefaultFolderReopensOnlyTheNewestReadableMatchingDatabase()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var storage = new RayDatabaseFiles(files.Path("光线数据库"));
        var project = files.Path("saved.staropt");
        var first = storage.NewPath("light / lens");
        var second = storage.NewPath("light / lens");
        Assert.NotEqual(first, second);
        Assert.Equal(Path.Combine(storage.Folder, "my.starrdb"), storage.ResolveOutput("my.starrdb", "scene"));
        Assert.Equal(project, storage.ResolveOutput(project, "scene"));
        Assert.Equal(storage.Folder, Path.GetDirectoryName(first));
        using (var app = WorkbenchApplication.Create("blank"))
        {
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            await app.Documents.SaveAsync(project);
            await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: first));
            await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: second));
            File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddMinutes(-2));
            File.SetLastWriteTimeUtc(second, DateTime.UtcNow.AddMinutes(-1));
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: storage.NewPath("other")));
            File.WriteAllText(Path.Combine(storage.Folder, "broken.starrdb"), "broken");
        }
        using var reopened = WorkbenchApplication.Create("blank");
        await reopened.Documents.OpenAsync(project);
        var analysis = reopened.NonSequentialAnalysis;
        var selected = analysis.InspectLatestRayDatabase(storage.Folder);
        Assert.Equal(second, selected?.Path);
        Assert.Null(analysis.GetCurrentSession());
        Assert.Throws<OperationCanceledException>(() => analysis.InspectLatestRayDatabase(storage.Folder, new CancellationToken(true)));
        reopened.NonSequential.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
        Assert.Null(analysis.InspectLatestRayDatabase(storage.Folder));
    }

    [Fact]
    public async Task AutomaticViewerKeepsCurrentResultsAndNeverRequiresAFilePicker()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialExecutionWindowTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            var storage = new RayDatabaseFiles(files.Path("Databases"));
            var analysis = app.NonSequentialAnalysis;
            async Task CheckWindow(bool empty)
            {
                var viewer = new NonSequentialRayDatabaseWindow(analysis, documentService: app.NonSequential, files: storage);
                try
                {
                    viewer.Show();
                    await viewer.InitialLoad;
                    Dispatcher.UIThread.RunJobs();
                    viewer.UpdateLayout();
                    var children = viewer.GetVisualDescendants().OfType<Control>().ToArray();
                    Assert.True(children.Single(c => c.Name == "nsc-database-open").IsEffectivelyVisible);
                    Assert.Equal(empty, children.Single(c => c.Name == "nsc-database-trace").IsEffectivelyVisible);
                    Assert.Equal(empty, children.Single(c => c.Name == "nsc-database-empty").IsEffectivelyVisible);
                    if (empty) Assert.Contains(children.OfType<SelectableTextBlock>(), t => t.Text == storage.Folder && t.IsEffectivelyVisible);
                    if (analysis.GetCurrentSession() is not { HasRayDatabase: false })
                    {
                        var output = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), ".tmp", "nsc-repair");
                        Directory.CreateDirectory(output);
                        using var bitmap = new RenderTargetBitmap(new PixelSize((int)viewer.Bounds.Width, (int)viewer.Bounds.Height));
                        bitmap.Render(viewer);
                        bitmap.Save(Path.Combine(output, empty ? "database-empty.png" : "database-auto.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                finally { viewer.Close(); }
            }

            await CheckWindow(true);
            Assert.False(Directory.Exists(storage.Folder));
            Assert.Null(analysis.GetCurrentSession());
            var stored = storage.NewPath("example");
            await analysis.TraceAsync(new(RayDatabasePath: stored));
            var custom = files.Path("custom.starrdb");
            await analysis.TraceAsync(new(RayDatabasePath: custom));
            await CheckWindow(false);
            Assert.Equal(custom, analysis.GetCurrentSession()?.RayDatabasePath);
            await analysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.DetectorOnly));
            await CheckWindow(true);
            Assert.False(analysis.GetCurrentSession()!.HasRayDatabase);
            await analysis.ClearDetectorsAsync();
            await CheckWindow(false);
            Assert.Equal(stored, analysis.GetCurrentSession()?.RayDatabasePath);
            Assert.Null(analysis.GetCurrentSession()!.TraceConfigurationFingerprint);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN", 96)]
    [InlineData("Dark", "ja-JP", 144)]
    [InlineData("Isekai", "en-US", 192)]
    public async Task DatabaseParentNavigationAndWrappedTraceCommandsWorkOffscreen(string theme, string language, double dpi)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialExecutionWindowTests));
        await session.Dispatch<bool>(async () =>
        {
            var previousLanguage = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles();
            var path = files.Path("family.starrdb");
            using (var stream = File.Create(path))
                NonSequentialExecutionTests.Write(stream,
                    NonSequentialRayDatabaseHeader.Create(NonSequentialExecutionTests.Scene()), [1, 3, 2]);
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint);
            void SetSourceCount(int count)
            {
                var source = app.NonSequential.GetDocument().Objects.Single();
                var parameters = Assert.IsType<Dto.SourcePointParameters>(source.Parameters);
                app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(source) with
                {
                    Parameters = parameters with { LayoutRayCount = 3, AnalysisRayCount = count }
                });
            }
            SetSourceCount(1_000_000);
            var database = new NonSequentialRayDatabaseWindow(app.NonSequentialAnalysis, path);
            var storage = new RayDatabaseFiles(files.Path("光线数据库"));
            var trace = new NonSequentialTraceControlWindow(app.NonSequential, app.NonSequentialAnalysis, storage);
            try
            {
                database.Show();
                await database.InitialLoad;
                database.UpdateLayout();
                T Find<T>(string name) where T : Control
                {
                    var controls = database.GetLogicalDescendants().Concat(database.GetVisualDescendants())
                        .Distinct().OfType<Control>().ToArray();
                    var found = controls.OfType<T>().Where(control => control.Name == name).ToArray();
                    Assert.True(found.Length == 1, $"{name}: {string.Join(", ", controls.Select(control => control.GetType().Name + ":" + control.Name))}");
                    return found[0];
                }
                var grid = Find<DataGrid>("nsc-branch-grid");
                var input = Find<TextBox>("nsc-branch-id");
                Assert.True(grid.IsEnabled);
                Assert.True(input.IsEffectivelyEnabled);
                await NonSequentialExecutionTests.UntilAsync(() => grid.ItemsSource?.Cast<object>().Count() == 3);
                input.Text = "3";
                Find<Button>("nsc-branch-locate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => grid.SelectedItem is not null
                    && grid.ItemsSource!.Cast<object>().Count() == 2);
                Assert.Equal("3", input.Text);
                Find<Button>("nsc-branch-parent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => grid.ItemsSource!.Cast<object>().Count() == 3);
                Assert.Equal("1", input.Text);
                Assert.NotNull(grid.SelectedItem);

                trace.Show();
                trace.UpdateLayout();
                T Field<T>(string name) where T : Control =>
                    trace.GetLogicalDescendants().OfType<T>().Single(control => control.Name == "nsc-trace-" + name);
                var pause = Field<Button>("pause");
                var start = Field<Button>("start");
                var cancel = Field<Button>("cancel");
                var save = Field<CheckBox>("save-database");
                var append = Field<Button>("append");
                var clear = Field<Button>("clear");
                var file = Field<TextBox>("path");
                var advanced = Field<Expander>("advanced");
                var filter = Field<TextBox>("filter");
                var progress = Field<ProgressBar>("progress");
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    trace.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Capture(string variant)
                {
                    Tick();
                    var visible = ((Panel)pause.Parent!).Children.OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
                    Assert.Equal(progress.IsVisible ? 2 : 4, visible.Length);
                    Assert.All(visible, button =>
                    {
                        var icon = Assert.Single(button.GetVisualDescendants().OfType<LocalIcon>());
                        if (button == pause) Assert.Equal(variant == "paused" ? "action-run" : "circle-pause", icon.IconName);
                        var point = button.TranslatePoint(default, trace)!.Value;
                        Assert.True(button.Bounds.Width > 0);
                        Assert.InRange(point.X, 0, trace.Bounds.Width - button.Bounds.Width + 0.01);
                        Assert.InRange(point.Y, 0, trace.Bounds.Height - button.Bounds.Height + 0.01);
                    });
                    using var bitmap = new RenderTargetBitmap(
                        new PixelSize((int)(trace.Bounds.Width * dpi / 96), (int)(trace.Bounds.Height * dpi / 96)), new Vector(dpi, dpi));
                    bitmap.Render(trace);
                    var output = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), ".tmp", "nsc-repair");
                    Directory.CreateDirectory(output);
                    bitmap.Save(Path.Combine(output, $"trace-controls-{theme}-{variant}.png"), PngBitmapEncoderOptions.Default);
                }
                Assert.True(save.IsChecked);
                Assert.Equal(storage.Folder, ToolTip.GetTip(file));
                Assert.False(Directory.Exists(storage.Folder));
                Assert.Equal(UiLocalization.Text("保存光线数据库"), save.Content);
                Assert.True(file.IsEffectivelyVisible);
                Assert.False(advanced.IsExpanded);
                Assert.False(pause.IsVisible);
                Assert.False(cancel.IsVisible);
                Assert.False(progress.IsVisible);
                Assert.False(append.IsEnabled);
                Assert.True(trace.Bounds.Height < 500);
                Assert.Equal(2, trace.GetLogicalDescendants().OfType<TextBox>().Count());
                Capture("idle");
                advanced.IsExpanded = true;
                filter.Text = "Q1";
                Tick();
                Assert.Equal(UiLocalization.Text("高级设置（已启用路径筛选）"), advanced.Header);
                Assert.True(filter.IsEffectivelyVisible);
                Assert.True(filter.Bounds.Height > 0);
                var filterTop = filter.TranslatePoint(default, trace)!.Value.Y;
                var statusTop = Field<TextBlock>("status").TranslatePoint(default, trace)!.Value.Y;
                Assert.InRange(filterTop + filter.Bounds.Height, 1, statusTop);
                Capture("filter");
                advanced.IsExpanded = false;
                filter.Text = "";
                Tick();
                Assert.Equal(UiLocalization.Text("高级设置"), advanced.Header);
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => app.NonSequentialAnalysis.GetTraceProgress() is not null);
                pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => pause.Content?.ToString() == UiLocalization.Text("继续"));
                Assert.True(app.NonSequentialAnalysis.GetTraceProgress()!.IsPaused);
                Assert.True(progress.IsVisible);
                Assert.False(save.IsEffectivelyEnabled);
                Assert.True(cancel.IsVisible);
                Assert.False(start.IsVisible);
                Capture("paused");
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => start.IsEnabled);
                Assert.False(progress.IsVisible);
                Assert.Null(app.NonSequentialAnalysis.GetTraceProgress());
                Assert.Equal(path, app.NonSequentialAnalysis.GetCurrentSession()!.RayDatabasePath);
                Assert.False(cancel.IsVisible);
                Assert.True(save.IsEffectivelyEnabled);
                SetSourceCount(50);
                var destination = files.Path("appended.starrdb");
                file.Text = destination;
                save.IsChecked = false;
                trace.UpdateLayout();
                Assert.False(file.IsEffectivelyVisible);
                Assert.False(append.IsEnabled);
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => start.IsEnabled);
                Assert.False(app.NonSequentialAnalysis.GetCurrentSession()!.HasRayDatabase);
                Assert.Equal(50, app.NonSequentialAnalysis.GetCurrentSession()!.BranchCount);
                Assert.False(File.Exists(destination));
                // The earlier cancelled run created the directory, but must leave no database or staging file.
                Assert.Empty(Directory.EnumerateFileSystemEntries(storage.Folder));
                Assert.True(File.Exists(path));
                Assert.False(append.IsEnabled);
                Assert.Contains(UiLocalization.Text("完成"), Field<TextBlock>("status").Text);
                Capture("detector");
                save.IsChecked = true;
                Assert.True(file.IsEffectivelyVisible);
                Assert.Equal(destination, file.Text);
                Assert.False(append.IsEnabled);
                file.Text = "";
                filter.Text = "Q1";
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => start.IsEnabled);
                var initial = app.NonSequentialAnalysis.GetCurrentSession()!;
                Assert.False(initial.IsTemporaryDatabase);
                Assert.Equal(storage.Folder, Path.GetDirectoryName(initial.RayDatabasePath));
                Assert.True(File.Exists(initial.RayDatabasePath));
                Assert.Contains(Path.GetFileName(initial.RayDatabasePath), Field<TextBlock>("status").Text);
                Assert.Equal("Q1", initial.FilterExpression);
                Assert.Equal(50, initial.BranchCount);
                Assert.True(append.IsEnabled);
                file.Text = destination;
                append.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => start.IsEnabled);
                var combined = app.NonSequentialAnalysis.GetCurrentSession()!;
                Assert.Equal(2, combined.TracePassCount);
                Assert.Equal(100, combined.BranchCount);
                Assert.Contains("appended.starrdb", Field<TextBlock>("status").Text);
                Assert.Equal(destination, combined.RayDatabasePath);
                Assert.True(File.Exists(destination));
                trace.Width = trace.MinWidth;
                Tick();
                Capture("narrow");
                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await NonSequentialExecutionTests.UntilAsync(() => app.NonSequentialAnalysis.GetCurrentSession() is null);
                Assert.False(append.IsEnabled);
                Assert.True(File.Exists(destination));
                Assert.True(File.Exists(initial.RayDatabasePath));
                var reopened = new NonSequentialRayDatabaseWindow(app.NonSequentialAnalysis,
                    showPathAnalysis: true, documentService: app.NonSequential, files: storage);
                try
                {
                    reopened.Show();
                    await reopened.InitialLoad;
                    reopened.UpdateLayout();
                    Assert.Equal(initial.RayDatabasePath, app.NonSequentialAnalysis.GetCurrentSession()?.RayDatabasePath);
                    Assert.Equal(1, reopened.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex);
                }
                finally { reopened.Close(); }
                return true;
            }
            finally
            {
                trace.Close(); database.Close(); await database.InitialLoad;
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(previousLanguage);
            }
        }, CancellationToken.None);
    }
}
