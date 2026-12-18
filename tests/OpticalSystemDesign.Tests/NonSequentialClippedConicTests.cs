using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialClippedConicTests
{
    private static NonSequentialDocument Lens(bool front = false, double conic = 0, double inner = 0)
    {
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(front ? -1 : 0, front ? 0 : 1, conic, conic,
                .5, .5, "BK7", .3, .3)
            { InnerRadiusMillimeters = inner }
        };
        return new("clipped conic", [new("green", 550, 1, true)], [item]);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, -1)]
    [InlineData(false, -1)]
    [InlineData(true, -2)]
    [InlineData(false, -2)]
    public void FirstRootOutsideApertureDoesNotHideVertex(bool front, double conic)
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens(front, conic));
        // The line through the vertex and the off-aperture point at r=0.8
        // passes above the shoulder and intersects the vertex second.
        var sag = .64 / (1 + Math.Sqrt(1 - (1 + conic) * .64));
        var vertex = new Vector3D(0, 0, front ? 0 : .5);
        var arm = new Vector3D(.8, 0, front ? -sag : sag);
        var hit = scene.Intersect(new(vertex + 2 * arm, -arm / arm.Length, 550));
        Assert.NotNull(hit);
        Assert.True(hit.Entering);
        Assert.Equal(front ? 1 : 2, hit.FaceNumber);
        Assert.InRange((hit.Position - vertex).Length, 0, 1e-12);
        Assert.Equal(front ? -1 : 1, hit.Normal.Z, 12);
    }

    [Fact]
    public void ObliqueSecondHitIsOnTheCapAndNotOnTheFarRim()
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens());
        var hit = scene.Intersect(new(new(1.8942104528357078, -.6418463681972073, 1.6865273900607973),
            new(-.8218268865441415, .29058924347615617, -.49005964956229353), 550));
        Assert.NotNull(hit);
        Assert.True(hit.Entering);
        Assert.Equal(2, hit.FaceNumber);
        var expected = new Vector3D(-.08643118450179377, .058487442261993206, .505460473664693);
        Assert.InRange((hit.Position - expected).Length, 0, 1e-12);
        Assert.InRange((hit.Normal - (new Vector3D(0, 0, 1.5) - expected)).Length, 0, 1e-12);
    }

    [Fact]
    public void BoreClippedRootDoesNotMaskSecondAnnularHit()
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens(inner: .1));
        var first = new Vector3D(.05, 0, 1.5 - Math.Sqrt(1 - .05 * .05));
        var second = new Vector3D(.25, 0, 1.5 - Math.Sqrt(1 - .25 * .25));
        var arm = second - first;
        var hit = scene.Intersect(new(first - .25 * arm, arm / arm.Length, 550));
        Assert.NotNull(hit);
        Assert.Equal(2, hit.FaceNumber);
        Assert.InRange((hit.Position - second).Length, 0, 1e-12);
    }

    [Fact]
    public void OppositeSheetCannotReplaceClippedHit()
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens());
        var arm = new Vector3D(-.8, 0, 1.6);
        Assert.Null(scene.Intersect(new(new(1.6, 0, -.7), arm / arm.Length, 550)));
    }

    [Fact]
    public void InApertureNearRootWinsUntilLaunchIsOnThatFace()
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens());
        var height = 1.5 - Math.Sqrt(1 - .2 * .2);
        var near = scene.Intersect(new(new(-.25, 0, height), new(1, 0, 0), 550));
        Assert.NotNull(near);
        Assert.Equal(-.2, near.Position.X, 12);
        var far = scene.Intersect(new(near.Position, new(1, 0, 0), 550));
        Assert.NotNull(far);
        Assert.Equal(.2, far.Position.X, 12);
        Assert.Equal(2, far.FaceNumber);
    }
}
