using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

public sealed partial class OperandInsertionMenuTests
{
    [Fact]
    public async Task MeritClipboardShortcutsPreserveReferencesAndLeaveCellEditingAlone()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            app.Optimization.SetMeritFunction([
                new(1, true, "EFFL", 0, 1, 0, 0, 0, 0, 0, 10, 1, 0, 0, "A"),
                new(2, true, "FNUM", 0, 1, 0, 0, 0, 0, 0, 2, 1, 0, 0, "B"),
                new(3, false, "DIFF", 1, 1, 2, 0, 0, 0, 0, 0, 1, 0, 0, "C", ZemaxInt1: 1, ZemaxInt2: 2)
            ]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1250, Height = 510 };
            void Shortcut(Key key)
            {
                var mod = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                window.KeyPress(key, mod, PhysicalKey.None, null);
                window.KeyRelease(key, mod, PhysicalKey.None, null);
                Layout(window);
            }
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var initial = app.Optimization.GetMeritFunction();
                var revision = app.Events.Revision;
                SelectRow(window, grid, 2);
                Shortcut(Key.V);
                Assert.Equal(revision, app.Events.Revision);
                SelectRow(window, grid, 0, RawInputModifiers.Control);
                Assert.Equal(2, grid.SelectedItems.Count);
                Shortcut(Key.C);
                Assert.Equal(revision, app.Events.Revision);
                SelectRow(window, grid, 1);
                Shortcut(Key.V);
                var rows = app.Optimization.GetMeritFunction();
                Assert.Equal(new[] { "A", "B", "A", "C", "C" }, rows.Select(row => row.Comment));
                Assert.Equal(3, rows[3].ZemaxInt1);
                Assert.Equal(2, rows[3].ZemaxInt2);
                Assert.Equal(2, grid.SelectedItems.Count);
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(initial, app.Optimization.GetMeritFunction());

                SelectRow(window, grid, 1);
                Shortcut(Key.C);
                SelectRow(window, grid, 0);
                grid.CurrentColumn = grid.Columns.Single(c => Equals(c.Header, UiLocalization.Text("目标")));
                grid.Focus();
                Assert.True(grid.BeginEdit()); Layout(window);
                var editor = grid.GetVisualDescendants().OfType<TextBox>().Single(t => t.IsFocused);
                editor.SelectAll();
                Shortcut(Key.C);
                Shortcut(Key.V);
                Assert.True(editor.IsFocused);
                Assert.Equal(3, app.Optimization.GetMeritFunction().Count);
                grid.CancelEdit(); Layout(window);
                var menu = RightClick(window, grid, 0);
                Assert.Equal(Key.V, Command(menu, "粘贴").InputGesture!.Key);
                Choose(window, menu, "粘贴");
                Assert.Equal(new[] { "A", "B", "B", "C" }, app.Optimization.GetMeritFunction().Select(r => r.Comment));
                Choose(window, RightClick(window, grid, 0), "复制");
                SelectRow(window, grid, 3);
                Shortcut(Key.V);
                Assert.Equal(new[] { "A", "B", "B", "C", "A" }, app.Optimization.GetMeritFunction().Select(r => r.Comment));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MeritBatchUsesSelectionOrderInTheTableAndRemapsInternalAndExternalReferences()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            MeritOperandRowDto Row(int n, string type, int a = 0, int b = 0) =>
                new(n, false, type, a, 1, b, 0, 0, 0, 0, 0, 1, 0, 0, $"R{n}", ZemaxInt1: a, ZemaxInt2: b);
            app.Optimization.SetMeritFunction([Row(1, "EFFL"), Row(2, "FNUM"), Row(3, "DIFF", 1, 2),
                Row(4, "CTVA", 2), Row(5, "ABSO", 2)]);
            using var panel = new OptimizationPanel(app.Prescription, app.Optimization, app.Events);
            var window = new Window { Content = panel, Width = 1100, Height = 520 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var original = app.Optimization.GetMeritFunction();
                var revision = app.Events.Revision;
                SelectRow(window, grid, 1);
                SelectRow(window, grid, 2, RawInputModifiers.Shift);
                var menu = BatchMenu(window, grid, 1, [1, 2], 74);
                CaptureMenu(window, "merit-batch.png");
                ChooseBatch(window, menu, "复制", 2);
                Assert.Equal(revision, app.Events.Revision);
                ChooseBatch(window, BatchMenu(window, grid, 3, [3]), "粘贴", 2);
                var rows = app.Optimization.GetMeritFunction();
                Assert.Equal(new[] { "R1", "R2", "R3", "R4", "R2", "R3", "R5" }, rows.Select(row => row.Comment));
                Assert.Equal(1, rows[5].ZemaxInt1);
                Assert.Equal(5, rows[5].ZemaxInt2);
                Assert.Equal(2, rows[6].ZemaxInt1);
                ChooseBatch(window, BatchMenu(window, grid, 5, [4, 5]), "删除", 2);
                Assert.Equal(original, app.Optimization.GetMeritFunction());
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(rows, app.Optimization.GetMeritFunction());
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(original, app.Optimization.GetMeritFunction());
                SelectRow(window, grid, 0);
                SelectRow(window, grid, 1, RawInputModifiers.Shift);
                ChooseBatch(window, BatchMenu(window, grid, 0, [0, 1]), "删除", 2);
                Assert.Equal(original, app.Optimization.GetMeritFunction());
                SelectRow(window, grid, 0);
                SelectRow(window, grid, 4, RawInputModifiers.Shift);
                ChooseBatch(window, BatchMenu(window, grid, 3, [0, 1, 2, 3, 4]), "复制", 5);
                ChooseBatch(window, BatchMenu(window, grid, 1, [0, 1, 2, 3, 4]), "删除", 5);
                Assert.Empty(app.Optimization.GetMeritFunction());
                Click(window, grid.TranslatePoint(new Point(90, 100), window)!.Value, MouseButton.Right);
                ChooseBatch(window, grid.ContextMenu!, "粘贴", 5);
                Assert.Equal(original, app.Optimization.GetMeritFunction());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToleranceBatchSupportsDisjointSelectionAndIndependentCopies()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            var window = new Window { Content = panel, Width = 1350, Height = 720 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var rows = Assert.IsAssignableFrom<IList<ToleranceOperandEditorRow>>(grid.ItemsSource);
                var source = rows[0].ToDto();
                for (var i = 1; i < 5; i++) rows.Add(new(source with { Index = i + 1, Comment = $"R{i + 1}" }));
                rows[0].Comment = "R1";
                SelectRow(window, grid, 3);
                SelectRow(window, grid, 1, RawInputModifiers.Control);
                var menu = BatchMenu(window, grid, 3, [1, 3], 135);
                CaptureMenu(window, "tolerance-batch.png");
                ChooseBatch(window, menu, "复制", 2);
                rows[1].Comment = "changed";
                ChooseBatch(window, BatchMenu(window, grid, 1, [1, 3]), "粘贴", 2);
                Assert.Equal(new[] { "R1", "changed", "R3", "R4", "R2", "R4", "R5" }, rows.Select(r => r.Comment));
                Assert.NotSame(rows[3], rows[5]);
                ChooseBatch(window, BatchMenu(window, grid, 4, [4, 5]), "删除", 2);
                SelectRow(window, grid, 1);
                SelectRow(window, grid, 3, RawInputModifiers.Control);
                ChooseBatch(window, BatchMenu(window, grid, 1, [1, 3]), "删除", 2);
                Assert.Equal(new[] { "R1", "R3", "R5" }, rows.Select(r => r.Comment));
                Assert.Equal(new[] { 1, 2, 3 }, rows.Select(r => r.Index));
                Assert.True(panel.HasUnsavedChanges);
                SelectRow(window, grid, 0);
                SelectRow(window, grid, 2, RawInputModifiers.Shift);
                ChooseBatch(window, BatchMenu(window, grid, 1, [0, 1, 2]), "删除", 3);
                Assert.Empty(rows);
                Click(window, grid.TranslatePoint(new Point(90, 100), window)!.Value, MouseButton.Right);
                var emptyMenu = Assert.IsType<ContextMenu>(grid.ContextMenu);
                Assert.True(emptyMenu.IsOpen);
                CaptureMenu(window, "tolerance-empty-paste.png");
                ChooseBatch(window, emptyMenu, "粘贴", 2);
                Assert.Equal(new[] { "R2", "R4" }, rows.Select(r => r.Comment));
                Assert.Equal(new[] { 1, 2 }, rows.Select(r => r.Index));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ConfigurationBatchMapsCompatibleTargetsAndCommitsOnlyOneUndoStep()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            var service = app.MultiConfiguration;
            service.Add();
            service.ReplaceOperandRows([new(MultiConfigurationParameterKind.Thickness, 1),
                new(MultiConfigurationParameterKind.Thickness, 2), new(MultiConfigurationParameterKind.Thickness, 3),
                new(MultiConfigurationParameterKind.Thickness, 4), new(MultiConfigurationParameterKind.Material, 4)], app.Events.Revision);
            service.SetOperandValue(1, 1, 4.25, app.Events.Revision);
            service.SetOperandValue(3, 1, 7.75, app.Events.Revision);
            service.SetOperandVariable(4, 1, true, app.Events.Revision);
            var rows = service.GetOperandRows();
            var revision = app.Events.Revision;
            Assert.Throws<ArgumentException>(() => service.PasteOperandValues(
                [(2, rows[0]), (5, rows[4] with { TextValues = ["BK7", "MISSING-GLASS-FOR-PASTE"] })], revision));
            Assert.Equal(revision, app.Events.Revision);
            Assert.Equal(rows[1].Values, service.GetOperandRows()[1].Values);
            using var panel = new MultiConfigurationPanel(service, app.Events);
            var window = new Window { Content = panel, Width = 1000, Height = 560 };
            try
            {
                window.Show(); Layout(window);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                SelectRow(window, grid, 3);
                SelectRow(window, grid, 1, RawInputModifiers.Control, 305);
                var menu = BatchMenu(window, grid, 3, [1, 3], 300);
                CaptureMenu(window, "configuration-batch.png");
                int[] MarkedNumbers() => grid.GetVisualDescendants().OfType<DataGridRow>()
                    .Select(row => grid.Columns[0].GetCellContent(row)).OfType<TextBlock>()
                    .Where(text => text.FontWeight == FontWeight.Bold).Select(text => int.Parse(text.Text!)).Order().ToArray();
                Assert.Equal(new[] { 1, 3 }, MarkedNumbers());
                ChooseBatch(window, menu, "复制", 2);
                SelectRow(window, grid, 2);
                SelectRow(window, grid, 4, RawInputModifiers.Control);
                ChooseBatch(window, BatchMenu(window, grid, 2, [2, 4]), "粘贴各配置值", 2);
                var pasted = service.GetOperandRows();
                Assert.Equal(rows[0].Values, pasted[1].Values);
                Assert.Equal(rows[2].Values, pasted[3].Values);
                Assert.True(pasted[3].Variables[1]);
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(rows[1].Values, service.GetOperandRows()[1].Values);
                Assert.Equal(rows[3].Values, service.GetOperandRows()[3].Values);
                SelectRow(window, grid, 1);
                Assert.Empty(MarkedNumbers());
                ChooseBatch(window, BatchMenu(window, grid, 1, [1]), "粘贴各配置值", 2);
                Assert.Equal(rows[2].Values, service.GetOperandRows()[1].Values);
                menu = BatchMenu(window, grid, 4, [4]);
                Assert.False(Command(menu, "粘贴各配置值").IsEnabled);
                menu.Close(); Layout(window);
                Choose(window, BatchMenu(window, grid, 1, [1]), "复制");
                SelectRow(window, grid, 2);
                SelectRow(window, grid, 4, RawInputModifiers.Control);
                menu = BatchMenu(window, grid, 4, [2, 4]);
                CaptureMenu(window, "configuration-paste.png");
                ChooseBatch(window, menu, "粘贴各配置值", 2);
                Assert.Equal(rows[0].Values, service.GetOperandRows()[1].Values);
                Assert.Equal(rows[0].Values, service.GetOperandRows()[3].Values);
                SelectRow(window, grid, 1);
                SelectRow(window, grid, 2, RawInputModifiers.Shift);
                ChooseBatch(window, BatchMenu(window, grid, 2, [1, 2]), "删除", 2);
                Assert.Equal(new[] { 3, 4, 4 }, service.GetOperandRows().Select(r => r.SurfaceNumber));
                Assert.True(app.Documents.Undo()); Layout(window);
                Assert.Equal(5, service.GetOperandRows().Count);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static Point RowPoint(Window window, DataGrid grid, int index, double x)
    {
        Layout(window);
        var item = grid.ItemsSource!.Cast<object>().ElementAt(index);
        var row = grid.GetVisualDescendants().OfType<DataGridRow>().Single(r => ReferenceEquals(r.DataContext, item));
        return row.TranslatePoint(new Point(x, row.Bounds.Height / 2), window)!.Value;
    }

    private static void SelectRow(Window window, DataGrid grid, int index,
        RawInputModifiers modifiers = RawInputModifiers.None, double x = 20) =>
        Click(window, RowPoint(window, grid, index, x), MouseButton.Left, modifiers);

    private static ContextMenu BatchMenu(Window window, DataGrid grid, int index, int[] expected, double x = 20)
    {
        Click(window, RowPoint(window, grid, index, x), MouseButton.Right);
        var menu = Assert.IsType<ContextMenu>(grid.ContextMenu);
        Assert.True(menu.IsOpen);
        var items = grid.ItemsSource!.Cast<object>().ToList();
        Assert.Equal(expected, grid.SelectedItems.Cast<object>().Select(item => items.IndexOf(item)).Order());
        return menu;
    }

    private static void ChooseBatch(Window window, ContextMenu menu, string name, int count) =>
        Choose(window, menu, $"{UiLocalization.Text(name)} ({count})");
}
