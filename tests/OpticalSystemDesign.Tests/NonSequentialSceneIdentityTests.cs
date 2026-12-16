using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Validation;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialSceneIdentityTests
{
    [Theory]
    [InlineData("air", "B42FCF5D3711F62D6EE178B79F474E8E604082E811A00625EC8381DD1DDB5056")]
    [InlineData("immersion", "9FA179E1FD25DB9FB921A5A7BF85B525B366F3CB6CA5760ED60FE5DD8375C995")]
    public void OriginalAndCombinedIdentitiesCheckAllNondefaultSettings(string name, string combinedHash)
    {
        var root = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation/rechecks/2026-11-01/cemented-immersion/final-controls");
        var project = StarOptProjectStore.Deserialize(EvidenceFiles.ReadAllBytes(Path.Combine(root, name + ".staropt")));
        var scene = project.NonSequentialDocument!;
        var materials = project.Configurations[0].Materials;
        using var stream = EvidenceFiles.OpenRead(Path.Combine(root, name + ".starrdb"));
        using var database = new NonSequentialRayDatabaseReader(stream);
        var combined = database.Header with { SceneHash = combinedHash };
        var current = NonSequentialRayDatabaseHeader.Create(scene, materials: materials);
        Assert.False(database.IsStale(scene, materials));
        Assert.Equal(combinedHash, combined.ComputeCurrentHash(scene, materials));
        Assert.Equal(current.SceneHash, current.ComputeCurrentHash(scene, materials));
        Assert.NotEqual(database.Header.SceneHash, current.SceneHash);
        void Changed(NonSequentialDocument other)
        {
            Assert.True(database.IsStale(other, materials));
            Assert.NotEqual(combinedHash, combined.ComputeCurrentHash(other, materials));
            Assert.NotEqual(current.SceneHash, current.ComputeCurrentHash(other, materials));
        }
        var settings = scene.TraceSettings;
        foreach (var changed in new[] { settings with { UseUnpolarizedFresnel = false },
            settings with { ApplyBulkAbsorption = false }, settings with { TraceSurfaceScattering = false } })
        {
            var other = scene.Clone();
            other.TraceSettings = changed;
            Changed(other);
        }
        var sensor = scene.Objects.Single(o => o.Parameters is DetectorRectangleParameters);
        var p = (DetectorRectangleParameters)sensor.Parameters;
        foreach (var changed in new[] { p with { AngularXMinDegrees = -75 }, p with { AngularXMaxDegrees = 75 },
            p with { AngularYMinDegrees = -65 }, p with { AngularYMaxDegrees = 65 } })
        {
            var other = scene.Clone();
            other.Replace(sensor.Id, sensor with { Parameters = changed });
            Changed(other);
        }
    }
}
