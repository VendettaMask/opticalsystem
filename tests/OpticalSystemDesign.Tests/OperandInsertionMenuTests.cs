using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.ViewModels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed partial class OperandInsertionMenuTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public async Task MeritTypePickersShareBothEdgesAndFollowColumnWidth()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            string[] codes = ["EFFL", "FNUM", "CTVA", "DIFF"];
            app.Optimization.SetMeritFunction(codes.Select((code, index) => new MeritOperandRowDto(
                index + 1, false, code, 1, 1, 2, 0, 0, 0, 0, 0, 1, 0, 0, "")).ToArray());
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1040, Height = 390 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                double PickerWidth()
                {
                    var pickers = grid.GetVisualDescendants().OfType<ComboBox>()
                        .Where(p => p.IsVisible && p.DataContext is MeritOperandEditorRow).ToArray();
                    Assert.Equal(codes.Length, pickers.Length);
                    Assert.Single(pickers.Select(p => p.TranslatePoint(default, grid)!.Value.X).Distinct());
                    return Assert.Single(pickers.Select(p => p.Bounds.Width).Distinct());
                }

                var width = PickerWidth();
                if (Environment.GetEnvironmentVariable("OSD_OPERAND_WIDTH_CAPTURE") is { } path)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(path, PngBitmapEncoderOptions.Default);
                }
                var type = grid.GetVisualDescendants().OfType<ComboBox>().Single(p => Equals(p.SelectedItem, "FNUM"));
                Assert.DoesNotContain(type.Items.OfType<string>(), code => code is "UDOC" or "ZPLM" or "CMFV");
                Assert.Contains("TOLR", type.Items.OfType<string>());
                Click(window, type.TranslatePoint(new Point(type.Bounds.Width - 15, type.Bounds.Height / 2), window)!.Value,
                    MouseButton.Left);
                Assert.True(type.IsDropDownOpen);
                CaptureMenu(window, "merit-open.png");
                type.IsDropDownOpen = false;
                Layout(window);
                grid.Columns[1].Width = new DataGridLength(grid.Columns[1].ActualWidth + 40);
                Layout(window);
                Assert.Equal(width + 40, PickerWidth(), 1);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ExistingExtensionRowsKeepTheirCodesAndCanBeReplaced()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            string[] codes = ["ZPLM", "UDOC", "CMFV"];
            app.Optimization.SetMeritFunction(codes.Select((code, index) => new MeritOperandRowDto(
                index + 1, false, code, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "")).ToArray());
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1040, Height = 390 };
            try
            {
                window.Show(); Layout(window);
                var pickers = panel.GetVisualDescendants().OfType<ComboBox>()
                    .Where(c => c.DataContext is MeritOperandEditorRow).ToArray();
                foreach (var code in codes)
                {
                    var picker = Assert.Single(pickers, c => c.DataContext is MeritOperandEditorRow row && row.Type == code);
                    Assert.DoesNotContain(code, picker.Items.OfType<string>());
                    Assert.Contains(picker.GetVisualDescendants().OfType<TextBlock>(),
                        t => t.IsEffectivelyVisible && t.Text == code);
                }
                Assert.Equal(codes, app.Optimization.GetMeritFunction().Select(o => o.Type));
                pickers.Single(c => c.DataContext is MeritOperandEditorRow row && row.Type == "UDOC").SelectedItem = "EFFL";
                Layout(window);
                Assert.Equal(new[] { "ZPLM", "EFFL", "CMFV" }, app.Optimization.GetMeritFunction().Select(o => o.Type));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MeritMoveCommandsFollowTheClickedOperandAndUpdateReferences()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            MeritOperandRowDto Row(int n, string type, int a, int b) =>
                new(n, false, type, a, 1, b, 0, 0, 0, 0, 0, 1, 0, 0, "", ZemaxInt1: a, ZemaxInt2: b);
            app.Optimization.SetMeritFunction([Row(1, "EFFL", 0, 0), Row(2, "FNUM", 0, 0), Row(3, "DIFF", 1, 2)]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1050, Height = 450 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var menu = RightClick(window, grid, 0);
                Assert.False(Command(menu, "上移").IsEnabled);
                Choose(window, menu, "下移");
                var moved = app.Optimization.GetMeritFunction();
                Assert.Equal("FNUM", moved[0].Type);
                Assert.Equal(2, moved[2].ZemaxInt1);
                Assert.Equal(1, moved[2].ZemaxInt2);
                Choose(window, RightClick(window, grid, 1), "上移");
                Assert.Equal("EFFL", app.Optimization.GetMeritFunction()[0].Type);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EmptyMeritTableCanInsertItsFirstOperandWithoutAnAddButton()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.Optimization.SetMeritFunction([]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1040, Height = 460 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                Assert.InRange(grid.TranslatePoint(default, panel)!.Value.Y, 0, 1);
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<NumericUpDown>(), c => c.IsVisible);
                Assert.Empty(grid.ItemsSource!.Cast<object>());
                var point = grid.TranslatePoint(new Point(grid.Bounds.Width / 2, grid.Bounds.Height / 2), window)!.Value;
                var hit = window.InputHitTest(point);
                Click(window, point, MouseButton.Right);
                var menu = Assert.IsType<ContextMenu>(grid.ContextMenu);
                Assert.True(menu.IsOpen, $"Empty grid {grid.Bounds} hit {hit?.GetType().Name}, menu count {menu.ItemCount}");
                Choose(window, menu, "插入操作数");
                Assert.Equal("RSCE", Assert.Single(app.Optimization.GetMeritFunction()).Type);
                Choose(window, RightClick(window, grid, 0), "删除");
                Assert.Empty(app.Optimization.GetMeritFunction());
                Click(window, point, MouseButton.Right);
                Choose(window, menu, "插入操作数");
                Assert.Single(app.Optimization.GetMeritFunction());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(5, false)]
    public async Task MeritInsertionUsesTheRightClickedRowAndPreservesReferences(int clicked, bool above)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            MeritOperandRowDto Row(int n, string type, int a, int b) =>
                new(n, false, type, a, 1, b, 0, 0, 0, 0, 0, 1, 0, 0, $"Row {n}", ZemaxInt1: a, ZemaxInt2: b);
            app.Optimization.SetMeritFunction([
                Row(1, "EFFL", 0, 0), Row(2, "CTVA", 3, 0), Row(3, "FNUM", 0, 0),
                Row(4, "DIFF", 1, 3), Row(5, "OSUM", 2, 3), Row(6, "ABSO", 4, 1)
            ]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1200, Height = 510 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                grid.SelectedIndex = clicked == 0 ? 1 : 0;
                var revision = app.Events.Revision;
                var menu = RightClick(window, grid, clicked, x: clicked switch { 0 => 70, 1 => 810, 2 => 340, _ => 20 });
                Assert.Equal(revision, app.Events.Revision);
                if (clicked == 2 && Environment.GetEnvironmentVariable("OSD_INSERT_CAPTURE") is { } path)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(path, PngBitmapEncoderOptions.Default);
                }
                Insert(window, menu, above);
                int index = above ? clicked : clicked + 1;
                int Shift(int n) => n > index ? n + 1 : n;
                var rows = app.Optimization.GetMeritFunction();
                Assert.Equal(7, rows.Count);
                Assert.Equal("RSCE", rows[index].Type);
                Assert.Equal(index, grid.SelectedIndex);
                Assert.Equal(Enumerable.Range(1, 7), rows.Select(row => row.Index));
                Assert.Equal(3, rows[Shift(2) - 1].ZemaxInt1);
                Assert.Equal(Shift(1), rows[Shift(4) - 1].ZemaxInt1);
                Assert.Equal(Shift(3), rows[Shift(4) - 1].ZemaxInt2);
                Assert.Equal(Shift(2), rows[Shift(5) - 1].ZemaxInt1);
                Assert.Equal(Shift(3), rows[Shift(5) - 1].ZemaxInt2);
                Assert.Equal(Shift(4), rows[Shift(6) - 1].ZemaxInt1);
                Assert.Equal(1, rows[Shift(6) - 1].ZemaxInt2);
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(6, app.Optimization.GetMeritFunction().Count);
                Assert.Equal(3, app.Optimization.GetMeritFunction()[3].ZemaxInt2);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RightClickInAnEditingCellKeepsItsValueAndIgnoresRequestsOffTheRow()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            app.Optimization.SetMeritFunction([new(1, true, "EFFL", 0, 1, 0, 0, 0, 0, 0, 10, 1, 0, 0, "")]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1200, Height = 510 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                grid.SelectedIndex = 0;
                foreach (var y in new[] { 10, grid.Bounds.Height - 50 })
                {
                    Click(window, grid.TranslatePoint(new Point(20, y), window)!.Value, MouseButton.Right);
                    Assert.False(grid.ContextMenu!.IsOpen);
                }
                grid.CurrentColumn = grid.Columns.Single(c => Equals(c.Header, UiLocalization.Text("目标")));
                grid.Focus();
                Assert.True(grid.BeginEdit());
                Layout(window);
                var editor = grid.GetVisualDescendants().OfType<TextBox>().Single(t => t.IsFocused);
                editor.Text = "42";
                Click(window, editor.TranslatePoint(new Point(10, 10), window)!.Value, MouseButton.Right);
                Assert.True(grid.ContextMenu!.IsOpen);
                Insert(window, grid.ContextMenu, true);
                var rows = app.Optimization.GetMeritFunction();
                Assert.Equal(new[] { "RSCE", "EFFL" }, rows.Select(r => r.Type));
                Assert.Equal(42, rows[1].Target);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MeritCopyPastesAnIndependentOperandBelowTheClickedRowAndDeleteProtectsReferences()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            app.Optimization.SetMeritFunction([
                new(1, true, "EFFL", 0, 1, 0, 0, 0, 0, 0, 10, 1, 0, 0, "A"),
                new(2, true, "FNUM", 0, 1, 0, 0, 0, 0, 0, 2, 1, 0, 0, "B"),
                new(3, false, "CTVA", 3, 1, 0, 0, 0, 0, 0, 9, 4, 0, 0, "C", ZemaxInt1: 3),
                new(4, false, "DIFF", 1, 1, 2, 0, 0, 0, 0, 0, 1, 0, 0, "D", ZemaxInt1: 1, ZemaxInt2: 2)
            ]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1200, Height = 510 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var revision = app.Events.Revision;
                var menu = RightClick(window, grid, 2, x: 75);
                CaptureMenu(window, "merit-menu.png");
                Assert.False(Command(menu, "粘贴").IsEnabled);
                Choose(window, menu, "复制");
                Assert.Equal(revision, app.Events.Revision);
                menu = RightClick(window, grid, 0, x: 340);
                if (Environment.GetEnvironmentVariable("OSD_OPERAND_MENU_CAPTURE") is { } path)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(path, PngBitmapEncoderOptions.Default);
                }
                Choose(window, menu, "粘贴");
                var rows = app.Optimization.GetMeritFunction();
                Assert.Equal(new[] { "A", "C", "B", "C", "D" }, rows.Select(row => row.Comment));
                Assert.Equal(rows[3] with { Index = 2 }, rows[1]);
                Assert.Equal(3, rows[4].ZemaxInt2);
                Assert.Equal(1, grid.SelectedIndex);
                Choose(window, RightClick(window, grid, 1), "删除");
                rows = app.Optimization.GetMeritFunction();
                Assert.Equal(new[] { "A", "B", "C", "D" }, rows.Select(row => row.Comment));
                Assert.Equal(2, rows[3].ZemaxInt2);
                Choose(window, RightClick(window, grid, 0), "删除");
                Assert.Equal(rows, app.Optimization.GetMeritFunction());
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(5, app.Optimization.GetMeritFunction().Count);
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(rows, app.Optimization.GetMeritFunction());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToleranceInsertionSelectsAndRenumbersWithoutReplacingExistingOperands()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            var window = new Window { Content = panel, Width = 1300, Height = 700 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var rows = Assert.IsAssignableFrom<IList<ToleranceOperandEditorRow>>(grid.ItemsSource);
                var original = Assert.Single(rows);
                Insert(window, RightClick(window, grid, 0), true);
                Assert.True(panel.HasUnsavedChanges);
                Assert.Same(original, rows[1]);
                Assert.Equal(0, grid.SelectedIndex);
                Insert(window, RightClick(window, grid, 0), false);
                Assert.Same(original, rows[2]);
                Assert.Equal(1, grid.SelectedIndex);
                Assert.Equal(new[] { 1, 2, 3 }, rows.Select(row => row.Index));
                original.Comment = "original";
                original.Minimum = -0.375;
                var menu = RightClick(window, grid, 2, x: 135);
                CaptureMenu(window, "tolerance-menu.png");
                Choose(window, menu, "复制");
                original.Comment = "changed";
                Choose(window, RightClick(window, grid, 0), "粘贴");
                Assert.Equal(1, grid.SelectedIndex);
                Assert.Equal("original", rows[1].Comment);
                Assert.Equal(-0.375, rows[1].Minimum);
                Assert.NotSame(original, rows[1]);
                Choose(window, RightClick(window, grid, 3), "删除");
                Assert.DoesNotContain(original, rows);
                Assert.Equal(new[] { 1, 2, 3 }, rows.Select(row => row.Index));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public void PasteConfigurationValuesIsAtomicAndRespectsCellBindings()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var service = app.MultiConfiguration;
        service.Add();
        service.ReplaceOperandRows([
            new(MultiConfigurationParameterKind.Thickness, 2),
            new(MultiConfigurationParameterKind.Thickness, 3),
            new(MultiConfigurationParameterKind.Material, 2),
            new(MultiConfigurationParameterKind.Material, 4)
        ], app.Events.Revision);
        service.SetOperandValue(1, 1, 7.25, app.Events.Revision);
        var rows = service.GetOperandRows();
        var revision = app.Events.Revision;
        Assert.False(rows[1].CanPasteValuesFrom(rows[2]));
        Assert.Throws<InvalidOperationException>(() => service.PasteOperandValues(2, rows[2], revision));
        Assert.Throws<ArgumentException>(() => service.PasteOperandValues(4,
            rows[2] with { TextValues = ["BK7", "MISSING-GLASS-FOR-PASTE"] }, revision));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(rows[3].TextValues, service.GetOperandRows()[3].TextValues);
        service.PasteOperandValues(2, rows[0], revision);
        Assert.Equal(rows[0].Values, service.GetOperandRows()[1].Values);
        Assert.Throws<InvalidOperationException>(() => service.PasteOperandValues(2, rows[0], revision));
        Assert.True(app.Documents.Undo());
        Assert.Equal(rows[1].Values, service.GetOperandRows()[1].Values);
        service.SetOperandPickup(2, 1, new(1, 0), app.Events.Revision);
        Assert.False(service.GetOperandRows()[1].CanPasteValuesFrom(rows[0]));
        Assert.Throws<InvalidOperationException>(() => service.PasteOperandValues(2, rows[0], app.Events.Revision));
        service.SetOperandTextValue(3, 1, "BK7", app.Events.Revision);
        var material = service.GetOperandRows()[2];
        service.PasteOperandValues(4, material, app.Events.Revision);
        Assert.Equal(material.TextValues, service.GetOperandRows()[3].TextValues);
    }

    [Fact]
    public async Task MultiConfigurationInsertionUsesOperandNumbersExcludingAperture()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            app.MultiConfiguration.Add();
            app.MultiConfiguration.ReplaceOperandRows([new(MultiConfigurationParameterKind.Thickness, 4)],
                app.Events.Revision);
            app.MultiConfiguration.SetOperandVariable(1, 1, true, app.Events.Revision);
            using var panel = new MultiConfigurationPanel(app.MultiConfiguration, app.Events);
            var window = new Window { Content = panel, Width = 1140, Height = 760 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                RightClick(window, grid, 0, expectMenu: false);
                panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleMultiConfigurationProperties")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(window);
                var target = panel.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "MultiConfigurationOperandTarget");
                target.Text = "2";
                Insert(window, RightClick(window, grid, 1), true);
                Assert.Equal(1, grid.SelectedIndex);
                target.Text = "3";
                Insert(window, RightClick(window, grid, 1), false);
                var rows = app.MultiConfiguration.GetOperandRows();
                Assert.Equal(new[] { 2, 3, 4 }, rows.Select(row => row.SurfaceNumber));
                Assert.True(rows[2].Variables[1]);
                Assert.Equal(2, grid.SelectedIndex);
                var menu = RightClick(window, grid, 1, x: 85);
                CaptureMenu(window, "configuration-menu.png");
                Choose(window, menu, "复制");
                Choose(window, RightClick(window, grid, 3), "粘贴各配置值");
                var updated = app.MultiConfiguration.GetOperandRows();
                Assert.Equal(rows[0].Values, updated[2].Values);
                Assert.Equal(4, updated[2].SurfaceNumber);
                Assert.True(updated[2].Variables[1]);
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(rows[2].Values, app.MultiConfiguration.GetOperandRows()[2].Values);
                Choose(window, RightClick(window, grid, 2), "删除");
                Assert.Equal(new[] { 2, 4 }, app.MultiConfiguration.GetOperandRows().Select(row => row.SurfaceNumber));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static ContextMenu RightClick(Window window, DataGrid grid, int index, bool expectMenu = true, double x = 20)
    {
        Layout(window);
        var item = grid.ItemsSource!.Cast<object>().ElementAt(index);
        var row = grid.GetVisualDescendants().OfType<DataGridRow>().Single(r => ReferenceEquals(r.DataContext, item));
        var point = row.TranslatePoint(new Point(x, row.Bounds.Height / 2), window)!.Value;
        Click(window, point, MouseButton.Right);
        var menu = Assert.IsType<ContextMenu>(grid.ContextMenu);
        Assert.Equal(expectMenu, menu.IsOpen);
        if (expectMenu)
        {
            Assert.Equal(index, grid.SelectedIndex);
            string[] names = ["上插入", "下插入", "复制",
                grid.Name == "MultiConfigurationOperands" ? "粘贴各配置值" : "粘贴", "删除"];
            if (item is MeritOperandEditorRow) names = [.. names[..2], "上移", "下移", .. names[2..]];
            Assert.Equal(names.Select(name => UiLocalization.Text(name)),
                menu.Items.OfType<MenuItem>().Select(item => item.Header));
        }
        return menu;
    }

    private static void Insert(Window window, ContextMenu menu, bool above) =>
        Choose(window, menu, above ? "上插入" : "下插入");

    private static MenuItem Command(ContextMenu menu, string name) =>
        menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiLocalization.Text(name)));

    private static void Choose(Window window, ContextMenu menu, string name)
    {
        var command = Command(menu, name);
        Assert.True(command.IsEnabled);
        var point = command.TranslatePoint(new Point(command.Bounds.Width / 2, command.Bounds.Height / 2), window)!.Value;
        Click(window, point, MouseButton.Left);
        Assert.False(menu.IsOpen);
    }

    private static void CaptureMenu(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("OSD_OPERAND_TYPE_CAPTURE_DIR") is not { } directory) return;
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
    }

    private static void Click(Window window, Point point, MouseButton button, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseMove(point);
        window.MouseDown(point, button, modifiers);
        window.MouseUp(point, button, modifiers);
        Layout(window);
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
