using System.Reflection;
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
using OpticalSystemDesign.App.ViewModels;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class LensSurfaceContextMenuTests
{
    private const string CaptureDirectory = "OPTICAL_SYSTEM_DESIGN_SURFACE_MENU_CAPTURE_DIR";

    public static AppBuilder BuildAvaloniaApp()
    {
        var capture = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(CaptureDirectory));
        var builder = AppBuilder.Configure<global::OpticalSystemDesign.App.App>();
        if (capture) builder.UseSkia();
        return builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = !capture });
    }

    [Fact]
    public void ContextRequestCanBeInterceptedBeforeTextBoxMenu()
    {
        Assert.True(InputElement.ContextRequestedEvent.RoutingStrategies.HasFlag(RoutingStrategies.Tunnel));
    }

    [Theory]
    [InlineData(0, 3)] // Insert below surface 2.
    [InlineData(1, 2)] // Insert above surface 2.
    [InlineData(2, 3)] // Coordinate break below surface 2.
    [InlineData(3, 2)] // Coordinate break above surface 2.
    [InlineData(6, 2)] // Delete surface 2 and select its neighbor.
    public async Task RightClickOperatesOnClickedRowWithSurfaceAndCoordinateCommands(int command, int selected)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LensSurfaceContextMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new LensEditorPanel(app.Prescription, app.Events, new SurfaceSelectionService());
            var window = new Window { Width = 1100, Height = 500, Content = panel };
            try
            {
                window.Show();
                Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var before = app.Prescription.GetSurfaces();
                grid.SelectedIndex = 1;
                var revision = app.Events.Revision;
                // The first columns retain row actions; solve-value cells use their own menus.
                RightClick(window, Row(grid, 2));
                var menu = Menu(panel);
                Assert.True(menu.IsOpen);
                Assert.Equal(2, Assert.IsType<SurfaceEditorRow>(grid.SelectedItem).Number);
                Assert.Equal(revision, app.Events.Revision); // Opening must not dirty unchanged cells.
                var items = menu.Items.Cast<MenuItem>().ToArray();
                Assert.Equal(new[] { "下插入", "上插入", "下插入坐标间断", "上插入坐标间断", "复制", "粘贴", "删除" }, items.Select(item => item.Header));
                Assert.Equal(new[] { true, true, true, true, true, false, true }, items.Select(item => item.IsEnabled));
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(), button =>
                    button.Content is LocalIconLabel label && label.Children.OfType<TextBlock>()
                        .Any(text => text.Text is "添加" or "删除"));
                var captureDirectory = Environment.GetEnvironmentVariable(CaptureDirectory);
                if (command == 0 && !string.IsNullOrWhiteSpace(captureDirectory))
                {
                    Directory.CreateDirectory(captureDirectory);
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(captureDirectory, "lens-surface-menu.png"), PngBitmapEncoderOptions.Default);
                }
                items[command].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Layout(window);
                Assert.Equal(revision + 1, app.Events.Revision);
                var rows = app.Prescription.GetSurfaces();
                Assert.Equal(before.Count + (command == 6 ? -1 : 1), rows.Count);
                Assert.Equal(selected, Assert.IsType<SurfaceEditorRow>(grid.SelectedItem).Number);
                if (command == 6)
                    Assert.Equal(before[3].Radius, rows[2].Radius);
                else if (command is 2 or 3)
                {
                    Assert.True(rows[selected].IsCoordinateReference);
                    Assert.Equal(0, rows[selected].Thickness);
                }
                else
                    Assert.Equal(40, rows[selected].Radius);
                Assert.False(menu.IsOpen);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EndpointsAreProtectedAndOpenMenuCannotUseStaleSurfaceNumbers()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LensSurfaceContextMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new LensEditorPanel(app.Prescription, app.Events, new SurfaceSelectionService());
            var window = new Window { Width = 1000, Height = 500, Content = panel };
            try
            {
                window.Show();
                Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var menu = Menu(panel);
                RightClick(window, Row(grid, 0));
                Assert.Equal(new[] { true, false, true, false, false, false, false }, menu.Items.Cast<MenuItem>().Select(item => item.IsEnabled));
                menu.Close();
                RightClick(window, Row(grid, app.Prescription.GetSurfaces().Count - 1));
                Assert.Equal(new[] { false, true, false, true, false, false, false }, menu.Items.Cast<MenuItem>().Select(item => item.IsEnabled));
                menu.Close();
                RightClick(window, Row(grid, 2));
                var insert = menu.Items.Cast<MenuItem>().First();
                app.Prescription.InsertSurface(1, after: false);
                var revision = app.Events.Revision;
                // Simulate a menu command arriving before the queued refresh.
                insert.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(revision, app.Events.Revision);
                Layout(window);
                Assert.False(menu.IsOpen);
                RightClick(window, grid.GetVisualDescendants().OfType<DataGridColumnHeader>().First());
                Assert.False(menu.IsOpen);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ClickingAlreadyCurrentImageNumberHighlightsTheWholeRowInAnEmptyLens()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LensSurfaceContextMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create();
            using var panel = new LensEditorPanel(app.Prescription, app.Events, new SurfaceSelectionService());
            var window = new Window { Width = 1360, Height = 270, Content = panel };
            try
            {
                window.Show();
                Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var image = Row(grid, app.Prescription.GetSurfaces().Count - 1);
                grid.SelectedItem = image.DataContext;
                var revision = app.Events.Revision;
                ClickRow(window, image);
                Assert.Same(image.DataContext, Assert.Single(grid.SelectedItems.Cast<object>()));
                var overlay = panel.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "LensRowSelection");
                Assert.True(overlay.IsVisible);
                Assert.False(overlay.IsHitTestVisible);
                Assert.Equal(grid.Bounds.Width, overlay.Bounds.Width);
                Assert.Equal(revision, app.Events.Revision);
                Capture(window, "lens-image-selected");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RowNumberSelectionKeepsMultipleRowsThroughCopyPasteAndUndo()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LensSurfaceContextMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new LensEditorPanel(app.Prescription, app.Events, new SurfaceSelectionService());
            var window = new Window { Width = 1260, Height = 500, Content = panel };
            try
            {
                window.Show();
                Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var highlight = panel.GetVisualDescendants().OfType<Control>().Single(b => b.Name == "LensRowSelection");
                int[] Selected() => grid.SelectedItems.Cast<SurfaceEditorRow>().Select(r => r.Number).Order().ToArray();
                var before = app.Prescription.GetSurfaces();
                var revision = app.Events.Revision;
                Assert.False(highlight.IsVisible);
                ClickRow(window, Row(grid, 3));
                Assert.Equal(new[] { 3 }, Selected());
                Assert.True(highlight.IsVisible);
                Capture(window, "lens-row-selected");
                ClickRow(window, Row(grid, 1), RawInputModifiers.Control);
                Assert.Equal(new[] { 1, 3 }, Selected());
                RightClick(window, Row(grid, 3));
                var menu = Menu(panel);
                Assert.True(menu.IsOpen);
                Assert.Equal(new[] { 1, 3 }, Selected());
                menu.Items.Cast<MenuItem>().ElementAt(4).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Layout(window);
                Assert.Equal(2, app.Prescription.CopiedSurfaceCount);
                Assert.Equal(revision, app.Events.Revision);
                RightClick(window, Row(grid, before.Count - 1));
                var paste = menu.Items.Cast<MenuItem>().ElementAt(5);
                Assert.True(paste.IsEnabled);
                paste.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Layout(window);
                Assert.Equal(revision + 1, app.Events.Revision);
                var after = app.Prescription.GetSurfaces();
                Assert.Equal(before.Count + 2, after.Count);
                Assert.Equal(before[1].Radius, after[^3].Radius);
                Assert.Equal(before[3].Radius, after[^2].Radius);
                Assert.Equal(before[^1].Label, after[^1].Label);
                Assert.Equal(new[] { before.Count - 1, before.Count }, Selected());
                Capture(window, "lens-rows-selected");
                Assert.True(app.Documents.Undo());
                Layout(window);
                Assert.Equal(before.Select(r => r.Radius), app.Prescription.GetSurfaces().Select(r => r.Radius));
                ClickRow(window, Row(grid, 1), x: 255);
                Assert.False(highlight.IsVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShiftRangeAndKeyboardPasteSelectTheNewRows()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LensSurfaceContextMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new LensEditorPanel(app.Prescription, app.Events, new SurfaceSelectionService());
            var window = new Window { Width = 1000, Height = 500, Content = panel };
            try
            {
                window.Show();
                Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var revision = app.Events.Revision;
                ClickRow(window, Row(grid, 2));
                ClickRow(window, Row(grid, 4), RawInputModifiers.Shift);
                Assert.Equal(3, grid.SelectedItems.Count);
                void Shortcut(Key key)
                {
                    var mod = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                    window.KeyPress(key, mod, PhysicalKey.None, null);
                    window.KeyRelease(key, mod, PhysicalKey.None, null);
                    Layout(window);
                }
                Shortcut(Key.C);
                Assert.Equal(3, app.Prescription.CopiedSurfaceCount);
                ClickRow(window, Row(grid, 0));
                Shortcut(Key.V);
                Assert.Equal(revision + 1, app.Events.Revision);
                Assert.Equal(new[] { 1, 2, 3 }, grid.SelectedItems.Cast<SurfaceEditorRow>().Select(r => r.Number).Order());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable(CaptureDirectory) is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static void ClickRow(Window window, DataGridRow row, RawInputModifiers modifiers = RawInputModifiers.None, double x = 20)
    {
        var point = row.TranslatePoint(new Point(x, row.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Layout(window);
    }

    private static DataGridRow Row(DataGrid grid, int number) => grid.GetVisualDescendants()
        .OfType<DataGridRow>().Single(row => row.DataContext is SurfaceEditorRow surface && surface.Number == number);

    private static ContextMenu Menu(LensEditorPanel panel) => Assert.IsType<ContextMenu>(typeof(LensEditorPanel)
        .GetField("_surfaceContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel));

    private static void RightClick(Window window, Control target)
    {
        var point = target.TranslatePoint(new Point(8, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        Layout(window);
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
