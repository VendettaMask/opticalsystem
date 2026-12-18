using System.Text.Json;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Extensions;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class ExtendedMeritPersistenceTests
{
    [Theory]
    [InlineData(14, 0)]
    [InlineData(14, 1)]
    [InlineData(14, 2)]
    [InlineData(15, 0)]
    [InlineData(15, 1)]
    [InlineData(15, 2)]
    public void MalformedMacroTablesFailValidationWithoutNullOrParserExceptions(int schema, int kind)
    {
        var snapshot = Optic.CreateCookeTriplet().ToSnapshot() with
        {
            SchemaVersion = schema,
            MeritAnalysisContext = new(ZplMacros: [kind == 0 ? null! : new(0, kind == 1 ? null! : "UNRECOGNIZED COMMAND")])
        };
        Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot));
    }
    [Theory]
    [InlineData("UDOC")]
    [InlineData("FICL")]
    [InlineData("CMFV")]
    [InlineData("OSCD")]
    [InlineData("LPTD")]
    public void NewlyConnectedNativeDefinitionsDoNotPromoteUnverifiedImportedColumns(string code)
    {
        var source = OpticalFormatCatalog.Import($"MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 20\nSURF 2\n DISZ 0\n{code} 1 1 0 0 0 0 .25 2 0 0\n", ".zmx");
        var restored = Optic.FromSnapshot(source.ToSnapshot() with { SchemaVersion = 14 });
        var row = Assert.Single(restored.MeritFunctionOperands); Assert.True(row.CompatibilityOnly); Assert.False(row.Enabled);
        Assert.Equal(383, ZemaxOperandRegistry.Descriptors.Count);
        Assert.Equal(7, ZemaxOperandRegistry.Descriptors.Count(d => d.SupportLevel == ZemaxOperandSupportLevel.CompatibilityOnly));
    }
    [Theory]
    [InlineData("FICL")]
    [InlineData("OSCD")]
    public async Task NewPhysicalRowsRemainTypedAcrossNativeSaveAndForeignRowsRemainOpaque(string code)
    {
        var optic = code == "FICL" ? SingleModeFiberCouplingTests.Relay() : Optic.CreateCookeTriplet();
        var row = code == "FICL" ? SingleModeFiberCouplingTests.Row(0) : new MeritOperandDefinition { Type = "OSCD", ZemaxIntegerParameters = [1, 0], ZemaxDataParameters = [0, 0, 0, 0] };
        optic.MeritFunctionOperands.Add(row);
        var path = Path.Combine(Path.GetTempPath(), $"physical-merit-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var saved = Assert.Single(restored.MeritFunctionOperands); Assert.Equal(code, saved.Type); Assert.False(saved.CompatibilityOnly);
            Assert.Equal(row.ZemaxDataParameters, saved.ZemaxDataParameters);
            Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(optic.ToSnapshot() with { SchemaVersion = 14 }));
            await ZplMeritOperandTests.ForgeOlderPayload(path, 48, 47); await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
        }
        finally { File.Delete(path); }
        var imported = OpticalFormatCatalog.Import($"MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 20\nSURF 2\n DISZ 0\n{code} 1 1 0 0 0 0 .25 2 0 0\n", ".zmx");
        Assert.True(Assert.Single(Optic.FromSnapshot(imported.ToSnapshot()).MeritFunctionOperands).CompatibilityOnly);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExtendedMacrosAndNativeProgramsRoundtripAndRejectOlderPayloads(bool userOperand)
    {
        var optic = Optic.CreateCookeTriplet();
        if (userOperand) optic.MeritFunctionOperands.Add(new() { Type = "UDOC", ZemaxIntegerParameters = [3, 0], ZemaxDataParameters = [0, 0, 0, 0, 0] });
        else optic.MeritAnalysisContext = new(ZplMacros: [new(3, "DECLARE a,DOUBLE,1,1\na(1)=RADI(1)\nOPTRETURN 0,a(1)")]);
        var snapshot = optic.ToSnapshot(); Assert.Equal(15, snapshot.SchemaVersion);
        Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 14 }));
        var path = Path.Combine(Path.GetTempPath(), $"native-merit-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            if (userOperand)
            {
                var row = Assert.Single(restored.MeritFunctionOperands); Assert.False(row.CompatibilityOnly); Assert.Equal("UDOC", row.Type);
            }
            else Assert.Equal(optic.MeritAnalysisContext!.ZplMacros![0].Source, Assert.Single(restored.MeritAnalysisContext!.ZplMacros!).Source);
            await ZplMeritOperandTests.ForgeOlderPayload(path, 48, 47);
            await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
            Assert.Throws<NotSupportedException>(() => OpticalFormatCatalog.Export(optic, ".zmx"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ForeignUdocRowsRemainOpaqueAndNativeProgramPathsAreNotStoredInProjects()
    {
        var imported = OpticalFormatCatalog.Import("MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 20\nSURF 2\n DISZ 0\nUDOC 3 0 1 2 3 4 .25 2 0 0\n", ".zmx");
        Assert.True(Assert.Single(imported.MeritFunctionOperands).CompatibilityOnly);
        using var app = WorkbenchApplication.Create("cooke"); var revision = app.Events.Revision;
        var binding = UserOperandProcessTests.Program();
        app.Optimization.RestoreUserOperandProgram(new(binding.Number, binding.ExecutablePath, binding.Sha256));
        Assert.Single(app.Optimization.GetUserOperandPrograms()); Assert.Equal(revision, app.Events.Revision);
        var path = Path.Combine(Path.GetTempPath(), $"local-binding-{Guid.NewGuid():N}.staropt");
        try
        {
            await app.Documents.SaveAsync(path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var native = JsonSerializer.Serialize(restored.ToSnapshot(), UserOperandProtocol.Json);
            Assert.DoesNotContain(Path.GetFileName(binding.ExecutablePath), native, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(binding.Sha256, native, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ExecutablePath", native, StringComparison.Ordinal);
        }
        finally { File.Delete(path); }
        app.Optimization.RemoveUserOperandProgram(3); Assert.Empty(app.Optimization.GetUserOperandPrograms());
    }
}
