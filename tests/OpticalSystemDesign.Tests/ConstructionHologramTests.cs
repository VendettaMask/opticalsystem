using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class ConstructionHologramTests
{
    [Fact]
    public void ConstructionEikonalsAndGradientsComeFromTheActualTwoOpticalSystems()
    {
        var first = Beam(50, 5); var second = Beam(100, 7);
        var profile = new ConstructedHologramPhaseProfile(first, second);
        const double x = .3, y = .4; var k = 2 * Math.PI / .00055;
        var expected = k * ((Math.Sqrt(2500 + .25) - 50) - (Math.Sqrt(10000 + .25) - 100));
        Assert.Equal(expected, profile.Phase(x, y, 550), 7);
        var gradient = profile.Gradient(x, y, 550);
        Assert.Equal(k * x * (1 / Math.Sqrt(2500 + .25) - 1 / Math.Sqrt(10000 + .25)), gradient.Dx, 7);
        Assert.Equal(k * y * (1 / Math.Sqrt(2500 + .25) - 1 / Math.Sqrt(10000 + .25)), gradient.Dy, 7);
        const double h = 1e-4;
        Assert.InRange(Math.Abs((profile.Phase(x + h, y, 550) - profile.Phase(x - h, y, 550)) / (2 * h) - gradient.Dx), 0, 1e-5);
        // Actual production playback: recording beam #2 plus the recorded fringe momentum becomes beam #1.
        second.SurfaceGroup.Items[1].InteractionModel = new DiffractivePhaseInteractionModel(profile);
        var ray = second.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, x, y, .55, aimAtStop: true).Rays.Single();
        var playback = second.SequentialRayTracer.TraceToSurface(ray, 1)!;
        Assert.Equal(x / Math.Sqrt(2500 + .25), playback.Direction.X, 9);
        Assert.Equal(y / Math.Sqrt(2500 + .25), playback.Direction.Y, 9);
        // Input mutation does not alter a frozen recording. Explicit replacement changes both phase and CMFV.
        first.SurfaceGroup.Items[0].Thickness = 60; first.SurfaceGroup.Renumber();
        Assert.Equal(expected, profile.Phase(x, y, 550), 7);
        Assert.NotEqual(profile.Phase(x, y, 550), profile.WithConstructionSystem(1, first).Phase(x, y, 550));
    }

    [Fact]
    public void CmfvSelectsTheCorrectRecordingPairRowAndFormalWeightedRms()
    {
        var optic = Playback();
        Assert.Equal(5, Value(optic, 1, 1)); Assert.Equal(7, Value(optic, 2, 1));
        Assert.Equal(Math.Sqrt((2 * 4 + .0025) / 3), Value(optic, 1, 0), 10);
        Assert.Equal(Math.Sqrt((2 * 16 + .0025) / 3), Value(optic, 2, 0), 10);
        Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, Row(3, 0)).Error);
        Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, Row(1, 99)).Error);
        var profile = (ConstructedHologramPhaseProfile)((DiffractivePhaseInteractionModel)optic.SurfaceGroup.Items[1].InteractionModel).Profile;
        var copied = profile.CreateConstructionSystem(1); copied.SurfaceGroup.Items[1].Thickness = 123;
        Assert.Equal(5, Value(optic, 1, 1));
    }

    [Fact]
    public async Task FrozenRecordingSystemsRoundtripAndRejectOlderOrInvalidPayloads()
    {
        var optic = Playback(); optic.MeritFunctionOperands.Add(Row(1, 1));
        var snapshot = optic.ToSnapshot(); Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 14 }));
        var restored = Optic.FromSnapshot(snapshot);
        Assert.Equal(Value(optic, 1, 1), Value(restored, 1, 1));
        var path = Path.Combine(Path.GetTempPath(), $"constructed-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            Assert.Equal(Value(optic, 2, 0), Value((await StarOptProjectStore.LoadAsync(path)).Configurations[0], 2, 0));
            await ZplMeritOperandTests.ForgeOlderPayload(path, 48, 47);
            await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
        }
        finally { File.Delete(path); }
        Assert.Throws<NotSupportedException>(() => new ConstructedHologramPhaseProfile(optic, Beam(100, 5)));
        var mismatched = Beam(100, 5); mismatched.Wavelengths[0].Nanometers = 650;
        Assert.Throws<ArgumentException>(() => new ConstructedHologramPhaseProfile(Beam(50, 5), mismatched));
    }

    [Fact]
    public async Task DesktopBindingIsAtomicUndoableAndRejectsStaleOrIneligibleChanges()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"recording-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        try
        {
            var first = Path.Combine(directory, "one.optic.json"); var second = Path.Combine(directory, "two.optic.json");
            await OpticJsonStore.SaveAsync(Beam(50, 5), first); await OpticJsonStore.SaveAsync(Beam(100, 7), second);
            var playback = Beam(100, 5); var target = Path.Combine(directory, "playback.optic.json"); await OpticJsonStore.SaveAsync(playback, target);
            using var app = WorkbenchApplication.Create("cooke"); await app.Documents.OpenAsync(target);
            var revision = app.Events.Revision;
            await app.Optimization.BindConstructionHologramAsync(1, first, second, 1, revision);
            Assert.True(Assert.Single(app.Optimization.GetConstructionHolograms()).IsBound);
            Assert.True(app.Documents.Undo()); Assert.False(Assert.Single(app.Optimization.GetConstructionHolograms()).IsBound);
            Assert.True(app.Documents.Redo()); Assert.True(Assert.Single(app.Optimization.GetConstructionHolograms()).IsBound);
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.Optimization.BindConstructionHologramAsync(1, first, second, 2, revision));
            Assert.Equal(1, Assert.Single(app.Optimization.GetConstructionHolograms()).Order);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static Optic Playback()
    { var optic = Beam(100, 5); optic.SurfaceGroup.Items[1].InteractionModel = new DiffractivePhaseInteractionModel(new ConstructedHologramPhaseProfile(Beam(50, 5), Beam(100, 7))); return optic; }
    internal static Optic Beam(double objectDistance, double imageDistance)
    {
        var optic = new Optic($"Recording {objectDistance}"); optic.Aperture.Kind = ApertureKind.FloatByStopSize;
        optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = objectDistance }, new() { IsStop = true, SemiDiameter = 1, Thickness = imageDistance }, new() { SemiDiameter = 5 }]);
        optic.MeritFunctionOperands.Add(new() { Type = "CTVA", Target = 3, Weight = 2, ZemaxIntegerParameters = [1, 0], ZemaxDataParameters = [0, 0, 0, 0] });
        optic.MeritFunctionOperands.Add(new() { Type = "WLEN", Target = .5, Weight = 1, ZemaxIntegerParameters = [1, 0], ZemaxDataParameters = [0, 0, 0, 0] });
        return optic;
    }
    private static MeritOperandDefinition Row(int construction, int row) => new() { Type = "CMFV", ZemaxIntegerParameters = [construction, row], ZemaxDataParameters = [0, 0, 0, 0] };
    private static double Value(Optic optic, int construction, int row)
    { var result = MeritFunctionCatalog.Evaluate(optic, Row(construction, row)); Assert.True(string.IsNullOrEmpty(result.Error), result.Error); return result.Value; }
}
