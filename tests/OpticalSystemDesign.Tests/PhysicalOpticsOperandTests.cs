using System.Text.Json.Nodes;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class PhysicalOpticsOperandTests
{
    [Fact]
    public void DataMetricsAndPixelsComeFromTheSameActualComplexField()
    {
        var optic = Ready(); var physical = PhysicalOpticsPropagationEngine.Compute(optic, optic.MeritAnalysisContext!.PhysicalOptics!);
        var rows = new[] { 0, 1, 2, 3, 4, 11, 12, 13, 21, 22, 23, 24 }.Select(data => Row("POPD", data)).ToArray();
        var values = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        var expected = new[] { physical.TotalCoupling, physical.SystemEfficiency, physical.ReceiverEfficiency,
            physical.Metrics.TotalPowerWatts, physical.Metrics.PeakIrradianceWattsPerSquareMillimeter, 0, 0, 0,
            physical.Metrics.CentroidXMillimeters, physical.Metrics.CentroidYMillimeters,
            physical.Metrics.WidthXMillimeters, physical.Metrics.WidthYMillimeters };
        for (var index = 0; index < values.Count; index++) Assert.Equal(expected[index], values[index].Value, 10);
        var pixel = 64 * 128 + 61; var field = physical.Field(64, 61);
        var samples = Enumerable.Range(0, 8).Select(data => Row("POPI", data, pixel)).ToArray();
        values = MeritFunctionCatalog.EvaluateAll(optic, samples);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        expected = [field.Magnitude * field.Magnitude, field.Magnitude * field.Magnitude, 0, field.Real, field.Imaginary, 0, 0, field.Phase];
        for (var index = 0; index < values.Count; index++) Assert.Equal(expected[index], values[index].Value, 10);
        Assert.Equal(physical.TotalCoupling, Evaluate(optic, Row("FICP", 0)), 10);
        optic.LensLengthUnit = LensLengthUnit.Inch;
        Assert.Equal(physical.Metrics.WidthXMillimeters / 25.4, Evaluate(optic, Row("POPD", 23)), 10);
        Assert.Equal(physical.Metrics.PeakIrradianceWattsPerSquareMillimeter, Evaluate(optic, Row("POPD", 4)), 10);
    }

    [Fact]
    public void ChangesToMediumGeometryModesAndComponentDoNotReuseStaleResults()
    {
        var optic = Ready(); var saved = optic.MeritAnalysisContext!.PhysicalOptics!;
        var before = Evaluate(optic, Row("POPD", 23));
        optic.SurfaceGroup.Items[1].Thickness = 40; optic.SurfaceGroup.Renumber();
        Assert.True(Evaluate(optic, Row("POPD", 23)) > before);
        var coupled = Evaluate(optic, Row("FICP", 0));
        optic.MeritAnalysisContext = optic.MeritAnalysisContext with { PhysicalOptics = saved with { Receiver = new(CenterXMillimeters: .04), Component = ScalarBeamComponent.Y } };
        Assert.NotEqual(coupled, Evaluate(optic, Row("FICP", 0)));
        Assert.Equal(0, Evaluate(optic, Row("POPI", 1, 8000)));
        Assert.True(Evaluate(optic, Row("POPI", 2, 8000)) > 0);
    }

    [Fact]
    public void InvalidModesUndefinedPhaseAndMissingContextNeverBecomeSuccessfulZeros()
    {
        var optic = Ready(); var badExtra = Row("POPD", 23); badExtra.ZemaxDataParameters[2] = 1;
        var badWave = Row("POPD", 3); badWave.ZemaxIntegerParameters[1] = 99;
        foreach (var row in new[] { Row("FICP", 1), Row("POPD", 5), Row("POPI", 8), Row("POPI", 0, 128 * 128), badExtra, badWave })
            Assert.False(string.IsNullOrWhiteSpace(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        optic.MeritAnalysisContext = null;
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("POPD", 3)])).Error));
    }

    [Fact]
    public void BeamWidthDrivesFormalDlsOnActualSurfaceSeparation()
    {
        var optic = Ready(); optic.SurfaceGroup.Items[1].ThicknessVariable = true;
        var row = Row("POPD", 23); row.Target = .12; row.Weight = 1; optic.MeritFunctionOperands.Add(row);
        var runtime = new WorkbenchRuntime(optic);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 40);
        Assert.True(result.FinalMerit < result.InitialMerit); Assert.InRange(result.FinalMerit, 0, 1e-10);
        var expected = Math.PI * .01 / .00055 * Math.Sqrt(.44);
        Assert.Equal(expected, runtime.CurrentOptic.SurfaceGroup.Items[1].Thickness, 3);
    }

    [Fact]
    public async Task SettingsAreAtomicPortableAndDoNotEnableUnverifiedImportedRows()
    {
        var source = Ready(); source.MeritFunctionOperands.Add(Row("POPD", 23));
        var imported = Row("FICP", 0); imported.CompatibilityOnly = true; source.MeritFunctionOperands.Add(imported);
        var path = Path.Combine(Path.GetTempPath(), $"pop-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([source], 0), path);
            using var app = WorkbenchApplication.Create("cooke"); await app.Documents.OpenAsync(path);
            var settings = new Dictionary<string, string> { ["Sampling"] = "128", ["SourceRadiusX"] = ".11", ["UseReceiver"] = "true" };
            app.Analyses.SaveMeritAnalysisSettings("Physical Optics Propagation", settings);
            Assert.True(app.Optimization.GetMeritFunction()[1].CompatibilityOnly);
            var revision = app.Events.Revision;
            app.Analyses.SaveMeritAnalysisSettings("Physical Optics Propagation", settings); Assert.Equal(revision, app.Events.Revision);
            var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Physical Optics Propagation", settings));
            Assert.Equal(16384, result.View.Series[0].Points.Count);
            Assert.Equal(OpticalSystemDesign.Application.Contracts.AnalysisAxisUnit.WattsPerSquareMillimeter, result.View.Series[0].ValueUnit);
            Assert.True(app.Documents.Undo()); Assert.True(app.Documents.Redo()); await app.Documents.SaveAsync(path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            Assert.Equal(.11, restored.MeritAnalysisContext!.PhysicalOptics!.SourceMode.RadiusXMillimeters);
            Assert.False(restored.MeritFunctionOperands[0].CompatibilityOnly); Assert.True(restored.MeritFunctionOperands[1].CompatibilityOnly);
            Assert.True(Evaluate(restored, restored.MeritFunctionOperands[0]) > .1);
            var native = await File.ReadAllBytesAsync(path);
            using var input = new MemoryStream(native, 52, BinaryPrimitives.ReadInt32LittleEndian(native.AsSpan(16, 4)));
            using var inflater = new BrotliStream(input, CompressionMode.Decompress);
            var payload = JsonNode.Parse(inflater)!.AsObject(); Assert.Equal(44, payload["FormatVersion"]!.GetValue<int>());
            payload["FormatVersion"] = 43;
            var json = System.Text.Encoding.UTF8.GetBytes(payload.ToJsonString());
            using var compressed = new MemoryStream();
            using (var deflater = new BrotliStream(compressed, CompressionLevel.Optimal, true)) deflater.Write(json);
            var forged = new byte[52 + compressed.Length]; native.AsSpan(0, 52).CopyTo(forged);
            BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(12, 4), json.Length);
            BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(16, 4), (int)compressed.Length);
            SHA256.HashData(json).CopyTo(forged, 20); compressed.ToArray().CopyTo(forged, 52);
            await File.WriteAllBytesAsync(path, forged);
            await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SnapshotVersionAndExternalColumnGuardsPreserveTheLocalDefinition()
    {
        var optic = Ready(); var snapshot = optic.ToSnapshot();
        Assert.Equal(OpticSnapshotValidator.DefaultSchemaVersion, snapshot.SchemaVersion);
        Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 12 }));
        Assert.Throws<NotSupportedException>(() => OpticalFormatCatalog.Export(optic, ".zmx"));
        foreach (var code in new[] { "POPD", "POPI", "FICP" })
        {
            var imported = OpticalFormatCatalog.Import($"MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 20\nSURF 2\n DISZ 0\n{code} 0 0 0 0 0 0 .25 2 0 0\n", ".zmx");
            Assert.True(Assert.Single(Optic.FromSnapshot(imported.ToSnapshot()).MeritFunctionOperands).CompatibilityOnly);
        }
    }

    internal static MeritOperandDefinition Row(string code, int data, int pixel = 0) => new()
    { Type = code, Target = .25, Weight = 2, ZemaxIntegerParameters = [0, 0], ZemaxDataParameters = [0, data, pixel, 0] };
    private static Optic Ready()
    { var optic = PhysicalOpticsPropagationTests.Planes(20); optic.MeritAnalysisContext = new(PhysicalOptics: new(Receiver: new())); return optic; }
    private static double Evaluate(Optic optic, MeritOperandDefinition row)
    { var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])); Assert.True(string.IsNullOrEmpty(result.Error), result.Error); return result.Value; }
}
