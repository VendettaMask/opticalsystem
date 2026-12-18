using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class SeidelAsphereTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static async Task<WorkbenchRuntime> LoadExample()
    {
        var runtime = new WorkbenchRuntime(Optic.CreateBlank());
        var example = SequentialExampleCatalog.Examples.Single(e => e.RelativePath == "Objectives/Even Asphere.zmx");
        await runtime.LoadAsync(example.FilePath);
        return runtime;
    }

    [Fact]
    public async Task MenuExampleReportsBothAsphericFacesAndAllSevenDiagramSeries()
    {
        var runtime = await LoadExample();
        var optic = runtime.CurrentOptic;
        var report = runtime.BuildAnalysisView("赛德尔系数");
        var chart = runtime.BuildAnalysisView("赛德尔图");
        Assert.True(report.Outcome == AnalysisOutcome.Success, report.OutcomeReason);
        Assert.True(chart.Outcome == AnalysisOutcome.Success, chart.OutcomeReason);
        Assert.Equal(6, report.ReportSections!.Count);
        Assert.Equal(5, report.Table!.Rows.Count);
        Assert.Equal(7, chart.SeriesList.Count);
        var data = SeidelMetrics.Calculate(optic, .55);
        var total = data.Total.ToArray();
        for (var j = 0; j < total.Length; j++)
        {
            Assert.Equal(total[j], chart.SeriesList[j].Points[^1].Y, 12);
            Assert.Equal(total[j], data.Surfaces.Sum(s => s.Coefficients.ToArray()[j]), 12);
        }
        output.WriteLine(report.ReportText);

        // 20 mm entrance pupil at the stop. The first lens face is 5 mm behind it.
        var surfaces = optic.SurfaceGroup.Items;
        var glass = surfaces[2].MaterialAfter.RefractiveIndex(550);
        var angle = Math.Tan(5 * Math.PI / 180);
        double y = 10, chief = 5 * angle;
        foreach (var i in new[] { 2, 3 })
        {
            var face = surfaces[i];
            var profile = Assert.IsType<EvenAsphereGeometry>(face.Geometry);
            var a4 = profile.Coefficients[1];
            Assert.NotEqual(0, a4);
            face.Geometry = new StandardGeometry(face.Radius);
            var spherical = SeidelMetrics.Calculate(optic, .55);
            face.Geometry = profile;
            var g = 8 * a4 * (i == 2 ? glass - 1 : 1 - glass);
            double[] delta = [g * Math.Pow(y, 4), g * Math.Pow(y, 3) * chief, g * y * y * chief * chief,
                0, g * y * Math.Pow(chief, 3), 0, 0];
            for (var j = 0; j < delta.Length; j++)
            {
                var value = chart.SeriesList[j].Points[i - 1].Y;
                Assert.Equal(delta[j], value - spherical.Surfaces[i - 1].Coefficients.ToArray()[j], 11);
                Assert.Equal(delta[j], total[j] - spherical.Total.ToArray()[j], 11);
            }
            Assert.Equal(data.PetzvalCurvature, spherical.PetzvalCurvature, 13);
            Assert.Equal(chart.SeriesList[4].Points[i - 1].Y / .0011,
                SeidelMetrics.Distortion(optic, .55, i, absolute: false), 11);
            if (i == 2)
            {
                var power = (glass - 1) / face.Radius;
                y -= 10 * power * y / glass;
                chief += 10 * (angle - power * chief) / glass;
            }
        }
    }

    [Fact]
    public async Task ThirdOrderSphericalCoefficientAgreesWithSmallPupilRealRays()
    {
        var optic = (await LoadExample()).CurrentOptic;
        var surfaces = optic.SurfaceGroup.Items;
        var paraxial = optic.Paraxial.MarginalRay(.55);
        surfaces[^2].Thickness = -paraxial.Heights[^2][0] / paraxial.Slopes[^2][0];
        optic.SurfaceGroup.Renumber();
        var analysis = new SeidelCoefficientsAnalysis(optic).GenerateData();
        var expected = ((double[][])analysis.Values["TransverseAberrationCoefficientsMillimeters"])[^1][0];
        // TSPH uses paraxial minus real intercept. Remove the fifth-order term by extrapolation.
        double Transverse(double pupil)
        {
            var rays = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, pupil, .55, aimAtStop: false);
            using var trace = optic.SequentialRayTracer.Trace(rays, TraceRequest.Selected([surfaces.Count - 1]));
            var sample = trace.GetSurfaceSamples(surfaces.Count - 1)[0]!.Value;
            return -sample.Position.Y / Math.Pow(pupil, 3);
        }
        var coarse = Transverse(.08);
        var fine = Transverse(.04);
        var finer = Transverse(.02);
        var estimate = (4 * finer - fine) / 3;
        output.WriteLine($"TSPH = {expected:G16} mm. Real rays = {coarse:G16}, {fine:G16}, {finer:G16}. Limit = {estimate:G16} mm.");
        Assert.True(Math.Abs(finer - expected) < Math.Abs(coarse - expected));
        Assert.InRange(Math.Abs(estimate - expected), 0, 2e-6);
    }
}
