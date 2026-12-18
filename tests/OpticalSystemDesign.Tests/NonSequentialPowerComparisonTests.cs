using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPowerComparisonTests
{
    [Fact]
    public void LedComparisonUsesLocalFlightsAndPreservesPhysicalFlux()
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Evidence,
            "native-led-paired/native-led-paired.json")));
        var records = new List<object>();
        var differences = new List<double>();
        foreach (var row in reference.RootElement.EnumerateArray())
        {
            var doc = NonSequentialPolarDetectorTests.PairedLedDocument(row);
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
            var before = JsonSerializer.Serialize(trace);
            var report = NonSequentialPowerComparison.Replay(doc, trace);
            Assert.Equal(before, JsonSerializer.Serialize(trace));
            var native = row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray()
                .Skip(1).Select(s => s.GetProperty("intensity").GetDouble()).ToArray();
            var physical = Assert.Single(trace.Branches).Segments.Select(s => s.Intensity).ToArray();
            var comparison = report.Segments.Select(s => s.ComparisonPowerWatts).ToArray();
            Assert.Equal(native.Length, comparison.Length);
            Assert.Equal(physical, report.Segments.Select(s => s.PhysicalPowerWatts));
            var detector = Assert.Single(report.Detectors);
            Assert.Equal(Assert.Single(trace.Detectors).TotalPowerWatts, detector.PhysicalPowerWatts);
            var physicalError = MaxError(native, physical);
            var comparisonError = MaxError(native, comparison);
            var detectorError = Math.Abs(native[^1] - detector.ComparisonPowerWatts);
            differences.Add(Math.Max(comparisonError, detectorError));
            records.Add(new
            {
                angle = row.GetProperty("angle").GetDouble(),
                native,
                physical,
                comparison,
                physicalError,
                comparisonError,
                detectorError,
                detector.PhysicalPowerWatts,
                detector.ComparisonPowerWatts
            });
        }
        Export("comparison-led.json", records);
        Assert.Equal(5, records.Count);
        Assert.All(differences, d => Assert.InRange(d, 0, 1e-12));
    }

    [Fact]
    public void ComponentComparisonMatchesEveryNativePixelWithoutChangingPhysicalDetector()
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Root,
            "validation/rechecks/2026-12-06/continuation/detector-controls/native-detector-components.json")));
        var records = new List<object>();
        var differences = new List<double>();
        foreach (var row in reference.RootElement.EnumerateArray().Where(r => r.GetProperty("polarized").GetBoolean()))
        {
            var flag = row.GetProperty("flag").GetInt32();
            var mirror = row.GetProperty("mirroring").GetInt32();
            var doc = ComponentScene(flag, mirror);
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
            var before = JsonSerializer.Serialize(trace);
            var result = NonSequentialPowerComparison.Replay(doc, trace);
            Assert.Equal(before, JsonSerializer.Serialize(trace));
            var frame = Assert.Single(result.Detectors);
            var physical = Assert.Single(trace.Detectors);
            Assert.Equal(physical.TotalPowerWatts, frame.PhysicalPowerWatts);
            Assert.Equal(physical.PowerByWavelength[1], frame.PhysicalPixelsByWavelength[1]);
            var native = row.GetProperty("power").GetDouble();
            var pixels = row.GetProperty("pixels").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var physicalError = Math.Abs(native - frame.PhysicalPowerWatts);
            var comparisonError = Math.Abs(native - frame.ComparisonPowerWatts);
            var physicalPixelError = MaxError(pixels, frame.PhysicalPixelsByWavelength[1]);
            var comparisonPixelError = MaxError(pixels, frame.ComparisonPixelsByWavelength[1]);
            differences.Add(Math.Max(comparisonError, comparisonPixelError));
            records.Add(new
            {
                flag,
                mirror,
                native,
                frame.PhysicalPowerWatts,
                frame.ComparisonPowerWatts,
                physicalError,
                comparisonError,
                physicalPixelError,
                comparisonPixelError,
                pixels = pixels.Length
            });
        }
        Export("comparison-components.json", records);
        Assert.Equal(20, records.Count);
        Assert.All(differences, d => Assert.InRange(d, 0, 1e-12));
    }

    [Fact]
    public void RejectPartialCoherentOrSplitPaths()
    {
        var doc = ComponentScene(1, 0);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Throws<InvalidDataException>(() => NonSequentialPowerComparison.Replay(doc, trace with { Branches = [] }));
        var branch = Assert.Single(trace.Branches);
        Assert.Throws<NotSupportedException>(() => NonSequentialPowerComparison.Replay(doc,
            trace with { Branches = [branch with { Level = 1 }] }));
        doc.TraceSettings = doc.TraceSettings with { CoherentDetection = true };
        Assert.Throws<NotSupportedException>(() => NonSequentialPowerComparison.Replay(doc, trace));
        doc.TraceSettings = doc.TraceSettings with { CoherentDetection = false, UsePolarization = false };
        Assert.Throws<NotSupportedException>(() => NonSequentialPowerComparison.Replay(doc, trace));
    }

    internal static NonSequentialDocument ComponentScene(int flag, int mirror)
    {
        var k = new Vector3D(.12, .06, 1);
        k /= k.Length;
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(new Vector3D(1.2, .8, 0) - 10 * k),
            Parameters = new SourceRayParameters(LocalDirection: k)
            { Physics = new(new SystemPolarization(false, .6, .8, 0, 45)) { PositiveTimePhaseConvention = true } }
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            Parameters = new DetectorRectangleParameters(8, 6, 8, 6)
            { PolarizationComponent = flag, Mirroring = (NonSequentialDetectorMirroring)mirror }
        };
        return new("power control", [new("green", 550, 1, true)], [source, detector],
            traceSettings: new() { UsePolarization = true, CoherentDetection = false });
    }

    private static double MaxError(IReadOnlyList<double> native, IReadOnlyList<double> actual)
    {
        Assert.Equal(native.Count, actual.Count);
        return native.Zip(actual, (a, b) => Math.Abs(a - b)).Max();
    }

    private static void Export(string name, object records)
    {
        if (Environment.GetEnvironmentVariable("NSC_POWER_COMPARISON_EVIDENCE") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }));
    }
}
