using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPolarDetectorTests(ITestOutputHelper output)
{
    internal static string Root => ProductDependencyArchitectureTests.RepositoryRoot();
    internal static string Original => Path.Combine(Root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX");
    internal static string Evidence => Path.Combine(Root, "validation/rechecks/2026-12-08/remaining-24");

    internal static NonSequentialDocument PairedLedDocument(JsonElement row)
    {
        var import = ZemaxNonSequentialReader.Read(Original);
        if (!import.CanApply) throw new InvalidDataException(string.Join("\n", import.Diagnostics));
        var doc = import.Document!; var source = doc.Objects.Single(o => o.Parameters is SourceParameters);
        var old = (SourceParameters)source.Parameters;
        var theta = row.GetProperty("angle").GetDouble() * Math.PI / 180; var phi = row.GetProperty("phi").GetDouble() * Math.PI / 180;
        doc.Replace(source.Id, source with
        {
            Kind = NonSequentialObjectKind.SourceRay,
            Parameters = new SourceRayParameters(
            LocalDirection: new(Math.Sin(theta) * Math.Cos(phi), Math.Sin(theta) * Math.Sin(phi), Math.Cos(theta)), PowerWatts: 1, WavelengthNumber: 1, LayoutRayCount: 1, AnalysisRayCount: 1)
            { Physics = (old.Physics ?? new()) with { Polarization = new(false, .6, .8, 0, 45) } }
        });
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = true, SplitFresnelRays = false, TraceSurfaceScattering = false, ApplyBulkAbsorption = true };
        return doc;
    }

    [Fact]
    public void ImportedPhysicsSwitchesMatchTheIndependentlySavedNativeFields()
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(Evidence, "native-nsc-flags/native-nsc-flags.json")));
        foreach (var row in reference.RootElement.EnumerateArray())
        {
            var text = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nNSCD " + string.Join(" ", row.GetProperty("NSCD").EnumerateArray().Select(v => v.GetString()))
                + "\nSURF 1\nTYPE NONSEQCO\nNSOH NSC_RECT 0 0\nNSOP 0 0 0 0 0 0 ABSORB\nNSOD 1 5\nNSOD 2 5\n";
            var imported = ZemaxNonSequentialReader.Parse(text); Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
            var settings = imported.Document!.TraceSettings; var actual = row.GetProperty("actual");
            Assert.Equal(actual.GetProperty("polarized").GetBoolean(), settings.UsePolarization);
            Assert.Equal(actual.GetProperty("split").GetBoolean(), settings.SplitFresnelRays);
            Assert.Equal(actual.GetProperty("scatter").GetBoolean(), settings.TraceSurfaceScattering);
            Assert.Equal(settings.UsePolarization, settings.ApplyBulkAbsorption);
        }
    }

    [Theory]
    [InlineData("native-polar-controls-corrected")]
    [InlineData("native-polar-cap90")]
    public void PhysicalFacetsPathAndEveryAngularPixelMatchIndependentNativeControls(string name)
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(Evidence, name, "native-polar.json")));
        var reports = new List<object>();
        foreach (var row in reference.RootElement.EnumerateArray())
        {
            double N(string n, double fallback) => row.TryGetProperty(n, out var value) ? value.GetDouble() : fallback;
            var polar = new NonSequentialPolarDetector(N("maximum", 180), N("radius", 10));
            var nr = (int)N("radial", 19); var np = (int)N("azimuth", 36);
            var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            {
                Parameters = new DetectorRectangleParameters(2 * polar.RadiusMillimeters, 2 * polar.RadiusMillimeters, nr, np, false)
                { Polar = polar, UsePixelInterpolation = row.GetProperty("interpolation").GetBoolean() }
            };
            var doc = new NonSequentialDocument("polar control", [new("green", 550, 1, true)], [detector],
                traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false });
            Vector3D V(JsonElement values) { var v = values.EnumerateArray().Select(v => v.GetDouble()).ToArray(); return new(v[0], v[1], v[2]); }
            var direction = V(row.GetProperty("direction"));
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
                new(DirectRay: new(V(row.GetProperty("origin")), direction, 550)));
            var segment = Assert.Single(Assert.Single(trace.Branches).Segments);
            var last = row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().Last();
            var position = (segment.End - new Vector3D(last.GetProperty("x").GetDouble(), last.GetProperty("y").GetDouble(), last.GetProperty("z").GetDouble())).Length;
            var path = Math.Abs(segment.CumulativeOpticalPathLength - last.GetProperty("pathLength").GetDouble());
            var outgoing = (segment.OutgoingDirection - direction).Length;
            var frame = Assert.Single(trace.Detectors); var native = new double[nr * np];
            foreach (var p in row.GetProperty("pixels").EnumerateArray()) native[p.GetProperty("pixel").GetInt32() - 1] = p.GetProperty("power").GetDouble();
            var pixel = frame.PowerByWavelength[1].Zip(native).Max(v => Math.Abs(v.First - v.Second));
            reports.Add(new { name, theta = N("theta", 0), phi = N("phi", 0), interpolation = row.GetProperty("interpolation").GetBoolean(), position, path, outgoing, pixel });
            output.WriteLine(JsonSerializer.Serialize(new
            {
                theta = N("theta", 0),
                position,
                path,
                outgoing,
                pixel,
                atan = Math.Atan2(Math.Sqrt(segment.OutgoingDirection.X * segment.OutgoingDirection.X + segment.OutgoingDirection.Y * segment.OutgoingDirection.Y), segment.OutgoingDirection.Z) * 180 / Math.PI,
                acos = Math.Acos(segment.OutgoingDirection.Z) * 180 / Math.PI,
                actual = frame.PowerByWavelength[1].Select((v, i) => (v, i)).Where(p => p.v != 0).Select(p => new { pixel = p.i + 1, power = p.v })
            }));
            Assert.InRange(position, 0, 1e-10); Assert.InRange(path, 0, 1e-10); Assert.InRange(outgoing, 0, 1e-12); Assert.InRange(pixel, 0, 1e-12);
            Assert.Equal(frame.PowerByWavelength[1], frame.AngularPowerByWavelength![1]);
        }
        output.WriteLine(JsonSerializer.Serialize(reports));
        if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } folder)
        { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, name + "-errors.json"), JsonSerializer.Serialize(reports)); }
    }

    [Fact]
    public void CompleteLedOpticsMatchTheSameNativeIncidentRaysInDirectionOpticalPathAndPower()
    {
        var folder = Path.Combine(Evidence, "native-led-paired");
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "native-led-paired.json")));
        var reports = new List<object>(); var powers = new List<double>();
        foreach (var row in reference.RootElement.EnumerateArray())
        {
            var file = row.GetProperty("file").GetString()!; var doc = PairedLedDocument(row);
            Assert.False(doc.TraceSettings.TraceSurfaceScattering); Assert.True(doc.TraceSettings.UsePolarization); Assert.False(doc.TraceSettings.SplitFresnelRays);
            var native = row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
            var actual = Assert.Single(trace.Branches).Segments; Assert.Equal(native.Length, actual.Count);
            Vector3D V(JsonElement n) => new(n.GetProperty("l").GetDouble(), n.GetProperty("m").GetDouble(), n.GetProperty("n").GetDouble());
            double position = 0, direction = 0, path = 0, power = 0, cumulative = 0;
            for (var i = 0; i < native.Length; i++)
            {
                var n = native[i]; var next = native[Math.Min(i + 1, native.Length - 1)];
                position = Math.Max(position, (actual[i].End - new Vector3D(n.GetProperty("x").GetDouble(), n.GetProperty("y").GetDouble(), n.GetProperty("z").GetDouble())).Length);
                direction = Math.Max(direction, (actual[i].OutgoingDirection - V(next)).Length);
                cumulative += n.GetProperty("pathLength").GetDouble() * n.GetProperty("index").GetDouble();
                path = Math.Max(path, Math.Abs(actual[i].CumulativeOpticalPathLength - cumulative));
                // Ordinary interface segments retain the incident flight flux;
                // their outgoing direction belongs to the following native segment.
                power = Math.Max(power, Math.Abs(actual[i].Intensity - n.GetProperty("intensity").GetDouble()));
            }
            reports.Add(new { file, position, direction, path, power }); output.WriteLine(JsonSerializer.Serialize(new { file, position, direction, path, power }));
            powers.Add(power);
            Assert.InRange(position, 0, 1e-10); Assert.InRange(direction, 0, 1e-12); Assert.InRange(path, 0, 1e-10);
        }
        if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } folderOut)
        { Directory.CreateDirectory(folderOut); File.WriteAllText(Path.Combine(folderOut, "led-paired-errors.json"), JsonSerializer.Serialize(reports)); }
        Assert.All(powers, power => Assert.InRange(power, 0, 1e-12));
    }

    [Fact]
    public async Task OriginalLedRunsItsCompleteSourceBudgetAndKeepsAllEditedPixelsOnReopen()
    {
        var import = ZemaxNonSequentialReader.Read(Original); Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.Document!; Assert.Equal(11, doc.Objects.Count);
        var item = doc.Objects.Single(o => o.Parameters is DetectorRectangleParameters { Polar: not null });
        var p = (DetectorRectangleParameters)item.Parameters; Assert.Equal(180, p.Polar!.MaximumAngleDegrees); Assert.Equal(10, p.Polar.RadiusMillimeters);
        Assert.Equal((181, 180), (p.PixelsX, p.PixelsY));
        var count = NonSequentialDocumentTracer.SourceRayCount(doc);
        NonSequentialDocumentTraceResult Trace(NonSequentialDocument d)
        {
            var work = new NonSequentialTraceWork();
            var result = new NonSequentialDocumentTracer().Trace(d, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Work = work });
            Assert.Equal(count, work.LaunchedRays); Assert.True(result.Detectors.Sum(d => d.TotalPowerWatts) > 0);
            Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8); return result;
        }
        var original = doc.Clone();
        doc.Replace(item.Id, item with
        {
            Parameters = p with
            {
                WidthMillimeters = 22,
                HeightMillimeters = 22,
                Polar = p.Polar with { RadiusMillimeters = 11 }
            }
        });
        using var files = new CameraSensorFileTests.TemporaryFiles(); var file = files.Path("led-polar.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), file);
        NonSequentialGaussianScatteringTests.RejectDowngrade(file, 65);
        var reopened = (await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
        var completed = new List<object>();
        NonSequentialDocumentTraceResult Stage(string stage, NonSequentialDocument current)
        {
            var result = Trace(current); completed.Add(new
            {
                stage,
                sourceRays = count,
                energy = result.EnergyBalance,
                detectors = result.Detectors.Select(d => new { d.PixelsX, d.PixelsY, d.TotalPowerWatts, flux = d.PowerByWavelength, hits = d.HitCountByWavelength })
            });
            if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } progress)
            { Directory.CreateDirectory(progress); File.WriteAllText(Path.Combine(progress, "core-led-full.json"), JsonSerializer.Serialize(completed)); }
            return result;
        }
        var before = Stage("original", original); var edited = Stage("edited", doc); var after = Stage("reopened", reopened);
        Assert.Equal(JsonSerializer.Serialize(edited.Detectors), JsonSerializer.Serialize(after.Detectors)); Assert.Equal(edited.EnergyBalance, after.EnergyBalance);
        Assert.Equal(NonSequentialSceneHasher.Compute(doc), NonSequentialSceneHasher.Compute(reopened));
        var reports = new[] { ("original", before), ("edited", edited), ("reopened", after) }.Select(r => new
        {
            stage = r.Item1,
            sourceRays = count,
            energy = r.Item2.EnergyBalance,
            detectors = r.Item2.Detectors.Select(d => new { d.PixelsX, d.PixelsY, d.TotalPowerWatts, flux = d.PowerByWavelength, hits = d.HitCountByWavelength })
        });
        output.WriteLine(JsonSerializer.Serialize(new { sourceRays = count, passes = 3, editedReopenMaximumPixelDifference = 0 }));
        if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } folder)
        { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "core-led-full.json"), JsonSerializer.Serialize(reports)); }
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    public void CompleteSolidAngleIncludesHalfWidthEndBins(double angle)
    {
        var polar = new NonSequentialPolarDetector(angle, 10); var sum = Enumerable.Range(0, 181).Sum(i => polar.PixelSolidAngle(i, 181, 180)) * 180;
        Assert.InRange(Math.Abs(sum - 2 * Math.PI * (1 - Math.Cos(angle * Math.PI / 180))), 0, 1e-13);
    }
}
