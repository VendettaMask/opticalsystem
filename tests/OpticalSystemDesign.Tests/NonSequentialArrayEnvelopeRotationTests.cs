using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialArrayEnvelopeRotationTests
{
    private static NonSequentialArrayEnvelope Envelope()
    {
        Vector3D[] vertices = [new(-.5,-5,-1),new(.5,-5,-1),new(.5,5,-1),new(-.5,5,-1),
            new(-.5,-5,1),new(.5,-5,1),new(.5,5,1),new(-.5,5,1)];
        NonSequentialMeshTriangle[] faces = [new(0,2,1,1),new(0,3,2,1),new(4,5,6,2),new(4,6,7,2),
            new(0,1,5,3),new(0,5,4,3),new(1,2,6,3),new(1,6,5,3),
            new(2,3,7,3),new(2,7,6,3),new(3,0,4,3),new(3,4,7,3)];
        var asset = NonSequentialStlImporter.FromGeometry(vertices, faces, "Independent 1 by 10 by 2 box", "rotation control");
        var parent = new NonSequentialObjectDefinition(Guid.NewGuid(), "box mesh", NonSequentialObjectKind.Mesh, false, false,
            CoordinateSystem.Global, null, null, new MeshObjectParameters(asset.Id, NonSequentialSurfaceBehavior.Refractive, "N-BK7"));
        var solid = new BooleanSolidParameters("A", [parent.Id], "N-BK7");
        var item = new NonSequentialObjectDefinition(Guid.NewGuid(), "Boolean envelope", NonSequentialObjectKind.BooleanSolid, false, false,
            CoordinateSystem.Global, null, null, solid);
        var doc = new NonSequentialDocument("rotated envelope control", [new("green", 550, 1, true)], [parent, item], meshAssets: [asset]);
        return NonSequentialArrayEnvelope.Create(doc, solid)!;
    }

    [Fact]
    public void RotatedOverlappingBoxesCannotReceiveATranslationOnlySeparationCertificate()
    {
        var a = CoordinateSystem.Global;
        var b = new CoordinateSystem(new(3, 0, 0), RotationZDegrees: 90);
        // The global origin is strictly inside both boxes: this is an
        // independent witness of overlap, not a bounding-box heuristic.
        var witness = b.ToLocalPoint(Vector3D.Zero);
        Assert.InRange(Math.Abs(witness.X), 0, .499);
        Assert.InRange(Math.Abs(witness.Y), 0, 4.999);
        Assert.False(Envelope().Separates(a, b));
        Assert.False(Envelope().Separates(b, a));
    }

    [Theory]
    [InlineData(3, 0, true)]
    [InlineData(3, 90, false)]
    [InlineData(6, 90, true)]
    [InlineData(5.50000005, 90, false)]
    [InlineData(5.5000002, 90, true)]
    public void BothOrientationsAreProjectedAndTheOriginalGapIsRetained(double shift, double angle, bool separated)
    {
        var a = CoordinateSystem.Global; var b = new CoordinateSystem(new(shift, 0, 0), RotationZDegrees: angle);
        Assert.Equal(separated, Envelope().Separates(a, b));
        Assert.Equal(separated, Envelope().Separates(b, a));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(6, true)]
    public void ACommonWorldRotationAndTranslationCannotChangeTheCertificate(double shift, bool separated)
    {
        var world = new CoordinateSystem(new(1e6, -2e6, 3e6), 17, 31, 58);
        CoordinateSystem Frame(Vector3D p, double z) => CoordinateSystem.FromRotation(world.ToGlobalPoint(p),
            world.RotationMatrix() * new CoordinateSystem(Vector3D.Zero, RotationZDegrees: z).RotationMatrix());
        Assert.Equal(separated, Envelope().Separates(Frame(default, 0), Frame(new(shift, 0, 0), 90)));
    }
}
