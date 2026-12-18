using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class ExtendedSourceOperandTests
{
    [Theory]
    [InlineData(1, 500, .1963495408, 797.88456)]
    [InlineData(2, 1000, .5, 1000)]
    [InlineData(3, 1000, .5, 1000)]
    [InlineData(4, 500, .25, 707.10678)]
    public void ActualSquareSourceMatchesAnalyticalFractionsAndDistances(int type, double distance, double fraction, double median)
    {
        var optic = Relay();
        optic.MeritAnalysisContext = new(new(FieldSize: 2, SourceSampling: 3, RayCount: 12000, Reference: "vertex"));
        var rows = new[] { Row("XENF", type, distance), Row("XENC", type, .5) };
        var results = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(results, result => Assert.True(string.IsNullOrEmpty(result.Error), result.Error));
        Assert.InRange(Math.Abs(results[0].Value - fraction), 0, .012);
        Assert.InRange(Math.Abs(results[1].Value - median), 0, 18);
        Assert.Equal(2 * Math.Pow(results[0].Value - .25, 2), results[0].Contribution, 12);
        // Repeated mixed rows reuse the same physical integration without moving its knots.
        var repeated = MeritFunctionCatalog.EvaluateAll(optic, rows.Concat(rows.Select(row => row.Clone())).ToArray());
        Assert.Equal(repeated[0].Value, repeated[2].Value);
        Assert.Equal(repeated[1].Value, repeated[3].Value);
    }

    [Theory]
    [InlineData("XENC", 5, .5, 0)]
    [InlineData("XENC", 1, 1, 0)]
    [InlineData("XENC", 1, 0, 0)]
    [InlineData("XENC", 1, .8, 10)]
    [InlineData("XENF", 2, -1, 0)]
    [InlineData("XENF", 2, 1000, 100)]
    public void InvalidFractionsModesAndOutOfWindowRequestsRemainErrors(string code, int type, double value, double maximum)
    {
        var optic = Relay(); optic.MeritAnalysisContext = new(new(FieldSize: 2, RayCount: 1000));
        var row = Row(code, type, value); row.ZemaxDataParameters[1] = maximum;
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
    }

    [Fact]
    public void MissingContextAfocalAndInvalidSavedFieldNeverFallBackToAPointSource()
    {
        var optic = Relay(); var row = Row("XENF", 1, 500);
        Assert.Contains("Save", Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error);
        optic.MeritAnalysisContext = new(new(FieldSize: 2, RayCount: 1000));
        optic.ImageSpaceAfocal = true;
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        optic.ImageSpaceAfocal = false;
        optic.MeritAnalysisContext = new(new(FieldNumber: 99));
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
    }

    [Fact]
    public async Task AnalysisSettingsFreezeSourcePixelsUndoAndReopenWithoutTheExternalFile()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.MultiConfiguration.Add();
        app.Optimization.SetMeritFunction([new(1, false, "XENF", 1, 0, 1, 0, 0, 0, 0, .25, 2, 0, 0, "",
            CompatibilityOnly: true, ZemaxInt1: 1, ZemaxInt2: 1, ZemaxData1: 10, ZemaxData2: 0, ZemaxData3: 0, ZemaxData4: 0)]);
        var directory = Path.Combine(Path.GetTempPath(), "extended-operand-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var ima = Path.Combine(directory, "source.ima");
        var project = Path.Combine(directory, "frozen.staropt");
        await File.WriteAllTextAsync(ima, "2\n13\n57\n");
        try
        {
            var settings = new Dictionary<string, string>
            {
                ["SourceFile"] = ima,
                ["FieldSize"] = ".1",
                ["NumRays"] = "1000",
                ["SourceSampling"] = "1",
                ["Reference"] = "vertex"
            };
            app.Analyses.SaveMeritAnalysisSettings("Extended Source Encircled Energy", settings);
            Assert.False(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
            var revision = app.Events.Revision;
            app.Analyses.SaveMeritAnalysisSettings("Extended Source Encircled Energy", settings);
            Assert.Equal(revision, app.Events.Revision);
            Assert.Throws<ArgumentException>(() => app.Analyses.SaveMeritAnalysisSettings("Extended Source Encircled Energy",
                settings.Concat(new[] { new KeyValuePair<string, string>("FieldNumber", "99") }).ToDictionary(pair => pair.Key, pair => pair.Value)));
            Assert.Equal(revision, app.Events.Revision);
            Assert.True(app.Documents.Undo());
            Assert.True(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
            Assert.True(app.Documents.Redo());
            await app.Documents.SaveAsync(project);
            File.Delete(ima);
            var restored = await StarOptProjectStore.LoadAsync(project);
            Assert.All(restored.Configurations, optic => Assert.Equal(new double[] { 1, 3, 5, 7 },
                optic.MeritAnalysisContext!.ExtendedSourceEnergy!.SourceImage!.Values));
            var optic = restored.Configurations[0];
            Assert.False(Assert.Single(optic.MeritFunctionOperands).CompatibilityOnly);
            var value = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("XENF", 1, 10)]));
            Assert.True(string.IsNullOrEmpty(value.Error), value.Error);
            var snapshot = optic.ToSnapshot();
            Assert.Equal(OpticSnapshotValidator.DefaultSchemaVersion, snapshot.SchemaVersion);
            Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 11 }));
            await ForgeOlderPayload(project);
            await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(project));
        }
        finally
        {
            foreach (var path in new[] { ima, project }) if (File.Exists(path)) File.Delete(path);
            Directory.Delete(directory);
        }
    }

    [Fact]
    public void ContextSourceWeightsAreFrozenAndAffectPhysicalEnergy()
    {
        var values = new[] { 1d, 0d };
        var source = new ExtendedSourceImage(2, 1, values);
        values[0] = 0; values[1] = 1;
        var optic = Relay();
        optic.MeritAnalysisContext = new(new(FieldSize: 2, SourceSampling: 3, RayCount: 12000, Reference: "centroid", SourceImage: source));
        var narrow = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("XENC", 2, .5)]));
        optic.MeritAnalysisContext = new(new(FieldSize: 2, SourceSampling: 3, RayCount: 12000, Reference: "centroid"));
        var wide = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("XENC", 2, .5)]));
        Assert.InRange(narrow.Value, 480, 520); Assert.InRange(wide.Value, 980, 1020);
    }

    [Fact]
    public void SourceImportRemainsReadOnlyUntilActualAnalysisInputsAreSupplied()
    {
        var optic = OpticalSystemDesign.Core.FileIO.OpticalFormatCatalog.Import("""
            MODE SEQ
            ENPD 2
            WAVM 1 .55 1
            SURF 0
              DISZ 20
            SURF 1
              STOP
              DISZ 20
            SURF 2
              DISZ 0
            XENC 1 1 .5 0 0 0 .25 2 0 0
            """, ".zmx");
        var row = Assert.Single(Optic.FromSnapshot(optic.ToSnapshot()).MeritFunctionOperands);
        Assert.True(row.CompatibilityOnly); Assert.False(row.Enabled);
        using var app = WorkbenchApplication.Create("cooke");
        var descriptor = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == "XENC");
        Assert.False(descriptor.CompatibilityOnly); Assert.Equal(6, descriptor.Parameters!.Count);
    }

    private static MeritOperandDefinition Row(string code, int type, double value) => new()
    { Type = code, Weight = 2, Target = .25, ZemaxIntegerParameters = [type, 1], ZemaxDataParameters = [value, 0, 0, 0] };

    private static Optic Relay()
    {
        var optic = new Optic { FieldDefinition = FieldDefinitionKind.ObjectHeight };
        optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = 20 },
            new() { IsStop = true, SemiDiameter = 1, Thickness = 20, InteractionModel = new ParaxialLensInteractionModel(.1, .1) },
            new() { Thickness = 0, SemiDiameter = 10 }]);
        return optic;
    }

    private static async Task ForgeOlderPayload(string path)
    {
        var native = await File.ReadAllBytesAsync(path);
        using var input = new MemoryStream(native, 52, BinaryPrimitives.ReadInt32LittleEndian(native.AsSpan(16, 4)));
        using var inflater = new BrotliStream(input, CompressionMode.Decompress);
        var payload = JsonNode.Parse(inflater)!;
        Assert.Equal(40, payload["FormatVersion"]!.GetValue<int>());
        payload["FormatVersion"] = 39;
        var json = System.Text.Encoding.UTF8.GetBytes(payload.ToJsonString());
        using var compressed = new MemoryStream();
        using (var deflater = new BrotliStream(compressed, CompressionLevel.Optimal, true)) deflater.Write(json);
        var forged = new byte[52 + compressed.Length]; native.AsSpan(0, 52).CopyTo(forged);
        BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(12, 4), json.Length);
        BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(16, 4), (int)compressed.Length);
        SHA256.HashData(json).CopyTo(forged, 20); compressed.ToArray().CopyTo(forged, 52);
        await File.WriteAllBytesAsync(path, forged);
    }
}
