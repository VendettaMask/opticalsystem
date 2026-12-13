using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialFullCapTests
{
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public void VerifiedRimExitsUseTheTrueCapAndItsNormal(bool front, double shape)
    {
        const double radius = 2;
        const double thickness = 5;
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(front ? radius : 0, front ? 0 : -radius,
                front ? shape - 1 : 0, front ? 0 : shape - 1, thickness, radius / Math.Sqrt(shape), "BK7")
        };
        var scene = NonSequentialDocumentTracer.CompileIntersections(new NonSequentialDocument(
            "full cap", [new("green", 570, 1, true)], [lens]));
        var z = front ? radius / shape : thickness - radius / shape;
        var sign = front ? -1 : 1;
        var origin = new Vector3D(0, 0, z - sign * 1.4 / shape);
        foreach (var h in new[] { 1e-6, 1e-7, 2e-8, 1e-8, 1e-9 })
        foreach (var i in new[] { 0, 1, 8, 13, 31, 527, 1348 })
        {
            var angle = i * Math.PI / 900;
            var r = Math.Sqrt((radius - shape * h) * (radius + shape * h) / shape);
            var target = new Vector3D(r * Math.Cos(angle), r * Math.Sin(angle), z + sign * h);
            var normal = new Vector3D(target.X, target.Y, sign * shape * h);
            normal /= normal.Length;
            var k = (target - origin) / (target - origin).Length;
            var hit = scene.Intersect(new(origin, k, 570));
            Assert.NotNull(hit);
            Assert.Equal(front ? 1 : 2, hit.FaceNumber);
            Assert.False(hit.Entering);
            Assert.InRange((hit.Position - target).Length, 0, 1e-12);
            Assert.InRange((hit.Normal - normal).Length, 0, 1e-12);
        }
    }
}
