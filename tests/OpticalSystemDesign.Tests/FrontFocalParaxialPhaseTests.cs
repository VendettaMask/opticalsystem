using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;

namespace OpticalSystemDesign.Tests;

public sealed class FrontFocalParaxialPhaseTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void OffAxisPointGeneratesAPlaneWaveReferencedToTheDownstreamStop(int mode)
    {
        var source = OpticalFormatCatalog.Import(Prescription(mode, "80"), ".zmx");
        foreach (var optic in new[] { source, Optic.FromSnapshot(source.ToSnapshot()),
            OpticalFormatCatalog.Import(OpticalFormatCatalog.Export(source, ".zmx"), ".zmx") })
        {
            Assert.Empty(OpticCapabilityPreflight.Inspect(optic));
            var model = Assert.IsType<ParaxialLensInteractionModel>(optic.SurfaceGroup.Items[1].InteractionModel);
            Assert.Equal(mode, model.OpdMode);
            var tracer = optic.SequentialRayTracer;
            var chiefBundle = tracer.RayGenerator.GenerateGeneric(0, 1, 0, 0, .55, true);
            var chief = tracer.Trace(chiefBundle).RayHistories[0].Single(hit => hit.SurfaceNumber == 1);
            Assert.InRange(Math.Abs(chief.Direction.Y + 12 / Math.Sqrt(80 * 80 + 12 * 12)), 0, 1e-14);
            Assert.InRange(Math.Abs(chief.Position.Y - 1.8), 0, 1e-9);
            foreach (var (px, py) in new[] { (.7, .4), (-.5, -.75), (0, -.3), (.2, 0) })
            {
                var bundle = tracer.RayGenerator.GenerateGeneric(0, 1, px, py, .55, true);
                var ray = tracer.Trace(bundle).RayHistories[0].Single(hit => hit.SurfaceNumber == 1);
                Assert.InRange((ray.Direction - chief.Direction).Length, 0, 1e-14);
                var expected = (ray.Position.Y - chief.Position.Y) * chief.Direction.Y;
                var actual = ray.PhaseInclusiveOpticalPathLength!.Value - chief.PhaseInclusiveOpticalPathLength!.Value;
                Assert.InRange(Math.Abs(actual - expected), 0, 1e-12);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void FiniteNearFocusDoesNotQualifyAsCollimated(int mode)
    {
        var optic = OpticalFormatCatalog.Import(Prescription(mode, "80.000001"), ".zmx");
        Assert.NotEmpty(OpticCapabilityPreflight.Inspect(optic));
        Assert.IsNotType<ParaxialLensInteractionModel>(optic.SurfaceGroup.Items[1].InteractionModel);
    }

    private static string Prescription(int mode, string thickness) => $"""
        MODE SEQ
        UNIT MM
        FLOA
        FTYP 1 0 2 1 0 0 0
        XFLN 0 0
        YFLN 0 12
        WAVM 1 .55 1
        PWAV 1
        SURF 0
          TYPE STANDARD
          DISZ {thickness}
          DIAM 12
        SURF 1
          TYPE PARAXIAL
          PARM 1 80
          PARM 2 {mode}
          DISZ 12
          DIAM 20
        SURF 2
          TYPE STANDARD
          STOP
          DISZ 5
          DIAM 4 1
        SURF 3
          TYPE STANDARD
          DIAM 10
        """;
}
