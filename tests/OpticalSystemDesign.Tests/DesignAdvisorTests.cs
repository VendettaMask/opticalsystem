using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class DesignAdvisorTests
{
    internal static string PathToLens => Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "src",
        "OpticalSystemDesign.App", "Assets", "SequentialExamples", "Objectives", "Doublet.zmx");

    private static MultiConfiguration Lens() => new(new ZemaxZmxImporter().Import(File.ReadAllText(PathToLens)));

    [Fact]
    public void CompareSurfacesAndVerifyResultsWithoutEditingTheLens()
    {
        var lens = Lens();
        var result = DesignAdvisor.Compare(lens, new());
        Assert.Equal(2, result.Eligible);
        Assert.Contains(result.Exclusions, msg => msg.Contains("S2"));
        Assert.Equal(2, result.Candidates.Count);
        Assert.Equal(result.Candidates.OrderByDescending(c => c.Score), result.Candidates);
        Assert.True(result.ReferenceRms <= result.OriginalRms);
        foreach (var c in result.Candidates)
        {
            Assert.InRange(c.Surface, 1, 3);
            Assert.NotEqual(2, c.Surface);
            Assert.True(c.GainPercent > 0 && c.Rms < result.ReferenceRms);
            Assert.True(c.Departure > 0 && c.Slope > 0 && c.Sensitivity >= 0);
            Assert.InRange(c.FocusShift, -.5, .5);
            Assert.InRange(c.FocalChangePercent, 0, 2);
            var surface = c.Prescription.Configurations[0].SurfaceGroup.Items[c.Surface];
            var shape = Assert.IsType<EvenAsphereGeometry>(surface.Geometry);
            Assert.Equal(c.A4, shape.Coefficients[1]);
            Assert.Equal(c.A6, shape.Coefficients[2]);
            // Recheck the proposed design with a denser pupil through the standard spot analysis.
            Assert.True(SpotMetricEvaluator.Evaluate(c.Prescription.Configurations[0], 12).RmsSpotRadius
                < SpotMetricEvaluator.Evaluate(lens.Configurations[0], 12).RmsSpotRadius);
            Assert.IsNotType<EvenAsphereGeometry>(lens.Configurations[0].SurfaceGroup.Items[c.Surface].Geometry);
        }
        var strict = DesignAdvisor.Compare(lens, new(Iterations: 2, RefocusLimitMm: 0, MaxDepartureMicrons: .0001));
        Assert.All(strict.Candidates, c => { Assert.Equal(0, c.FocusShift); Assert.True(c.Departure <= .0001); });
    }

    [Fact]
    public void IncidentMediaAndConstraintsAreRespectedForLegacySurfaces()
    {
        var lens = Lens();
        var faces = lens.Configurations[0].SurfaceGroup.Items;
        faces[2].MaterialBefore = new AirMaterial();
        faces[3].MaterialBefore = new AirMaterial();
        faces[1].BlockedVariableProperties = ["radius"];
        faces[3].BlockedVariableProperties = ["thickness"];
        var result = DesignAdvisor.Compare(lens, new());
        Assert.Equal(1, result.Eligible);
        Assert.Contains(result.Exclusions, msg => msg.StartsWith("S1"));
        Assert.Contains(result.Exclusions, msg => msg.StartsWith("S2"));
        Assert.Equal(result.OriginalRms, result.ReferenceRms);
        var rear = Assert.Single(result.Candidates);
        Assert.Equal(3, rear.Surface);
        Assert.Equal(0, rear.FocusShift);
        Assert.True(rear.Departure > 0);
        Assert.IsType<AirMaterial>(faces[3].MaterialBefore);
    }

    [Fact]
    public void QuotesAndFilterLimitsUseRealCatalogData()
    {
        var lens = Lens();
        var source = lens.Configurations[0].SurfaceGroup.Items[1].MaterialAfter.Name;
        const string list = "SCHOTT:N-BK7HT\t0\t1.25\nSCHOTT:N-BK7,7,23.50";
        var options = new DesignSearch(1, Iterations: 4, SupplierList: list, MaximumRelativeCost: 2,
            MinimumTransmissionPercent: 90, RequireThermalData: true, AdjustCurvatures: false);
        var result = DesignAdvisor.Compare(lens, options);
        var row = Assert.Single(result.Candidates);
        var glass = Assert.IsType<GlassEvidence>(row.Glass);
        Assert.Equal("SCHOTT:N-BK7", glass.Name);
        Assert.Equal(7, glass.Stock);
        Assert.Equal(23.5, glass.Quote);
        Assert.Equal(1, glass.Cost);
        Assert.InRange(glass.TransmissionPercent!.Value, 99, 100);
        Assert.InRange(glass.Abbe, 63, 65);
        Assert.Equal(7.1, glass.Alpha);
        Assert.NotNull(glass.DnDt);
        Assert.True(row.BeforeOptimization >= row.Rms);
        Assert.Equal(source, lens.Configurations[0].SurfaceGroup.Items[1].MaterialAfter.Name);
        Assert.Equal(lens.Configurations[0].SurfaceGroup.Items[1].Radius, row.FrontRadius);
        Assert.Empty(DesignAdvisor.Compare(lens, options with { MaximumRelativeCost = .5 }).Candidates);
        Assert.Empty(DesignAdvisor.Compare(lens, options with { MinimumTransmissionPercent = 100 }).Candidates);
        Assert.Throws<ArgumentException>(() => DesignAdvisor.Compare(lens, options with { SupplierList = "SCHOTT:BK7,-2,wrong" }));
        Assert.Throws<ArgumentException>(() => DesignAdvisor.Compare(lens, options with { SupplierList = list + "\n" + list }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyingAnOptionIsOneUndoableEditAndRetainsThermalSolves(bool glass)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(PathToLens);
        app.MultiConfiguration.MakeThermal(2, -40, 80, true, false, app.Events.Revision);
        var revision = app.Events.Revision;
        var original = app.Prescription.GetSurfaces()[1].Material;
        var review = await app.Optimization.CompareDesignsAsync(new(glass ? 1 : null, Candidates: 4));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(3, review.Configurations);
        Assert.NotEmpty(review.Candidates);
        var choice = review.Candidates[0];
        Assert.Throws<InvalidOperationException>(() => app.Optimization.ApplyDesign(review with { }, 0));
        app.Optimization.ApplyDesign(review, 0);
        var path = files.Path("selected.staropt");
        await app.Documents.SaveAsync(path);
        var saved = await StarOptProjectStore.LoadAsync(path);
        var front = saved.Configurations[0].SurfaceGroup.Items[choice.Surface];
        var hot = saved.Configurations[2].SurfaceGroup.Items[choice.Surface];
        if (glass)
        {
            Assert.NotEqual(original, front.Material);
            Assert.Equal(front.Material, hot.Material);
            Assert.Equal(hot.MaterialAfter.Name, saved.Configurations[2].SurfaceGroup.Items[choice.Surface + 1].MaterialBefore.Name);
        }
        else
        {
            var a = Assert.IsType<EvenAsphereGeometry>(front.Geometry);
            var b = Assert.IsType<EvenAsphereGeometry>(hot.Geometry);
            Assert.Equal(choice.A4, a.Coefficients[1]);
            Assert.InRange(Math.Abs(a.Coefficients[1] / Math.Pow(hot.Radius / front.Radius, 3) - b.Coefficients[1]), 0, 1e-16);
            Assert.Contains(saved.OperandPickups!, p => p.Thermal && p.Operand.Parameter == "c1" && p.ConfigurationIndex == 2);
        }
        Assert.True(app.Documents.Undo());
        Assert.Equal(original, app.Prescription.GetSurfaces()[1].Material);
        Assert.DoesNotContain(app.MultiConfiguration.GetOperandRows(), r => r.Parameter == "c1");
        Assert.True(app.Documents.Redo());
        await app.Documents.OpenAsync(path);
        app.MultiConfiguration.SetOperandValue(1, 2, 20, app.Events.Revision);
        var radius = app.MultiConfiguration.GetOperandRows().Single(r => r.Kind == MultiConfigurationParameterKind.Curvature
            && r.SurfaceNumber == choice.Surface);
        Assert.Equal(radius.Values[0], radius.Values[2], 12);
    }

    [Fact]
    public async Task StaleCancelledAndInvalidPreviewsNeverChangeTheWorkspace()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(PathToLens);
        var rev = app.Events.Revision;
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            app.Optimization.CompareDesignsAsync(new(), cancellationToken: cancel.Token));
        await Assert.ThrowsAsync<ArgumentException>(() => app.Optimization.CompareDesignsAsync(new(Iterations: 0)));
        Assert.Equal(rev, app.Events.Revision);
        var review = await app.Optimization.CompareDesignsAsync(new());
        app.Prescription.UpdateEnvironmentSettings(new(true, 40, 1));
        rev = app.Events.Revision;
        Assert.Throws<InvalidOperationException>(() => app.Optimization.ApplyDesign(review, 0));
        Assert.Equal(rev, app.Events.Revision);
        Assert.Equal(40, app.Prescription.GetEnvironmentSettings().TemperatureCelsius);
    }
}
