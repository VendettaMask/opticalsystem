using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;

namespace IndependentAcceptance;

internal static class ApplicationTests
{
    public static void AdaptiveEnergyGuardsUndersampledDefocusAndAcceptsFocusedSinglet()
    {
        var defocused = TestOptics.CreateSinglet();
        var runtime = new WorkbenchRuntime(defocused);
        var settings = runtime.MergeAnalysisSettings("Diffraction Encircled Energy", null);
        var rejected = runtime.BuildAnalysisData("Diffraction Encircled Energy", settings);
        Check.Equal(AnalysisOutcome.Unavailable, rejected.Outcome,
            "default adaptive energy reports Unavailable for the heavily defocused singlet");
        Check.Equal(0, rejected.PlotSeries.Count,
            "default adaptive energy does not publish unresolved curves");
        Check.True(rejected.Values.TryGetValue("FourierSamplingValidation", out var raw)
            && raw is FourierValidationReport, "adaptive energy returns a typed validation report");
        var report = (FourierValidationReport)raw!;
        Check.True(!report.Validated, "adaptive validation does not claim convergence");
        Check.Equal(0, report.ReturnedPupilSampling, "no refined sampling is published as converged");
        if (!rejected.Values.TryGetValue("RequestedPupilPhaseSampling", out var phaseValue)
            || phaseValue is not FftPupilSampling phase)
            throw new CheckFailedException("adaptive validation exposes the requested phase diagnostic");
        Check.Equal(FftPhaseSamplingStatus.UndersampledPhase, phase.Status,
            "default validation diagnoses the unresolved pupil phase");

        var focused = TestOptics.CreateSinglet();
        var matrix = focused.Paraxial.GetTransferMatrix(
            1, 2, TestOptics.DLineNanometers);
        focused.SurfaceGroup.Items[2].Thickness = -matrix.A / matrix.C;
        focused.SurfaceGroup.Items[2].IsStop = true;
        focused.SurfaceGroup.Renumber();
        var focusedRuntime = new WorkbenchRuntime(focused);
        var focusedSettings = focusedRuntime.MergeAnalysisSettings(
            "Diffraction Encircled Energy", null);
        var accepted = focusedRuntime.BuildAnalysisData(
            "Diffraction Encircled Energy", focusedSettings);
        Check.Equal(AnalysisOutcome.Success, accepted.Outcome,
            $"default adaptive energy succeeds at paraxial focus: {accepted.OutcomeReason}");
        Check.Equal(2, accepted.PlotSeries.Count,
            "focused adaptive energy returns the field and diffraction-limit series");
    }

    public static void DefaultRuntimeSpotDiagramProducesFinitePlottedPanes()
    {
        var runtime = new WorkbenchRuntime(TestOptics.CreateSinglet());
        var settings = runtime.MergeAnalysisSettings("Spot Diagram", null);
        var data = runtime.BuildAnalysisData("Spot Diagram", settings);
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"default WorkbenchRuntime spot analysis succeeds: {data.OutcomeReason}");
        Check.True(data.PlotPanes is { Count: > 0 },
            "default WorkbenchRuntime spot analysis returns plot panes");
        Check.True(data.PlotPanes!.SelectMany(pane => pane.Series)
            .SelectMany(series => series.Points)
            .All(point => double.IsFinite(point.X) && double.IsFinite(point.Y)),
            "default WorkbenchRuntime spot data contains only finite coordinates");
    }

    public static void DefaultRuntimeMtfAnalysisProducesFiniteCurves()
    {
        var runtime = new WorkbenchRuntime(Optic.CreateCookeTriplet());
        var settings = runtime.MergeAnalysisSettings("MTF", null);
        var data = runtime.BuildAnalysisData("MTF", settings);
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"default WorkbenchRuntime MTF analysis succeeds: {data.OutcomeReason}");
        Check.True(data.PlotSeries.Count > 0,
            "default WorkbenchRuntime MTF returns plot series");
        Check.True(data.PlotSeries.SelectMany(series => series.Points)
            .All(point => double.IsFinite(point.X) && double.IsFinite(point.Y)),
            "default WorkbenchRuntime MTF coordinates are all finite");
    }

    public static void DefaultRuntimeFirstOrderMatchesParaxialProperties()
    {
        var optic = TestOptics.CreateSinglet();
        var runtime = new WorkbenchRuntime(optic);
        var settings = runtime.MergeAnalysisSettings("First Order", null);
        var data = runtime.BuildAnalysisData("First Order", settings);
        Check.Equal(AnalysisOutcome.Success, data.Outcome,
            $"default WorkbenchRuntime First Order succeeds: {data.OutcomeReason}");
        Check.Near(optic.Paraxial.EstimateEffectiveFocalLength(),
            Convert.ToDouble(data.Values["EffectiveFocalLength"]), 1e-12,
            "application First Order EFL equals paraxial EFL");
        Check.Near(optic.Paraxial.EstimateFNumber(),
            Convert.ToDouble(data.Values["FNumber"]), 1e-12,
            "application First Order F-number equals paraxial F-number");
    }

    public static void DefaultRuntimeFirstOrderReportIsGenerated()
    {
        var runtime = new WorkbenchRuntime(TestOptics.CreateSinglet());
        var report = runtime.BuildAnalysisReport("First Order");
        Check.True(report.Length > 40, "WorkbenchRuntime produces a non-trivial First Order report");
        Check.True(report.Contains("EffectiveFocalLength", StringComparison.Ordinal)
            || report.Contains("有效焦距", StringComparison.Ordinal)
            || report.Contains("EFL", StringComparison.OrdinalIgnoreCase)
            || report.Contains("焦距", StringComparison.Ordinal),
            "First Order report includes effective-focal-length content");
        var view = runtime.BuildAnalysisView("First Order");
        Check.Equal(AnalysisOutcome.Success, view.Outcome,
            "WorkbenchRuntime First Order view is successful");
    }

    public static void WorkbenchDocumentSaveAndOpenRoundTripsAnEdit()
    {
        var directory = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-app-doc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "roundtrip.staropt");
        try
        {
            using var application = WorkbenchApplication.Create("cooke");
            var original = application.Prescription.GetSurfaces()[1];
            var editedRadius = original.Radius + 4.25d;
            application.Prescription.UpdateSurface(original with { Radius = editedRadius });
            var saved = application.Documents.GetSnapshot();
            application.Documents.SaveAsync(path).GetAwaiter().GetResult();
            Check.True(File.Exists(path), "WorkbenchApplication save writes the native STAROPT file");
            Check.Equal(path, application.Documents.CurrentPath,
                "save records the active document path");
            application.Documents.NewBlank();
            Check.True(application.Documents.GetSnapshot().SurfaceCount < saved.SurfaceCount,
                "NewBlank replaces the edited document with a small blank system");
            application.Documents.OpenAsync(path).GetAwaiter().GetResult();
            Check.Equal(saved.SurfaceCount, application.Documents.GetSnapshot().SurfaceCount,
                "application open restores the saved surface count");
            Check.Near(editedRadius, application.Prescription.GetSurfaces()[1].Radius, 1e-12,
                "application save/open restores the edited surface radius");
            Check.Equal(path, application.Documents.CurrentPath,
                "application open records the loaded file path");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    public static void WorkbenchAnalysisOperationReturnsASuccessfulSpotView()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var settings = application.Analyses.MergeSettings("Spot Diagram", null);
        var result = application.Analyses.RunAsync(new OpticalSystemDesign.Application.Contracts.AnalysisRequestDto(
            Guid.NewGuid(), 1, "Spot Diagram", settings)).GetAwaiter().GetResult();
        Check.Equal(OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Success, result.View.Outcome,
            $"application AnalysisService spot operation succeeds: {result.View.OutcomeReason}");
        Check.True(result.View.PlotPanes.Count > 0,
            "application AnalysisService spot result carries plot panes");
        Check.True(result.View.ReportText.Length > 0,
            "application AnalysisService spot result carries a report");
        Check.True(result.Provenance.CanonicalAnalysisKey.Length > 0,
            "application AnalysisService spot result carries execution provenance");
    }

    public static void WorkbenchVisualizationBuildsA2DSceneForTheCookeTriplet()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var options = application.Visualization.GetVisualizationOptions();
        Check.True(options.SurfaceNumbers.Count >= 3,
            "WorkbenchApplication visualization options enumerate the optical surfaces");
        var scene = application.Visualization.BuildSceneAsync(
                OpticalSystemDesign.Application.Contracts.SceneDimension.TwoDimensional)
            .GetAwaiter().GetResult();
        Check.Equal(OpticalSystemDesign.Application.Contracts.SceneDimension.TwoDimensional, scene.Dimension,
            "application visualization returns a two-dimensional scene");
        Check.True(scene.TwoDimensional is not null,
            "application visualization populates the 2D scene payload");
        Check.Equal(application.Documents.GetSnapshot().SurfaceCount, scene.Summary.SurfaceCount,
            "scene summary uses the live application document");
    }
}
