using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class ZplMeritOperandTests
{
    [Fact]
    public void OnlyDataZeroExecutesAndAllSixPassValuesAreIndependentNumbers()
    {
        var optic = Ready("OPTRETURN 0, PVHX()+PVHY()+PVPX()+PVPY()+PVEX()+PVEY()\nOPTRETURN 1, RADI(1)");
        var first = Row(0); first.ZemaxDataParameters = [1, 2, 3, 4, 5, 6];
        var second = Row(1); second.ZemaxDataParameters = [9, 9, 9, 9, 9, 9];
        var values = MeritFunctionCatalog.EvaluateAll(optic, [first, second]);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        Assert.Equal(21, values[0].Value); Assert.Equal(50, values[1].Value);
        Assert.Equal(2 * Math.Pow(21 - .25, 2), values[0].Contribution);
        Assert.NotEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [second])).Error);
        optic.SurfaceGroup.Items[1].Radius = 55;
        Assert.Equal(55, MeritFunctionCatalog.EvaluateAll(optic, [first, second])[1].Value);
    }

    [Fact]
    public void ReturnArrayBelongsToTheLensAndDoesNotCrossCandidateOrConfigurationBoundaries()
    {
        var optic = Ready("OPTRETURN 0, 1\nOPTRETURN 2, RADI(1)");
        optic.MeritAnalysisContext = optic.MeritAnalysisContext! with { ZplMacros = [new(3, "OPTRETURN 0, 1\nOPTRETURN 2, RADI(1)"), new(4, "OPTRETURN 0, 7")] };
        var alternate = Row(0); alternate.ZemaxIntegerParameters[0] = 4;
        var result = MeritFunctionCatalog.EvaluateAll(optic, [Row(0), alternate, Row(2)]);
        Assert.Equal(7, result[1].Value); Assert.Equal(50, result[2].Value);
        var readOnly = Row(2); readOnly.ZemaxIntegerParameters[0] = 99;
        Assert.Equal(50, MeritFunctionCatalog.EvaluateAll(optic, [Row(0), readOnly])[1].Value);
        var other = Optic.FromSnapshot(optic.ToSnapshot()); other.SurfaceGroup.Items[1].Radius = 75;
        var change = new MeritOperandDefinition { Type = "CONF", ZemaxIntegerParameters = [2, 0] };
        result = MeritFunctionCatalog.EvaluateAll(new MeritConfigurationContext([optic, other]), [Row(0), change, Row(2), Row(0), Row(2)]);
        Assert.NotEmpty(result[2].Error); Assert.Equal(75, result[4].Value); Assert.Equal(50, optic.SurfaceGroup.Items[1].Radius);
    }

    [Fact]
    public void FailedInvocationDoesNotPublishItsPartialReturnSlots()
    {
        var optic = Ready("OPTRETURN 0, 10\nOPTRETURN 1, 20\nOPTRETURN 2, 1/0");
        var values = MeritFunctionCatalog.EvaluateAll(optic, [Row(0), Row(1)]);
        Assert.All(values, value => Assert.NotEmpty(value.Error));
        optic.MeritAnalysisContext = new(ZplMacros: [new(3, "OPTRETURN 1, 5")]);
        Assert.NotEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row(0)])).Error);
    }

    [Fact]
    public void MacroCoreQueryDrivesFormalDampedLeastSquares()
    {
        var optic = Ready("power = OCOD(\"EFFL\")\nOPTRETURN 0, OPEV(power,0,1,0,0,0,0)");
        optic.SurfaceGroup.Items[1].RadiusVariable = true;
        var row = Row(0); row.Target = 60; row.Weight = 1; optic.MeritFunctionOperands.Add(row);
        var runtime = new WorkbenchRuntime(optic); var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 45);
        Assert.True(result.FinalMerit < result.InitialMerit); Assert.InRange(result.FinalMerit, 0, 1e-8);
        var value = MeritFunctionCatalog.Evaluate(runtime.CurrentOptic, new() { Type = "EFFL", ZemaxIntegerParameters = [0, 1] });
        Assert.Equal(60, value.Value, 3);
    }

    [Fact]
    public async Task NormalMacroServiceIsAtomicUndoablePortableAndKeepsImportedRowsReadOnly()
    {
        using var app = WorkbenchApplication.Create("cooke"); var original = app.Events.Revision;
        const string source = "OPTRETURN 0, RADI(1)\nOPTRETURN 1, PVHX()";
        app.Optimization.SaveMeritMacro(3, source); Assert.True(app.Events.Revision > original);
        var revision = app.Events.Revision; app.Optimization.SaveMeritMacro(3, source); Assert.Equal(revision, app.Events.Revision);
        Assert.Throws<ArgumentException>(() => app.Optimization.SaveMeritMacro(3, "DELETE 1")); Assert.Equal(revision, app.Events.Revision);
        Assert.True(app.Documents.Undo()); Assert.Empty(app.Optimization.GetMeritMacros()); Assert.True(app.Documents.Redo());
        Assert.Equal(source, Assert.Single(app.Optimization.GetMeritMacros()).Source);
        var path = Path.Combine(Path.GetTempPath(), $"zpl-native-{Guid.NewGuid():N}.staropt");
        try
        {
            await app.Documents.SaveAsync(path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            Assert.Equal(source, Assert.Single(restored.MeritAnalysisContext!.ZplMacros!).Source);
            Assert.True(string.IsNullOrEmpty(MeritFunctionCatalog.Evaluate(restored, Row(0)).Error));
            Assert.Throws<NotSupportedException>(() => OpticalFormatCatalog.Export(restored, ".zmx"));
            var snapshot = restored.ToSnapshot(); Assert.Equal(15, snapshot.SchemaVersion);
            Assert.Single(Optic.FromSnapshot(snapshot with { SchemaVersion = 14 }).MeritAnalysisContext!.ZplMacros!);
            Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 13 }));
            await ForgeOlderPayload(path); await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
        }
        finally { File.Delete(path); }
        var imported = OpticalFormatCatalog.Import("MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 20\nSURF 2\n DISZ 0\nZPLM 3 0 1 2 3 4 .25 2 0 0\n", ".zmx");
        imported.MeritAnalysisContext = new(ZplMacros: [new(3, source)]);
        Assert.True(Assert.Single(Optic.FromSnapshot(imported.ToSnapshot()).MeritFunctionOperands).CompatibilityOnly);
        app.Optimization.RemoveMeritMacro(3); Assert.Empty(app.Optimization.GetMeritMacros()); Assert.True(app.Documents.Undo());
        Assert.Single(app.Optimization.GetMeritMacros());
        var type = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == "ZPLM");
        Assert.False(type.CompatibilityOnly); Assert.Equal(8, type.Parameters!.Count);
    }

    [Fact]
    public async Task SavingAndRemovingMacrosUpdatesEveryConfigurationWithoutDroppingOtherInputs()
    {
        var first = Optic.CreateCookeTriplet(); var second = first.Clone();
        first.MeritAnalysisContext = new(PhysicalOptics: new()); second.MeritAnalysisContext = new(PhysicalOptics: new());
        var path = Path.Combine(Path.GetTempPath(), $"zpl-multi-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([first, second], 0), path);
            using var app = WorkbenchApplication.Create("cooke"); await app.Documents.OpenAsync(path);
            app.Optimization.SaveMeritMacro(3, "OPTRETURN 0, RADI(1)"); await app.Documents.SaveAsync(path);
            var restored = await StarOptProjectStore.LoadAsync(path);
            Assert.All(restored.Configurations, optic => { Assert.Single(optic.MeritAnalysisContext!.ZplMacros!); Assert.NotNull(optic.MeritAnalysisContext.PhysicalOptics); });
            app.Optimization.RemoveMeritMacro(3); await app.Documents.SaveAsync(path);
            Assert.All((await StarOptProjectStore.LoadAsync(path)).Configurations, optic =>
            { Assert.Null(optic.MeritAnalysisContext!.ZplMacros); Assert.NotNull(optic.MeritAnalysisContext.PhysicalOptics); });
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MacroTablesFreezeTheirSourceListAndRejectDuplicateOrInvalidEntries()
    {
        var optic = Ready("OPTRETURN 0, 1"); var list = new List<SavedMeritMacro> { new(3, "OPTRETURN 0, 2") };
        optic.MeritAnalysisContext = new(ZplMacros: list); list.Clear(); Assert.Single(optic.MeritAnalysisContext.ZplMacros!);
        Assert.Throws<ArgumentException>(() => optic.MeritAnalysisContext = new(ZplMacros: [new(3, "OPTRETURN 0,1"), new(3, "OPTRETURN 0,2")]));
        Assert.Throws<ArgumentException>(() => optic.MeritAnalysisContext = new(ZplMacros: [new(100, "OPTRETURN 0,1")]));
        Assert.Throws<ArgumentException>(() => optic.MeritAnalysisContext = new(ZplMacros: [new(3, "")]));
        Assert.Single(optic.MeritAnalysisContext.ZplMacros!);
    }

    internal static MeritOperandDefinition Row(int data) => new() { Type = "ZPLM", Target = .25, Weight = 2, ZemaxIntegerParameters = [3, data], ZemaxDataParameters = [0, 0, 0, 0, 0, 0] };
    private static Optic Ready(string source)
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = double.PositiveInfinity },
            new() { Radius = 50, IsStop = true, SemiDiameter = 5, Thickness = 5, MaterialAfter = new ConstantIndexMaterial("Lens", 1.5) },
            new() { Radius = -50, SemiDiameter = 5, Thickness = 50 }, new() { SemiDiameter = 100 }]);
        optic.SurfaceGroup.SynchronizeFollowingMedia(1); optic.MeritAnalysisContext = new(ZplMacros: [new(3, source)]); return optic;
    }
    internal static async Task ForgeOlderPayload(string path, int expectedVersion = 46, int olderVersion = 45)
    {
        var native = await File.ReadAllBytesAsync(path);
        using var input = new MemoryStream(native, 52, BinaryPrimitives.ReadInt32LittleEndian(native.AsSpan(16, 4)));
        using var inflater = new BrotliStream(input, CompressionMode.Decompress); var payload = JsonNode.Parse(inflater)!;
        Assert.Equal(expectedVersion, payload["FormatVersion"]!.GetValue<int>()); payload["FormatVersion"] = olderVersion;
        var json = System.Text.Encoding.UTF8.GetBytes(payload.ToJsonString()); using var compressed = new MemoryStream();
        using (var deflater = new BrotliStream(compressed, CompressionLevel.Optimal, true)) deflater.Write(json);
        var forged = new byte[52 + compressed.Length]; native.AsSpan(0, 52).CopyTo(forged);
        BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(12, 4), json.Length); BinaryPrimitives.WriteInt32LittleEndian(forged.AsSpan(16, 4), (int)compressed.Length);
        SHA256.HashData(json).CopyTo(forged, 20); compressed.ToArray().CopyTo(forged, 52); await File.WriteAllBytesAsync(path, forged);
    }
}
