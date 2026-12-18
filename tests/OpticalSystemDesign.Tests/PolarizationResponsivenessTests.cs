using System.Diagnostics;
using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

public sealed class PolarizationResponsivenessTests
{
    [Fact]
    public async Task SavedCrystalPupilRequestsPublishActualProgress()
    {
        using var app = WorkbenchApplication.Create();
        var source = SequentialExampleCatalog.Examples.Single(e => e.RelativePath.EndsWith("/Rochon prism.zmx"));
        await app.Documents.OpenAsync(source.FilePath);
        static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) =>
            pane.Windows ?? pane.Children!.SelectMany(Windows).ToArray();
        var maps = Windows(SequentialExampleWorkspace.ForDocument(source.FilePath)!.Layout)
            .Where(w => w.Kind == "Polarization Pupil Map").ToArray();
        var reports = new List<object>();
        var catalog = Stopwatch.StartNew();
        _ = UiLocalization.Text("设置");
        var catalogInitializationMs = catalog.Elapsed.TotalMilliseconds;
        foreach (var map in maps)
        {
            var timer = Stopwatch.StartNew();
            var settings = app.Analyses.MergeSettings(map.Kind, map.Descriptor([]).Settings);
            var settingsMs = timer.Elapsed.TotalMilliseconds;
            var progress = new Observer(timer);
            var run = app.Analyses.RunAsync(new(Guid.NewGuid(), 1, map.Kind, settings), progress: progress);
            var submissionMs = timer.Elapsed.TotalMilliseconds - settingsMs;
            var result = await run.WaitAsync(TimeSpan.FromSeconds(120));
            var calculationMs = timer.Elapsed.TotalMilliseconds;
            var localization = Stopwatch.StartNew();
            var localized = UiLocalization.AnalysisReport(result.View.ReportText);
            var localizationMs = localization.Elapsed.TotalMilliseconds;
            Assert.True(localizationMs < 2500, $"Report localization blocked for {localizationMs:F0} ms.");
            Assert.Equal(AnalysisOutcome.Success, result.View.Outcome);
            Assert.Equal(197, result.View.Table!.Rows.Count);
            Assert.Contains(progress.Updates, u => u.Value.Stage == AnalysisComputationStage.Polarization && u.Value.Completed == u.Value.Total && u.Value.Total > 0);
            reports.Add(new
            {
                CatalogInitializationMs = catalogInitializationMs,
                SettingsMs = settingsMs,
                SubmissionMs = submissionMs,
                CalculationMs = calculationMs,
                LocalizationMs = localizationMs,
                ReportLength = result.View.ReportText.Length,
                TotalMs = timer.Elapsed.TotalMilliseconds,
                Settings = settings,
                Progress = progress.Updates.Select(u => new { u.Milliseconds, u.Value }).ToArray()
            });
        }
        var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_POLARIZATION_PERF_DIR");
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "timing.json"), JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private sealed class Observer(Stopwatch timer) : IProgress<AnalysisProgressDto>
    {
        public List<(double Milliseconds, AnalysisProgressDto Value)> Updates { get; } = [];
        public void Report(AnalysisProgressDto value) { lock (Updates) Updates.Add((timer.Elapsed.TotalMilliseconds, value)); }
    }
}
