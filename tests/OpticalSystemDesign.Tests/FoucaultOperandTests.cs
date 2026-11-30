using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using SkiaSharp;

namespace OpticalSystemDesign.Tests;

public sealed class FoucaultOperandTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(.1)]
    public void OperandAndAnalysisShareThePhysicalPixelRms(double referenceOffset)
    {
        var optic = Optic.CreateCookeTriplet();
        var calculated = new FoucaultAnalysis(optic, sampling: 16, wavelengthNumber: 1).GenerateData();
        var values = calculated.PlotSeries[0].Points.Select(point => point.Value!.Value + referenceOffset).ToArray();
        var reference = new FoucaultReference(16, values);
        optic.MeritAnalysisContext = new(Foucault: new(Sampling: 16, WavelengthNumber: 1, Reference: reference));
        var rows = new[] { new MeritOperandDefinition { Type = "FOUC", Target = .03, Weight = 2 },
            new MeritOperandDefinition { Type = "FOUC", Target = .04, Weight = 3 } };
        var results = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(results, row => Assert.True(string.IsNullOrEmpty(row.Error), row.Error));
        Assert.Equal(referenceOffset, results[0].Value, 12);
        Assert.Equal(results[0].Value, results[1].Value);
        Assert.Equal(2 * Math.Pow(referenceOffset - .03, 2), results[0].Contribution, 12);
        foreach (var display in new[] { "计算的", "参考图", "差异" })
        {
            var data = new FoucaultAnalysis(optic, sampling: 16, wavelengthNumber: 1, dataSource: display, reference: reference).GenerateData();
            Assert.Equal(referenceOffset, (double)data.Values["RmsDifference"], 12);
            if (display == "差异") Assert.All(data.PlotSeries[0].Points, point => Assert.Equal(-referenceOffset, point.Value!.Value, 12));
        }
    }

    [Fact]
    public void InvalidReferenceGridsAndMissingInputsRemainExplicitErrors()
    {
        var optic = Optic.CreateCookeTriplet();
        var row = new MeritOperandDefinition { Type = "FOUC" };
        Assert.Contains("reference", Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error);
        Assert.Throws<ArgumentException>(() => new FoucaultReference(16, [1d]));
        Assert.Throws<ArgumentException>(() => new FoucaultReference(8, Enumerable.Repeat(double.NaN, 64).ToArray()));
        var reference = new FoucaultReference(8, new double[64]);
        Assert.Throws<ArgumentException>(() => new FoucaultAnalysis(optic, sampling: 16, reference: reference));
        Assert.Throws<ArgumentException>(() => new FoucaultAnalysis(optic, sampling: 16, dataSource: "差异"));
        Assert.Throws<ArgumentException>(() => new FoucaultMeritSettings(Sampling: 16, Reference: reference).Validate());
    }

    [Fact]
    public async Task NormalAnalysisSettingsFreezeTheReferenceAndRemainPortableWithUndo()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Optimization.SetMeritFunction([new(1, false, "FOUC", 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "", CompatibilityOnly: true)]);
        var directory = Path.Combine(Path.GetTempPath(), "foucault-reference-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var reference = Path.Combine(directory, "reference.png"); var project = Path.Combine(directory, "saved.staropt");
        using (var bitmap = new SKBitmap(16, 16))
        {
            bitmap.Erase(new SKColor(64, 64, 64));
            using var file = File.Create(reference); bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
        }
        try
        {
            var settings = new Dictionary<string, string> { ["Sampling"] = "16 x 16", ["ReferenceFile"] = reference, ["WavelengthNumber"] = "1" };
            app.Analyses.SaveMeritAnalysisSettings("Foucault Analysis", settings);
            Assert.False(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
            var revision = app.Events.Revision;
            app.Analyses.SaveMeritAnalysisSettings("Foucault Analysis", settings);
            Assert.Equal(revision, app.Events.Revision);
            var analysis = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Foucault Analysis", settings));
            Assert.Equal(OpticalSystemDesign.Application.Contracts.AnalysisAxisUnit.Dimensionless, analysis.View.Series[0].ValueUnit);
            Assert.True(app.Documents.Undo()); Assert.True(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
            Assert.True(app.Documents.Redo());
            await app.Documents.SaveAsync(project); File.Delete(reference);
            var restored = (await StarOptProjectStore.LoadAsync(project)).Configurations[0];
            Assert.Equal(256, restored.MeritAnalysisContext!.Foucault!.Reference!.Values.Count);
            var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(restored, [new MeritOperandDefinition { Type = "FOUC" }]));
            Assert.True(string.IsNullOrEmpty(result.Error), result.Error); Assert.True(result.Value > 0);
        }
        finally
        {
            foreach (var file in new[] { reference, project }) if (File.Exists(file)) File.Delete(file);
            Directory.Delete(directory);
        }
    }
}
