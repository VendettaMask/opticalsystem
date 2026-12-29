using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Serialization;
using Parameter = OpticalSystemDesign.Application.Contracts.OptimizationVariableKind;
using Criterion = OpticalSystemDesign.Application.Contracts.QuickAdjustCriterion;

namespace OpticalSystemDesign.Tests;

public sealed class QuickAdjustTests
{
    [Theory]
    [InlineData(false, 51, 49, 52)]
    [InlineData(true, -51, -52, -49)]
    [InlineData(false, 51, 50.5, 52)]
    public async Task ThicknessPreviewPreservesModelAndCommitsOneUndoableSolution(
        bool reflected, double original, double min, double max)
    {
        using var files = new ReportTestDirectory();
        var optic = Optic.CreateBlank("Single surface");
        optic.SurfaceGroup.Replace([
            new OpticalSurface { Thickness = double.PositiveInfinity },
            new OpticalSurface { Geometry = reflected ? new StandardGeometry(-100) : new PlaneGeometry(),
                Thickness = original, SemiDiameter = 6, IsStop = true,
                InteractionModel = reflected ? new RefractiveReflectiveInteractionModel() : new ThinLensInteractionModel(50),
                IsReflective = reflected },
            new OpticalSurface { Geometry = new PlaneGeometry() }
        ]);
        optic.Aperture.Value = 2;
        optic.Fields.Clear(); optic.Fields.Add(new FieldPoint());
        optic.Wavelengths.Clear(); optic.Wavelengths.Add(new Wavelength { Nanometers = 550, IsPrimary = true });
        var path = Path.Combine(files.Path, "model.optic.json");
        await OpticJsonStore.SaveAsync(optic, path);
        using var app = WorkbenchApplication.Create();
        await app.Documents.OpenAsync(path);
        Assert.Equal(reflected, app.Prescription.GetSurfaces()[1].IsReflective);
        var revision = app.Events.Revision;
        var result = await app.Optimization.PreviewQuickAdjustAsync(new(1, Parameter.Thickness, 2, Criterion.Spot, min, max, revision));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(original, app.Prescription.GetSurfaces()[1].Thickness);
        Assert.True(result.Improved);
        Assert.InRange(result.FinalValue, min, max);
        Assert.Equal(min == 50.5, result.AtLimit);
        Assert.InRange(Math.Abs(result.FinalValue - (reflected ? -50 : Math.Max(min, 50))), 0, .02);
        Assert.Throws<InvalidOperationException>(() => app.Optimization.ApplyQuickAdjust(result with { FinalValue = 99 }));
        app.Optimization.ApplyQuickAdjust(result);
        Assert.Equal(result.FinalValue, app.Prescription.GetSurfaces()[1].Thickness);
        Assert.Throws<InvalidOperationException>(() => app.Optimization.ApplyQuickAdjust(result));
        var saved = Path.Combine(files.Path, "solution.optic.json");
        await app.Documents.SaveAsync(saved);
        var loaded = await OpticJsonStore.LoadAsync(saved);
        Assert.Equal(reflected, loaded.SurfaceGroup.Items[1].IsReflective);
        Assert.Equal(result.FinalRms, QuickAdjustMetric.Evaluate(loaded, 2, false).Radial, 7);
        // Incoming rays are parallel. The angular spread at the powered surface must be
        // nonzero and agree with free propagation to the subsequent plane.
        var outgoing = QuickAdjustMetric.Evaluate(loaded, 1, true);
        Assert.InRange(outgoing.Radial, 10, 20);
        Assert.Equal(outgoing.Radial, QuickAdjustMetric.Evaluate(loaded, 2, true).Radial, 7);
        Assert.True(app.Documents.Undo());
        Assert.Equal(original, app.Prescription.GetSurfaces()[1].Thickness);
        Assert.True(app.Documents.Redo());
        Assert.Equal(result.FinalValue, app.Prescription.GetSurfaces()[1].Thickness);
    }

    [Fact]
    public async Task RadiusSearchWorksAtAnIntermediateSurfaceAndRejectsStaleResults()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var initial = app.Prescription.GetSurfaces()[1].Radius;
        var result = await app.Optimization.PreviewQuickAdjustAsync(new(1, Parameter.Radius, 2, Criterion.AngularY,
            initial * .8, initial * 1.2, app.Events.Revision));
        Assert.True(result.Improved);
        Assert.Equal(initial, app.Prescription.GetSurfaces()[1].Radius);
        var field = app.Prescription.GetFields()[0];
        app.Prescription.UpdateField(field with { Weight = 2 });
        Assert.Throws<InvalidOperationException>(() => app.Optimization.ApplyQuickAdjust(result));
        Assert.Equal(initial, app.Prescription.GetSurfaces()[1].Radius);
        Assert.Equal(2, app.Prescription.GetFields()[0].Weight);
        var fresh = await app.Optimization.PreviewQuickAdjustAsync(result.Request with { Revision = app.Events.Revision });
        app.Optimization.ApplyQuickAdjust(fresh);
        Assert.Equal(fresh.FinalValue, app.Prescription.GetSurfaces()[1].Radius);
        Assert.True(app.Documents.Undo());
        Assert.Equal(initial, app.Prescription.GetSurfaces()[1].Radius);
    }

    [Fact]
    public async Task CurvatureSearchStartsOnAPlaneAndHonoursPickups()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var surface = app.Prescription.GetSurfaces()[1];
        app.Prescription.UpdateSurface(surface with { Radius = 0 });
        var request = new QuickAdjustRequestDto(1, Parameter.Curvature, 2, Criterion.Angular, -.08, .08, app.Events.Revision);
        var preview = await app.Optimization.PreviewQuickAdjustAsync(request);
        Assert.Equal(0, preview.InitialValue);
        Assert.True(preview.Improved);
        app.Optimization.ApplyQuickAdjust(preview);
        Assert.Equal(1 / preview.FinalValue, app.Prescription.GetSurfaces()[1].Radius, 8);
        app.Prescription.SetRadiusSolve(2, new RadiusSolveUpdateDto(RadiusSolveKind.Pickup, 1, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Optimization.PreviewQuickAdjustAsync(
            request with { SurfaceNumber = 2, EvaluationSurface = 3, Revision = app.Events.Revision }));
    }

    [Fact]
    public async Task UnchangedOutgoingAnglesDoNotProduceAnApplicableSolution()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var surface = app.Prescription.GetSurfaces()[^2];
        var revision = app.Events.Revision;
        var preview = await app.Optimization.PreviewQuickAdjustAsync(new(surface.Number, Parameter.Thickness,
            surface.Number + 1, Criterion.Angular, surface.Thickness - 1, surface.Thickness + 1, revision));
        Assert.False(preview.Improved);
        Assert.Throws<InvalidOperationException>(() => app.Optimization.ApplyQuickAdjust(preview));
        Assert.Equal(revision, app.Events.Revision);
    }

    [Fact]
    public async Task InvalidBoundsTargetsAndCancellationCannotModifyThePrescription()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var revision = app.Events.Revision;
        var request = new QuickAdjustRequestDto(1, Parameter.Radius, 2, Criterion.Spot, 1, 1000, revision);
        foreach (var invalid in new[] { request with { Minimum = double.NaN }, request with { Minimum = -1 },
            request with { EvaluationSurface = 1 }, request with { SurfaceNumber = 0 }, request with { Maximum = 1 },
            request with { Parameter = Parameter.Conic }, request with { EvaluationSurface = 100 } })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => app.Optimization.PreviewQuickAdjustAsync(invalid));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            app.Optimization.PreviewQuickAdjustAsync(request, new CancellationToken(true)));
        Assert.Equal(revision, app.Events.Revision);
        app.Documents.NewBlank();
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Optimization.PreviewQuickAdjustAsync(request));
    }

    [Fact]
    public async Task CancellationDuringASearchDoesNotCommitPartialResults()
    {
        using var app = WorkbenchApplication.Create("cooke");
        using var cancel = new CancellationTokenSource();
        var revision = app.Events.Revision;
        var original = app.Prescription.GetSurfaces()[1];
        var pending = app.Optimization.PreviewQuickAdjustAsync(new(1, Parameter.Radius, 2,
            Criterion.SpotX, original.Radius / 2, original.Radius * 2, revision), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(original.Radius, app.Prescription.GetSurfaces()[1].Radius);
    }

    [Fact]
    public void FieldAndSpectralWeightsAndBothAxesAreRespected()
    {
        var optic = Optic.CreateCookeTriplet();
        var image = optic.SurfaceGroup.Items[^1].Number;
        var fields = optic.Fields;
        QuickAdjustMetric Read(double first, double last)
        {
            foreach (var f in fields) f.Weight = 0;
            fields[0].Weight = first;
            fields[^1].Weight = last;
            return QuickAdjustMetric.Evaluate(optic, image, false);
        }
        var center = Read(1, 0);
        var edge = Read(0, 1);
        var combined = Read(1, 3);
        Assert.Equal(Math.Sqrt((center.Radial * center.Radial + 3 * edge.Radial * edge.Radial) / 4), combined.Radial, 8);
        Assert.Equal(double.Hypot(combined.X, combined.Y), combined.Radial, 8);
        Assert.Throws<InvalidOperationException>(() => Read(0, 0));
        foreach (var w in optic.Wavelengths) w.Weight = 0;
        Assert.Throws<InvalidOperationException>(() => Read(1, 0));
        optic.Wavelengths[0].Weight = 1;
        var blue = Read(1, 0);
        Assert.Single(blue.RayCounts);
        Assert.NotEqual(center.Radial, blue.Radial);
        optic.Wavelengths[0].Weight = 5;
        Assert.Equal(blue.Radial, Read(1, 0).Radial, 8);
    }
}
