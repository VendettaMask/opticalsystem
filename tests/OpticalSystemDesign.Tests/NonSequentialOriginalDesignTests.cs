using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialOriginalDesignTests
{
    private static string Source(string suffix) => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath == "LightningTrace/Lightning Trace " + suffix + ".ZMX").FilePath;

    [Theory]
    [InlineData("Demonstration 2", 59, 13, 1000000, true)]
    [InlineData("Optimization Demonstration", 7, 3, 10000000, false)]
    public async Task OrdinarySceneRetainsOriginalConstraintsAfterEditingAndReopening(
        string suffix, int meritRows, int objectCount, int rays, bool coatings)
    {
        var path = Source(suffix);
        var read = ZemaxNonSequentialReader.Read(path);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        Assert.Contains(read.Diagnostics, d => !d.Blocking && d.Code == "ArchivedMeritFunction");
        Assert.Equal(coatings, read.Diagnostics.Any(d => !d.Blocking && d.Code == "DormantAntiReflection"));
        Assert.Equal(rays, NonSequentialDocumentTracer.SourceRayCount(read.Document!));
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(path);
        var scene = app.NonSequential.GetDocument();
        Assert.Null(scene.ZemaxSource);
        Assert.Equal(meritRows, scene.OriginalDesign!.MeritFunction.Count);
        Assert.Equal(objectCount, scene.Objects.Count);
        await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        var layout = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.NotEmpty(layout.ThreeDimensional!.Rays);
        foreach (var item in scene.Objects.Where(o => o.Parameters is not Dto.SourceParameters))
            Assert.Contains(layout.ThreeDimensional.Surfaces, s => s.SurfaceNumber == item.ObjectNumber && s.Faces.Count > 0);
        var detector = scene.Objects.Last();
        var p = Assert.IsType<Dto.DetectorRectangleParameters>(detector.Parameters);
        var edited = p with { WidthMillimeters = p.WidthMillimeters * .9 };
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(detector) with { Parameters = edited });
        Assert.True(app.Documents.Undo());
        Assert.Equal(p, app.NonSequential.GetDocument().Objects.Last().Parameters);
        Assert.True(app.Documents.Redo());
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var saved = files.Path("archive.staropt");
        await app.Documents.SaveAsync(saved);
        var loaded = (await StarOptProjectStore.LoadAsync(saved)).NonSequentialDocument!;
        Assert.Equal(edited.WidthMillimeters, Assert.IsType<DetectorRectangleParameters>(loaded.FindObject(detector.Id).Parameters).WidthMillimeters);
        Assert.Equal(rays, NonSequentialDocumentTracer.SourceRayCount(loaded));
        var archive = loaded.Clone().OriginalDesign!;
        Assert.Equal(meritRows, archive.MeritFunction.Count);
        Assert.Equal(coatings, archive.HasDormantCoatings);
        Assert.Equal(read.SourceSha256, archive.Sha256);
        var export = files.Path("export.zmx");
        await archive.ExportOriginalAsync(export);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(export));
        NonSequentialGaussianScatteringTests.RejectDowngrade(saved, 76);
    }

    [Fact]
    public void ALocalFilmCatalogueDoesNotActivateArchivedGeometricCoatings()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var file = files.Path("scene.ZMX");
        var original = Source("Demonstration 2");
        File.Copy(original, file);
        File.Copy(Path.Combine(Path.GetDirectoryName(original)!, "..", "Objects", "Bitmaps", "barchart.BMP"),
            files.Path("BARCHART.BMP"));
        File.WriteAllText(files.Path("COATING.DAT"), """
            MATE MGF2
            .4 1.38 0
            .8 1.37 0
            COAT AR
            MGF2 .25
            """);
        var result = ZemaxNonSequentialReader.Read(file);
        Assert.True(result.CanApply, string.Join("\n", result.Diagnostics));
        var document = result.OpenDocument();
        Assert.True(document.OriginalDesign!.HasDormantCoatings);
        Assert.False(document.TraceSettings.UsePolarization);
        Assert.DoesNotContain(document.Objects, o => o.Parameters is StandardLensParameters { LayeredCoating: not null });
        document.Validate();
    }

    [Fact]
    public void ActiveCoatingsAndUnrecognizedOperandsStayBlocked()
    {
        var path = Source("Demonstration 2");
        var read = ZemaxNonSequentialReader.Read(path);
        var original = ZemaxZmxReader.Decode(read.OriginalBytes());
        var nscd = read.Records.Single(r => r.Keyword == "NSCD");
        var polarized = nscd.Values.ToArray();
        polarized[9] = "1";
        foreach (var changed in new[] {
            original.Replace("TRAC ", "UNKNOWN "), original.Replace("DMFS ", "DMFS 0 "),
            original.Replace("ENVD 20 1 1", "ENVD 21 1 1"), original.Replace("NSCS 1 1 AR", "NSCS 1 1 OTHER"),
            original.Replace(nscd.Original, "NSCD " + string.Join(" ", polarized)) })
        {
            Assert.NotEqual(original, changed);
            Assert.False(ZemaxNonSequentialReader.Parse(changed, "renamed.zmx", Path.GetDirectoryName(path)).CanApply);
        }
        var doc = read.Document!.Clone();
        var tracer = new NonSequentialDocumentTracer();
        var materials = Optic.CreateBlank().Materials;
        var settings = doc.TraceSettings;
        foreach (var entry in new[] { settings with { UsePolarization = true }, settings with { SplitFresnelRays = true },
            settings with { CoherentDetection = true }, settings with { UseUnpolarizedFresnel = true },
            settings with { TraceSurfaceScattering = true } })
        {
            doc.TraceSettings = entry;
            Assert.Throws<NotSupportedException>(doc.Validate);
        }
        doc.TraceSettings = settings;
        Assert.Throws<NotSupportedException>(() => tracer.Trace(doc, materials, new(SplitFresnelRays: true)));
        Assert.Throws<NotSupportedException>(() => tracer.Trace(doc, materials, new(SplittingMode: NonSequentialSplittingMode.SimpleStochastic)));
        var archive = doc.OriginalDesign!;
        Assert.Throws<InvalidDataException>(() => new ZemaxNscOriginalDesign(archive.FileName, archive.OriginalFileBase64, new string('0', 64)));
    }
}
