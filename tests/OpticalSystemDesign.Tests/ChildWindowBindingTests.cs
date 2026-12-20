using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using static OpticalSystemDesign.Tests.WindowBindingChecks;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class ChildWindowBindingTests
{
    [Theory]
    [InlineData("Surface Sag Table")]
    [InlineData("Angle vs Image Height")]
    [InlineData("Polarization Pupil Map")]
    [InlineData("Single Ray Trace")]
    public Task DataCellsAndClipboardFollowTheirRowsAcrossTabChangesAndReopen(string analysis) =>
        CheckBindings(async window =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke");
            using var manager = new PanelManager(app, new AppSettings(), new WorkspaceSessionStore(files.Path("layouts")));
            window.Content = manager.WorkspaceControl;
            window.Show();
            Render(window);
            var factory = manager.Factory;
            var lens = factory.OpenDocuments().Single(d => d.Id == WorkspaceDockFactory.LensDocumentId);
            for (var pass = 0; pass < 2; pass++)
            {
                manager.ShowAnalysis(analysis);
                Render(window);
                var page = factory.PrimaryDocumentDock!.ActiveDockable!;
                var panel = Assert.IsType<AnalysisPanel>(page.Context);
                Assert.True(await panel.RunForGuiCaptureAsync());
                Render(window);
                var tabs = Assert.Single(panel.GetVisualDescendants().OfType<AnalysisResultTabs>());
                tabs.SelectedIndex = 1;
                Render(window);
                VerifyTable(tabs);
                tabs.SelectedIndex = 2;
                Render(window);
                factory.SetActiveDockable(lens);
                Render(window);
                factory.SetActiveDockable(page);
                Render(window);
                tabs.SelectedIndex = 1;
                Render(window);
                VerifyTable(tabs);
                factory.CloseDockable(page);
                Render(window);
                Assert.DoesNotContain(page, factory.OpenDocuments());
            }
            window.Close();
        });

    private static void VerifyTable(AnalysisResultTabs tabs)
    {
        var grid = Assert.Single(tabs.GetVisualDescendants().OfType<DataGrid>(), g => g.IsEffectivelyVisible);
        var rows = grid.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.IsEffectivelyVisible).ToArray();
        Assert.NotEmpty(rows);
        Assert.NotEmpty(grid.Columns);
        foreach (var row in rows)
        {
            var values = Assert.IsAssignableFrom<IReadOnlyList<string>>(row.DataContext);
            for (var i = 0; i < grid.Columns.Count; i++)
            {
                var column = grid.Columns[i];
                var cell = Assert.IsType<TextBlock>(column.GetCellContent(row));
                Assert.Equal(values[i], cell.Text);
                if (row != rows[0]) continue;
                var copy = new TextBlock { DataContext = values };
                using var binding = copy.Bind(TextBlock.TextProperty, column.ClipboardContentBinding!);
                Assert.Equal(values[i], copy.Text);
            }
        }
    }

    [Fact]
    public Task ChildDialogsSwitchTabsAndReopenWithoutBindingWarnings() => CheckBindings(window =>
    {
        using var app = WorkbenchApplication.Create("cooke");
        window.Show();
        Render(window);
        for (var pass = 0; pass < 2; pass++)
        {
            var settings = new DisplaySettingsWindow(new AppSettings());
            settings.Show(window);
            Render(settings);
            var tolerance = new TolerancingRunWindow(TolerancingRunWindow.DefaultOptions(),
                app.Prescription.GetFields(), app.Prescription.GetSurfaces(), app.Prescription.GetWavelengths());
            tolerance.Show(window);
            Render(tolerance);
            var tabs = Assert.Single(tolerance.GetVisualDescendants().OfType<TabControl>());
            Assert.True(tabs.ItemCount > 1);
            for (var index = 0; index < tabs.ItemCount; index++)
            {
                tabs.SelectedIndex = index;
                Render(tolerance);
            }
            settings.Activate();
            Render(settings);
            tolerance.Activate();
            tolerance.Close();
            Render(settings);
            settings.Close();
            Render(window);
            Assert.False(tolerance.IsVisible);
            Assert.False(settings.IsVisible);
        }
        window.Close();
        return Task.CompletedTask;
    });
}
