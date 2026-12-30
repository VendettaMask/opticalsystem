using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoFdtdCsvTests
{
    private static async Task<string[][]> Read(NanoFdtdTable table, params NanoSpectrumSample[] rows)
    {
        string path = Path.GetTempFileName();
        try
        {
            await NanoFdtdCsv.ExportAsync(path, table, rows);
            var csv = (await File.ReadAllLinesAsync(path)).Select(x => x.Split(',')).ToArray();
            Assert.All(csv, x => Assert.Equal(csv[0].Length, x.Length));
            return csv;
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RejectedWavelengthKeepsItsPlaceAndOnlyDiagnosticsContainTheRawNumbers()
    {
        var ok = new NanoSpectrumSample(551.5, .75, .25, 0) { Polarized = new(.6, .4, .9, .1) }
            .WithOrders(NanoScene.Example, [new(0, 0, new(0, 0, 1), .75, .25, false, false)]);
        var raw = ok with { Wavelength = 552 };
        var rejected = raw with { Resolved = false, Cutoff = new(raw) };
        var coarse = raw with { Transmission = .7 };
        var mismatch = raw with { Resolved = false, MeshReview = new(20, 10, coarse, raw, .05, false) };
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            foreach (var table in new[] { NanoFdtdTable.Spectrum, NanoFdtdTable.Orders })
            {
                var csv = await Read(table, ok, rejected, mismatch);
                Assert.Equal("551.5", csv[1][0]);
                Assert.Equal("0.75", csv[1][Array.IndexOf(csv[0], "T")]);
                Assert.Equal("cutoff", csv[2][1]);
                Assert.Equal("mesh_failed", csv[3][1]);
                Assert.All(csv.Skip(2).SelectMany(row => row.Skip(3)), x => Assert.Empty(x));
            }
            var d = await Read(NanoFdtdTable.Diagnostics, rejected, mismatch);
            Assert.Equal(["single", "coarse", "fine"], d.Skip(1).Select(x => x[3]));
            Assert.Equal(["0.75", "0.7", "0.75"], d.Skip(1).Select(x => x[Array.IndexOf(d[0], "raw_T")]));
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Theory]
    [InlineData(NanoFieldPlane.XY, -5, 10, 7)]
    [InlineData(NanoFieldPlane.XZ, -5, 7, 10)]
    [InlineData(NanoFieldPlane.YZ, 7, -5, 10)]
    public async Task FieldKeepsPhysicalCoordinatesComplexValuesAndTheMagneticHalfStep(NanoFieldPlane plane, int x, int y, int z)
    {
        var probe = new NanoTimeProbe(1, 2, 3);
        var field = new NanoFieldSlice(new(plane, 7, NanoFieldComponent.Hy, 600, true) { Probe = probe },
            1, 1, -5, 10, 5, 5, 1, .25, true, [new Complex(.4, -.3)])
        {
            Dielectric = new([new Complex(2.25, 0)], false),
            Trace = new(probe, .5, .5, [Complex.Zero, Complex.ImaginaryOne], [new(1, .5, 1, 2)])
        };
        var sample = new NanoSpectrumSample(600, .6, .5, -.1, false) { Field = field };
        var map = await Read(NanoFdtdTable.Field, sample);
        Assert.Equal("time_failed", map[1][1]);
        Assert.Equal(["Hy", "s", plane.ToString(), $"{x}", $"{y}", $"{z}", "1", "0.25", "0.4", "-0.3", "1.5", ""], map[1].Skip(3));
        var time = await Read(NanoFdtdTable.Trace, sample);
        Assert.Equal("-0.25", time[1][Array.IndexOf(time[0], "sample_fs")]);
        Assert.Empty(time[1][^1]);
        Assert.Equal(["0.5", "1", "2", "0.5"], time[2].TakeLast(4));
        Assert.False(NanoFdtdCsv.Available(NanoFdtdTable.Trace, [sample with { Field = field with { Trace = null } }]));
        Assert.False(NanoFdtdCsv.Available(NanoFdtdTable.Field, [sample with { Field = field with { IsFrequencyDomain = false } }]));
    }

    [Fact]
    public async Task CancelledOrMissingResultsDoNotReplaceAnExistingFile()
    {
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "saved");
            var samples = new[] { new NanoSpectrumSample(500, .6, .4, 0) };
            await Assert.ThrowsAsync<InvalidDataException>(async () => await NanoFdtdCsv.ExportAsync(path, NanoFdtdTable.Field, samples));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                NanoFdtdCsv.ExportAsync(path, NanoFdtdTable.Spectrum, samples, new CancellationToken(true)));
            Assert.Equal("saved", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }
}
