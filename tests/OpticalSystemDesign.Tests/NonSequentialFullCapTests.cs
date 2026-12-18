using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialFullCapTests
{
    [Theory]
    [InlineData(true, 1, 2)]
    [InlineData(false, 1, 2)]
    [InlineData(true, 4, 2)]
    [InlineData(false, 4, 2)]
    [InlineData(true, 0.64, 3)]
    [InlineData(false, 2.25, 0.8)]
    public void RimCrossingsInBothDirectionsUseTheTrueCapAndItsNormal(bool front, double shape, double radius)
    {
        var thickness = Math.Max(2.5 * radius, 2 * radius / shape);
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(front ? radius : 0, front ? 0 : -radius,
                front ? shape - 1 : 0, front ? 0 : shape - 1, thickness, radius / Math.Sqrt(shape), "BK7")
        };
        var scene = NonSequentialDocumentTracer.CompileIntersections(new NonSequentialDocument(
            "full cap", [new("green", 570, 1, true)], [lens]));
        var z = front ? radius / shape : thickness - radius / shape;
        var sign = front ? -1 : 1;
        var origin = new Vector3D(0, 0, z - sign * 0.7 * radius / shape);
        foreach (var h in new[] { 1e-6, 1e-7, 2e-8, 1e-8, 1e-9 })
            foreach (var i in new[] { 0, 1, 8, 13, 31, 527, 1348 })
            {
                var angle = i * Math.PI / 900;
                var r = Math.Sqrt((radius - shape * h) * (radius + shape * h) / shape);
                var target = new Vector3D(r * Math.Cos(angle), r * Math.Sin(angle), z + sign * h);
                var normal = new Vector3D(target.X, target.Y, sign * shape * h);
                normal /= normal.Length;
                var k = (target - origin) / (target - origin).Length;
                foreach (var reverse in new[] { false, true })
                {
                    var hit = scene.Intersect(new(reverse ? target + k * (radius / 4) : origin, reverse ? -k : k, 570));
                    Assert.NotNull(hit);
                    Assert.Equal(front ? 1 : 2, hit.FaceNumber);
                    Assert.Equal(reverse, hit.Entering);
                    Assert.InRange((hit.Position - target).Length, 0, 1e-12);
                    Assert.InRange((hit.Normal - normal).Length, 0, 1e-12);
                }
            }
    }

    [Fact]
    public void ClippedConvexCapKeepsItsMechanicalSideForTheSameIncomingRay()
    {
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(0, -2, 0, 0, 5, 2, "BK7", BackClearRadius: 1.9)
        };
        var scene = NonSequentialDocumentTracer.CompileIntersections(new NonSequentialDocument(
            "clipped convex cap", [new("green", 570, 1, true)], [lens]));
        const double height = 1e-8;
        var target = new Vector3D(Math.Sqrt((2 - height) * (2 + height)), 0, 3 + height);
        var outgoing = target - new Vector3D(0, 0, 1.6);
        outgoing /= outgoing.Length;

        var hit = scene.Intersect(new(target + .5 * outgoing, -outgoing, 570));
        Assert.NotNull(hit);
        Assert.True(hit.Entering);
        Assert.Equal(3, hit.FaceNumber);
        Assert.Equal(2, hit.Position.X, 12);
        Assert.Equal(new Vector3D(1, 0, 0), hit.Normal);
    }
}
