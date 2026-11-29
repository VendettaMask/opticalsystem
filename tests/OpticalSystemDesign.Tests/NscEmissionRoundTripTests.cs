using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class NscEmissionRoundTripTests
{
    [Theory]
    [InlineData(.01)]
    [InlineData(.5)]
    [InlineData(.7)]
    [InlineData(50)]
    public void DiodeSobolSamplingUsesFixedCoordinatesWithContinuousSuperGaussianDensity(double exponent)
    {
        var item = OpticalSystemDesign.Core.NonSequential.NonSequentialObjectDefinition.Create(
            OpticalSystemDesign.Core.NonSequential.NonSequentialObjectKind.SourceDiode) with
        {
            Parameters = new OpticalSystemDesign.Core.NonSequential.SourceDiodeParameters(
                new(12, exponent, 3, 1, .2, .15, exponent), new(20, exponent, 2, 1, .1, .1, exponent), AnalysisRayCount: 64)
            { Physics = new() { UseSobolSampling = true } }
        };
        var document = new OpticalSystemDesign.Core.NonSequential.NonSequentialDocument("diode", [new("d", 550, 1, true)], [item]);
        var tracer = new OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer();
        var first = tracer.Trace(document, OpticalSystemDesign.Core.Optic.CreateBlank().Materials);
        var second = tracer.Trace(document.Clone(), OpticalSystemDesign.Core.Optic.CreateBlank().Materials);
        Assert.Equal(64, first.Branches.Count);
        if (exponent == .5)
        {
            var k = first.Branches[1].FinalDirection!.Value;
            var expected = -6 * Math.Log(1 - .5 * (1 - Math.Exp(-15)));
            Assert.Equal(expected, Math.Atan2(k.X, k.Z) * 180 / Math.PI, 10);
        }
        Assert.Equal(first.Branches.Select(p => p.FinalDirection), second.Branches.Select(p => p.FinalDirection));
        Assert.All(first.Branches, p => Assert.True(double.IsFinite(p.FinalDirection!.Value.Length)));
    }

    [Theory]
    [InlineData("Fibers/Light pipe.ZMX")]
    [InlineData("Fibers/Fiber with tilted face.ZMX")]
    [InlineData("Sources/Diode sample.ZMX")]
    [InlineData("Sources/Array of diodes.ZMX")]
    [InlineData("Sources/Projector Modeled Using an IES Data File.ZMX")]
    public async Task ImportedEmissionEditsUndoDrawsAndReopensThroughNormalServices(string relative)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        var example = NonSequentialExampleCatalog.Examples.Single(p => p.RelativePath == relative);
        await app.Documents.OpenAsync(example.FilePath);
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        var document = app.NonSequential.GetDocument();
        Assert.Null(document.ZemaxSource);
        var source = document.Objects.First(p => p.Parameters is SourceParameters);
        var originalIdentity = app.NonSequential.GetDesignSceneIdentity();
        NonSequentialObjectParameters parameters = source.Parameters switch
        {
            SourceDiodeParameters diode => diode with { PowerWatts = diode.PowerWatts * .9, Astigmatism = diode.Astigmatism + .01 },
            SourceParameters emission => emission with { PowerWatts = emission.PowerWatts * .9 },
            _ => throw new InvalidOperationException()
        };
        app.NonSequential.UpdateObject(new(source.Id, source.Enabled, source.Visible, source.Kind, source.Name,
            source.ReferenceObjectId, source.ContainingObjectId, source.X + .125, source.Y, source.Z, source.TiltXDegrees,
            source.TiltYDegrees, source.TiltZDegrees, parameters, source.SurfaceBsdf, source.DisplayOpacity, source.IntrinsicXyz));
        var editedIdentity = app.NonSequential.GetDesignSceneIdentity();
        Assert.NotEqual(originalIdentity, editedIdentity);
        Assert.True(app.Documents.Undo());
        Assert.Equal(originalIdentity, app.NonSequential.GetDesignSceneIdentity());
        Assert.True(app.Documents.Redo());
        await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        var scene = await app.Visualization.BuildSceneAsync(SceneDimension.ThreeDimensional);
        Assert.NotEmpty(scene.ThreeDimensional!.Rays);
        Assert.Contains(scene.ThreeDimensional.Surfaces, p => p.Faces.Count > 0);
        var path = files.Path("emission.staropt");
        await app.Documents.SaveAsync(path);
        await app.Documents.OpenAsync(path);
        Assert.Equal(editedIdentity, app.NonSequential.GetDesignSceneIdentity());
        await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        var restored = await app.Visualization.BuildSceneAsync(SceneDimension.ThreeDimensional);
        Assert.Equal(scene.ThreeDimensional.Surfaces.SelectMany(p => p.Faces).SelectMany(p => p.Points),
            restored.ThreeDimensional!.Surfaces.SelectMany(p => p.Faces).SelectMany(p => p.Points));
        Assert.Equal(scene.ThreeDimensional.Rays.SelectMany(p => p.Points), restored.ThreeDimensional.Rays.SelectMany(p => p.Points));
    }
}
