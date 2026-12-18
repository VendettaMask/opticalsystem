using System.Globalization;
using System.Text.Json;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Validation;

namespace OpticalSystemDesign.Tests;

public sealed class GrinProfileAnalysisTests
{
    [Theory]
    [InlineData(GrinProfileAxis.X)]
    [InlineData(GrinProfileAxis.Y)]
    [InlineData(GrinProfileAxis.Z)]
    public void AxesFixedCoordinatesAndTableFollowTheActualPolynomial(GrinProfileAxis axis)
    {
        var optic = Lens(new Gradient4IndexProfile(1.5, .01, .002, .03, .004, .05, .006));
        var before = optic.SurfaceGroup.Items.Select(s => (s.Thickness, s.SemiDiameter, s.MaterialAfter)).ToArray();
        var result = new GrinProfileAnalysis(optic, new(Axis: axis, MinimumCoordinate: -.5, MaximumCoordinate: 1,
            FixedX: .2, FixedY: .3, FixedZ: .4, MinimumIndex: 1.4, MaximumIndex: 1.9, Samples: 7)).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, result.Outcome);
        var series = Assert.Single(result.PlotSeries);
        Assert.Equal(AnalysisAxisQuantity.Coordinate, series.XQuantity); Assert.Equal(AnalysisAxisUnit.Millimeter, series.XUnit);
        Assert.Equal(AnalysisAxisQuantity.RefractiveIndex, series.YQuantity); Assert.Equal(AnalysisAxisUnit.Dimensionless, series.YUnit);
        Assert.Equal(1.4, result.PlotOptions!.YMinimum); Assert.Equal(1.9, result.PlotOptions.YMaximum);
        Assert.Equal(-.5, result.PlotOptions.XMinimum); Assert.Equal(1, result.PlotOptions.XMaximum);
        Assert.Equal(7, result.Table!.Rows.Count);
        for (var i = 0; i < series.Points.Count; i++)
        {
            var t = -.5 + .25 * i; var x = axis == GrinProfileAxis.X ? t : .2;
            var y = axis == GrinProfileAxis.Y ? t : .3; var z = axis == GrinProfileAxis.Z ? t : .4;
            var expected = 1.5 + .01 * x + .002 * x * x + .03 * y + .004 * y * y + .05 * z + .006 * z * z;
            Assert.Equal(t, series.Points[i].X, 14); Assert.Equal(expected, series.Points[i].Y, 14);
            var row = result.Table.Rows[i].Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(x, row[0], 14); Assert.Equal(y, row[1], 14); Assert.Equal(z, row[2], 14); Assert.Equal(expected, row[3], 14);
        }
        Assert.Equal(before, optic.SurfaceGroup.Items.Select(s => (s.Thickness, s.SemiDiameter, s.MaterialAfter)).ToArray());
    }

    [Fact]
    public void GridCurvesUseTheFrozenPositionQueryReferencesRatherThanTheVolumeGradientInterpolant()
    {
        using var document = JsonDocument.Parse(EvidenceFiles.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "grid-gradient-phase-native-v1.json")));
        var root = document.RootElement;
        foreach (var curve in root.GetProperty("curves").EnumerateArray())
        {
            var m = root.GetProperty("materials").GetProperty(curve.GetProperty("grid").GetString()!);
            var grid = m.GetProperty("bundledSample").GetBoolean() ? GridGradientCatalog.Resolve("Sample.GGD", null, 1)!
                : GridGradientCatalog.Read(Convert.FromBase64String(m.GetProperty("bytesBase64").GetString()!), "control.ggd", 1);
            var coords = curve.GetProperty("coordinates").EnumerateArray().Select(p => p.GetDouble()).ToArray();
            var expected = curve.GetProperty("indexValues").EnumerateArray().Select(p => p.GetDouble()).ToArray();
            var settings = new GrinProfileSettings(Axis: Enum.Parse<GrinProfileAxis>(curve.GetProperty("axis").GetString()!),
                MinimumCoordinate: coords[0], MaximumCoordinate: coords[^1], FixedX: curve.GetProperty("x").GetDouble(),
                FixedY: curve.GetProperty("y").GetDouble(), FixedZ: curve.GetProperty("z").GetDouble(), Samples: coords.Length);
            var data = new GrinProfileAnalysis(Lens(grid), settings).GenerateData();
            Assert.True(data.Outcome == AnalysisOutcome.Success, data.OutcomeReason);
            var points = Assert.Single(data.PlotSeries).Points;
            for (var i = 0; i < points.Count; i++)
            {
                Assert.InRange(Math.Abs(points[i].X - coords[i]), 0, 1e-12);
                Assert.InRange(Math.Abs(points[i].Y - expected[i]), 0, 1e-12);
            }
        }
    }

    [Fact]
    public void WavelengthDispersionAndLocalMillimetersArePreserved()
    {
        var values = new double[6 * 6 * 6 * 11];
        for (var i = 0; i < values.Length; i += 11) { values[i] = 1; values[i + 1] = .25; values[i + 2] = .1; }
        var optic = Lens(new GridGradientIndexProfile(6, 6, 6, new(-.5, -.5, 0), new(.2, .2, .2), values));
        optic.LensLengthUnit = LensLengthUnit.Centimeter; optic.Wavelengths.Add(new Wavelength { Nanometers = 650 });
        var first = new GrinProfileAnalysis(optic, new(Axis: GrinProfileAxis.Z)).GenerateData();
        var second = new GrinProfileAnalysis(optic, new(WavelengthNumber: 2, Axis: GrinProfileAxis.Z)).GenerateData();
        Assert.Null(first.PlotOptions!.YMinimum); Assert.Null(first.PlotOptions.YMaximum);
        Assert.Equal(1, first.PlotSeries[0].Points[^1].X);
        Assert.All(first.PlotSeries[0].Points, p => Assert.Equal(1 + Math.Sqrt(.25 + .1 * .55 * .55), p.Y, 13));
        Assert.All(second.PlotSeries[0].Points, p => Assert.Equal(1 + Math.Sqrt(.25 + .1 * .65 * .65), p.Y, 13));
    }

    [Fact]
    public void InvalidSettingsHomogeneousMaterialsAndUndefinedDomainsNeverBecomeFakeCurves()
    {
        var optic = Lens(new Gradient1IndexProfile(1.5));
        foreach (var s in new GrinProfileSettings[] { new(SurfaceIndex: 0), new(SurfaceIndex: 2), new(WavelengthNumber: 0), new(WavelengthNumber: 2),
            new(Axis: (GrinProfileAxis)3), new(Samples: 1), new(Samples: 10002), new(MinimumCoordinate: 1),
            new(FixedX: double.NaN), new(MaximumCoordinate: double.PositiveInfinity), new(MinimumIndex: -1),
            new(MinimumIndex: 2, MaximumIndex: 1) })
            Assert.Equal(AnalysisOutcome.Unavailable, new GrinProfileAnalysis(optic, s).GenerateData().Outcome);
        optic.SurfaceGroup.Items[1].MaterialAfter = new AirMaterial();
        Assert.Equal(AnalysisOutcome.Unavailable, new GrinProfileAnalysis(optic).GenerateData().Outcome);
        var values = new double[6 * 6 * 6 * 11]; for (var i = 0; i < values.Length; i += 11) values[i] = 1.5;
        optic = Lens(new GridGradientIndexProfile(6, 6, 6, new(-.5, -.5, 0), new(.2, .2, .2), values));
        Assert.Equal(AnalysisOutcome.Unavailable, new GrinProfileAnalysis(optic, new(MaximumCoordinate: 1)).GenerateData().Outcome);
        // Index exists at a radial cusp; an index-only analysis must not ask for its undefined derivative.
        var cusp = new GrinProfileAnalysis(Lens(new Gradient1IndexProfile(1.5, radialLinear: .01))).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, cusp.Outcome); Assert.Equal(1.5, cusp.PlotSeries[0].Points[0].Y);
    }

    [Fact]
    public void ProgressCountsSamplesAndCancellationStopsWithoutPartialSuccess()
    {
        var updates = new List<ComputationProgressUpdate>(); using var cts = new CancellationTokenSource();
        using (ComputationProgress.Push(new ImmediateProgress(p => { updates.Add(p); if (p.Completed == 3) cts.Cancel(); })))
            Assert.Throws<OperationCanceledException>(() => new GrinProfileAnalysis(Lens(new Gradient1IndexProfile(1.5))).GenerateData(cts.Token));
        Assert.Equal(3, updates[^1].Completed); Assert.All(updates, p => Assert.Equal(201, p.Total));
        updates.Clear();
        using (ComputationProgress.Push(new ImmediateProgress(updates.Add)))
            Assert.Equal(AnalysisOutcome.Success, new GrinProfileAnalysis(Lens(new Gradient1IndexProfile(1.5)), new(Samples: 5)).GenerateData().Outcome);
        Assert.Equal(Enumerable.Range(0, 6).Select(n => (long)n), updates.Select(p => p.Completed));
    }

    [Fact]
    public void CatalogRuntimeAndRibbonUseOneCanonicalAnalysisIdentity()
    {
        Assert.Equal(GrinProfileAnalysis.Key, WorkbenchAnalysisCatalog.CanonicalKey("Grin Profile"));
        var descriptor = WorkbenchAnalysisCatalog.Descriptors.Single(d => d.CanonicalKey == GrinProfileAnalysis.Key);
        Assert.NotNull(descriptor.RibbonCommand);
        Assert.Contains(WorkbenchAnalysisCatalog.RibbonMenus, m => m.CommandIds.Contains(descriptor.RibbonCommand.Id));
        Assert.IsType<GrinProfileAnalysis>(Lens(new Gradient1IndexProfile(1.5)).Analyses.Create(GrinProfileAnalysis.Key));
        var runtime = new WorkbenchRuntime(Lens(new Gradient1IndexProfile(1.5)));
        Assert.Contains(runtime.GetAnalysisParameters(GrinProfileAnalysis.Key), p => p.Key == "FixedZ");
    }

    private sealed class ImmediateProgress(Action<ComputationProgressUpdate> receive) : IProgress<ComputationProgressUpdate>
    { public void Report(ComputationProgressUpdate value) => receive(value); }

    private static Optic Lens(ISpatialRefractiveIndex profile)
    {
        var optic = new Optic("GRIN index section"); optic.Fields.Add(new FieldPoint());
        optic.Wavelengths.Add(new Wavelength { Nanometers = 550, IsPrimary = true });
        var material = new GradientIndexMaterial("spatial material", profile, 100);
        optic.SurfaceGroup.Replace([new OpticalSurface { Thickness = double.PositiveInfinity },
            new OpticalSurface { Thickness = 1, MaterialAfter = material, IsStop = true, SemiDiameter = .5 },
            new OpticalSurface { MaterialBefore = material, SemiDiameter = .5 }]);
        return optic;
    }
}
