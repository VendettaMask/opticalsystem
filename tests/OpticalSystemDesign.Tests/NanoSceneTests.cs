using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoSceneTests
{
    [Fact]
    public void FiniteArrayUsesCentredPhysicalCoordinatesAndRejectsOverlaps()
    {
        var scene = NanoScene.Example.Validate();
        var obj = Assert.Single(scene.Structures);
        Assert.Equal(-900, obj.CenterX(0)); Assert.Equal(900, obj.CenterY(6));
        var even = scene.Replace(0, obj with { CountX = 4, X = 10, PitchX = 400 });
        Assert.Equal(-590, even.Structures[0].CenterX(0));
        Assert.Equal(610, even.Structures[0].CenterX(3));
        Assert.Throws<InvalidDataException>(() => scene.Replace(0, obj with { Radius = 151 }));
        Assert.Throws<InvalidDataException>(() => scene.Replace(0, obj with { CountY = -1 }));
        Assert.Throws<InvalidDataException>(() => scene.Replace(0, obj with { CountX = 100, CountY = 100 }));
        Assert.Throws<InvalidDataException>(() => (scene with { MeshStep = double.NaN }).Validate());
        Assert.Same(obj, scene.Structures[0]);
    }

    [Fact]
    public async Task GeometryRoundTripExcludesPreviewAndRejectsForeignDocuments()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("custom.micro.json");
        var scene = NanoScene.Example with
        {
            Structures = [NanoStructure.Pillars, NanoStructure.Pillars with
                { Shape = NanoShape.Box, Material = NanoMaterial.SiliconNitride, X = 1600, Name = "Box" }],
            Thickness = 610, MeshStep = 4, MonitorZ = 1200
        };
        await NanoSceneFile.SaveAsync(path, scene);
        var loaded = await NanoSceneFile.LoadAsync(path);
        Assert.Equal(scene.Structures, loaded.Structures);
        Assert.Equal(scene, loaded with { Structures = scene.Structures });
        Assert.DoesNotContain("Transmission", await File.ReadAllTextAsync(path));
        if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } output)
            await NanoSceneFile.SaveAsync(Path.Combine(output, "array.micro.json"), NanoScene.Example);
        await GratingFiles.SaveAsync(path, new());
        await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
        await File.WriteAllTextAsync(path, """{"Format":"micro-optics-scene-v1","Scene":{}}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
    }
}
