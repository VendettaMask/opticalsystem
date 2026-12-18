using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialSharedRingTests(ITestOutputHelper output)
{
    private static NonSequentialDocument Pair(double radius, bool shared)
    {
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { Enabled = false, Parameters = new StandardLensParameters(3, -3, 0, 0, 1, 1, "N-BK7") };
        var ring = new NonSequentialObjectDefinition(Guid.NewGuid(), "ring", NonSequentialObjectKind.LensArray, true, true,
            CoordinateSystem.Global, null, null, new LensArrayParameters(lens.Id, 2, 1, 1, default,
                new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default, ring: new(0, radius, 17, 0, 0, 360, 0) { SharedLensMedium = shared }));
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 100)), Parameters = new DetectorRectangleParameters(200, 200, 11, 11) };
        return new NonSequentialDocument("ring pair", [new("green", 550, 1, true)], [lens, ring, detector],
            // Same settings as rings.py and the ZMX reader when UsePolarization is off.
            traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false, ApplyBulkAbsorption = false });
    }

    [Fact]
    public void PositiveClearanceAndUncertifiedCasesKeepTheirOriginalGate()
    {
        foreach (var mode in new[] { false, true })
        {
            Assert.Throws<NotSupportedException>(() => Pair(1 + 4.9e-8, mode));
            Assert.Throws<NotSupportedException>(() => Pair(1 - 4.9e-8, mode));
            Assert.Throws<NotSupportedException>(() => Pair(0, mode));
            Pair(1 + 5.1e-8, mode);
        }
        Assert.Throws<NotSupportedException>(() => Pair(1, false));
        Assert.Throws<NotSupportedException>(() => Pair(.8, false));
        Pair(1, true);
        Pair(.8, true);
    }

    [Fact]
    public void AllIndependentNativeRingRaysRetainInternalCrossingsAndOpticalPaths()
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation/rechecks/2026-12-12/accuracy/arrays/native-ring-rays.json")));
        Assert.Equal(30, reference.RootElement.GetArrayLength());
        var materials = Optic.CreateBlank().Materials;
        double position = 0, direction = 0, path = 0, power = 0;
        foreach (var entry in reference.RootElement.EnumerateArray())
        {
            var radius = entry.GetProperty("radius").GetDouble();
            var doc = Pair(radius, true);
            var native = entry.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().ToArray();
            static Vector3D V(JsonElement n, string x, string y, string z) => new(n.GetProperty(x).GetDouble(), n.GetProperty(y).GetDouble(), n.GetProperty(z).GetDouble());
            var trace = new NonSequentialDocumentTracer().Trace(doc, materials, new(DirectRay: new(V(native[0], "x", "y", "z"), V(native[0], "l", "m", "n"), 550)));
            var branch = Assert.Single(trace.Branches);
            var actual = branch.Segments;
            var escaped = native[^1].GetProperty("hitObj").GetInt32() == 0;
            output.WriteLine(entry.GetProperty("status").GetProperty("savedFile").GetString()!);
            Assert.Equal(native.Length - (escaped ? 2 : 1), actual.Count);
            double cumulative = 0;
            for (var i = 0; i < actual.Count; i++)
            {
                var segment = actual[i]; var row = native[i + 1];
                cumulative += row.GetProperty("pathLength").GetDouble() * row.GetProperty("index").GetDouble();
                position = Math.Max(position, (segment.End - V(row, "x", "y", "z")).Length);
                if (i + 2 < native.Length) direction = Math.Max(direction, (segment.OutgoingDirection - V(native[i + 2], "l", "m", "n")).Length);
                path = Math.Max(path, Math.Abs(segment.CumulativeOpticalPathLength - cumulative));
                power = Math.Max(power, Math.Abs(segment.Intensity - row.GetProperty("intensity").GetDouble()));
            }
        }
        output.WriteLine(JsonSerializer.Serialize(new { position, direction, path, power }));
        Assert.InRange(position, 0, 1e-10);
        Assert.InRange(direction, 0, 1e-12);
        Assert.InRange(path, 0, 1e-10);
        Assert.InRange(power, 0, 1e-12);
    }

    [Theory]
    [InlineData("Ring Array Example 1- Fly's Eye Array.ZMX", 16, 100000)]
    [InlineData("Ring Array Example 3- Hexapolar Array.ZMX", 18, 1000000)]
    public async Task OriginalAndEditedRingsKeepAllFacesAndSourceRaysAfterReopen(string fileName, int instances, int count)
    {
        var imported = ZemaxNonSequentialReader.Read(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation", fileName));
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        var original = doc.Clone();
        var arrays = doc.Objects.Where(o => o.Parameters is LensArrayParameters).ToArray();
        Assert.Equal(2, arrays.Length);
        Assert.Equal(instances, arrays.Sum(o => ((LensArrayParameters)o.Parameters).Placements.Count));
        var first = arrays[0];
        var p = (LensArrayParameters)first.Parameters;
        Assert.True(p.Ring!.SharedLensMedium);
        var updated = new LensArrayParameters(p.TemplateId, p.CountX, 1, 1, default, p.AxisX, p.AxisY, p.AxisZ, default,
            ring: p.Ring with { Gamma = p.Ring.Gamma + 2 });
        doc.Replace(first.Id, first with { Parameters = updated });
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("array.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 68);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(NonSequentialSceneHasher.Compute(doc), NonSequentialSceneHasher.Compute(reopened));
        var reports = new List<object>();
        NonSequentialDocumentTraceResult Run(string stage, NonSequentialDocument scene)
        {
            var faces = 0;
            foreach (var item in arrays)
            {
                var a = scene.FindObject(item.Id);
                var parameters = (LensArrayParameters)a.Parameters;
                var templateFaces = NonSequentialDisplayGeometry.LocalFaces(scene, scene.FindObject(parameters.TemplateId)).Length;
                Assert.True(templateFaces > 0);
                var visible = NonSequentialDisplayGeometry.LocalFaces(scene, a).Length;
                Assert.Equal(parameters.Placements.Count * templateFaces, visible);
                faces += visible;
            }
            var work = new NonSequentialTraceWork();
            var result = new NonSequentialDocumentTracer().Trace(scene, Optic.CreateBlank().Materials,
                new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Work = work });
            Assert.Equal(count, work.LaunchedRays);
            Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
            var detectorWatts = Assert.Single(result.Detectors).TotalPowerWatts;
            Assert.True(detectorWatts > 0);
            var report = new
            {
                stage,
                faces,
                instances,
                launched = work.LaunchedRays,
                segments = work.Segments,
                energy = result.EnergyBalance,
                detectorWatts,
                detectorHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(result.Detectors)))
            };
            output.WriteLine(JsonSerializer.Serialize(report)); reports.Add(report);
            if (Environment.GetEnvironmentVariable("NSC_RING_EVIDENCE") is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, $"core-{instances}.json"), JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
            }
            return result;
        }
        Run("original", original);
        var edited = Run("edited", doc);
        var restored = Run("reopened", reopened);
        Assert.Equal(JsonSerializer.Serialize(edited.Detectors), JsonSerializer.Serialize(restored.Detectors));
        Assert.Equal(edited.EnergyBalance, restored.EnergyBalance);
    }
}
