using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.App.ViewModels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class FieldEditorPanelTests
{
    public static AppBuilder BuildAvaloniaApp() => LensConfigurationNavigationTests.BuildAvaloniaApp();

    [Fact]
    public async Task TableCommitsIndividualValuesAndPersistsWithoutRoundingNeighbours()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(FieldEditorPanelTests));
        await session.Dispatch(async () =>
        {
            Configure();
            using var files = new ReportTestDirectory();
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(DoubleGaussSfrTests.StandardLens);
            using var panel = new FieldEditorPanel(app.Prescription, app.MultiConfiguration, app.Events);
            var window = new Window { Content = panel, Width = 1700, Height = 820 };
            try
            {
                window.Show(); Tick(window);
                var grid = Find<DataGrid>(panel, "FieldDataGrid");
                Assert.Equal(10, grid.Columns.Count);
                AssertEqualDataWidths(grid);
                Assert.Equal("瞳孔旋转 (°)", Assert.IsType<TextBlock>(grid.Columns[9].Header).Text);
                Assert.Equal(3, grid.ItemsSource!.Cast<FieldEditorRow>().Count());
                var initial = app.Prescription.GetFields()[1];
                Edit(1, "边缘 A");
                Edit(2, "-4.123456789", pressEnter: true);
                Assert.Equal(-4.123456789, app.Prescription.GetFields()[1].X);
                Edit(3, "6");
                Edit(4, "0.5");
                Edit(5, "-0.11");
                Edit(6, "0.21");
                Edit(7, "0.12");
                Edit(8, "-0.22");
                Edit(9, "15");
                var updated = initial with { Label = "边缘 A", X = -4.123456789, Y = 6, Weight = .5,
                    VignetteDecenterX = -.11, VignetteDecenterY = .21, VignetteFactorX = .12,
                    VignetteFactorY = -.22, VignetteAngleDegrees = 15 };
                Assert.Equal(updated, app.Prescription.GetFields()[1]);
                Capture(window, "editor");
                foreach (var (column, invalid) in new[] { (4, "-1"), (2, "NaN"), (7, "1.1"), (3, "bad") })
                {
                    var revision = app.Events.Revision;
                    Edit(column, invalid, false);
                    Assert.Equal(revision, app.Events.Revision);
                    Assert.Equal(updated, app.Prescription.GetFields()[1]);
                }
                Assert.True(app.Documents.Undo()); Tick(window);
                Assert.Equal(initial.VignetteAngleDegrees, app.Prescription.GetFields()[1].VignetteAngleDegrees);
                Assert.True(app.Documents.Redo()); Tick(window);
                Assert.Equal(updated, ((FieldEditorRow)grid.SelectedItem!).ToDto());
                var path = Path.Combine(files.Path, "fields.staropt");
                await app.Documents.SaveAsync(path);
                app.Documents.NewBlank(); Tick(window);
                await app.Documents.OpenAsync(path); Tick(window);
                Assert.Equal(updated, app.Prescription.GetFields()[1]);

                void Edit(int column, string value, bool valid = true, bool pressEnter = false)
                {
                    grid.SelectedIndex = 1; grid.CurrentColumn = grid.Columns[column];
                    grid.ScrollIntoView(grid.SelectedItem, grid.CurrentColumn);
                    grid.Focus(); Tick(window);
                    Assert.True(grid.BeginEdit()); Tick(window);
                    var input = Assert.Single(grid.GetVisualDescendants().OfType<TextBox>());
                    input.Text = value; Tick(window);
                    if (pressEnter)
                    {
                        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
                        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
                        Tick(window);
                        Assert.Empty(grid.GetVisualDescendants().OfType<TextBox>());
                        return;
                    }
                    Assert.Equal(valid, grid.CommitEdit(DataGridEditingUnit.Cell, true));
                    if (valid) Assert.True(grid.CommitEdit(DataGridEditingUnit.Row, true));
                    else
                    {
                        Assert.True(Find<TextBlock>(panel, "FieldError").IsVisible);
                        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
                        window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
                        Tick(window);
                        Assert.False(Find<TextBlock>(panel, "FieldError").IsVisible);
                        Assert.Empty(grid.GetVisualDescendants().OfType<TextBox>());
                    }
                    Tick(window);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MapTracksRealFieldsAndSelectionAtBothPaneSizes()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(FieldEditorPanelTests));
        await session.Dispatch(async () =>
        {
            Configure();
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(DoubleGaussSfrTests.StandardLens);
            using var panel = new FieldEditorPanel(app.Prescription, app.MultiConfiguration, app.Events);
            var window = new Window { Content = panel, Width = 1550, Height = 820 };
            try
            {
                window.Show(); Tick(window);
                var grid = Find<DataGrid>(panel, "FieldDataGrid");
                var map = Find<FieldMapControl>(panel, "FieldMap");
                var toggle = Find<Button>(panel, "ShowFieldMap");
                Assert.InRange(toggle.Bounds.Width, 20, 40);
                Assert.True(toggle.Bounds.Left >= grid.Bounds.Right && toggle.Bounds.Right <= map.Bounds.Left);
                Assert.InRange(grid.Bounds.Width - grid.Columns.Sum(c => c.ActualWidth), -2, 2);
                var type = Find<ComboBox>(panel, "FieldDefinition");
                var revision = app.Events.Revision;
                var xy = Points(map);
                Assert.Equal(3, xy.Count);
                Assert.True(xy[0].Y > xy[1].Y && xy[1].Y > xy[2].Y);
                Assert.Equal(xy[0].X, xy[1].X, 6);
                var at = map.TranslatePoint(xy[2], window)!.Value;
                window.MouseMove(at); window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left);
                Tick(window);
                Assert.Equal(2, grid.SelectedIndex);
                Click(window, panel, "PreviousField");
                Assert.Equal(1, grid.SelectedIndex);
                var splitter = Assert.Single(panel.GetVisualDescendants().OfType<GridSplitter>());
                var start = splitter.TranslatePoint(new Point(splitter.Bounds.Width / 2, 100), window)!.Value;
                var beforeDrag = grid.Bounds.Width;
                window.MouseMove(start); window.MouseDown(start, MouseButton.Left);
                window.MouseMove(start + new Vector(36, 0)); window.MouseUp(start + new Vector(36, 0), MouseButton.Left);
                Tick(window);
                Assert.True(grid.Bounds.Width > beforeDrag);
                AssertEqualDataWidths(grid);
                var expandedWidth = grid.Bounds.Width;
                var handle = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, 16), window)!.Value;
                window.MouseMove(handle); window.MouseDown(handle, MouseButton.Left); window.MouseUp(handle, MouseButton.Left);
                Tick(window);
                Assert.False(map.IsVisible);
                Assert.True(toggle.IsEffectivelyVisible);
                Assert.True(grid.Bounds.Width > 1500);
                Assert.Equal(grid.Bounds.Right, toggle.Bounds.Left, 1);
                Assert.Equal(window.Bounds.Width, toggle.Bounds.Right, 1);
                Assert.InRange(grid.Bounds.Width - grid.Columns.Sum(c => c.ActualWidth), -2, 2);
                AssertEqualDataWidths(grid);
                Capture(window, "collapsed");
                var reopen = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, 16), window)!.Value;
                window.MouseMove(reopen); window.MouseDown(reopen, MouseButton.Left); window.MouseUp(reopen, MouseButton.Left);
                Tick(window);
                Assert.True(map.IsVisible);
                Assert.Equal(expandedWidth, grid.Bounds.Width, 1);
                Click(window, panel, "ShowFieldMap");
                toggle.Focus();
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
                Tick(window);
                Assert.True(map.IsVisible);
                Assert.Equal(expandedWidth, grid.Bounds.Width, 1);
                Assert.Equal(revision, app.Events.Revision);
                Click(window, panel, "AddField");
                Assert.Equal(4, app.Prescription.GetFields().Count);
                Assert.Equal(3, grid.SelectedIndex);
                Click(window, panel, "DeleteField");
                Assert.Equal(3, app.Prescription.GetFields().Count);
                type.SelectedItem = "物高"; Tick(window);
                Assert.Equal("物高", app.Prescription.GetSystemSettings().FieldDefinition);
                Assert.Contains("mm", grid.Columns[2].Header!.ToString());
                Assert.True(app.Documents.Undo()); Tick(window);
                Assert.Equal("角度", type.SelectedItem);
                var row = app.Prescription.GetFields()[1];
                app.Prescription.UpdateField(row with { X = -row.Y }); Tick(window);
                xy = Points(map);
                Assert.Equal(xy[0].Y - xy[1].Y, xy[0].X - xy[1].X, 6);
                window.Width = 760; Tick(window);
                Assert.True(toggle.Bounds.Top >= grid.Bounds.Bottom && toggle.Bounds.Bottom <= map.Bounds.Top);
                Assert.InRange(toggle.Bounds.Height, 20, 40);
                Click(window, panel, "ShowFieldMap");
                Assert.False(map.IsVisible);
                Assert.True(toggle.IsEffectivelyVisible);
                Assert.Equal(grid.Bounds.Bottom, toggle.Bounds.Top, 1);
                Assert.Equal(window.Bounds.Height, toggle.TranslatePoint(new Point(0, toggle.Bounds.Height), window)!.Value.Y, 1);
                Click(window, panel, "ShowFieldMap");
                Assert.True(map.IsVisible);
                Assert.True(map.Bounds.Top >= grid.Bounds.Bottom);
                Assert.True(map.Bounds.Height > 160 && grid.Bounds.Height > 100);
                AssertEqualDataWidths(grid);
                Capture(window, "narrow");
                Click(window, panel, "DeleteField");
                Click(window, panel, "DeleteField");
                Assert.False(Find<Button>(panel, "DeleteField").IsEnabled);
                Assert.Single(Points(map));
                window.Width = 1600; Tick(window);
                Capture(window, "single");
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    }

    private static IReadOnlyList<Point> Points(FieldMapControl map) => (List<Point>)typeof(FieldMapControl)
        .GetField("_points", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(map)!;

    [Fact]
    public async Task SidebarAndCommandReuseTheSameDockedEditorAcrossConfigurationSwitches()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(FieldEditorPanelTests));
        await session.Dispatch(async () =>
        {
            Configure();
            using var files = new ReportTestDirectory();
            using var app = WorkbenchApplication.Create();
            using var panels = new PanelManager(app, new AppSettings(), new WorkspaceSessionStore(files.Path));
            var window = new Window { Content = panels.WorkspaceControl, Width = 1880, Height = 930 };
            try
            {
                window.Show(); Tick(window);
                await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "Sequential", "Zoom systems", "Zoom lens.zmx"));
                Tick(window);
                Assert.Equal(2, panels.Factory.OpenDocuments().Count);
                var sidebar = Assert.IsType<SystemPropertiesPanel>(WorkspaceDockFactory.EnumerateDockables(panels.Layout)
                    .Single(d => d.Id == WorkspaceDockFactory.SystemToolId).Context);
                Click(window, sidebar, "OpenFieldEditor");
                var editor = Assert.IsType<FieldEditorPanel>(panels.Factory.DocumentContent<Control>(WorkspaceDockFactory.FieldEditorDocumentId));
                panels.Show(WorkspacePanelId.FieldEditor); Tick(window);
                Assert.Same(editor, Assert.Single(panels.Factory.OpenDocuments(), d => d.Context is FieldEditorPanel).Context);
                var grid = Find<DataGrid>(editor, "FieldDataGrid");
                Assert.Equal("结构 1/3", Find<TextBlock>(editor, "FieldConfiguration").Text);
                Click(window, editor, "NextFieldConfiguration");
                Assert.Equal(1, app.MultiConfiguration.GetNavigationState().ActiveIndex);
                Assert.Equal("结构 2/3", Find<TextBlock>(editor, "FieldConfiguration").Text);
                Assert.Equal(app.Prescription.GetFields(), grid.ItemsSource!.Cast<FieldEditorRow>().Select(r => r.ToDto()));
                Capture(window, "workspace");
                Click(window, editor, "PreviousFieldConfiguration");
                Assert.Equal(0, app.MultiConfiguration.GetNavigationState().ActiveIndex);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LocalizedHeadingsAndCoincidentPointsSurviveScaling()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(FieldEditorPanelTests));
        await session.Dispatch(() =>
        {
            Configure();
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Dark");
            DisplayTypography.Configure(new() { Theme = "Dark", FontSize = 18 });
            UiLocalization.Apply("en-US");
            using var app = WorkbenchApplication.Create();
            app.Documents.NewBlank();
            app.Prescription.AddField();
            var first = app.Prescription.GetFields()[0];
            app.Prescription.UpdateField(first with { Index = 1, Label = "角度" });
            using var panel = new FieldEditorPanel(app.Prescription, app.MultiConfiguration, app.Events);
            DisplayTypography.Apply(panel);
            var window = new Window { Width = 1060, Height = 680, Content = panel };
            try
            {
                window.Show(); window.SetRenderScaling(1.5); Tick(window);
                var grid = Find<DataGrid>(panel, "FieldDataGrid");
                var map = Find<FieldMapControl>(panel, "FieldMap");
                var center = Points(map)[0];
                Assert.Equal(1, map.Hit(center));
                grid.SelectedIndex = 1; Tick(window);
                Assert.Equal(0, map.Hit(center));
                var definition = Find<ComboBox>(panel, "FieldDefinition");
                definition.SelectedItem = "近轴像高"; Tick(window);
                Assert.Equal("X Paraxial Image Height (mm)", grid.Columns[2].Header);
                AssertEqualDataWidths(grid);
                Assert.Equal("Field Data Editor", UiLocalization.Text("视场数据编辑器"));
                Assert.Contains(grid.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "角度");
                Capture(window, "dark");
                UiLocalization.Apply("ja-JP"); Tick(window);
                Assert.Equal("X 近軸像高 (mm)", grid.Columns[2].Header);
                AssertEqualDataWidths(grid);
                Assert.Equal("視野図", UiLocalization.Text("视场图"));
                Assert.Equal("角度", app.Prescription.GetFields()[1].Label);
            }
            finally { window.Close(); Configure(); }
        }, CancellationToken.None);
    }

    [Fact]
    public void StaleEditorsCannotWriteToAnotherPrescription()
    {
        using var app = WorkbenchApplication.Create();
        var revision = app.Events.Revision;
        var field = app.Prescription.GetFields()[0];
        app.Documents.NewCooke();
        var original = app.Prescription.GetFields();
        Assert.Throws<InvalidOperationException>(() => app.Prescription.UpdateField(field with { X = 45 }, revision));
        Assert.Throws<InvalidOperationException>(() => app.Prescription.RemoveField(0, revision));
        Assert.Throws<InvalidOperationException>(() => app.Prescription.SetFieldDefinition("物高", revision));
        Assert.Equal(original, app.Prescription.GetFields());
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void AssertEqualDataWidths(DataGrid grid)
    {
        var widths = grid.Columns.Skip(1).Select(c => c.ActualWidth).ToArray();
        Assert.Equal(9, widths.Length);
        Assert.True(grid.CanUserResizeColumns);
        Assert.True(grid.Columns[0].ActualWidth < widths.Min());
        Assert.InRange(widths.Max() - widths.Min(), 0, 1);
        Assert.True(grid.Columns.Sum(c => c.ActualWidth) >= grid.Bounds.Width - 2);
    }

    private static void Configure()
    {
        ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
        DisplayTypography.Configure(new());
        UiLocalization.InstallGlobalHooks();
        UiLocalization.Apply(UiLocalization.Chinese);
    }

    private static void Click(Window window, Control root, string name)
    {
        var button = Find<Button>(root, name);
        Assert.True(button.IsEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Tick(window);
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Capture(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("OPTICAL_FIELD_EDITOR_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        using var bitmap = window.CaptureRenderedFrame()!;
        bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
