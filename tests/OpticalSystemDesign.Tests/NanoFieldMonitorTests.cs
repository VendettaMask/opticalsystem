using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoFieldMonitorTests
{
    private static NanoScene Plate => NanoScene.Example with
    {
        Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false,
        IncidenceDegrees = 45, AzimuthDegrees = 37, SourceZ = 1075, MonitorZ = 847.5, TimeWindowFs = 200,
        FieldMonitor = new(NanoFieldPlane.XZ, 0, NanoFieldComponent.Ex, 600)
    };

    private sealed class Frames(Action<NanoFieldSlice> receive) : IProgress<NanoFieldSlice>
    {
        public void Report(NanoFieldSlice value) => receive(value);
    }

    [Theory]
    [InlineData(NanoFieldComponent.Ex, false, -.3950170851934477, .27833414806028545, false)]
    [InlineData(NanoFieldComponent.Hy, true, -.16263905017163607, .36904167506293956, false)]
    [InlineData(NanoFieldComponent.Ex, false, -.3950170851934477, .27833414806028545, true)]
    [InlineData(NanoFieldComponent.Hy, true, -.16263905017163607, .36904167506293956, true)]
    public void ComplexFieldMatchesOriginalPointDftAndDoesNotChangeThePower(NanoFieldComponent c,
        bool isS, double real, double imaginary, bool tilted)
    {
        var monitor = Plate.FieldMonitor! with { Component = c, IsS = isS };
        if (tilted)
            monitor = monitor with
            {
                Plane = NanoFieldPlane.Oblique, OffsetNm = 320, Section = new(0, 0, 60, 80, 30, 40)
            };
        var model = Plate with { FieldMonitor = monitor };
        var cell = new NanoUnitCell(model);
        var grid = NanoFdtd.Plan(cell);
        var live = new List<NanoFieldSlice>();
        var result = NanoFdtd.ScanBloch(cell, grid, null, [600], null, default, new Frames(live.Add)).Single();
        var slice = Assert.IsType<NanoFieldSlice>(result.Field);
        Assert.True(slice.IsFrequencyDomain);
        Assert.Equal(16662, slice.Step);
        Assert.Equal((slice.Step - (isS ? .5 : 0)) * grid.Dt / 299.792458, slice.TimeFs, 10);
        int i = tilted ? slice.Values.Count / 2 :
            (int)((320 - slice.BottomNm) / slice.DvNm) * slice.Width + slice.Width / 2;
        Assert.InRange((slice.Values[i] - new Complex(real, imaginary)).Magnitude, 0, 1e-12);
        Assert.NotEmpty(live);
        Assert.All(live, v =>
        {
            Assert.False(v.IsFrequencyDomain);
            Assert.Equal(slice.Monitor, v.Monitor);
            Assert.True(v.TimeFs <= slice.TimeFs);
        });
        var reference = new NanoUnitCell(model with { FieldMonitor = null });
        var power = Assert.Single(NanoFdtd.ScanBloch(reference, grid, null, [600], null, default));
        Assert.Equal(power, result with { Field = null });
    }

    [Fact]
    public void RealBroadbandUsesCustomPmlAndRetainsTheActualSPolarizedField()
    {
        var scene = NanoScene.Example with
        {
            Structures = [new("SiO2", NanoShape.Box, NanoMaterial.Silica, 10, 20, 20, 60, 40, 20, 1, 1, 0, 0, 30)],
            Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false, SourceZ = 1075, MonitorZ = 845,
            TimeWindowFs = 100, Pml = new(320, 1e-12, 2),
            FieldMonitor = new(NanoFieldPlane.XY, 30, NanoFieldComponent.Hx, 600, true)
        };
        var samples = NanoSpectrumSolver.Calculate(scene);
        var point = Assert.Single(samples, p => p.Field != null);
        Assert.Equal(600, point.Wavelength);
        var flux = Assert.IsType<NanoPolarizedFlux>(point.Polarized);
        Assert.False(flux.SharedBySymmetry);
        Assert.NotEqual(flux.PT, flux.ST);
        Assert.Equal(point.Transmission, .5 * (flux.PT + flux.ST), 13);
        Assert.Equal(point.Reflection, .5 * (flux.PR + flux.SR), 13);
        var slice = point.Field!;
        Assert.Equal((4, 2, 8904), (slice.Width, slice.Height, slice.Step));
        var reference = new Complex(-.014730551174921867, .14876657138607177);
        Assert.InRange((slice.Values[6] - reference).Magnitude, 0, 1e-12);
    }

    [Fact]
    public void NormalPlateMarksTheSharedPowerPassAndStillRecordsTheActualSField()
    {
        var scene = Plate with
        {
            IncidenceDegrees = 0, AzimuthDegrees = 0,
            FieldMonitor = new(NanoFieldPlane.XY, 30, NanoFieldComponent.Ey, 600, true)
        };
        var point = Assert.Single(NanoSpectrumSolver.Calculate(scene), p => p.Field != null);
        var flux = Assert.IsType<NanoPolarizedFlux>(point.Polarized);
        Assert.True(flux.SharedBySymmetry);
        Assert.Equal((point.Transmission, point.Reflection), (flux.PT, flux.PR));
        Assert.Equal((flux.PT, flux.PR), (flux.ST, flux.SR));
        Assert.Contains(point.Field!.Values, value => value.Magnitude > 0);
    }

    [Fact]
    public void FineGridOnlyAndUnresolvedFieldRemainsRaw()
    {
        var cell = new NanoUnitCell(Plate with
        {
            CheckMesh = true, MeshStep = 20, IncidenceDegrees = 80, AzimuthDegrees = 145,
            TimeWindowFs = 100, FieldMonitor = new(NanoFieldPlane.YZ, 0, NanoFieldComponent.Hz, 600, true)
        });
        var (fine, coarse) = NanoFdtd.PlanPair(cell);
        var result = NanoFdtd.ScanBloch(cell, fine, coarse, [600], null, default).Single();
        Assert.False(result.Resolved);
        Assert.Same(result.Field, result.MeshReview!.Fine.Field);
        Assert.NotNull(result.Field);
        Assert.Null(result.MeshReview.Coarse.Field);
        Assert.Equal(fine.Mesh.Step, result.Field.DvNm);
    }

    [Fact]
    public void MonitorCannotSilentlySnapToAnotherWavelengthOrWrapToAnotherUnitCell()
    {
        foreach (var monitor in new[]
        {
            new NanoFieldMonitor(NanoFieldPlane.XY, 0, NanoFieldComponent.Ex, 600.1),
            new NanoFieldMonitor(NanoFieldPlane.XZ, 200, NanoFieldComponent.Ey, 600),
            new NanoFieldMonitor(NanoFieldPlane.XY, 1500, NanoFieldComponent.Hx, 600)
        })
        {
            var cell = new NanoUnitCell(Plate with { FieldMonitor = monitor });
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(cell.Scene));
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(cell.Scene));
        }
    }

    [Fact]
    public void ExplicitRealSProbeDoesNotSubstituteTheEquivalentPFieldOrChangeSpectrum()
    {
        var scene = Plate with
        {
            IncidenceDegrees = 0, MeshStep = 20, TimeWindowFs = 100,
            FieldMonitor = new(NanoFieldPlane.XZ, 0, NanoFieldComponent.Ey, 600, true)
        };
        var control = NanoSpectrumSolver.Calculate(scene with { FieldMonitor = null });
        var recorded = NanoSpectrumSolver.Calculate(scene);
        var sample = recorded[150];
        Assert.NotNull(sample.Field);
        Assert.Contains(sample.Field.Values, z => z.Magnitude > 1e-4);
        recorded[150] = sample with { Field = null };
        Assert.Equal(control, recorded);
    }

    [Fact]
    public void FrequencyGridReconstructsTheReflectedHalfOfTheUnitCell()
    {
        var scene = Plate with
        {
            Structures = [new("SiO2", NanoShape.Box, NanoMaterial.Silica, 10, 20, 10, 60, 80, 10, 1, 1, 0, 0, 30)],
            IncidenceDegrees = 0, BlochBand = new(600, 600, false), TimeWindowFs = 100,
            FieldMonitor = new(NanoFieldPlane.XY, 30, NanoFieldComponent.Ex, 600)
        };
        var frame = Assert.Single(NanoSpectrumSolver.Calculate(scene)).Field!;
        Assert.Equal(8, frame.Width);
        Assert.True(frame.Values[4].Magnitude > 1e-4);
        for (int i = 1; i < 4; i++)
            Assert.InRange((frame.Values[4 + i] - frame.Values[4 - i]).Magnitude, 0, 1e-12);
    }

    // 09-12-material-p.ctl from the serial Meep 1.25.0 reference.
    [Theory]
    [InlineData(NanoMaterial.Silica, false, false, 1.33784374840355, 0, 1.0472825075462227)]
    [InlineData(NanoMaterial.Silicon, false, false, 2.1301344589572335, .002582376486081603, 1.0884510721276948)]
    [InlineData(NanoMaterial.Silicon, true, false, 2.130113468127135, 0, 2.130113468127135)]
    [InlineData(NanoMaterial.Silicon, true, true, 1.9681190635991597, 0, 1.9681190635991594)]
    public void IndexUsesTheActualYeeMaterialAndMeepEpsilonQuery(NanoMaterial mat, bool fixedFrequency,
        bool average, double n, double k, double right)
    {
        var scene = NanoScene.Example with
        {
            Structures = [new("Ridge", NanoShape.Box, mat, 10, 20, 20, 60, 40, 20, 1, 1, 0, 0, 30)],
            Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false, SourceZ = 1075, MonitorZ = 845,
            TimeWindowFs = 100, Pml = fixedFrequency ? null : new(320, 1e-12, 2),
            BlochBand = fixedFrequency ? new(600, 600, false) : null, SubpixelInterfaces = average,
            FieldMonitor = new(NanoFieldPlane.XY, 30, NanoFieldComponent.Ez, 600)
        };
        NanoDielectricSlice? first = null;
        var run = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd, live: new Frames(f =>
        {
            first ??= f.Dielectric;
            Assert.Same(first, f.Dielectric);
        }));
        var field = run.Single(r => r.Field != null).Field!;
        var d = Assert.IsType<NanoDielectricSlice>(field.Dielectric);
        Assert.Same(first, d);
        Assert.Equal(!fixedFrequency, d.UsesLorentzPoles);
        Assert.Equal(field.Width * field.Height, d.Permittivity.Count);
        Assert.Equal(Complex.One, d.IndexAt(4));
        Assert.InRange((d.IndexAt(5) - new Complex(n, k)).Magnitude, 0, 1e-12);
        Assert.Equal(right, d.IndexAt(7).Real, 12);
    }

    // Native Scheme 08-trace-p/s.ctl, at x=3, y=-2, z=315.6 nm.
    [Theory]
    [InlineData(false, -.0028569466542348455, -.20513372055228904, .5939177717342133)]
    [InlineData(true, -.05783838375188963, -.20145499278524817, .3958258983268181)]
    public void PointRecordAndDecayWindowsMatchMeepWithoutChangingTheMonitor(bool s, double re, double im, double ratio)
    {
        var monitor = new NanoFieldMonitor(NanoFieldPlane.XZ, 0, s ? NanoFieldComponent.Hy : NanoFieldComponent.Ex, 600, s);
        var cell = new NanoUnitCell(Plate with { FieldMonitor = monitor with { Probe = new(3, -2, 315.6) } });
        var grid = NanoFdtd.Plan(cell);
        var sample = Assert.Single(NanoFdtd.ScanBloch(cell, grid, null, [600], null, default,
            new Frames(frame => Assert.Null(frame.Trace))));
        var trace = Assert.IsType<NanoTimeTrace>(sample.Field!.Trace);
        Assert.Equal(16663, trace.Samples.Count);
        var medium = sample.Field.Dielectric!;
        Assert.True(medium.UsesLorentzPoles);
        Assert.All(medium.Permittivity.Skip(22 * sample.Field.Width).Take(sample.Field.Width),
            eps => Assert.InRange((eps - 2.125596056796592).Magnitude, 0, 1e-12));
        Assert.Equal(Complex.Zero, trace.Samples[0]);
        Assert.InRange((trace.Samples[1994] - new Complex(re, im)).Magnitude, 0, 1e-12);
        Assert.Equal(26, trace.Windows.Count);
        Assert.Equal(636, trace.Windows[0].Step);
        Assert.Equal(ratio, trace.Windows[4].Ratio!.Value, 12);
        Assert.Equal(sample.Field.TimeFs, trace.SampleTimeFs(trace.Samples.Count - 1), 10);
        Assert.Equal((636 - (s ? .5 : 0)) * grid.Dt / 299.792458, trace.SampleTimeFs(636), 12);
        Assert.Equal(636 * grid.Dt / 299.792458, trace.Windows[0].TimeFs, 12);
        var control = new NanoUnitCell(Plate with { FieldMonitor = monitor });
        var baseline = Assert.Single(NanoFdtd.ScanBloch(control, grid, null, [600], null, default));
        Assert.Equal(baseline with { Field = null }, sample with { Field = null });
        Assert.Equal(baseline.Field!.Values, sample.Field.Values);
        Assert.Null(baseline.Field.Trace);
    }

    [Fact]
    public void RealZeroTraceDoesNotReportAFalseDecayAndShortRecordsKeepTheirSamples()
    {
        var scene = Plate with
        {
            IncidenceDegrees = 0, TimeWindowFs = 100, MeshStep = 20,
            FieldMonitor = new(NanoFieldPlane.XZ, 0, NanoFieldComponent.Ez, 600) { Probe = new(0, 0, 0) }
        };
        var trace = NanoSpectrumSolver.Calculate(scene)[150].Field!.Trace!;
        Assert.NotEmpty(trace.Windows);
        Assert.All(trace.Windows, window => Assert.Null(window.Ratio));
        Assert.All(trace.Samples, z => Assert.Equal(Complex.Zero, z));
        var longWindow = scene with { FieldMonitor = scene.FieldMonitor with { Probe = new(0, 0, 0, 1000) } };
        var incomplete = NanoSpectrumSolver.Calculate(longWindow)[150].Field!.Trace!;
        Assert.Empty(incomplete.Windows);
        Assert.Equal(trace.Samples, incomplete.Samples);
    }

    [Fact]
    public void ProbeBoundsAndDecayWindowAreCheckedDuringPlanning()
    {
        // A plate without patterned structures has a 300 nm lateral period.
        var edge = Plate with { FieldMonitor = Plate.FieldMonitor! with { Probe = new(150, -150, -420) } };
        NanoSpectrumSolver.PlanMesh(edge);
        foreach (var probe in new NanoTimeProbe[] { new(150.001, 0, 0), new(0, -150.001, 0), new(0, 0, -420.001),
            new(0, 0, 1195.001),
            new(0, 0, double.NaN), new(0, 0, 0, 0), new(0, 0, 0, double.PositiveInfinity) })
        {
            var scene = Plate with { FieldMonitor = Plate.FieldMonitor! with { Probe = probe } };
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(scene));
        }
    }

    [Fact]
    public async Task FieldSettingsRoundTripWithoutPersistingTheLiveFrame()
    {
        string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var scene = Plate with { Pml = new(270), FieldMonitor = new(NanoFieldPlane.YZ, 25, NanoFieldComponent.Ez, 601, true) };
            await NanoSceneFile.SaveAsync(file, scene);
            var text = await File.ReadAllTextAsync(file);
            Assert.Contains("micro-optics-scene-v8", text);
            var loaded = await NanoSceneFile.LoadAsync(file);
            Assert.Equal(scene.FieldMonitor, loaded.FieldMonitor);
            Assert.Equal(scene.Pml, loaded.Pml);
            await File.WriteAllTextAsync(file, text.Replace("scene-v8", "scene-v7"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(file));
            var probe = scene with { FieldMonitor = scene.FieldMonitor with { Probe = new(3, -2, 315.6, 12) } };
            await NanoSceneFile.SaveAsync(file, probe);
            text = await File.ReadAllTextAsync(file);
            Assert.Contains("micro-optics-scene-v9", text);
            Assert.DoesNotContain("Samples", text);
            Assert.Equal(probe.FieldMonitor, (await NanoSceneFile.LoadAsync(file)).FieldMonitor);
            await File.WriteAllTextAsync(file, text.Replace("scene-v9", "scene-v8"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(file));
        }
        finally { File.Delete(file); }
    }
}
