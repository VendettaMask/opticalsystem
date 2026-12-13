using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialCrystalTests
{
    private static string FileFor(string prefix) => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath.StartsWith("Birefringence/" + prefix, StringComparison.OrdinalIgnoreCase)).FilePath;

    private static NonSequentialDocument Open(string prefix)
    {
        var read = ZemaxNonSequentialReader.Read(FileFor(prefix));
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        return read.Document!;
    }

    [Theory]
    [InlineData("Extraordinary dispersion", 100000, 1)]
    [InlineData("Imaging through", 1000000, 1)]
    [InlineData("Wollaston", 1, 2)]
    public async Task CrystalImportsDrawEditableSolidAndReopenWithVersionGuard(string prefix, int rays, int crystals)
    {
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(FileFor(prefix));
        await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.NotEmpty(scene.ThreeDimensional!.Rays);
        var objects = app.NonSequential.GetDocument().Objects;
        var volumes = objects.Where(o => o.Parameters.Waveplate is { SplitEigenmodes: true }).ToArray();
        Assert.Equal(crystals, volumes.Length);
        foreach (var volume in volumes)
            Assert.Contains(scene.ThreeDimensional.Surfaces, s => s.SurfaceNumber == volume.ObjectNumber && s.Faces.Count > 0);
        var item = volumes[0];
        var original = item.Parameters.Waveplate!;
        var edited = original with { LocalAxis = new(1, 0, 0), TraceReflections = !original.TraceReflections };
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(item) with
            { Parameters = item.Parameters with { Waveplate = edited } });
        Assert.True(app.Documents.Undo());
        Assert.Equal(original, app.NonSequential.GetDocument().Objects.Single(o => o.Id == item.Id).Parameters.Waveplate);
        Assert.True(app.Documents.Redo());
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("crystal.staropt");
        await app.Documents.SaveAsync(path);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var imported = Open(prefix);
        Assert.Equal(imported.Wavelengths, saved.Wavelengths);
        Assert.Equal(imported.InactiveSystemWavelengths, saved.InactiveSystemWavelengths);
        Assert.Equal(prefix == "Extraordinary dispersion" ? 22 : 23, saved.InactiveSystemWavelengths!.Count);
        Assert.Equal(edited, saved.FindObject(item.Id).Parameters.Waveplate);
        Assert.Equal(rays, NonSequentialDocumentTracer.SourceRayCount(saved));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 74);
    }

    [Fact]
    public void OnlyDeclaredSystemWavelengthsAreActiveAndReservedRowsRemainLossless()
    {
        var read = ZemaxNonSequentialReader.Read(FileFor("Extraordinary dispersion"));
        var doc = read.OpenDocument();
        Assert.Equal([460d, 570d], doc.Wavelengths.Take(2).Select(w => Math.Round(w.Nanometers, 8)).ToArray());
        Assert.Equal(52, doc.Wavelengths.Count); // 2 system rows plus 50 source-specific bands.
        Assert.Equal(24, read.Records.Count(r => r.Keyword == "WAVM"));
        var reserved = doc.InactiveSystemWavelengths!;
        Assert.Equal(22, reserved.Count);
        Assert.All(reserved, w => Assert.False(w.IsPrimary));
        var json = System.Text.Json.JsonSerializer.Serialize(doc);
        var reopened = System.Text.Json.JsonSerializer.Deserialize<NonSequentialDocument>(json)!.Clone();
        Assert.Equal(doc.Wavelengths, reopened.Wavelengths);
        Assert.Equal(reserved, reopened.InactiveSystemWavelengths);
        var original = string.Join("\n", read.Records.Where(r => r.Keyword != "FTYP").Select(r => r.Original));
        var legacy = ZemaxNonSequentialReader.Parse(original).Document!;
        Assert.Null(legacy.InactiveSystemWavelengths);
        Assert.Equal(legacy.Wavelengths.Take(24), reopened.Wavelengths.Take(2).Concat(reserved));
        Assert.Equal(legacy.Objects[0].Parameters is SourceParameters s ? s.Physics!.Spectrum : null,
            Assert.IsAssignableFrom<SourceParameters>(reopened.Objects[0].Parameters).Physics!.Spectrum);
    }

    [Fact]
    public void UniformRectangleUsesTheReservedSpectralAndVerticalSobolCoordinates()
    {
        var source = Open("Imaging through").Objects[0].Parameters;
        Assert.True(NonSequentialSobolSource.UsesRectangleTransform(source));
        var sobol = new NonSequentialSobolSource(1);
        Vector3D[] expected = [new(0, 0, 0), new(-3, 3, 0), new(3, -3, 0), new(-1.5, 1.5, 0),
            new(4.5, -4.5, 0), new(-4.5, -1.5, 0), new(1.5, 4.5, 0), new(-2.25, -2.25, 0)];
        for (var i = 0; i < expected.Length; i++)
        {
            sobol.BeginRay(i);
            Assert.Equal(expected[i], sobol.Rectangle(12, 12));
            sobol.BeginRay(i);
            _ = sobol.NextDouble();
            Assert.Equal(expected[i], sobol.Rectangle(12, 12));
        }
        Assert.False(NonSequentialSobolSource.UsesRectangleTransform(new SourceRectangleParameters()));
    }

    [Fact]
    public void ContactPreservesPhaseMomentumAndSplitsThroughBothCrystals()
    {
        var doc = Open("Wollaston");
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var hits = trace.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.DetectorHit)
            .OrderBy(b => b.Segments[^1].OutgoingDirection.Y).ToArray();
        Assert.Equal(2, hits.Length);
        Assert.All(hits, hit => Assert.Equal(4, hit.Segments.Count));
        Assert.Equal(-.1257152138363271, hits[0].Segments[^1].OutgoingDirection.Y, 12);
        Assert.Equal(-.04755063777607088, hits[1].Segments[^1].OutgoingDirection.Y, 12);
        Assert.Equal(1.4699098060898725, hits[0].Segments[1].IncidentField!.RefractiveIndex, 12);
        Assert.Equal(1.511129033112756, hits[0].Segments[2].IncidentField!.RefractiveIndex, 12);
        Assert.InRange(Math.Abs(trace.EnergyBalance.DetectorPowerWatts - .9999999800400305), 0, 1e-9);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
        var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, trace.Branches).Single();
        Assert.Equal(trace.Detectors.Single().PowerByWavelength[1], replay.PowerByWavelength[1]);
    }

    [Fact]
    public void ExtraordinaryWalkoffPropagatesOppositeTheProjectedCrystalAxis()
    {
        var axis = new Vector3D(1, 1, 1) / Math.Sqrt(3);
        var glass = new CrystalMedium(1.6615382078635361, 1.48780942062, axis);
        var air = CrystalMedium.Isotropic(1);
        Vector3D z = new(0, 0, 1);
        var field = NonSequentialFieldState.Create(z, null, "unpolarized");
        var modes = NonSequentialCrystal.Split(air, false, glass, z, z, field, null);
        var e = modes.Single(m => m.Extraordinary && !m.Reflected);
        Assert.Equal(-.0703833913, e.Direction.X, 9);
        Assert.Equal(e.Direction.X, e.Direction.Y, 12);
        Assert.Equal(1.5318847432842444, e.PhaseIndex, 10);
        Assert.Equal(1, modes.Sum(m => m.Fraction), 12);
        Assert.All(modes, m => Assert.Equal(1, m.Field.Power, 12));
        var exit = NonSequentialCrystal.Split(glass, true, air, e.Direction, -z, e.Field, null);
        var image = exit.Single(m => !m.Reflected);
        Assert.InRange((image.Direction - z).Length, 0, 1e-12);
        Assert.Equal(.9562542941201616, image.Fraction, 9);
        Assert.Equal(1, exit.Sum(m => m.Fraction), 12);
    }

    [Fact]
    public void SparseScalarPlanesShareTheHardBudgetAndPreserveReconstruction()
    {
        var doc = Open("Extraordinary dispersion");
        var budget = new NonSequentialStokesStorage(doc);
        Assert.True(budget.SparseScalar);
        Assert.Equal(100000, NonSequentialDocumentTracer.SourceRayCount(doc));
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(NonSequentialTracePurpose.Layout));
        var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, trace.Branches);
        Assert.Equal(2, trace.Detectors.Count);
        foreach (var frame in trace.Detectors)
        {
            Assert.True(frame.TotalPowerWatts > 0);
            var actual = replay.Single(d => d.DetectorId == frame.DetectorId);
            foreach (var (wave, values) in frame.PowerByWavelength)
            {
                Assert.Equal(frame.PixelsX * frame.PixelsY, values.Count);
                Assert.Equal(values, actual.PowerByWavelength[wave]);
                Assert.Equal(frame.HitCountByWavelength![wave], actual.HitCountByWavelength![wave]);
                Assert.Equal(frame.AngularPowerByWavelength![wave], actual.AngularPowerByWavelength![wave]);
                Assert.Equal(frame.AngularHitCountByWavelength![wave], actual.AngularHitCountByWavelength![wave]);
            }
        }
        for (int i = 0; i < NonSequentialDocument.MaximumDetectorPixelWavelengths / 256; i++) budget.ReserveBand();
        Assert.Throws<InvalidOperationException>(budget.ReserveCell);
        doc.TraceSettings = doc.TraceSettings with { CoherentDetection = true };
        Assert.Throws<InvalidOperationException>(doc.Validate);
    }
}
