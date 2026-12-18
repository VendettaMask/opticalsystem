using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialSlideTests(ITestOutputHelper output)
{
    internal static string Root => ProductDependencyArchitectureTests.RepositoryRoot();
    internal static string Original => Path.Combine(Root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/Slide sample.ZMX");
    internal static string Bitmap => Path.Combine(Root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/Bitmaps/Alex200.BMP");

    [Fact]
    public void EmbeddedBitmapAndFullSpectrumMatchAllIndependentNativeMonochromaticControls()
    {
        var mask = NonSequentialSlideTransmission.Load(Bitmap);
        Assert.Equal((200, 270), (mask.PixelsX, mask.PixelsY));
        using var native = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root,
            "validation/rechecks/2026-12-08/remaining-25-edge/native-slide/native-slide-spectrum.json")));
        double maximum = 0;
        foreach (var row in native.RootElement.GetProperty("rows").EnumerateArray())
        {
            Assert.True(row.GetProperty("status").GetProperty("succeeded").GetBoolean());
            Assert.Equal(0, row.GetProperty("status").GetProperty("errors").GetDouble());
            var actual = mask.Transmittance(row.GetProperty("x").GetDouble(), row.GetProperty("y").GetDouble(), 12, 16.2,
                row.GetProperty("wave").GetDouble() * 1000);
            maximum = Math.Max(maximum, Math.Abs(actual - row.GetProperty("power").GetDouble()));
        }
        output.WriteLine($"80 independent native monochromatic controls: maximum {maximum:G17} W");
        Assert.InRange(maximum, 0, 1e-12);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ATransparencyKeepsDirectionPathAndPhaseWhileAttenuatingPower(bool polarized, bool coherent)
    {
        var mask = NonSequentialSlideTransmission.Load(Bitmap);
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with { LocalCoordinateSystem = new(new(0, 0, -1)) };
        var slide = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        { Parameters = new PlaneRectangleParameters(12, 16.2, NonSequentialSurfaceBehavior.Refractive) { Slide = mask } };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 1)), Parameters = new DetectorRectangleParameters(20, 20, 1, 1, FrontOnly: false) };
        var doc = new NonSequentialDocument("same-medium transparency", [new("green", 550, 1, true)], [source, slide, detector],
            traceSettings: new() { UsePolarization = polarized, CoherentDetection = coherent, UseUnpolarizedFresnel = false });
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var ray = Assert.Single(result.Branches); Assert.Equal(2, ray.Segments.Count);
        Assert.Equal(2, ray.Segments[^1].CumulativeOpticalPathLength, 12);
        Assert.Equal(new Core.Backend.Vector3D(0, 0, 1), ray.Segments[0].OutgoingDirection);
        var expected = 92 / 255d;
        Assert.Equal(expected, Assert.Single(result.Detectors).TotalPowerWatts, 12);
        Assert.Equal(1 - expected, result.EnergyBalance.AbsorbedPowerWatts, 12);
        Assert.InRange(Math.Abs(1 - result.EnergyBalance.AccountedPowerWatts), 0, 1e-12);
        if (coherent)
        {
            var intensity = Assert.Single(result.Detectors).CoherentByWavelength!.Values.Single();
            Assert.Equal(expected, Assert.Single(intensity.PowerWatts), 12);
            var clear = doc.Clone(); clear.Remove(slide.Id);
            var reference = new NonSequentialDocumentTracer().Trace(clear, Optic.CreateBlank().Materials).Detectors.Single().CoherentByWavelength!.Values.Single();
            var actualMode = Assert.Single(intensity.Modes); var referenceMode = Assert.Single(reference.Modes);
            var actualFields = new[] { actualMode.First.Single().Field, actualMode.Second.Single().Field };
            var clearFields = new[] { referenceMode.First.Single().Field, referenceMode.Second.Single().Field };
            for (var m = 0; m < 2; m++)
            {
                Assert.InRange((actualFields[m].X - Math.Sqrt(expected) * clearFields[m].X).Magnitude, 0, 1e-12);
                Assert.InRange((actualFields[m].Y - Math.Sqrt(expected) * clearFields[m].Y).Magnitude, 0, 1e-12);
                Assert.InRange((actualFields[m].Z - Math.Sqrt(expected) * clearFields[m].Z).Magnitude, 0, 1e-12);
            }
        }
    }

    [Fact]
    public void SameIncidentWholeSystemRaysMatchNativeDirectionPathAndPowerWithoutScattering()
    {
        var doc = ZemaxNonSequentialReader.Read(Original).Document!;
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
        using var native = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root,
            "validation/rechecks/2026-12-08/remaining-25-edge/native-slide-paired-scalar/native-slide-paired.json")));
        var reports = new List<object>();
        foreach (var row in native.RootElement.EnumerateArray())
        {
            var ray = row.GetProperty("rays")[0]; var wavelength = ray.GetProperty("ray").GetProperty("wlUM").GetDouble() * 1000;
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
                DirectRay: new(new(row.GetProperty("x").GetDouble(), row.GetProperty("y").GetDouble(), -1), new(0, 0, 1), wavelength),
                SplitFresnelRays: false));
            var actual = Assert.Single(trace.Branches).Segments; var expected = ray.GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            Assert.Equal(actual.Count, expected.Length);
            double position = 0, direction = 0, path = 0, power = 0, cumulative = 0;
            for (var i = 0; i < actual.Count; i++)
            {
                Core.Backend.Vector3D Vector(JsonElement r, string a, string b, string c) => new(r.GetProperty(a).GetDouble(), r.GetProperty(b).GetDouble(), r.GetProperty(c).GetDouble());
                var n = expected[i]; position = Math.Max(position, (actual[i].End - Vector(n, "x", "y", "z")).Length);
                var next = expected[Math.Min(i + 1, expected.Length - 1)];
                direction = Math.Max(direction, (actual[i].OutgoingDirection - Vector(next, "l", "m", "n")).Length);
                cumulative += n.GetProperty("pathLength").GetDouble() * n.GetProperty("index").GetDouble();
                path = Math.Max(path, Math.Abs(actual[i].CumulativeOpticalPathLength - cumulative));
                power = Math.Max(power, Math.Abs(actual[i].Intensity - next.GetProperty("intensity").GetDouble()));
            }
            reports.Add(new { x = row.GetProperty("x").GetDouble(), y = row.GetProperty("y").GetDouble(), wavelength, position, direction, path, power });
            Assert.InRange(position, 0, 1e-10); Assert.InRange(direction, 0, 1e-12); Assert.InRange(path, 0, 1e-10); Assert.InRange(power, 0, 1e-12);
        }
        output.WriteLine(JsonSerializer.Serialize(reports));
        if (Environment.GetEnvironmentVariable("NSC_SLIDE_EVIDENCE") is { Length: > 0 } folder)
        { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "core-native-paired-errors.json"), JsonSerializer.Serialize(reports)); }
    }

    [Fact]
    public async Task OriginalFullTenMillionRaySceneEditsAndReopensWithIdenticalDetectorPixelsAndLedger()
    {
        var import = ZemaxNonSequentialReader.Read(Original);
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.Document!; Assert.Equal(4, doc.Objects.Count); Assert.Equal(10_000_000, NonSequentialDocumentTracer.SourceRayCount(doc));
        var item = doc.Objects.Single(o => o.Parameters.Slide is not null); var plane = (PlaneRectangleParameters)item.Parameters;
        Assert.Equal(12, plane.WidthMillimeters); Assert.Equal(16.2, plane.HeightMillimeters, 12);
        var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var request = new NonSequentialDocumentTraceRequest(OutputMode: NonSequentialTraceOutputMode.SummaryOnly);
        var before = tracer.Trace(doc, materials, request);
        Assert.True(before.Detectors.Sum(d => d.TotalPowerWatts) > 0);
        doc.Replace(item.Id, item with { Parameters = plane with { WidthMillimeters = 12.2 } });
        var edited = tracer.Trace(doc, materials, request);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var project = files.Path("slide.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), project);
        NonSequentialGaussianScatteringTests.RejectDowngrade(project, 64);
        var reopened = (await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
        Assert.Equal(plane.Slide!.Sha256, reopened.FindObject(item.Id).Parameters.Slide!.Sha256);
        var after = tracer.Trace(reopened, materials, request);
        Assert.Equal(JsonSerializer.Serialize(edited.Detectors), JsonSerializer.Serialize(after.Detectors));
        Assert.Equal(edited.EnergyBalance, after.EnergyBalance);
        Assert.NotEqual(JsonSerializer.Serialize(before.Detectors), JsonSerializer.Serialize(edited.Detectors));
        foreach (var result in new[] { before, edited, after })
            Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            file = Original,
            sourceRaysPerPass = 10_000_000,
            passes = 3,
            original = before.EnergyBalance,
            edited = edited.EnergyBalance,
            reopened = after.EnergyBalance,
            reopenMaximumPixelDifference = 0
        }));
        if (Environment.GetEnvironmentVariable("NSC_SLIDE_EVIDENCE") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            var rows = new[] { ("original", before), ("edited", edited), ("reopened", after) }.Select(r => new
            {
                stage = r.Item1,
                sourceRays = 10_000_000,
                energy = r.Item2.EnergyBalance,
                detectors = r.Item2.Detectors.Select(d => new
                {
                    d.PixelsX,
                    d.PixelsY,
                    d.TotalPowerWatts,
                    hits = d.HitCountByWavelength!.Values.Sum(v => v.Sum()),
                    flux = Enumerable.Range(0, d.PixelsX * d.PixelsY).Select(i => d.PowerByWavelength.Values.Sum(p => p[i])).ToArray()
                })
            });
            await File.WriteAllTextAsync(Path.Combine(folder, "core-slide-full.json"), JsonSerializer.Serialize(rows));
        }
    }

    [Fact]
    public void CorruptOrCompetingMasksCannotBecomeExecutable()
    {
        Assert.Throws<NotSupportedException>(() => new NonSequentialSlideTransmission("bad.bmp", Convert.ToBase64String(new byte[54])));
        var mask = NonSequentialSlideTransmission.Load(Bitmap);
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        { Parameters = new PlaneRectangleParameters() { Slide = mask } };
        Assert.Throws<NotSupportedException>(() => new NonSequentialDocument("reflection is not a transparency", [new("green", 550, 1, true)], [item]));
        Assert.Equal(0, mask.Transmittance(6.01, 0, 12, 16.2, 550));
    }
}
