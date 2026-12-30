using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoProjectTests
{
    private static NanoScene Mixed => MicroOpticsExamples.FiniteMixed().Scene;
    private static NanoScene Plate => NanoScene.Example with
    {
        Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 20, AutoMesh = false, TimeWindowFs = 100,
        SourceZ = 1075, MonitorZ = 847.5, FieldMonitor = new(NanoFieldPlane.XY, 320, NanoFieldComponent.Ex, 600),
        AdditionalMonitors =
        [
            new(NanoFieldPlane.XY, 320, NanoFieldComponent.Hy, 600, true) { Probe = new(0, 0, 320) },
            new(NanoFieldPlane.XY, 320, NanoFieldComponent.Hy, 599)
        ]
    };

    private static string[][] Native(string file) => File.ReadLines(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
        "validation", "rechecks", "2026-12-30", "meep-functions", file)).Skip(1).Select(x => x.Split(',')).ToArray();

    [Fact]
    public async Task MixedSourcesAndCompoundBlocksMatchNativeMeepAtBothMonitors()
    {
        var project = Mixed;
        var plan = NanoFiniteSolver.Plan(project);
        Assert.Equal(6, plan.ObjectCount);
        Assert.Equal(4048, plan.Mesh.Steps);
        var maps = NanoFiniteSolver.Calculate(project);
        var fields = maps.AllFields().ToArray();
        Assert.Equal(2, fields.Length);
        var trace = Native("trace.csv");
        var dft = Native("phasor.csv");
        Assert.Equal(4049, trace.Length);
        Assert.Equal(50, dft.Length);
        static double Parse(string x) => double.Parse(x, CultureInfo.InvariantCulture);
        for (int k = 0; k < fields.Length; k++)
        {
            var f = fields[k];
            Assert.Equal(k, f.MonitorIndex);
            Assert.Equal(4049, f.Trace!.Samples.Count);
            for (int i = 0; i < trace.Length; i++)
                Assert.InRange((f.Trace.Samples[i] - Parse(trace[i][k+1])).Magnitude, 0, 2e-12);
            Assert.Equal(25, f.Values.Count);
            for (int i = 0; i < f.Values.Count; i++)
            {
                var r = dft[k*25+i];
                Assert.InRange((f.Values[i] - new Complex(Parse(r[4]), Parse(r[5]))).Magnitude, 0, 1e-13);
            }
        }
        var file = Path.GetTempFileName();
        try
        {
            await NanoFdtdCsv.ExportAsync(file, NanoFdtdTable.Field, maps);
            var csv = File.ReadAllLines(file);
            Assert.Contains("monitor_id", csv[0]);
            Assert.Contains("sources", csv[0]);
            Assert.Equal(51, csv.Length);
            Assert.Contains("550,2,Ex,multi", csv[26]);
            Assert.Contains("|Hy:", csv[26]);
            Assert.All(csv, row => Assert.Equal(csv[0].Split(',').Length, row.Split(',').Length));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentPeriodicMonitorsAgreeWithIndividualRunsAndRoundTrip(bool bloch)
    {
        var scene = bloch ? Plate with { IncidenceDegrees = 45, AzimuthDegrees = 37, BlochBand = new(599,600,false) } : Plate;
        var combined = NanoSpectrumSolver.Calculate(scene);
        var maps = combined.Where(p => p.Field != null).SelectMany(p => p.Field!.AllFields())
            .OrderBy(f => f.MonitorIndex).ToArray();
        Assert.Equal(3, maps.Length);
        for (int i = 0; i < maps.Length; i++)
        {
            var f = maps[i];
            var single = NanoSpectrumSolver.Calculate(scene.WithMonitors([f.Monitor]));
            var value = single.Single(x => x.Field != null);
            Assert.Equal(i, f.MonitorIndex);
            Assert.Equal(value.Field!.Values.ToArray(), f.Values.ToArray());
            Assert.Equal(value.Field.Dielectric!.Permittivity.ToArray(), f.Dielectric!.Permittivity.ToArray());
            Assert.Equal(value.Transmission, combined.Single(x => x.Wavelength == value.Wavelength).Transmission);
        }
        var file = Path.GetTempFileName();
        try
        {
            var sweep = GratingDesign.Spectrometer.Simulate();
            await NanoSceneFile.SaveProjectAsync(file, new(scene, combined, null, sweep));
            var restored = await NanoSceneFile.LoadProjectAsync(file);
            Assert.Equal(sweep.Sweep.ToArray(), restored.Grating!.Sweep.ToArray());
            Assert.Equal(combined.Length, restored.Spectrum.Length);
            foreach (var (a,b) in combined.Zip(restored.Spectrum))
            {
                Assert.Equal(a.Resolved, b.Resolved);
                Assert.Equal(a.Orders.ToArray(), b.Orders.ToArray());
                Assert.Equal(a.BlochReview, b.BlochReview);
                Assert.Equal(a.Polarized, b.Polarized);
            }
            Assert.True(NanoFdtdCsv.Available(NanoFdtdTable.Trace, restored.Spectrum));
            await NanoFdtdCsv.ExportAsync(file, NanoFdtdTable.Trace, restored.Spectrum);
            var rows = File.ReadAllLines(file);
            Assert.Equal(maps[1].Step + 2, rows.Length);
            Assert.Contains(",2,Hy,s,", rows[1]);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task BothMeshesAndRawProbesSurviveSavingAndEditedFilesAreRejected()
    {
        var scene = Mixed with { Finite = Mixed.Finite! with { VerifyMesh = true } };
        var result = NanoFiniteSolver.Calculate(scene);
        var file = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveAsync(file, scene);
            var json = await File.ReadAllTextAsync(file);
            Assert.Contains("micro-optics-scene-v14", json);
            await File.WriteAllTextAsync(file, json.Replace("scene-v14", "scene-v13"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(file));
            await NanoSceneFile.SaveProjectAsync(file, new(scene, [], result));
            var loaded = await NanoSceneFile.LoadProjectAsync(file);
            foreach (var (a,b) in result.AllFields().Zip(loaded.FiniteField!.AllFields()))
            {
                Assert.Equal(a.FieldMesh!.CoarseValues.ToArray(), b.FieldMesh!.CoarseValues.ToArray());
                Assert.Equal(a.FieldMesh.Passed, b.FieldMesh.Passed);
                Assert.Equal(a.Trace!.Samples.ToArray(), b.Trace!.Samples.ToArray());
                Assert.Equal(a.Trace.Windows.ToArray(), b.Trace.Windows.ToArray());
                Assert.Equal(a.Values.ToArray(), b.Values.ToArray());
            }
            var saved = await File.ReadAllTextAsync(file);
            Assert.Contains("\"MeshStep\":20", saved);
            await File.WriteAllTextAsync(file, saved.Replace("\"MeshStep\":20", "\"MeshStep\":10"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadProjectAsync(file));
            await File.WriteAllTextAsync(file, saved.Replace("\"MonitorIndex\":1", "\"MonitorIndex\":0"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadProjectAsync(file));
            await File.WriteAllTextAsync(file, saved.Replace("\"Width\":5,", "\"Width\":6,"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadProjectAsync(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task LocalSpectraRetainOrderAndRejectedMeshDiagnostics()
    {
        var file = Path.GetTempFileName();
        try
        {
            var plate = Plate with
            {
                AdditionalMonitors = null, BlochBand = new(600, 600, false),
                CheckMesh = true, IncidenceDegrees = 80, AzimuthDegrees = 145
            };
            var data = NanoSpectrumSolver.Calculate(plate);
            var point = Assert.Single(data);
            Assert.False(point.Resolved);
            await NanoSceneFile.SaveProjectAsync(file, new(plate, data));
            var restored = Assert.Single((await NanoSceneFile.LoadProjectAsync(file)).Spectrum);
            Assert.False(restored.Resolved);
            Assert.Equal(point.MeshReview!.MaximumPowerChange, restored.MeshReview!.MaximumPowerChange);
            Assert.Equal(point.MeshReview.Fine.BlochReview, restored.MeshReview.Fine.BlochReview);
            Assert.Equal(point.Field!.Values.ToArray(), restored.Field!.Values.ToArray());
            var rcwa = NanoScene.Example with { Structures = [], Precision = new(600, 600, .25, 3) };
            var spectrum = NanoSpectrumSolver.Calculate(rcwa);
            await NanoSceneFile.SaveProjectAsync(file, new(rcwa, spectrum));
            var copy = Assert.Single((await NanoSceneFile.LoadProjectAsync(file)).Spectrum);
            Assert.NotNull(copy.OrderReview);
            Assert.Equal(Assert.Single(spectrum), copy);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void EveryMemberIsValidatedBeforePropagation()
    {
        var scene = Mixed;
        var domain = scene.Finite!;
        var extra = domain.AdditionalSources!.Single();
        var monitor = scene.AdditionalMonitors!.Single();
        foreach (var bad in new[]
        {
            scene with { Finite = domain with { AdditionalSources = [extra with { Dipole = extra.Dipole with { XNm = 70 } }] } },
            scene with { Finite = domain with { AdditionalSources = [extra with { WavelengthNm = 42 }] } },
            scene with { Finite = domain with { AdditionalSources = Enumerable.Repeat(extra,16).ToArray() } },
            scene with { AdditionalMonitors = [monitor with { IsS = true }] },
            scene with { AdditionalMonitors = [monitor with { OffsetNm = 90 }] },
            scene with { AdditionalMonitors = Enumerable.Repeat(monitor,16).ToArray() },
            scene with { Structures = [scene.Structures[0] with { VoxelMask = "01\n1" }] },
            scene with { Structures = [scene.Structures[0] with { VoxelMask = "00\n00" }] },
            scene with { Structures = [scene.Structures[0] with { VoxelMask = "11\n00\n\n11\nON" }] }
        }) Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(bad));
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(Plate with
        {
            AdditionalMonitors = [monitor with { WavelengthNm = 612.3 }]
        }));
    }
}
