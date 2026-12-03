using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Tests;

public sealed class GeometricImageConstraintTests
{
    private static readonly RgbImage Uniform = new(new double[,,] { { { 1, 1 }, { 1, 1 } } });
    private static Optic Relay()
    {
        var optic = new Optic { FieldDefinition = FieldDefinitionKind.ObjectHeight };
        optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = 20 },
            new() { IsStop = true, SemiDiameter = 1, Thickness = 20, InteractionModel = new ParaxialLensInteractionModel(.1, .1) },
            new() { SemiDiameter = 10 }]);
        return optic;
    }
    private static Optic Cone()
    {
        var optic = new Optic { FieldDefinition = FieldDefinitionKind.ObjectHeight };
        optic.Aperture.Value = 4; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = 2 }, new() { IsStop = true, SemiDiameter = 2, Thickness = 2 }, new() { SemiDiameter = 20 }]);
        return optic;
    }
    private static AnalysisData Run(Optic optic, GeometricImageTraceSettings? settings = null, double width = 4,
        double field = 2, GeometricImageDisplay display = GeometricImageDisplay.GrayScale, RgbImage? source = null,
        int surface = 0, int rays = 4, int wave = 0) => new GeometricImageAnalysis(optic, fieldHeight: field, source: source ?? Uniform,
            detectorPixels: 16, detectorWidth: width, raysInThousands: rays, display: display,
            traceSettings: settings ?? new(), surfaceNumber: surface, wavelengthNumber: wave).GenerateData();
    private static double Efficiency(AnalysisData data) => (double)data.Values["Efficiency"];

    [Fact]
    public void DetectorEfficiencyExcludesOutsideRaysAndSurfaceMomentsRemainIndependent()
    {
        var small = Run(Relay(), width: .2); var large = Run(Relay());
        Assert.InRange(Efficiency(small), .001, .03);
        Assert.Equal(1, Efficiency(large), 12);
        Assert.Equal(small.Values["SurfaceMetrics"], large.Values["SurfaceMetrics"]);
        Assert.Equal(Efficiency(small), ((GeometricImageMetricsResult)small.Values["Metrics"]).Efficiency);
        Assert.Equal(100 * Efficiency(small), (double)small.Values["EfficiencyPercent"]);
    }

    [Fact]
    public void PixelInterpolationPreservesPowerAndTotalWattsScalesOnlyAbsoluteOutput()
    {
        var optic = Relay();
        var baseline = Run(optic, width: 1.4);
        var interpolated = Run(optic, new(PixelInterpolation: true), width: 1.4);
        var scaled = Run(optic, new(PixelInterpolation: true, TotalWatts: 7), width: 1.4);
        Assert.Equal(Efficiency(baseline), Efficiency(interpolated), 12);
        Assert.Equal(Efficiency(interpolated), Efficiency(scaled), 12);
        var points = Assert.Single(interpolated.PlotSeries).Points;
        Assert.Equal((double)interpolated.Values["CollectedPowerWatts"], points.Sum(p => p.Value!.Value) * Math.Pow(1.4 / 16, 2), 12);
        Assert.Equal(7 * (double)interpolated.Values["CollectedPowerWatts"], (double)scaled.Values["CollectedPowerWatts"], 12);
        Assert.NotEqual(Assert.Single(baseline.PlotSeries).Points.Select(p => p.Value), points.Select(p => p.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumericalApertureAndLambertianWeightMatchIndependentConeIntegrals(bool lambertian)
    {
        const double na = .5;
        var actual = Run(Cone(), new(Source: lambertian ? GeometricImageSource.Lambertian : GeometricImageSource.Uniform,
            NumericalAperture: na, Reference: GeometricImageReference.SurfaceVertex), width: 20, field: 0, rays: 24);
        // Source-stop distance 2, pupil radius 2: r_cut=2 NA/sqrt(1-NA²).
        var expected = lambertian ? (2 / Math.Sqrt(1 - na * na) - 2) / (Math.Sqrt(8) - 2)
            : na * na / (1 - na * na);
        Assert.InRange(Math.Abs(Efficiency(actual) - expected), 0, .015);
    }

    [Fact]
    public void SourceRotationAndParityActBeforeTracing()
    {
        var source = new RgbImage(new double[,,] { { { 1, 0 }, { 0, 0 } } });
        var optic = Relay(); var options = new GeometricImageTraceSettings(Reference: GeometricImageReference.SurfaceVertex);
        var original = Assert.Single(Run(optic, options, display: GeometricImageDisplay.SpotDiagram, source: source).PlotSeries).Points;
        var rotated = Assert.Single(Run(optic, options with { RotationDegrees = 90 }, display: GeometricImageDisplay.SpotDiagram, source: source).PlotSeries).Points;
        var flipped = Assert.Single(Run(optic, options with { OddParity = true }, display: GeometricImageDisplay.SpotDiagram, source: source).PlotSeries).Points;
        for (var i = 0; i < original.Count; i++)
        {
            Assert.Equal(-original[i].Y, rotated[i].X, 10); Assert.Equal(original[i].X, rotated[i].Y, 10);
            Assert.Equal(original[i].X, flipped[i].X, 10); Assert.Equal(-original[i].Y, flipped[i].Y, 10);
        }
    }

    [Fact]
    public void ReferenceChangesOnlyCoordinatesAndCentroidReferenceHasZeroWeightedMean()
    {
        var optic = Relay(); optic.Fields[0].X = .5; optic.Fields[0].Y = 1;
        var vertex = Run(optic, new(Reference: GeometricImageReference.SurfaceVertex), display: GeometricImageDisplay.SpotDiagram);
        var chief = Run(optic, new(Reference: GeometricImageReference.ChiefRay), display: GeometricImageDisplay.SpotDiagram);
        var centroid = Run(optic, new(Reference: GeometricImageReference.Centroid), display: GeometricImageDisplay.SpotDiagram);
        Assert.Equal(vertex.Values["SurfaceMetrics"], chief.Values["SurfaceMetrics"]);
        Assert.Equal(vertex.Values["SurfaceMetrics"], centroid.Values["SurfaceMetrics"]);
        var points = Assert.Single(centroid.PlotSeries).Points;
        Assert.InRange(Math.Abs(points.Sum(p => p.X * p.Value!.Value) / points.Sum(p => p.Value!.Value)), 0, 1e-12);
        Assert.InRange(Math.Abs(points.Sum(p => p.Y * p.Value!.Value) / points.Sum(p => p.Value!.Value)), 0, 1e-12);
        Assert.Equal(-.5, (double)chief.Values["ReferenceXmm"], 12);
        Assert.Equal(-1, (double)chief.Values["ReferenceYmm"], 12);
        Assert.InRange(Math.Abs(((GeometricImageMetricsResult)centroid.Values["Metrics"]).CentroidX), 0, 1e-12);
    }

    [Fact]
    public void PrimaryChiefReferenceUsesPrimaryWavelengthEvenWhenAnotherIsSelected()
    {
        var optic = Optic.CreateCookeTriplet();
        var primary = optic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1;
        var other = primary == 1 ? 2 : 1;
        var f = optic.Fields[^1]; optic.Fields.Clear(); optic.Fields.Add(f);
        var primaryData = Run(optic, new(Reference: GeometricImageReference.ChiefRay), field: 0, display: GeometricImageDisplay.SpotDiagram, wave: primary);
        var otherData = Run(optic, new(Reference: GeometricImageReference.PrimaryChiefRay), field: 0, display: GeometricImageDisplay.SpotDiagram, wave: other);
        Assert.Equal(primaryData.Values["ReferenceXmm"], otherData.Values["ReferenceXmm"]);
        Assert.Equal(primaryData.Values["ReferenceYmm"], otherData.Values["ReferenceYmm"]);
    }

    [Fact]
    public void ShowingVignettedDiagnosticRaysNeverAddsDetectedPower()
    {
        var optic = Relay(); optic.SurfaceGroup.Items[^1].PhysicalAperture = new OffsetRadialAperture(.6);
        var hidden = Run(optic, new(), display: GeometricImageDisplay.SpotDiagram);
        var shown = Run(optic, new(DeleteVignetted: false), display: GeometricImageDisplay.SpotDiagram);
        Assert.Equal(Efficiency(hidden), Efficiency(shown), 12);
        var hp = Assert.Single(hidden.PlotSeries).Points; var sp = Assert.Single(shown.PlotSeries).Points;
        Assert.True(sp.Count > hp.Count); Assert.Contains(sp, p => p.Value == 0);
        Assert.Equal(hp.Sum(p => p.Value), sp.Sum(p => p.Value));
    }

    [Fact]
    public void NALimitStillRemovesRaysWhenVignettedDiagnosticsAreShown()
    {
        var data = Run(Cone(), new(NumericalAperture: .5, DeleteVignetted: false), field: 0, display: GeometricImageDisplay.SpotDiagram);
        var points = Assert.Single(data.PlotSeries).Points;
        Assert.InRange(points.Count, 1000, 1800); Assert.All(points, p => Assert.True(p.Value > 0));
    }

    [Fact]
    public void CentroidReferenceRemainsUndefinedWhenNoPowerReachesTheSurface()
    {
        var optic = Relay(); optic.SurfaceGroup.Items[^1].PhysicalAperture = new OffsetRadialAperture(.1, offsetX: 100);
        Assert.Throws<AnalysisDataUnavailableException>(() => Run(optic, new(Reference: GeometricImageReference.Centroid)));
    }

    [Fact]
    public void RemovingVignettingFactorsUsesAnIsolatedCopyAndPreservesPhysicalApertures()
    {
        var optic = Cone(); optic.Fields[0].VignetteFactorX = .5;
        var before = Run(optic, new(), width: 20, field: 0);
        var after = Run(optic, new(RemoveVignettingFactors: true), width: 20, field: 0);
        Assert.Equal(.5, optic.Fields[0].VignetteFactorX);
        Assert.True(((GeometricImageMetricsResult)after.Values["SurfaceMetrics"]).RmsX > 1.8 * ((GeometricImageMetricsResult)before.Values["SurfaceMetrics"]).RmsX);
        Assert.Equal(1, Efficiency(after), 12);
    }

    [Fact]
    public void PolarizedPowerMatchesTheTwoBareInterfaceFresnelProduct()
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = double.PositiveInfinity },
            new() { IsStop = true, SemiDiameter = 10, Thickness = 2, MaterialAfter = new ConstantIndexMaterial("glass", 1.5) },
            new() { SemiDiameter = 10, Thickness = 2 }, new() { SemiDiameter = 10 }]);
        var geometric = Run(optic, new(), field: 0);
        var polarized = Run(optic, new(UsePolarization: true), field: 0);
        Assert.Equal(1, Efficiency(geometric), 12);
        Assert.Equal(.96 * .96, Efficiency(polarized), 12);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PolarizedSourceUsesTheActualSystemJonesStateAtBrewsterIncidence(bool p)
    {
        var optic = new Optic(); optic.Aperture.Value = 2;
        var angle = Math.Atan(1.5);
        optic.Fields.Add(new() { X = angle * 180 / Math.PI });
        optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.Polarization = new SystemPolarization(Unpolarized: false, Jx: p ? 1 : 0, Jy: p ? 0 : 1);
        optic.SurfaceGroup.Replace([new() { Thickness = double.PositiveInfinity },
            new() { IsStop = true, SemiDiameter = 10, Thickness = 2, MaterialAfter = new ConstantIndexMaterial("glass", 1.5) },
            new() { SemiDiameter = 10, Thickness = 2 }, new() { SemiDiameter = 10 }]);
        var transmittedAngle = Math.Asin(Math.Sin(angle) / 1.5);
        var rs = Math.Pow((Math.Cos(angle) - 1.5 * Math.Cos(transmittedAngle)) / (Math.Cos(angle) + 1.5 * Math.Cos(transmittedAngle)), 2);
        Assert.Equal(p ? 1 : Math.Pow(1 - rs, 2), Efficiency(Run(optic, new(UsePolarization: true), field: 0)), 10);
    }

    [Fact]
    public void UnsupportedStatisticalScatterIsExplicitAndTurningItOffPreservesTheDocument()
    {
        var optic = Cone(); optic.SurfaceGroup.Items[1].ScatteringModel = new OpticalSystemDesign.Core.Scattering.MainRayScatterLossApproximation(.5);
        Assert.Throws<AnalysisDataUnavailableException>(() => Run(optic, new(ScatterRays: true), field: 0, width: 20));
        Assert.Equal(1, Efficiency(Run(optic, new(ScatterRays: false), field: 0, width: 20)), 12);
        Assert.NotNull(optic.SurfaceGroup.Items[1].ScatteringModel);
    }

    [Fact]
    public void AFiniteAfocalImagePlaneAndASurfaceBeforeTheStopAreNotArtificiallyRejected()
    {
        var optic = Cone(); optic.ImageSpaceAfocal = true;
        Assert.Equal(1, Efficiency(Run(optic, width: 20, field: 0)), 12);
        optic.SurfaceGroup.Items[1].IsStop = false; optic.SurfaceGroup.Items[2].IsStop = true;
        optic.SurfaceGroup.Items[2].PhysicalAperture = new OffsetRadialAperture(.1, offsetX: 100);
        Assert.Equal(1, Efficiency(Run(optic, width: 20, field: 0, surface: 1)), 12);
    }

    [Fact]
    public void LegacyMissingSettingsKeepTheirOldDefaultsWhileNewWindowsUseDirectTracing()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var old = app.Analyses.MergeSettings("Geometric Image Analysis", new Dictionary<string, string> { ["SourceImage"] = "分辨率靶标" });
        Assert.Equal("0", old["DetectorPixels"]); Assert.Equal("0", old["FieldHeight"]);
        var fresh = app.Analyses.MergeSettings("Geometric Image Analysis", null);
        Assert.Equal("100", fresh["DetectorPixels"]); Assert.Equal("1", fresh["FieldHeight"]);
    }

    [Fact]
    public void SavedPhysicalInputsRoundTripAndCannotHideInAnOlderSnapshotSchema()
    {
        var optic = Relay(); var settings = new GeometricImageTraceSettings(Source: GeometricImageSource.Lambertian,
            RotationDegrees: 45, OddParity: true, UsePolarization: true, NumericalAperture: .1, TotalWatts: 3,
            Reference: GeometricImageReference.PrimaryChiefRay, PixelInterpolation: true, RemoveVignettingFactors: true, DeleteVignetted: false);
        optic.MeritAnalysisContext = new(GeometricImage: new(new(2, 2, [1, 1, 1, 1]), FieldSize: 2, TraceSettings: settings));
        var snapshot = optic.ToSnapshot();
        Assert.Equal(16, snapshot.SchemaVersion);
        Assert.Equal(settings, Optic.FromSnapshot(snapshot).MeritAnalysisContext!.GeometricImage!.TraceSettings);
        Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 15 }));
    }

    [Fact]
    public void UnrelatedProjectsRetainTheirPreviousSnapshotSchema()
    {
        var optic = Relay();
        Assert.Equal(15, optic.ToSnapshot().SchemaVersion);
        optic.MeritAnalysisContext = new(GeometricImage: new(new(1, 1, [1]), FieldSize: 1));
        Assert.Equal(15, optic.ToSnapshot().SchemaVersion);
        Assert.Equal(15, Optic.FromSnapshot(optic.ToSnapshot()).ToSnapshot().SchemaVersion);
    }

    [Fact]
    public async Task SavingAdvancedWindowInputsFreezesThemForMeritEvaluationAndUndo()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Optimization.SetMeritFunction([new(1, false, "IMAE", 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "", CompatibilityOnly: true)]);
        var settings = app.Analyses.MergeSettings("Geometric Image Analysis", null);
        settings["SourceDistribution"] = "Lambertian"; settings["RotationDegrees"] = "30";
        settings["OddParity"] = "true"; settings["NA"] = ".2"; settings["TotalWatts"] = "3";
        settings["Reference"] = "Centroid"; settings["PixelInterpolation"] = "true";
        settings["RaysX1000"] = "1"; settings["FieldHeight"] = ".1";
        app.Analyses.SaveMeritAnalysisSettings("Geometric Image Analysis", settings);
        var revision = app.Events.Revision;
        app.Analyses.SaveMeritAnalysisSettings("Geometric Image Analysis", settings);
        Assert.Equal(revision, app.Events.Revision);
        Assert.True(app.Documents.Undo()); Assert.True(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
        Assert.True(app.Documents.Redo());
        var path = Path.Combine(Path.GetTempPath(), "gia-physical-" + Guid.NewGuid().ToString("N") + ".staropt");
        try
        {
            await app.Documents.SaveAsync(path);
            var saved = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var trace = saved.MeritAnalysisContext!.GeometricImage!.TraceSettings!;
            Assert.Equal(GeometricImageSource.Lambertian, trace.Source); Assert.Equal(30, trace.RotationDegrees);
            Assert.True(trace.OddParity); Assert.Equal(.2, trace.NumericalAperture); Assert.Equal(3, trace.TotalWatts);
            Assert.Equal(GeometricImageReference.Centroid, trace.Reference); Assert.True(trace.PixelInterpolation);
            var row = new MeritOperandDefinition { Type = "IMAE", ZemaxIntegerParameters = [0, 0], ZemaxDataParameters = [0, 0, 0, 0] };
            var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(saved, [row]));
            Assert.True(string.IsNullOrEmpty(result.Error), result.Error); Assert.InRange(result.Value, 0, 1.000000000001);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData(53, false)]
    [InlineData(54, true)]
    public async Task ProjectVersionGateCannotSilentlyDropPhysicalSourceInputs(int version, bool accepted)
    {
        var optic = Relay(); optic.MeritAnalysisContext = new(GeometricImage: new(new(1, 1, [1]),
            FieldSize: 1, TraceSettings: new(RotationDegrees: 30)));
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        { FormatVersion = version, Application = "Optical System Design", ActiveConfigurationIndex = 0, Configurations = new[] { optic.ToSnapshot() } },
            new System.Text.Json.JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals });
        using var compressed = new MemoryStream();
        using (var writer = new System.IO.Compression.BrotliStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) writer.Write(payload);
        var encoded = compressed.ToArray();
        var bytes = new byte[52 + encoded.Length]; "STAROPT\x1a"u8.CopyTo(bytes);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), StarOptProjectStore.ContainerVersion);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), payload.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), encoded.Length);
        System.Security.Cryptography.SHA256.HashData(payload).CopyTo(bytes, 20); encoded.CopyTo(bytes, 52);
        var path = Path.Combine(Path.GetTempPath(), "gia-gate-" + Guid.NewGuid().ToString("N") + ".staropt");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            if (accepted) Assert.Equal(30, (await StarOptProjectStore.LoadAsync(path)).Configurations[0].MeritAnalysisContext!.GeometricImage!.TraceSettings!.RotationDegrees);
            else Assert.Contains("54", (await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path))).Message);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData(FieldDefinitionKind.ObjectHeight)]
    [InlineData(FieldDefinitionKind.ParaxialImageHeight)]
    [InlineData(FieldDefinitionKind.RealImageHeight)]
    public void MeritSourceWidthOverrideUsesProjectLengthUnitsForEveryHeightField(FieldDefinitionKind definition)
    {
        var optic = Relay(); optic.FieldDefinition = definition;
        optic.MeritAnalysisContext = new(GeometricImage: new(new(2, 2, [1, 1, 1, 1]), FieldSize: 2, RaysInThousands: 2, TraceSettings: new()));
        var row = new MeritOperandDefinition { Type = "IMAE", ZemaxIntegerParameters = [0, 0], ZemaxDataParameters = [0, 5, 2, 0] };
        var mm = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])); Assert.True(string.IsNullOrEmpty(mm.Error), mm.Error);
        optic.LensLengthUnit = LensLengthUnit.Inch; row.ZemaxDataParameters[2] = 2 / 25.4;
        var inch = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])); Assert.True(string.IsNullOrEmpty(inch.Error), inch.Error);
        Assert.Equal(mm.Value / 25.4, inch.Value, 12);
    }
}
