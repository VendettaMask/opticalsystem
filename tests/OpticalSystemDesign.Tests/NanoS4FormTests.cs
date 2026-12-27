using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoS4FormTests
{
    private static NanoScene Post(NanoS4Options options) => NanoScene.Example with
    {
        IncidenceDegrees = 30, AzimuthDegrees = 90, SubpixelInterfaces = true,
        Structures = [NanoStructure.Pillars with { Radius = 90 }],
        Precision = new(573, 573, .25, 3), S4 = options
    };

    // Independent S4 executable, 7fd00a2316, validation/rechecks/2026-12-27/micro-s4-forms/native.ps1 -Orders 3.
    [Theory]
    [InlineData(NanoS4Form.Closed, false, 0.85820567744549991, 0.14179368658626257, 0.64871233289598662, 0.35128702186927424)]
    [InlineData(NanoS4Form.Normal, false, 0.93395606654903329, 0.066442761945288642, 0.86109522812853734, 0.019331205085806338)]
    [InlineData(NanoS4Form.Vector, false, 0.92852611286338038, 0.068327504022089786, 1.0069288332208379, 0.16955856135587941)]
    [InlineData(NanoS4Form.Jones, false, 0.93099023483465304, 0.068788552707473874, 0.95430128435916084, 0.050528985530670326)]
    [InlineData(NanoS4Form.Fft, false, 0.85834018834678705, 0.14165917173445317, 0.64439326124505092, 0.35560609214590438)]
    [InlineData(NanoS4Form.FftNormal, false, 0.90352536507633596, 0.10512975213496289, 0.91530225944759702, 0.0035048146294662887)]
    [InlineData(NanoS4Form.FftVector, false, 0.8837110459279135, 0.11451861730491049, 0.59724367387508037, 0.76498093274788403)]
    [InlineData(NanoS4Form.FftJones, false, 0.84996903320975548, 0.14830852874695025, 0.9804348620998139, 0.029428148575084662)]
    [InlineData(NanoS4Form.Subpixel, false, 0.85621868900807496, 0.1437806714854071, 0.99631936210115046, 0.0036800135179815853)]
    [InlineData(NanoS4Form.Experimental, false, 0.9223425049487074, 0.077657280565431183, 0.65830486748498407, 0.3416944211386484)]
    [InlineData(NanoS4Form.Closed, true, 0.87644469055424212, 0.1235546634714588, 0.59497663869873041, 0.4050227630700462)]
    [InlineData(NanoS4Form.Normal, true, 0.96164244864181592, 0.037272054138715989, 0.94567508310213033, 0.051992360718108116)]
    [InlineData(NanoS4Form.Vector, true, 0.95256950155446418, 0.045869291430226257, 0.92625858970455988, 0.07561659374959806)]
    [InlineData(NanoS4Form.Jones, true, 0.9624616128837048, 0.037895459651727983, 0.94418809401332893, 0.05633004984009702)]
    [InlineData(NanoS4Form.Fft, true, 0.91630049043995998, 0.083695165989805129, 0.81406737350379599, 0.18581440658195231)]
    [InlineData(NanoS4Form.FftNormal, true, 0.98349432759447253, 0.044143654609946369, 0.91510519442790517, 0.07252423637228346)]
    [InlineData(NanoS4Form.FftVector, true, 0.9435427797214806, 0.073225480879913943, 0.86285228412849835, 0.15813297555758155)]
    [InlineData(NanoS4Form.FftJones, true, 0.98157327850670306, 0.066783963424935505, 0.90143580543457014, 0.083543631267914115)]
    public void EveryScalarFormPreservesBothPolarizationsAndTheRawPowerCheck(
        NanoS4Form form, bool lanczos, double pt, double pr, double st, double sr)
    {
        var scene = Post(new(form, 8, lanczos, 1.25, 2));
        var sample = Assert.Single(NanoSpectrumSolver.Calculate(scene, NanoSolver.Rcwa));
        var review = Assert.IsType<NanoOrderReview>(sample.OrderReview);
        var p = sample.Polarized!;
        Assert.Equal(pt, p.PT, tolerance: 1e-10);
        Assert.Equal(pr, p.PR, tolerance: 1e-10);
        Assert.Equal(st, p.ST, tolerance: 1e-10);
        Assert.Equal(sr, p.SR, tolerance: 1e-10);
        bool invalid = pt + pr > 1.0000001 || st + sr > 1.0000001;
        Assert.Equal(invalid, sample.RcwaPowerInvalid);
        if (invalid) Assert.False(sample.Resolved);
        if (form == NanoS4Form.Closed && !lanczos) Assert.Null(review.Direct);
        else Assert.Equal(.6487123328959866, review.Direct!.Polarized!.ST, tolerance: 1e-10);
    }

    [Fact]
    public void CircularUsesTheSameShellForTheControlAndTheSelectedForm()
    {
        var scene = Post(new(NanoS4Form.FftJones, 8, true, 1.25, 2, true));
        var sample = Assert.Single(NanoSpectrumSolver.Calculate(scene, NanoSolver.Rcwa));
        Assert.Equal(.9568644072630246, sample.Polarized!.PT, tolerance: 1e-10);
        Assert.Equal(.9005800128778091, sample.Polarized.ST, tolerance: 1e-10);
        Assert.Equal(.6393183862333687, sample.OrderReview!.Direct!.Polarized!.ST, tolerance: 1e-10);
        Assert.False(sample.Resolved);
    }

    [Fact]
    public void RejectsInvalidOrIgnoredCombinationsAndAmbiguousLegacySettings()
    {
        NanoS4Options[] bad =
        [
            new((NanoS4Form)84), new(Resolution: 0), new(Resolution: 65), new(Width: double.NaN),
            new(Width: 0), new(Power: 0), new(NanoS4Form.Subpixel, Lanczos: true),
            new(NanoS4Form.Experimental, Lanczos: true)
        ];
        foreach (var option in bad) Assert.Throws<InvalidDataException>(() => Post(option).Validate());
        var scene = Post(new(NanoS4Form.Fft));
        Assert.Throws<InvalidDataException>(() => (scene with
            { Precision = scene.Precision! with { CircularNormals = true } }).Validate());
        foreach (int resolution in new[] { 2, 3 })
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(
                Post(new(NanoS4Form.Fft, resolution)), NanoSolver.Rcwa));
    }

    [Theory]
    [InlineData(NanoS4Form.Jones, false, true, 0, 0, .48041330439487895, .17430652168906888)]
    [InlineData(NanoS4Form.Fft, true, true, -1, 0, 7.884085426372158e-9, 2.5184836339569018e-8)]
    [InlineData(NanoS4Form.Subpixel, false, false, -1, -1, .012270016102429742, .03771443223747404)]
    public void OffsetLayersPreserveTheIndividualOrderPowers(NanoS4Form form, bool smooth, bool ridge,
        int m, int n, double t, double r)
    {
        var top = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box, Width = 360, Length = ridge ? 660 : 240,
            Height = 90, Z = 175, PitchX = 800, PitchY = 660
        };
        var bottom = top with
        {
            Shape = ridge ? NanoShape.Box : NanoShape.Cylinder, Material = NanoMaterial.Silica,
            X = 105, Y = ridge ? 0 : -70, Z = 65, Width = 230, Radius = 115, Height = 130
        };
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 22, AzimuthDegrees = 31, Structures = [top, bottom],
            S4 = new(form, 8, smooth, 1.25, 2)
        };
        var p = new NanoRcwa(new NanoUnitCell(scene), ridge ? 5 : 3).Orders(574)[0];
        var actual = p.Single(o => o.M == m && o.N == n);
        Assert.Equal(t, actual.Transmission, tolerance: 1e-11);
        Assert.Equal(r, actual.Reflection, tolerance: 1e-11);
        if (scene.RcwaOptions.Discrete)
        {
            var wrapped = new NanoUnitCell(scene with { Structures = [top, bottom with { X = 350 }] });
            Assert.Throws<InvalidDataException>(() => new NanoRcwa(wrapped, 3));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdvancedOptionsRoundTripAndRejectSilentDowngrades(bool precision)
    {
        var path = Path.GetTempFileName();
        try
        {
            var scene = Post(new(NanoS4Form.FftNormal, 12, true, 1.25, 3, true));
            if (!precision) scene = scene with { Precision = null };
            await NanoSceneFile.SaveAsync(path, scene);
            var restored = await NanoSceneFile.LoadAsync(path);
            Assert.Equal(scene.Precision, restored.Precision);
            Assert.Equal(scene.S4, restored.S4);
            var data = await File.ReadAllTextAsync(path);
            Assert.Contains("micro-optics-scene-v6", data);
            foreach (var invalid in new[] { data.Replace("scene-v6", precision ? "scene-v5" : "scene-v4"),
                         data.Replace("\"FftNormal\"", "6"), data.Replace("FftNormal", "Unknown") })
            {
                await File.WriteAllTextAsync(path, invalid);
                await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
            }
        }
        finally { File.Delete(path); }
    }
}
