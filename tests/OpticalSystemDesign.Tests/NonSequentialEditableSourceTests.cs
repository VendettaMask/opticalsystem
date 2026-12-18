using System.Text;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialEditableSourceTests
{
    [Fact]
    public async Task KeepsOriginalEncodingAndPickupsAcrossParameterEditAndReopen()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        const string data = "MODE NSC\r\nUNIT MM\r\nSURF 1\r\nNSOH NSC_CUSTOM 0 0 光源\r\n  NSOP 0   0 0 0 0 0\r\n  NSOV 2 0 0 0 0 0\r\n  NSOD 1   4.5 1\r\nWAVM 1 .55 1\r\n";
        foreach (var encoding in new[] { Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF8 })
            foreach (var prefix in new[] { false, true })
            {
                var bom = prefix ? encoding.GetPreamble() : [];
                var original = bom.Concat(encoding.GetBytes(data)).ToArray();
                var source = ZemaxNonSequentialReader.Parse(data, originalBytes: original).OpenDocument().ZemaxSource!;
                Assert.Throws<InvalidOperationException>(() => source.EditNumericCell(1, 1, 1));
                var changed = source.EditNumericCell(1, 7, -0.375);
                Assert.Equal(bom.Concat(encoding.GetBytes(data.Replace("   4.5 1", "   -0.375 1"))), changed.OriginalBytes());
                var path = files.Path("modified.staropt");
                await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: changed.OpenDocument()), path);
                var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!.ZemaxSource!;
                Assert.Equal(-0.375, reopened.NumericCells(1).Single(c => c.Column == 7).Value);
                Assert.Equal(changed.SourceSha256, reopened.Sha256);
            }
    }

    [Fact]
    public async Task CompoundZemaxTiltsPreserveLocalAxesAndEditableAngles()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var document = ZemaxNonSequentialReader.Parse("MODE NSC\nUNIT MM\nWAVM 1 .55 1\nSURF 1\nNSOH NSC_NULL 0 0\nNSOP 0 0 0 90 0 -90").OpenDocument();
        var obj = Assert.Single(document.Objects);
        Assert.Equal(90, obj.LocalCoordinateSystem.RotationXDegrees);
        Assert.Equal(-90, obj.LocalCoordinateSystem.RotationZDegrees);
        var path = files.Path("compound.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: document), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var dx = reopened.ToWorldDirection(obj.Id, new(1, 0, 0));
        Assert.Equal(0, dx.X, 12); Assert.Equal(0, dx.Y, 12); Assert.Equal(-1, dx.Z, 12);
    }

    [Theory]
    [InlineData(0, 1, 4, 2, 1.5, 2)] // Tapered wall.
    [InlineData(4, 2, 0, 1, 1.5, 2)] // Reversing endpoints preserves the surface.
    [InlineData(0, 1, 4, 1, 1, 2)]   // Cylinder with open ends.
    public void OpenConeUsesAnalyticWallAndPassesAnAxialRay(double z1, double r1, double z2, double r2, double expectedX, double z)
    {
        var obj = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.ConeShell) with
        {
            Parameters = new ConeShellParameters(z1, r1, z2, r2, NonSequentialSurfaceBehavior.Absorbing)
        };
        var document = new NonSequentialDocument("shell", [new("d", 587.56, 1, true)], [obj]);
        var tracer = new NonSequentialDocumentTracer();
        var materials = Optic.CreateBlank().Materials;
        var transverse = new OpticalSystemDesign.Core.Rays.RealRay(new(4, 0, z), new(-1, 0, 0), 587.56);
        var axial = new OpticalSystemDesign.Core.Rays.RealRay(new(0, 0, -1), new(0, 0, 1), 587.56);
        var segment = Assert.Single(tracer.Trace(document, materials, new(DirectRay: transverse)).Branches.Single().Segments);
        Assert.Equal(expectedX, segment.End.X, 12);
        Assert.Empty(tracer.Trace(document, materials, new(DirectRay: axial)).Branches.Single().Segments);
    }

    [Fact]
    public void IdenticalMeshesAtDifferentPosesRetainIndependentInstances()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("instances.zmx");
        File.WriteAllText(files.Path("shape.pob"), "V 1 0 0 0\nV 2 0 1 0\nV 3 1 0 0\nT 1 2 3\n");
        File.WriteAllText(path, "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nSURF 1\n" +
            "NSOH NSC_POBJ 0 0 shape.pob\nNSOP 0 0 1 0 0 0 MIRROR\nNSOD 1 1\nNSOD 2 0\n" +
            "NSOH NSC_POBJ 0 0 shape.pob\nNSOP 3 0 1 0 0 0 MIRROR\nNSOD 1 1\nNSOD 2 0\n");
        var imported = ZemaxNonSequentialReader.Read(path);
        Assert.True(imported.CanApply);
        var scene = imported.OpenDocument();
        Assert.Single(scene.MeshAssets);
        Assert.Equal(2, scene.Objects.Count);
        Assert.NotEqual(scene.Objects[0].Id, scene.Objects[1].Id);
        Assert.Equal(3, scene.Objects[1].LocalCoordinateSystem.Origin.X);
    }

    [Fact]
    public async Task ChangedPolygonScaleUsesEmbeddedResourceAfterSourceDirectoryIsGone()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("scene.zmx");
        var resource = files.Path("new.pob");
        File.WriteAllText(resource, "V 1 0 0 0\nV 2 0 1 0\nV 3 1 0 0\nT 1 2 3\n");
        File.WriteAllText(path, "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nSURF 1\nNSOH NSC_POBJ 0 0 new.pob\nNSOP 0 0 0 0 0 0 MIRROR\nNSOD 1 2\nNSOD 2 0\nNSOH NSC_CUSTOM 0 0\nNSOP 0 0 5 0 0 0\n");
        var scene = ZemaxNonSequentialReader.Read(path).OpenDocument();
        Assert.Equal(2, Assert.Single(scene.MeshAssets).BoundsMaximum.X);
        var project = files.Path("portable.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), project);
        File.Delete(resource);
        var restored = (await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
        var edited = restored.ZemaxSource!.EditNumericCell(1, 7, 3).OpenDocument();
        Assert.Equal(3, Assert.Single(edited.MeshAssets).BoundsMaximum.X);
        Assert.Equal(2, restored.ZemaxSource.Design.Objects.Count);
    }
}
