using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class ParaxialWorkingApertureTests(ITestOutputHelper output)
{
    private static string Controls => Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
        "validation/rechecks/2026-12-12/accuracy/optimization");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task NativeConjugatesMatchPupilAndMarginalHeights(int index)
    {
        using var control = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Controls, "native-satp.json")));
        var row = control.RootElement[index];
        var path = Path.Combine(Controls, row.GetProperty("file").GetString()!);
        Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path))));
        var optic = await new ZemaxZmxImporter().ImportFileAsync(path);
        Assert.Equal(ApertureKind.ParaxialWorkingFNumber, optic.Aperture.Kind);
        Assert.Equal(row.GetProperty("fstop").GetDouble(), optic.Aperture.Value);
        var pupil = optic.Paraxial.EstimateEntrancePupilDiameter();
        var firstOrder = optic.Paraxial.MarginalRay(.55);
        var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, 1, .55, false);
        using var trace = optic.SequentialRayTracer.Trace(bundle, TraceRequest.FullHistory());
        Assert.True(trace.TryGetSample(0, 1, out var hit));
        var errors = new Dictionary<string, double>
        {
            ["epdi"] = Math.Abs(pupil - row.GetProperty("epdi").GetDouble()),
            ["height1"] = Math.Abs(firstOrder.Heights[1][0] - row.GetProperty("height1").GetDouble()),
            ["height2"] = Math.Abs(firstOrder.Heights[2][0] - row.GetProperty("height2").GetDouble()),
            ["marginalY"] = Math.Abs(hit.Position.Y - row.GetProperty("marginalY").GetDouble())
        };
        output.WriteLine(JsonSerializer.Serialize(new { index, errors }));
        foreach (var error in errors)
            Assert.True(error.Value <= 1e-10, $"{error.Key} differs from the native ray by {error.Value:R} mm");
        Assert.Equal(pupil, MeritFunctionCatalog.Evaluate(optic, new() { Type = "EPDI" }).Value, 12);
        using var merits = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Controls, "native-fnumbers.json")));
        var reference = merits.RootElement[index];
        Assert.Equal(Path.GetFileName(path), reference.GetProperty("file").GetString());
        foreach (var code in new[] { "ISNA", "ISFN", "EPDI", "WFNO", "SFNO", "TFNO" })
        {
            var read = MeritFunctionCatalog.Evaluate(optic, new() { Type = code });
            var delta = Math.Abs(read.Value - reference.GetProperty(code).GetDouble());
            Assert.True(delta <= 1e-10, $"{code} differs from the native operand by {delta:R}. {read.Error}");
        }
        var exported = new ZemaxZmxExporter().Export(optic);
        Assert.Contains($"FNUM {optic.Aperture.Value} 1", exported);
        var reimported = new ZemaxZmxImporter().Import(exported);
        Assert.Equal(optic.Aperture.Kind, reimported.Aperture.Kind);
        Assert.Equal(pupil, reimported.Paraxial.EstimateEntrancePupilDiameter(), 10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubmergedNeutralReferencePreservesSignedPathsDirectionsAndAperture(bool batched)
    {
        using var control = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Controls, "native-reference.json")));
        using var powers = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Controls, "native-power.json")));
        var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(Controls, "paraxial-4.zmx"));
        var stop = optic.SurfaceGroup.Items[2];
        foreach (var row in control.RootElement.EnumerateArray())
        {
            var py = row.GetProperty("py").GetDouble();
            var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, py, .55, false);
            using var trace = optic.SequentialRayTracer.Trace(bundle, TraceRequest.FullHistory() with { UseBatchedBackend = batched });
            var paths = new double[4];
            foreach (var expected in row.GetProperty("samples").EnumerateArray())
            {
                var i = expected.GetProperty("i").GetInt32();
                Assert.True(trace.TryGetSample(0, i, out var hit) && !hit.Vignetted, $"Pupil {py} failed on S{i}");
                var pos = optic.SurfaceGroup.Items[i].CoordinateSystem.ToLocalPoint(hit.Position);
                paths[i] = hit.CumulativeOpticalPathLength;
                Assert.InRange(Math.Abs(pos.Y - expected.GetProperty("REAY").GetDouble()), 0, 1e-10);
                Assert.InRange(Math.Abs(pos.Z - expected.GetProperty("REAZ").GetDouble()), 0, 1e-10);
                Assert.InRange(Math.Abs(hit.Direction.Y - expected.GetProperty("REAB").GetDouble()), 0, 1e-12);
                Assert.InRange(Math.Abs(hit.Direction.Z - expected.GetProperty("REAC").GetDouble()), 0, 1e-12);
                Assert.InRange(Math.Abs(paths[i] - expected.GetProperty("OPTH").GetDouble()), 0, 1e-10);
            }
            Assert.InRange(Math.Abs(paths[2] - paths[1] - row.GetProperty("segment12").GetDouble()), 0, 1e-10);
            Assert.InRange(Math.Abs(paths[3] - paths[2] - row.GetProperty("segment23").GetDouble()), 0, 1e-10);
            Assert.True(trace.TryGetSample(0, 1, out var entry));
            Assert.True(trace.TryGetSample(0, 2, out var reference));
            Assert.True(trace.TryGetSample(0, 3, out var image));
            var k = stop.MaterialBefore.ExtinctionCoefficient(550);
            Assert.True(k > 0);
            // The stop should only partition the straight, homogeneous segment.
            var direct = HomogeneousPowerAttenuation.Evaluate(k, 550, (image.Position - entry.Position).Length);
            Assert.InRange(Math.Abs(image.Intensity / entry.Intensity - direct), 0, 1e-13);
            var actual = reference.Intensity / entry.Intensity;
            var expectedRatio = powers.RootElement.EnumerateArray().Single(x => x.GetProperty("py").GetDouble() == py)
                .GetProperty("ratio").GetDouble();
            var nativeLength = row.GetProperty("segment12").GetDouble() / stop.MaterialBefore.RefractiveIndex(550);
            Assert.InRange(Math.Abs(reference.SegmentLength - nativeLength), 0, 1e-10);
            // A separate check of the signed propagation law, isolating the
            // catalog coefficient with the independently measured 5 mm axis ray.
            var scaled = Math.Pow(powers.RootElement[0].GetProperty("ratio").GetDouble(), reference.SegmentLength / 5);
            output.WriteLine(JsonSerializer.Serialize(new { py, actual, expectedRatio, scaled, nativeLength }));
            Assert.InRange(Math.Abs(scaled - expectedRatio), 0, 1e-10);
            Assert.InRange(Math.Abs(actual - Math.Exp(-4 * Math.PI * k * nativeLength / .00055)), 0, 1e-13);
        }
        var marginal = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, 1, .55, false);
        stop.PhysicalAperture = new CircularAperture(30);
        using var blocked = optic.SequentialRayTracer.Trace(marginal, TraceRequest.FullHistory());
        Assert.True(blocked.TryGetSample(0, 2, out var clipped));
        Assert.True(clipped.Vignetted);
        Assert.InRange(Math.Abs(clipped.Position.Y - control.RootElement[4].GetProperty("samples")[1].GetProperty("REAY").GetDouble()), 0, 1e-10);
    }

    [Fact]
    public async Task ReflectingSurfaceAndNegativeThicknessDoNotCreateVirtualGain()
    {
        var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(Controls, "paraxial-4.zmx"));
        var ray = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, 0, .55, false);
        var mirror = optic.SurfaceGroup.Items[2];
        mirror.Thickness = -3;
        mirror.IsReflective = true;
        optic.SurfaceGroup.Renumber();
        Assert.False(mirror.IsNeutralVirtualReference(mirror.MaterialBefore, 550));
        var k = optic.SurfaceGroup.Items[1].MaterialAfter.ExtinctionCoefficient(550);
        using var trace = optic.SequentialRayTracer.Trace(ray, TraceRequest.FullHistory());
        Assert.True(trace.TryGetSample(0, 3, out var image) && !image.Vignetted);
        Assert.True(image.Direction.Z < 0);
        Assert.InRange(Math.Abs(image.Intensity - HomogeneousPowerAttenuation.Evaluate(k, 550, 8)), 0, 1e-13);
        Assert.Equal(HomogeneousPowerAttenuation.Evaluate(k, 550, 3), HomogeneousPowerAttenuation.Evaluate(k, 550, -3));
    }

    [Fact]
    public async Task NativeSatpAndAperRowsResolveEachConfigurationIndependently()
    {
        using var reference = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Controls, "native-satp-mce.json")));
        var path = Path.Combine(Controls, "satp-mce.zmx");
        Assert.Equal(reference.RootElement.GetProperty("sha256").GetString(),
            Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(path))));
        var imported = new ZemaxZmxImporter().ImportConfigurationSet(await File.ReadAllTextAsync(path));
        var row = Assert.Single(imported.OperandRows!, r => r.Kind == MultiConfigurationOperandKind.ApertureType);
        Assert.Equal(2, imported.Configurations.Count);
        Assert.Equal(1, row.Read(imported.Configurations[0]));
        Assert.Equal(4, row.Read(imported.Configurations[1]));
        for (var i = 0; i < imported.Configurations.Count; i++)
        {
            var optic = imported.Configurations[i];
            var expected = reference.RootElement.GetProperty("configurations")[i];
            Assert.Equal(expected.GetProperty("value").GetDouble(), optic.Aperture.Value);
            Assert.Equal(expected.GetProperty("epdi").GetDouble(), optic.Paraxial.EstimateEntrancePupilDiameter(), 10);
        }
    }

    [Fact]
    public async Task ConfigurationEditingAndReopenPreserveConjugateAndVersions()
    {
        using var app = WorkbenchApplication.Create("cooke");
        await app.Documents.OpenAsync(Path.Combine(Controls, "paraxial-1.zmx"));
        var settings = app.Prescription.GetSystemSettings();
        Assert.Equal("近轴工作 F 数", settings.ApertureKind);
        app.Prescription.UpdateSystemSettings(settings with { ApertureKind = "像方 F 数" });
        app.MultiConfiguration.Add();
        app.MultiConfiguration.ReplaceOperandRows([new(MultiConfigurationParameterKind.ApertureType, 0)], app.Events.Revision);
        app.MultiConfiguration.SetOperandValue(1, 1, 4, app.Events.Revision);
        Assert.True(app.Documents.Undo());
        Assert.Equal(1, app.MultiConfiguration.GetOperandRows().Single().Values[1]);
        Assert.True(app.Documents.Redo());
        Assert.Equal(4, app.MultiConfiguration.GetOperandRows().Single().Values[1]);
        var target = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.staropt");
        try
        {
            await app.Documents.SaveAsync(target);
            NonSequentialGaussianScatteringTests.RejectDowngrade(target, 67);
            var saved = await StarOptProjectStore.LoadAsync(target);
            var binding = Assert.Single(saved.OperandRows!);
            var first = saved.Configurations[0];
            var second = saved.Configurations[1];
            Assert.Equal(1, binding.Read(first));
            Assert.Equal(4, binding.Read(second));
            Assert.Equal(15, first.ToSnapshot().SchemaVersion);
            var snapshot = second.ToSnapshot();
            Assert.Equal(17, snapshot.SchemaVersion);
            Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 16 }));
            Assert.Equal(13.356561601888714, first.Paraxial.EstimateEntrancePupilDiameter(), 10);
            Assert.Equal(18.00099057216406, second.Paraxial.EstimateEntrancePupilDiameter(), 10);
            second.SurfaceGroup.Items[0].Thickness = 100;
            second.SurfaceGroup.Renumber();
            Assert.Equal(27.597300183388338, second.Paraxial.EstimateEntrancePupilDiameter(), 10);
            Assert.Equal(5, MultiConfigurationOperand.ApertureCode(ApertureKind.ObjectConeAngle));
        }
        finally { File.Delete(target); }
    }

    [Fact]
    public void FalseOrUndefinedInputsCannotFallBackToAnUnrelatedDiameter()
    {
        var optic = Optic.CreateBlank();
        optic.Aperture.Kind = ApertureKind.ParaxialWorkingFNumber;
        optic.Aperture.Value = 4;
        optic.SurfaceGroup.Items[0].Thickness = double.PositiveInfinity;
        Assert.Throws<InvalidOperationException>(() => optic.Paraxial.EstimateEntrancePupilDiameter());
        var input = MultiConfigurationSystemOperandTests.ImportText.Replace("ENPD 5", "FNUM 4 2");
        Assert.Throws<NotSupportedException>(() => new ZemaxZmxImporter().ImportConfigurationSet(input));
    }
}
