using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

public sealed partial class OperandInsertionMenuTests
{
    [Fact]
    public async Task ToleranceShortcutsCopyDisjointRowsAndRespectCellEditing()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            var window = new Window { Content = panel, Width = 1300, Height = 670 };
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
                var grid = window.GetVisualDescendants().OfType<DataGrid>().Single();
                var rows = Assert.IsAssignableFrom<IList<ToleranceOperandEditorRow>>(grid.ItemsSource);
                rows[0].Comment = "A";
                rows.Add(new(rows[0].ToDto() with { Index = 2, Comment = "B" }));
                rows.Add(new(rows[0].ToDto() with { Index = 3, Comment = "C", Maximum = .17 }));
                SelectRow(window, grid, 0);
                Shortcut(Key.V);
                Assert.Equal(3, rows.Count);
                SelectRow(window, grid, 2, RawInputModifiers.Control);
                Shortcut(Key.C);
                rows[0].Comment = "edited";
                SelectRow(window, grid, 1);
                Shortcut(Key.V);
                Assert.Equal(new[] { "edited", "B", "A", "C", "C" }, rows.Select(r => r.Comment));
                Assert.Equal(Enumerable.Range(1, 5), rows.Select(r => r.Index));
                Assert.Equal(.17, rows[3].Maximum);
                Assert.NotSame(rows[3], rows[4]);
                Assert.Equal(2, grid.SelectedItems.Count);
                Assert.True(panel.HasUnsavedChanges);

                SelectRow(window, grid, 0);
                grid.CurrentColumn = grid.Columns.First(c => c.IsVisible && c.Header?.ToString() == "最大偏差");
                grid.Focus();
                Assert.True(grid.BeginEdit()); Layout(window);
                var editor = grid.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsFocused);
                editor.SelectAll();
                Shortcut(Key.C); Shortcut(Key.V);
                Assert.True(editor.IsFocused);
                Assert.Equal(5, rows.Count);
                grid.CancelEdit();
                SelectRow(window, grid, 1);
                Shortcut(Key.C);
                SelectRow(window, grid, 4);
                Shortcut(Key.V);
                Assert.Equal(6, rows.Count);
                Assert.Equal(rows[1].ToDto() with { Index = 6 }, rows[5].ToDto());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CatalogAbbeErrorOpensOneDialogOnValidateAndRun()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
            var wave = app.Prescription.GetWavelengths().First(w => !w.IsPrimary);
            app.Prescription.UpdateWavelength(wave with { Nanometers = 299 });
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            var owner = new Window { Content = panel, Width = 1250, Height = 640 };
            void CheckDialog()
            {
                Layout(owner);
                var error = Assert.Single(owner.OwnedWindows.OfType<Window>());
                Layout(error);
                CaptureMenu(error, "tolerance-abbe.png");
                var text = Assert.Single(error.GetVisualDescendants().OfType<SelectableTextBlock>()).Text!;
                Assert.Equal(2, text.Split("300–2500 nm").Length);
                Assert.Contains("N-FK51A", text);
                Assert.Contains("S-TIM28", text);
                Assert.Contains("TABB", text);
                Assert.Contains("299 nm", text);
                Assert.Contains("300–2500 nm", text);
                Assert.Contains("S-TIL25", text);
                Assert.Contains("停用", text);
                Assert.Null(panel.CurrentResult);
                error.Close();
                Layout(owner);
            }
            try
            {
                owner.Show(); Layout(owner);
                owner.GetVisualDescendants().OfType<Button>().Single(b =>
                    b.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "验证"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckDialog();
                var running = panel.ShowAnalysisDialogAsync(owner);
                var setup = Assert.Single(owner.OwnedWindows.OfType<TolerancingRunWindow>());
                Layout(setup);
                setup.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "运行"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Yield();
                CheckDialog();
                Assert.False(await running);
                Assert.Empty(owner.OwnedWindows);
            }
            finally { owner.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToleranceFitOptionsPersistAndResultsShowSamplesAndFormula()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OperandInsertionMenuTests));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var editor = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            using var viewer = new ToleranceResultsPanel(editor, () => { }, () => { }, () => { });
            var owner = new Window { Content = editor, Width = 720, Height = 600 };
            try
            {
                owner.Show(); Layout(owner);
                Assert.Equal(0, editor.BuildStudyFile().PolynomialTerms);
                var applying = editor.ShowAnalysisDialogAsync(owner);
                var setup = Assert.Single(owner.OwnedWindows.OfType<TolerancingRunWindow>());
                Layout(setup);
                var polynomial = setup.GetVisualDescendants().OfType<ComboBox>().Single(c =>
                    c.Items.OfType<string>().Any(text => text.Contains("五项")));
                var modes = setup.GetVisualDescendants().OfType<ComboBox>().Single(c =>
                    c.Items.OfType<string>().Contains("反向极限"));
                modes.SelectedIndex = 3;
                Assert.False(polynomial.IsEnabled);
                modes.SelectedIndex = 0;
                Assert.True(polynomial.IsEnabled);
                polynomial.SelectedIndex = 2;
                Layout(setup);
                CaptureMenu(setup, "tolerance-fit-settings.png");
                setup.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "应用设置"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(await applying);
                var study = editor.BuildStudyFile();
                Assert.Equal(12, study.SchemaVersion);
                Assert.Equal(5, editor.ParseStudyFile(JsonSerializer.Serialize(study)).PolynomialTerms);
                Assert.Throws<InvalidDataException>(() => editor.ParseStudyFile(JsonSerializer.Serialize(study with { SchemaVersion = 11 })));

                var options = TolerancingRunWindow.DefaultOptions() with { PolynomialTerms = 5, MonteCarloRuns = 0, CompensationIterations = 0 };
                Assert.True(await editor.RunAsync(options), editor.ResultMessage);
                Assert.Contains("5 项多项式拟合", editor.BuildToleranceReportText());
                owner.Content = viewer; Layout(owner);
                var tabs = viewer.GetVisualDescendants().OfType<TabControl>().Single();
                var fit = tabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, "多项式拟合"));
                Assert.True(fit.IsVisible);
                tabs.SelectedItem = fit; Layout(owner);
                CaptureMenu(owner, "tolerance-fit.png");
                Assert.Contains(viewer.GetVisualDescendants().OfType<SelectableTextBlock>(), text => text.Text?.Contains("EΔ⁴") == true);
                Assert.Equal(6, viewer.GetVisualDescendants().OfType<DataGrid>().Single().ItemsSource!.Cast<object>().Count());
                Assert.True(await editor.RunAsync(options with { PolynomialTerms = 0 }));
                Layout(owner);
                Assert.False(fit.IsVisible);
            }
            finally { owner.Close(); }
        }, CancellationToken.None);
    }
}
