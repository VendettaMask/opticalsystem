using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using SkiaSharp;

namespace OpticalSystemDesign.Tests;

public sealed class GeometricImageOperandTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(.5, 1)]
    public void AreaSourceMomentsMatchTheIndependentUnitMagnificationRelay(double x, double y)
    {
        var optic = Relay(x, y);
        var source = Source();
        optic.MeritAnalysisContext = new(GeometricImage: new(source, FieldSize: 2, RaysInThousands: 12));
        var rows = Enumerable.Range(0, 6).Select(Row).ToArray();
        var values = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        var expected = new[] { 1, -x, -y, 2 / Math.Sqrt(12), 2 / Math.Sqrt(12), Math.Sqrt(2d / 3) };
        for (var i = 0; i < expected.Length; i++) Assert.InRange(Math.Abs(expected[i] - values[i].Value), 0, .012);
        Assert.Equal(2 * Math.Pow(values[5].Value - .25, 2), values[5].Contribution, 12);
        var pixels = new double[1, 2, 2]; for (var row = 0; row < 2; row++) for (var col = 0; col < 2; col++) pixels[0, row, col] = 1;
        var analysis = new GeometricImageAnalysis(optic, fieldHeight: 2, source: new RgbImage(pixels),
            raysInThousands: 12, detectorPixels: 16, detectorWidth: .1).GenerateData();
        var metrics = (GeometricImageMetricsResult)analysis.Values["SurfaceMetrics"];
        Assert.Equal(metrics.Efficiency, values[0].Value, 12);
        Assert.Equal(metrics.RmsRadius, values[5].Value, 12);
        Assert.True((double)analysis.Values["CollectedPowerWatts"] < metrics.Efficiency);
        Assert.Equal((double)analysis.Values["CollectedPowerWatts"], ((GeometricImageMetricsResult)analysis.Values["Metrics"]).Efficiency, 12);
    }

    [Fact]
    public void SelectorsOverrideSavedInputsAndLengthsUseTheProjectUnit()
    {
        var optic = Relay(0, 0); optic.Fields.Add(new() { X = .5, Y = 1 });
        optic.MeritAnalysisContext = new(GeometricImage: new(Source(), FieldSize: 2, RaysInThousands: 8));
        var row = Row(2); row.ZemaxDataParameters[0] = 2;
        var mm = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(mm.Error), mm.Error); Assert.InRange(mm.Value, -1.012, -.988);
        optic.LensLengthUnit = LensLengthUnit.Inch;
        var inch = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.Equal(mm.Value / 25.4, inch.Value, 12);
        // A source-size override is expressed in project length units for object-height fields.
        row = Row(5); row.ZemaxDataParameters[2] = 2 / 25.4;
        var sized = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.InRange(sized.Value, .80 / 25.4, .83 / 25.4);
        row.ZemaxIntegerParameters[0] = 1; row.ZemaxIntegerParameters[1] = 1;
        var stop = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(stop.Error), stop.Error);
        Assert.NotEqual(sized.Value, stop.Value);
    }

    [Fact]
    public void MissingContextBadSelectorsAndBlockedCentroidsRemainErrors()
    {
        var optic = Relay(0, 0);
        Assert.Contains("Save", Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row(0)])).Error);
        optic.MeritAnalysisContext = new(GeometricImage: new(Source(), FieldSize: 2, RaysInThousands: 1));
        foreach (var row in new[] { Row(6), WithField(99), WithWave(99), WithSurface(99) })
            Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        optic.SurfaceGroup.Items[^1].PhysicalAperture = new OffsetRadialAperture(.01, offsetX: 100);
        var values = MeritFunctionCatalog.EvaluateAll(optic, [Row(0), Row(1), Row(5)]);
        Assert.True(string.IsNullOrEmpty(values[0].Error), values[0].Error); Assert.Equal(0, values[0].Value);
        Assert.All(values.Skip(1), value => Assert.False(string.IsNullOrEmpty(value.Error)));
        Assert.Throws<ArgumentException>(() => new MeritAnalysisContext(TolerancePlans: new SavedTolerancePlan[] { null! }).Validate());
    }

    [Fact]
    public async Task NormalAnalysisSaveFreezesPixelsSupportsUndoAndReopensWithoutTheBitmap()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Optimization.SetMeritFunction([new(1, false, "IMAE", 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "", CompatibilityOnly: true)]);
        var directory = Path.Combine(Path.GetTempPath(), "image-merit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var image = Path.Combine(directory, "source.png"); var project = Path.Combine(directory, "saved.staropt");
        using (var bitmap = new SKBitmap(2, 2))
        {
            bitmap.Erase(SKColors.White); using var file = File.Create(image); bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
        }
        try
        {
            var settings = new Dictionary<string, string> { ["SourceFile"] = image, ["FieldHeight"] = ".1", ["RaysX1000"] = "1" };
            app.Analyses.SaveMeritAnalysisSettings("Geometric Image Analysis", settings);
            Assert.False(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
            var revision = app.Events.Revision;
            app.Analyses.SaveMeritAnalysisSettings("Geometric Image Analysis", settings); Assert.Equal(revision, app.Events.Revision);
            Assert.True(app.Documents.Undo()); Assert.True(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
            Assert.True(app.Documents.Redo()); await app.Documents.SaveAsync(project); File.Delete(image);
            var optic = (await StarOptProjectStore.LoadAsync(project)).Configurations[0];
            Assert.Equal(4, optic.MeritAnalysisContext!.GeometricImage!.SourceImage.Values.Count);
            Assert.False(Assert.Single(optic.MeritFunctionOperands).CompatibilityOnly);
            var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row(0)]));
            Assert.True(string.IsNullOrEmpty(result.Error), result.Error); Assert.InRange(result.Value, .1, 1.001);
            var type = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == "IMAE");
            Assert.False(type.CompatibilityOnly); Assert.Equal(6, type.Parameters!.Count);
        }
        finally
        {
            foreach (var file in new[] { image, project }) if (File.Exists(file)) File.Delete(file);
            Directory.Delete(directory);
        }
    }

    [Theory]
    [InlineData(".zmx")]
    [InlineData(".seq")]
    [InlineData(".len")]
    [InlineData(".txt")]
    public void TextExportCannotDropPortableAnalysisInputs(string extension)
    {
        var optic = Optic.CreateCookeTriplet();
        optic.MeritAnalysisContext = new(GeometricImage: new(Source(), FieldSize: 2));
        Assert.Contains("STAROPT", Assert.Throws<NotSupportedException>(() => OpticalFormatCatalog.Export(optic, extension)).Message);
        Assert.NotNull(Optic.FromSnapshot(optic.ToSnapshot()).MeritAnalysisContext!.GeometricImage);
    }

    private static MeritOperandDefinition WithField(int field) { var row = Row(0); row.ZemaxDataParameters[0] = field; return row; }
    private static MeritOperandDefinition WithWave(int wave) { var row = Row(0); row.ZemaxIntegerParameters[1] = wave; return row; }
    private static MeritOperandDefinition WithSurface(int surface) { var row = Row(0); row.ZemaxIntegerParameters[0] = surface; return row; }
    private static MeritOperandDefinition Row(int data) => new()
    { Type = "IMAE", Target = .25, Weight = 2, ZemaxIntegerParameters = [0, 0], ZemaxDataParameters = [0, data, 0, 0] };
    private static ExtendedSourceImage Source() => new(2, 2, [1, 1, 1, 1]);
    private static Optic Relay(double x, double y)
    {
        var optic = new Optic { FieldDefinition = FieldDefinitionKind.ObjectHeight };
        optic.Aperture.Value = 2; optic.Fields.Add(new() { X = x, Y = y }); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = 20 },
            new() { IsStop = true, SemiDiameter = 1, Thickness = 20, InteractionModel = new ParaxialLensInteractionModel(.1, .1) },
            new() { SemiDiameter = 10 }]);
        return optic;
    }
}
