using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialColorTemperatureTests
{
    private const string Source = "MODE NSC\nUNIT MM X W\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\n"
        + "NSOH NSC_SRAY 0 0\nNSOP 0 0 -10 0 0 0\nNSOD 1 1\nNSOD 2 2048\nNSOD 3 1\nNSOD 4 1\nNSOD 5 0\nNSOD 6 0\nNSOD 7 0\nNSOD 8 1\nNSOD 9 0\n";
    private const string Detector = "NSOH NSC_DETC 0 0\nNSOP 0 0 20 0 0 0 ABSORB\nNSOD 1 10\nNSOD 2 10\nNSOD 3 8\nNSOD 4 8\n";
    private static ZemaxNscImportResult Import(double temperature = 6500, int mode = 6, double from = .4, double to = .8, int count = 7) =>
        ZemaxNonSequentialReader.Parse(Source + FormattableString.Invariant($"NSCS 7 3 {mode} {temperature} 0 0 {from} {to} {count} \"unused.spcd\"\n") + Detector);
    private static (double X, double Y) Color(IReadOnlyList<NonSequentialSpectralSample> spectrum)
    {
        double x = 0, y = 0, total = 0;
        foreach (var sample in spectrum)
        {
            var response = NonSequentialColorimetry.Response(sample.Nanometers);
            x += response.X * sample.RelativePower; y += response.Y * sample.RelativePower;
            total += (response.X + response.Y + response.Z) * sample.RelativePower;
        }
        return (x / total, y / total);
    }

    [Theory]
    [InlineData(2000, .526677, .413297)]
    [InlineData(2856, .44757, .40745)]
    [InlineData(6500, .313525, .323628)]
    [InlineData(10000, .280634, .288288)]
    public void PlanckianColorsUseTheFullVisibleObserver(double temperature, double x, double y)
    {
        var actual = NonSequentialColorimetry.ColorTemperatureTristimulus(temperature);
        Assert.InRange(Math.Abs(actual.X - x), 0, 5e-5);
        Assert.InRange(Math.Abs(actual.Y - y), 0, 5e-5);
        Assert.Equal(1, actual.X + actual.Y + actual.Z, 12);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(6500)]
    [InlineData(10000)]
    public void FittedTemperaturePreservesColorAcrossBandGridsWithoutReplacingItWithABlackbodySpectrum(double temperature)
    {
        var target = NonSequentialColorimetry.ColorTemperatureTristimulus(temperature);
        foreach (var (from, to, count) in new[] { (.4, .8, 7), (.44, .64, 20) })
        {
            var imported = Import(temperature, from: from, to: to, count: count);
            Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
            var source = Assert.IsAssignableFrom<SourceParameters>(imported.Document!.Objects[0].Parameters);
            Assert.Equal(0, source.WavelengthNumber);
            Assert.Equal(NonSequentialColorimetry.SpectrumFitProtocol, source.Physics!.SpectrumProtocol);
            var bands = source.Physics.Spectrum!;
            var color = Color(bands);
            Assert.Equal(target.X, color.X, 7); Assert.Equal(target.Y, color.Y, 7);
            var planck = NonSequentialColorimetry.SampleSpectrum(from * 1000, to * 1000, count, temperature);
            Assert.True(bands.Zip(planck, (a, b) => Math.Abs(a.RelativePower - b.RelativePower)).Sum() > .01);
            Assert.Equal(1, bands.Sum(s => s.RelativePower), 12);
            Assert.DoesNotContain(imported.Diagnostics, d => d.Code == "MissingAsset");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidTemperaturesAreRejected(double temperature) =>
        Assert.Throws<InvalidDataException>(() => NonSequentialColorimetry.ColorTemperatureTristimulus(temperature));

    [Fact]
    public void InfeasibleBandsRemainBlockedInsteadOfSubstitutingAColor()
    {
        var imported = Import(from: .7, to: .8);
        Assert.False(imported.CanApply); Assert.Null(imported.Document);
        Assert.Contains(imported.Diagnostics, d => d.Code == "ObjectDefinition" && d.Blocking);
    }

    [Fact]
    public async Task FittedLumenSourceTracesAndReopensWithItsExactWeights()
    {
        var xyz = Import().Document!;
        var p = (SourceParameters)xyz.Objects[0].Parameters;
        var efficiency = NonSequentialColorimetry.PhotopicLumensPerWatt(p.Physics!.Spectrum!);
        var text = Source.Replace("UNIT MM X W", "UNIT MM X L")
            + "NSCS 7 3 6 6500 0 0 .4 .8 7 \"unused.spcd\"\n" + Detector;
        var imported = ZemaxNonSequentialReader.Parse(text);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        var source = (SourceParameters)doc.Objects[0].Parameters;
        Assert.Equal(1 / efficiency, source.PowerWatts, 12);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Equal(source.PowerWatts, trace.Detectors.Single().TotalPowerWatts, 11);
        Assert.True(trace.Detectors.Single().PowerByWavelength.Count(b => b.Value.Sum() > 0) > 1);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("temperature.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var loaded = (SourceParameters)restored.Objects[0].Parameters;
        Assert.Equal(source.Physics!.Spectrum, loaded.Physics!.Spectrum);
        Assert.Equal(source.Physics.SpectrumProtocol, loaded.Physics.SpectrumProtocol);
        var again = new NonSequentialDocumentTracer().Trace(restored, Optic.CreateBlank().Materials);
        foreach (var (key, values) in trace.Detectors.Single().PowerByWavelength)
            Assert.Equal(values, again.Detectors.Single().PowerByWavelength[key]);
    }

    [Fact]
    public void OriginalLightingFilesRecoverTheirColorAndRejectUnknownActiveObjectSettings()
    {
        foreach (var name in new[] { "Lightning Trace Demonstration 1.ZMX", "Lightning Trace Optimization Demonstration.ZMX" })
        {
            var file = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == "LightningTrace/" + name).FilePath;
            var result = ZemaxNonSequentialReader.Read(file);
            Assert.True(result.CanApply, string.Join("\n", result.Diagnostics));
            Assert.DoesNotContain(result.Diagnostics, d => d.Code == "ObjectDefinition");
            var p = Assert.IsAssignableFrom<SourceParameters>(result.Objects[0].MappedObject!.Parameters);
            Assert.Equal(7, p.Physics!.Spectrum!.Count);
            var color = Color(p.Physics.Spectrum);
            Assert.InRange(Math.Abs(color.X - .313525), 0, 5e-5);
            var source = ZemaxZmxReader.Decode(result.OriginalBytes());
            // NSCS 24 enables importance sampling. Activating it with no targets
            // is invalid, independently of the unknown-property guard below.
            var incomplete = source.Replace("NSCS 24 0 0", "NSCS 24 0 1", StringComparison.Ordinal);
            Assert.NotEqual(source, incomplete);
            var invalid = ZemaxNonSequentialReader.Parse(incomplete, name, Path.GetDirectoryName(file));
            Assert.False(invalid.CanApply);
            Assert.Contains(invalid.Diagnostics, d => d.Blocking && d.Code == "ImportanceSampling");
            var unsupported = source.Replace("NSCS 24 0 0", "NSCS 9999 0 1", StringComparison.Ordinal);
            Assert.NotEqual(source, unsupported);
            var blocked = ZemaxNonSequentialReader.Parse(unsupported, name, Path.GetDirectoryName(file));
            Assert.False(blocked.CanApply);
            Assert.Contains(blocked.Diagnostics, d => d.Blocking && d.Code == "UnmappedObjectRecord");
        }
    }
}
