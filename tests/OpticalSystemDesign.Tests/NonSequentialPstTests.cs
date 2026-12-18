using System.Text.Json;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPstTests
{
    internal static NonSequentialDocument Scene(bool mirror = false)
    {
        var frame = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(new(12, -6, 0)),
            Parameters = new SourceRayParameters(PowerWatts: 900)
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            ReferenceObjectId = frame.Id,
            LocalCoordinateSystem = new(new(0, 0, mirror ? -2 : 3)),
            Parameters = new DetectorRectangleParameters(100, 100, 4, 4, FrontOnly: false)
        };
        var objects = new List<NonSequentialObjectDefinition> { frame, detector };
        if (mirror) objects.Add(NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        {
            ReferenceObjectId = frame.Id,
            LocalCoordinateSystem = new(new(0, 0, 5)),
            Parameters = new PlaneRectangleParameters(100, 100)
        });
        return new("PST test", [new("F", 486.1, 1, false), new("d", 587.6, 2, true)], objects);
    }

    internal static NonSequentialPstOptions Options => new(DetectorNumber: 2, EntranceX: 12, EntranceY: -6,
        EntranceRadius: 1, ThetaStart: 0, ThetaEnd: 30, ThetaStep: 30, Rays: 128,
        RefinePeak: false, CheckStability: false);

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void BareDetectorMatchesIndependentAreaRatioAndCosinePower(double irradiance)
    {
        var scene = Scene();
        string before = JsonSerializer.Serialize(scene);
        var result = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials, Options with { Irradiance = irradiance });
        Assert.Equal(2, result.Samples.Count);
        foreach (var sample in result.Samples)
        {
            double expectedPower = irradiance * Math.PI * 1e-6 * Math.Cos(sample.Direction.Theta * Math.PI / 180);
            Assert.Equal(expectedPower, sample.LaunchedPower, 13);
            Assert.Equal(expectedPower, sample.SelectedPower, 13);
            Assert.Equal(Math.PI / 10000, sample.Pst, 12);
            Assert.Equal(128, sample.Hits);
            Assert.Equal(sample.DetectorPower, sample.SelectedPower, 13);
        }
        Assert.Equal(before, JsonSerializer.Serialize(scene)); // Includes the disabled-source reference frame and all physics settings.
        Assert.Equal(result.Peak.SelectedPower, result.Origins.Sum(o => o.Power), 13);
        Assert.Equal(0, Assert.Single(result.Origins).ObjectNumber);
    }

    [Fact]
    public void ActualReflectedPathIsAttributedAndSharedPathFilterChangesOnlyIncludedPower()
    {
        var scene = Scene(mirror: true);
        var options = Options with { ThetaEnd = 0, PathFilter = "R3 & D2" };
        var result = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials, options);
        var origin = Assert.Single(result.Origins);
        Assert.Equal("一次反射", origin.Category);
        Assert.Equal(3, origin.ObjectNumber);
        Assert.Contains(origin.Representative, s => s.InteractionKind == RayInteractionKind.Reflected);
        Assert.Equal(scene.Objects[1].Id, origin.Representative[^1].ObjectId);
        Assert.Equal(result.Peak.SelectedPower, origin.Power, 13);
        Assert.True(origin.Power > 0);
        var excluded = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials, options with { PathFilter = "!R3" });
        Assert.Equal(0, excluded.Peak.Pst);
        Assert.Empty(excluded.Origins);
        Assert.Equal(result.Peak.DetectorPower, excluded.Peak.DetectorPower, 13);
    }

    [Fact]
    public void StabilityUsesActualDoubledCountsAndLowerCutoffWithoutChangingScene()
    {
        var scene = Scene();
        var options = Options with { ThetaEnd = 0, CheckStability = true, Cutoff = 1e-6 };
        var result = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials, options);
        Assert.Equal([128, 256, 256], result.Stability.Select(s => s.Rays));
        Assert.Equal([1e-6, 1e-6, 1e-7], result.Stability.Select(s => s.Cutoff));
        Assert.All(result.Stability, s => Assert.Equal(Math.PI / 10000, s.Pst, 12));
        var noCutoff = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials, options with { Cutoff = 0 });
        Assert.Equal(2, noCutoff.Stability.Count);
        Assert.Equal(10000, scene.TraceSettings.AnalysisRaysPerSource);
    }

    [Fact]
    public void StabilityExposesWeakScatteredPowerHiddenByTheOriginalCutoff()
    {
        var scene = Scene(mirror: true);
        scene.ReplaceObjects(scene.Objects.Select(o => o.Kind == NonSequentialObjectKind.PlaneRectangle
            ? o with { SurfaceBsdf = new(NonSequentialBsdfKind.LambertianReflection, .0005) } : o).ToArray());
        var result = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials,
            Options with { ThetaEnd = 0, Rays = 512, Cutoff = .001, CheckStability = true });
        Assert.Equal(0, result.Stability[0].Pst);
        Assert.Equal(0, result.Stability[1].Pst);
        Assert.True(result.Stability[2].Pst > 0);
        Assert.True(result.Stability[0].TruncatedPower > 0);
        var retained = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials,
            Options with { ThetaEnd = 0, Rays = 512, Cutoff = .0001 });
        var origin = Assert.Single(retained.Origins);
        Assert.Equal("散射", origin.Category);
        Assert.Equal(3, origin.ObjectNumber);
        Assert.Equal(retained.Peak.SelectedPower, origin.Power, 13);
        Assert.Contains(origin.Representative, s => s.InteractionKind == RayInteractionKind.DiffuseReflection);
        var repeated = NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials,
            Options with { ThetaEnd = 0, Rays = 512, Cutoff = .0001 });
        Assert.Equal(retained.Peak, repeated.Peak);
    }

    [Fact]
    public void AngularGridIncludesEndpointDeduplicatesAxisAndRefinesAcrossAzimuthSeam()
    {
        var options = Options with { ThetaStart = 0, ThetaEnd = 25, ThetaStep = 10, PhiStart = 359, AzimuthCount = 4 };
        var points = NonSequentialPstScan.Directions(options);
        Assert.Single(points, p => p.Theta == 0);
        Assert.Equal(4, points.Count(p => p.Theta == 25));
        var refined = NonSequentialPstScan.RefinementDirections(options, new(10, 359), points);
        Assert.Contains(refined, p => p.Phi == 8);
        Assert.Contains(refined, p => p.Phi == 350);
        Assert.All(refined, p => { Assert.InRange(p.Theta, 0, 25); Assert.InRange(p.Phi, 0, 359.999999999); });
        Assert.Equal(refined.Count, refined.Distinct().Count());
        Assert.DoesNotContain(refined, points.Contains);
        var fixedTheta = options with { ThetaStart = 10, ThetaEnd = 10 };
        Assert.Equal(2, NonSequentialPstScan.RefinementDirections(fixedTheta, new(10, 359), NonSequentialPstScan.Directions(fixedTheta)).Count);
        Assert.All(NonSequentialPstScan.RefinementDirections(options with { AzimuthCount = 1 }, new(10, 359), []), p => Assert.Equal(359, p.Phi));
    }

    [Fact]
    public void InvalidBudgetsCoherentDetectionAndNonabsorbingDetectorsAreRejectedBeforeTracing()
    {
        var scene = Scene();
        var materials = Optic.CreateBlank().Materials;
        Assert.Throws<ArgumentException>(() => NonSequentialPstScan.Run(scene, materials, Options with { Rays = 500001, CheckStability = true }));
        Assert.Throws<ArgumentException>(() => NonSequentialPstScan.Directions(Options with { ThetaStep = 1e-10 }));
        Assert.Throws<ArgumentException>(() => NonSequentialPstScan.Directions(Options with { ThetaEnd = 90 }));
        Assert.Throws<ArgumentException>(() => NonSequentialPstScan.Run(scene, materials, Options with { DetectorNumber = 1 }));
        scene.TraceSettings = scene.TraceSettings with { CoherentDetection = true };
        Assert.Throws<ArgumentException>(() => NonSequentialPstScan.Run(scene, materials, Options));
        scene.TraceSettings = scene.TraceSettings with { CoherentDetection = false };
        scene.ReplaceObjects(scene.Objects.Select(o => o.Parameters is DetectorRectangleParameters d
            ? o with { Parameters = d with { Absorb = false } } : o).ToArray());
        Assert.Throws<ArgumentException>(() => NonSequentialPstScan.Run(scene, materials, Options));
    }

    [Fact]
    public void CancellationDoesNotReturnPartialScan()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var scope = ComputationCancellation.Push(cancellation.Token);
        Assert.Throws<OperationCanceledException>(() => NonSequentialPstScan.Run(Scene(), Optic.CreateBlank().Materials, Options));
    }

    [Fact]
    public void CancellationAfterOneDirectionRejectsPartialResultsAndPreservesTheDocument()
    {
        var scene = Scene();
        string before = JsonSerializer.Serialize(scene);
        using var cancellation = new CancellationTokenSource();
        using var token = ComputationCancellation.Push(cancellation.Token);
        using var progress = ComputationProgress.Push(new CancelAfterDirection(cancellation));
        Assert.Throws<OperationCanceledException>(() => NonSequentialPstScan.Run(scene, Optic.CreateBlank().Materials, Options));
        Assert.Equal(before, JsonSerializer.Serialize(scene));
    }

    private sealed class CancelAfterDirection(CancellationTokenSource source) : IProgress<ComputationProgressUpdate>
    {
        public void Report(ComputationProgressUpdate value)
        {
            if (value.Completed == 1 && value.Total == 2) source.Cancel();
        }
    }

    [Fact]
    public async Task ActualAnalysisEntryIsNonSequentialOnlyAndExportsAllResultTables()
    {
        using var app = WorkbenchApplication.Create();
        Assert.False(WorkbenchAnalysisCatalog.IsAvailableInMode(NonSequentialPstScanAnalysis.Key, Dto.OpticalWorkbenchMode.Sequential));
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        var detector = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
        var document = app.NonSequential.GetDocument();
        int number = document.Objects.Select((o, i) => (o.Id, Number: i + 1)).Single(p => p.Id == detector).Number;
        var identity = app.NonSequential.GetDesignSceneIdentity();
        var revision = app.Events.Revision;
        var parameters = app.Analyses.GetParameters(NonSequentialPstScanAnalysis.Key);
        Assert.Contains(parameters, p => p.Key == "DetectorNumber");
        var run = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, NonSequentialPstScanAnalysis.Key,
            new Dictionary<string, string>
            {
                ["DetectorNumber"] = number.ToString(),
                ["EntranceZ"] = "-1",
                ["EntranceRadius"] = "1",
                ["ThetaEnd"] = "0",
                ["Rays"] = "64",
                ["RefinePeak"] = "false"
            }));
        Assert.Equal(Dto.AnalysisOutcome.Success, run.View.Outcome);
        Assert.Equal(Dto.AnalysisPresentationKind.NonSequentialPst, run.View.PresentationKind);
        Assert.Equal(4, run.View.ReportSections!.Count);
        Assert.All(run.View.Series, s => Assert.Equal(Dto.AnalysisAxisQuantity.IrradianceRatio, s.YQuantity));
        string csv = AnalysisCsvFormatter.Format(run.View);
        Assert.StartsWith("\"section\",\"row\",\"column\",\"value\",\"section_unit\"", csv);
        Assert.Contains("峰值方向代表路径", csv);
        Assert.Contains("峰值方向采样稳定性", csv);
        Assert.Contains("筛选功率 (W)", csv);
        Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
        Assert.Equal(revision, app.Events.Revision);
    }
}
