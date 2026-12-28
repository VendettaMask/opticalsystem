using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Tolerancing;
using Axis = OpticalSystemDesign.Core.Tolerancing.ElementAlignmentAxis;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Tests;

public sealed class ManufacturingMonteCarloTests
{
    private static Optic CreateOptic() =>
        new ZemaxZmxImporter().Import(File.ReadAllText(ZmxToleranceImportTests.Manufacturing));

    private static ElementAlignmentPerturbation Fixed(int start, int end, Axis axis, double value) =>
        new($"{start}–{end} {axis}", start, end, axis, value, value, true);

    [Fact]
    public void InvalidOpticalEvaluationsPreserveDirectionButDoNotMaskOtherExceptions()
    {
        var optic = CreateOptic();
        var study = optic.CreateTolerancing();
        study.HigherIsBetter = true;
        var failure = true;
        study.AddOperand(new Operand("MTF", 0, 1, () => failure
            ? throw new OptimizationEvaluationException("MTF", "No rays")
            : throw new InvalidOperationException("unexpected")));
        var monteCarlo = new MonteCarlo(optic, study);
        var result = Assert.Single(monteCarlo.RunDetailed(1));
        Assert.Equal(double.NegativeInfinity, result.CompensatedCriterion);
        Assert.Contains("No rays", result.Error);
        failure = false;
        Assert.Throws<InvalidOperationException>(() => monteCarlo.RunDetailed(1));
        Assert.ThrowsAny<OperationCanceledException>(() => monteCarlo.RunDetailed(1, 1, 0, new CancellationToken(true)));
    }

    [Fact]
    public void RepeatedAxesConsumeEveryDrawButShareOneCoordinateBreak()
    {
        var optic = CreateOptic();
        var study = optic.CreateTolerancing();
        var original = optic.SurfaceGroup.Items[2].CoordinateSystem;
        var first = new ElementAlignmentPerturbation("first", 2, 2, Axis.TiltY, -.95, .95, false);
        var second = new ElementAlignmentPerturbation("second", 2, 2, Axis.TiltY, -.14, .14, false);
        study.AddPerturbation(first);
        study.AddPerturbation(second);
        study.AddPerturbation(new ElementAlignmentPerturbation("next", 2, 2, Axis.DecenterX, -.1, .1, false));
        var expected = new Random(MonteCarlo.DeriveTrialSeed(47, 0));
        _ = expected.NextDouble();
        var angle = -.14 + .28 * expected.NextDouble();
        var shift = -.1 + .2 * expected.NextDouble();
        var observed = new List<CoordinateSystem>();
        study.SetCriterionEvaluator(() =>
        {
            observed.Add(optic.SurfaceGroup.Items[2].CoordinateSystem);
            return 1;
        });
        new MonteCarlo(optic, study).RunDetailed(1, 47);
        Assert.NotEmpty(observed);
        Assert.All(observed, pose =>
        {
            Assert.Equal(angle, pose.RotationYDegrees, 12);
            Assert.Equal(original.Origin.X + shift, pose.Origin.X, 12);
        });
        Assert.Equal(original, optic.SurfaceGroup.Items[2].CoordinateSystem);
        first.ApplyMaximum(optic);
        Assert.Equal(.95, optic.SurfaceGroup.Items[2].CoordinateSystem.RotationYDegrees, 12);
        first.Revert(optic);
        Assert.Equal(original, optic.SurfaceGroup.Items[2].CoordinateSystem);
    }

    [Fact]
    public void ChildPosesAreInTheManufacturedParentFrameIncludingSharedPivotAndUnequalGaps()
    {
        var a = CreateOptic();
        var b = CreateOptic();
        b.SurfaceGroup.SetAxialGap(3, 4.2);
        static Tolerancing Configure(Optic o)
        {
            var t = o.CreateTolerancing();
            t.AddPerturbation(Fixed(3, 5, Axis.TiltY, -7));
            t.AddPerturbation(Fixed(3, 5, Axis.DecenterX, .15));
            t.AddPerturbation(Fixed(3, 5, Axis.TiltX, 5));
            t.AddPerturbation(Fixed(3, 3, Axis.DecenterY, .2));
            t.AddPerturbation(Fixed(4, 4, Axis.TiltY, 1));
            t.AddPerturbation(Fixed(4, 4, Axis.DecenterX, -.25));
            t.AddPerturbation(Fixed(4, 4, Axis.TiltY, 2));
            return t;
        }
        var first = Configure(a);
        var second = Configure(b);
        var before = new[] { a, b }.ToDictionary(o => o, o => o.SurfaceGroup.Items.Select(s => s.CoordinateSystem).ToArray());
        SharedToleranceExecution.ApplyTrial([(a, first), (b, second)], 23, 0, default);
        foreach (var o in before.Keys)
        {
            var original = before[o];
            var pivot = original[3].Origin;
            var group = new CoordinateSystem(pivot + new Vector3D(.15, 0, 0), 5, -7) { IntrinsicXyz = true };
            var s = o.SurfaceGroup.Items;
            Equal(group.ToGlobalPoint(new(0, .2, 0)), s[3].CoordinateSystem.Origin);
            Equal(group.ToGlobalPoint(new(-.25, 0, original[4].Origin.Z - pivot.Z)), s[4].CoordinateSystem.Origin);
            var local = new CoordinateSystem(Vector3D.Zero, 0, 2);
            Equal(group.ToGlobalDirection(local.ToGlobalDirection(new(0, 0, 1))),
                s[4].CoordinateSystem.ToGlobalDirection(new(0, 0, 1)));
            Equal(group.ToGlobalPoint(original[5].Origin - pivot), s[5].CoordinateSystem.Origin);
            Assert.Equal(original[6], s[6].CoordinateSystem);
        }

        static void Equal(Vector3D expected, Vector3D actual)
        {
            Assert.Equal(expected.X, actual.X, 11);
            Assert.Equal(expected.Y, actual.Y, 11);
            Assert.Equal(expected.Z, actual.Z, 11);
        }
    }

    [Fact]
    public async Task CrossingRangesAreRejectedAndDuplicatesRemainAvailableForSensitivity()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        ToleranceOperandDto Row(int id, int first, int last) =>
            new(id, true, Kind.ElementTiltY, first, -.2, .2, EndSurfaceNumber: last);
        var repeated = Row(3, 1, 4) with { Minimum = -.8, Maximum = .8 };
        var valid = app.Tolerancing.ValidateOperands([Row(1, 1, 4), Row(2, 2, 3), repeated]);
        Assert.True(valid.IsValid, string.Join("\n", valid.Messages));
        Assert.False(app.Tolerancing.ValidateOperands([Row(1, 1, 4), Row(2, 1, 4)]).IsValid);
        Assert.False(app.Tolerancing.ValidateOperands([Row(1, 1, 4), Row(2, 3, 5)]).IsValid);
        Assert.False(app.Tolerancing.ValidateOperands([Row(1, 2, 3), Row(2, 1, 4)]).IsValid);
    }

    [Theory]
    [InlineData(0.73, 0.73)]
    [InlineData(-1.8, -1)]
    public void FirstCompensationCycleFindsBoundedQuadraticFocus(double focus, double expected)
    {
        var gap = .1;
        var study = CreateOptic().CreateTolerancing();
        study.AddCompensator(new DelegateVariable("image gap", () => gap, v => gap = v, -1, 1, .2));
        study.AddOperand(new Operand("ray 1", 0, 1, () => .08 * (gap - focus) + .012));
        study.AddOperand(new Operand("ray 2", 0, 1, () => .08 * (gap - focus) - .012));
        var result = study.EvaluateCompensated(1, default);
        Assert.Equal(expected, result.Compensators!.Single().Value, 10);
        Assert.Equal(.1, result.Compensators!.Single().Nominal, 12);
    }
}
