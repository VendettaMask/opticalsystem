using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class PrescriptionRepairWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => MultiConfigurationPanelTests.BuildAvaloniaApp();

    [Fact]
    public async Task VariableRangesCoverAllFiniteSampleInputs()
    {
        using var app = WorkbenchApplication.Create("blank");
        var template = app.Prescription.GetSurfaces().First();
        var files = Directory.GetFiles(ZmxToleranceImportTests.Examples, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".zmx", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.Equal(95, files.Length);
        var importer = new ZemaxZmxImporter();
        int zero = 0, negative = 0;
        foreach (var file in files)
        {
            var lens = await importer.ImportConfigurationSetFileAsync(file, CancellationToken.None, openNonSequential: true);
            var rows = lens.ActiveOptic.SurfaceGroup.Items.Select(s => template with
            {
                Number = s.Number, Radius = s.Radius, Thickness = s.Thickness, RadiusSolve = null, ThicknessSolve = null
            }).ToArray();
            var choices = OptimizationVariableSliderWindow.BuildChoices(rows);
            Assert.Equal(rows.Skip(1).SkipLast(1).Sum(r =>
                (double.IsFinite(r.Radius) ? 1 : 0) + (double.IsFinite(r.Thickness) ? 1 : 0)), choices.Count);
            foreach (var c in choices)
            {
                Assert.True(double.IsFinite(c.Minimum) && double.IsFinite(c.Maximum) && c.Minimum < c.Maximum, file);
                Assert.InRange(c.InitialValue, c.Minimum, c.Maximum);
                if (c.Kind != OptimizationVariableKind.Thickness) continue;
                if (c.InitialValue == 0) zero++;
                if (c.InitialValue < 0) negative++;
            }
        }
        Assert.True(zero > 0 && negative > 0);
    }

    [Fact]
    public async Task SelectingAndApplyingDoesNotClampSignedOrVerySmallGaps()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(Path.Combine(ZmxToleranceImportTests.Examples, "Objectives", "Doublet.zmx"));
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(PrescriptionRepairWindowTests));
        await session.Dispatch(() =>
        {
            foreach (var thickness in new[] { 0, -3.5, .00001, 2_500_000.0 })
            {
                var face = app.Prescription.GetSurfaces()[1];
                app.Prescription.UpdateSurface(face with { Thickness = thickness });
                var revision = app.Events.Revision;
                var window = new OptimizationVariableSliderWindow(app.Prescription);
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    var picker = window.GetVisualDescendants().OfType<ComboBox>().Single();
                    var slider = window.GetVisualDescendants().OfType<Slider>().Single();
                    void Click(string label) => window.GetVisualDescendants().OfType<Button>()
                        .Single(b => b.Content?.ToString() == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    picker.SelectedItem = picker.Items.Cast<OptimizationVariableSliderWindow.VariableChoice>()
                        .Single(c => c.SurfaceNumber == 1 && c.Kind == OptimizationVariableKind.Thickness);
                    Assert.Equal(thickness, slider.Value);
                    Click("应用");
                    Click("恢复初值");
                    Assert.Equal(revision, app.Events.Revision);
                    Assert.Equal(thickness, app.Prescription.GetSurfaces()[1].Thickness);
                    if (thickness == -3.5)
                    {
                        slider.Value = -4.5;
                        Click("应用");
                        Assert.Equal(-4.5, app.Prescription.GetSurfaces()[1].Thickness);
                        Click("恢复初值");
                        Assert.Equal(thickness, app.Prescription.GetSurfaces()[1].Thickness);
                        Assert.True(app.Documents.Undo());
                        Assert.Equal(-4.5, app.Prescription.GetSurfaces()[1].Thickness);
                    }
                }
                finally { window.Close(); }
            }
            return Task.CompletedTask;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TolerancePanelLoadsFiftyRowsOnConstructionAndFileSwitch()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(PrescriptionRepairWindowTests));
        await session.Dispatch(async () =>
        {
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            var window = new Window { Width = 1400, Height = 800, Content = panel };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var study = panel.BuildStudyFile();
                Assert.Equal(50, study.Operands.Count);
                Assert.Equal(11, study.SchemaVersion);
                Assert.False(panel.HasUnsavedChanges);
                var codes = File.ReadLines(ZmxToleranceImportTests.Manufacturing)
                    .Where(s => s.StartsWith("TOL ", StringComparison.Ordinal)).Select(s => s.Split(' ')[1]);
                Assert.Equal(codes, study.Operands.Select(r => ToleranceOperandEditorRow.CodeFor(r.Kind)));
                var serializer = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
                var json = JsonSerializer.Serialize(study, serializer);
                Assert.Equal(json, JsonSerializer.Serialize(panel.ParseStudyFile(json), serializer));
                await app.Documents.OpenAsync(Path.Combine(ZmxToleranceImportTests.Examples, "Objectives", "Doublet.zmx"));
                Dispatcher.UIThread.RunJobs();
                Assert.Single(panel.BuildStudyFile().Operands);
                await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(study.Operands, panel.BuildStudyFile().Operands);
                Assert.False(panel.HasUnsavedChanges);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
