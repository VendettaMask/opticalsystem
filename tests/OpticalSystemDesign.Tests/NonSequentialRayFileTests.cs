using System.Buffers.Binary;
using System.Text;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialRayFileTests
{
    private static NonSequentialDocument Scene(SourceFileParameters parameters) =>
        new("control", [new("visible", 550, 1, true)],
            [NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceFile) with { Parameters = parameters }]);

    private static RayFileData Text(string text) => new("control.dat", Convert.ToBase64String(Encoding.UTF8.GetBytes(text)));

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(1, 25.4)]
    [InlineData(2, 10)]
    [InlineData(3, 304.8)]
    [InlineData(4, 1)]
    public void BinaryDatUsesDeclaredUnitsAndFluxWeights(int unit, double scale)
    {
        var b = new byte[208 + 56];
        void I(int i, int x) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i), x);
        I(0, 1010); I(4, 2); I(136, unit);
        float[] records = [1, 0, 0, 0, 3, 4, 1, -1, 0, 0, 0, 0, -1, 3];
        for (int i = 0; i < records.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(208 + 4 * i), records[i]);
        var doc = Scene(new(new("weighted.dat", Convert.ToBase64String(b)), PowerWatts: 8, AnalysisRayCount: 2));
        var t = new NonSequentialDocumentTracer();
        var full = t.Trace(doc, Optic.CreateBlank().Materials);
        Assert.Equal(2, full.Branches.Count);
        var ray = full.Branches[0];
        Assert.Equal(scale, ray.FinalOrigin!.Value.X, 12);
        Assert.Equal(.8, ray.FinalDirection!.Value.Z, 12);
        Assert.Equal(2, ray.FinalIntensity, 12);
        Assert.Equal(6, full.Branches[1].FinalIntensity, 12);
        var layout = t.Trace(doc, Optic.CreateBlank().Materials, new(NonSequentialTracePurpose.Layout));
        // A subset retains the full-file mean weight.
        Assert.Equal(4, Assert.Single(layout.Branches).FinalIntensity, 12);
        Assert.Throws<InvalidOperationException>(() => t.Trace(doc, Optic.CreateBlank().Materials, new(RayCountOverride: 3)));
        I(192, 2);
        Assert.Throws<InvalidDataException>(() => new RayFileData("spectral.dat", Convert.ToBase64String(b)));
    }

    [Fact]
    public void SourceFileImportResolvesAssetAppliesOnlyDeclaredArrayAndUsesActiveWavelength()
    {
        var folder = Directory.CreateTempSubdirectory();
        var name = Path.Combine(folder.FullName, "test.dat");
        try
        {
            File.WriteAllText(name, "1 4\n1 0 0 0 0 1 1\n");
            const string prescription = """
                MODE NSC
                UNIT MM X L
                FTYP 0 0 1 1 0 0 0 1
                WAVM 1 .47 1
                WAVM 2 .55 1
                PWAV 1
                SURF 1
                TYPE NONSEQCO
                NSOH NSC_SFIL 0 0 test.dat
                NSCS 6 1 0 1 0 0 0 0 -0.2 0 0 0
                NSCS 7 1 1 2 3
                NSCS 7 2 0 0
                NSOP 0 0 0 0 0 0
                NSOD 1 1
                NSOD 2 1
                NSOD 3 62.13934
                NSOD 4 0
                NSOD 5 1
                NSOD 6 0
                NSOD 7 88888
                """;
            var imported = ZemaxNonSequentialReader.Parse(prescription, assetDirectory: folder.FullName);
            Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
            File.Delete(name);
            var trace = new NonSequentialDocumentTracer().Trace(imported.Document!, Optic.CreateBlank().Materials);
            Assert.Equal(6, trace.TotalBranchCount);
            Assert.Equal(6, trace.EnergyBalance.SourcePowerWatts, 12);
            Assert.All(trace.Branches, ray =>
            {
                Assert.Equal(-.2, ray.FinalOrigin!.Value.Z, 12);
                Assert.Equal(470, ray.WavelengthNanometers, 12);
            });
            Assert.False(ZemaxNonSequentialReader.Parse(prescription, assetDirectory: folder.FullName).CanApply);
        }
        finally { File.Delete(name); folder.Delete(); }
    }

    [Fact]
    public async Task EmbeddedFileArrayPreservesActualLaunchGeometryFluxAndOrderAcrossEdits()
    {
        var file = Text("! rays\n3 4\n1 0 0 0 0 1 1\n2 0 0 0 0 1 2\n3 0 0 0 0 1 3\n");
        var scene = Scene(new(file, true, PowerWatts: 6, AnalysisRayCount: 3, PrePropagation: -.2, Columns: 2, Rows: 3, PitchX: 10, PitchY: 5));
        var item = scene.Objects[0];
        var faces = NonSequentialDisplayGeometry.LocalFaces(scene, item);
        Assert.NotEmpty(faces);
        Assert.Equal(-4, faces.SelectMany(a => a).Min(p => p.X), 12);
        Assert.Equal(8, faces.SelectMany(a => a).Max(p => p.X), 12);
        Assert.Equal(18, NonSequentialDocumentTracer.SourceRayCount(scene));
        var tracer = new NonSequentialDocumentTracer();
        var first = tracer.Trace(scene, Optic.CreateBlank().Materials);
        Assert.Equal(36, first.EnergyBalance.SourcePowerWatts, 12);
        Assert.All(first.Branches, r => Assert.Equal(-.2, r.FinalOrigin!.Value.Z, 12));
        Assert.Equal(18, first.Branches.Select(b => b.FinalOrigin).Distinct().Count());
        scene.Replace(item.Id, item with { Parameters = ((SourceFileParameters)item.Parameters) with { PowerWatts = 12 } });
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), path);
            var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
            Assert.Equal(file.ContentBase64, Assert.IsType<SourceFileParameters>(reopened.Objects[0].Parameters).Data.ContentBase64);
            var second = tracer.Trace(reopened, Optic.CreateBlank().Materials);
            Assert.Equal(first.Branches.Select(r => r.FinalOrigin), second.Branches.Select(r => r.FinalOrigin));
            Assert.Equal(first.Branches.Select(r => 2 * r.FinalIntensity), second.Branches.Select(r => r.FinalIntensity));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("1 4\n0 0 0 0 0 0 1")]
    [InlineData("1 4\n0 0 0 0 0 1 -1")]
    [InlineData("1 4\n0 0 0 0 0 1 0")]
    [InlineData("1 4\n0 0 0 0 0 1 1 .55")]
    [InlineData("2 4\n0 0 0 0 0 1 1")]
    public void MalformedOrSpectralFilesCannotBeSubstituted(string input) =>
        Assert.Throws<InvalidDataException>(() => Text(input));
}
