using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialSourcePreviewTests
{
    [Fact]
    public async Task UnsupportedPolarizedGrinArrayRetainsSourceAndDependenciesWithoutEnablingPropagation()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Geometry Creation",
            "Array Example 2-  an array of GRIN lenses.ZMX");
        var lines = File.ReadAllLines(path);
        var index = Array.FindIndex(lines, line => line.StartsWith("NSCD ", StringComparison.Ordinal));
        Assert.True(index >= 0);
        var settings = lines[index].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("0", settings[10]);
        settings[10] = "1";
        lines[index] = string.Join(' ', settings);

        var import = ZemaxNonSequentialReader.Parse(string.Join("\n", lines));
        Assert.False(import.CanApply);
        Assert.Contains(import.Diagnostics, item => item.Code == "SceneValidation" && item.Message.Contains("偏振"));
        var doc = import.OpenDocument();
        Assert.Equal(import.OriginalFileBase64, doc.ZemaxSource!.OriginalFileBase64);
        Assert.Equal(import.Objects.Count, doc.ZemaxSource.Design.Objects.Count);
        Assert.Contains(doc.Objects, o => o.Parameters is LensArrayParameters);
        Assert.Throws<NotSupportedException>(() => new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials));

        using var files = new CameraSensorFileTests.TemporaryFiles();
        var archive = files.Path("source.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), archive);
        var reopened = (await StarOptProjectStore.LoadAsync(archive)).NonSequentialDocument!;
        Assert.Equal(import.OriginalFileBase64, reopened.ZemaxSource!.OriginalFileBase64);
        Assert.Equal(doc.Objects.Select(o => o.Id), reopened.Objects.Select(o => o.Id));
        Assert.Throws<NotSupportedException>(() => new NonSequentialDocumentTracer().Trace(reopened, Optic.CreateBlank().Materials));
    }

    [Fact]
    public async Task SupportedBooleanArrayOpensInExecutableModeAndTracesAfterReopen()
    {
        var import = ZemaxNonSequentialReader.Read(NonSequentialBooleanArrayTests.Original);
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.OpenDocument();
        Assert.Equal(File.ReadAllBytes(NonSequentialBooleanArrayTests.Original), import.OriginalBytes());
        Assert.Same(import.Document, doc);
        Assert.Equal(import.Objects.Count, doc.Objects.Count);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("boolean-array.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(doc.Objects.Select(o => o.Id), reopened.Objects.Select(o => o.Id));
        foreach (var scene in new[] { doc, reopened })
        {
            Assert.Null(scene.ZemaxSource);
            var array = Assert.Single(scene.Objects.Select(o => o.Parameters).OfType<LensArrayParameters>());
            Assert.Equal(900, array.Placements.Count);
            var trace = NonSequentialBooleanArrayTests.TraceInstance(scene, 899);
            Assert.Equal(new[] { 1_000_001, 1_000_002 },
                trace.Branches.SelectMany(b => b.Segments).Where(s => s.ObjectId == array.TemplateId).Select(s => s.FaceNumber));
            Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 11);
        }
    }
}
