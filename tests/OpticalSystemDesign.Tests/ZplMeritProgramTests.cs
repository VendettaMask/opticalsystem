using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ZplMeritProgramTests
{
    [Fact]
    public void SurfaceLoopUsesCurrentPrescriptionUnitsAndAnExplicitReturnArray()
    {
        var optic = Optic.CreateCookeTriplet();
        const string source = "total = PVHX()\nFOR surface = 1, NSUR(), 1\n total = total + THIC(surface)\nNEXT surface\nOPTRETURN 0, total\nOPTRETURN 50, RADI(0)\nEND";
        var program = ZplMeritProgram.Compile(source);
        var result = program.Execute(optic, [2, 0, 0, 0, 0, 0]);
        Assert.Equal(2 + optic.SurfaceGroup.Items.Skip(1).Sum(surface => surface.Thickness), result[0], 10);
        Assert.Equal(0, result[50]); Assert.Equal(2, result.Count);
        optic.LensLengthUnit = LensLengthUnit.Inch;
        Assert.Equal(2 + optic.SurfaceGroup.Items.Skip(1).Sum(surface => surface.Thickness) / 25.4, program.Execute(optic, [2, 0, 0, 0, 0, 0])[0], 10);
    }

    [Fact]
    public void RealCoreQueryAndPassedValuesRetainOpticalAndMathDefinitions()
    {
        var optic = Optic.CreateCookeTriplet();
        var result = ZplMeritProgram.Compile("! optical query\ncode = OCOD(\"EFFL\") # opaque identity\nf = OPEV(code, 0, PWAV(), 0, 0, 0, 0)\nOPTRETURN 0, f + PVHX() + PVHY() + PVPX() + PVPY() + PVEX() + PVEY()\nOPTRETURN 1, SINE(2*ACOS(0)/2) + POWR(2,3)\nOPTRETURN 2, GLCZ(NSUR())").Execute(optic, [1, 2, 3, 4, 5, 6]);
        var expected = MeritFunctionCatalog.Evaluate(optic, new() { Type = "EFFL", ZemaxIntegerParameters = [0, 1] });
        Assert.True(string.IsNullOrEmpty(expected.Error), expected.Error); Assert.Equal(expected.Value + 21, result[0], 10);
        Assert.Equal(9, result[1], 10); Assert.Equal(optic.SurfaceGroup.Items[^1].CoordinateSystem.Origin.Z, result[2], 10);
    }

    [Fact]
    public void NestedLoopsFreezeBoundsAndBothConditionalFormsExecute()
    {
        var source = "limit=2\nsum=0\nFOR a,1,limit,1\n limit=9\n FOR b,3,1,-1\n  IF b>1\n   sum=sum+a\n  ELSE\n   sum=sum-1\n  ENDIF\n NEXT\nNEXT\nIF (sum=4) THEN OPTRETURN 0, sum\nIF (sum<>4) THEN OPTRETURN 0, -1\nOPTRETURN 1, limit";
        var result = ZplMeritProgram.Compile(source).Execute(Optic.CreateCookeTriplet(), [0, 0, 0, 0, 0, 0]);
        Assert.Equal(4, result[0]); Assert.Equal(9, result[1]);
    }

    [Theory]
    [InlineData("OPTRETURN 0, SQRT(-1)")]
    [InlineData("OPTRETURN 0, 1/0")]
    [InlineData("OPTRETURN 51, 1")]
    [InlineData("OPTRETURN .5, 1")]
    [InlineData("OPTRETURN 0, unknown")]
    [InlineData("OPTRETURN 0, OPEV(1,0,0,0,0,0,0)")]
    [InlineData("FOR i,1,2,0\nNEXT\nOPTRETURN 0,1")]
    [InlineData("FOR i,1,2,-1\nNEXT\nOPTRETURN 0,1")]
    public void InvalidRuntimeInputsNeverProduceSuccessfulZeros(string source)
    {
        var program = ZplMeritProgram.Compile(source);
        Assert.Throws<InvalidOperationException>(() => program.Execute(Optic.CreateCookeTriplet(), [0, 0, 0, 0, 0, 0]));
    }

    [Theory]
    [InlineData("OUTPUT \"bad.txt\"")]
    [InlineData("IF 0\n DELETE 1\nENDIF\nOPTRETURN 0,1")]
    [InlineData("END\nLOADLENS \"anything.zmx\"")]
    [InlineData("OPTRETURN 0, FROBNICATE(1)")]
    [InlineData("OPTRETURN 0, OCOD(\"ZPLM\")")]
    [InlineData("OPTRETURN 0, OCOD(\"CONF\")")]
    [InlineData("OPTRETURN 0, OCOD(\"LPTD\")")]
    [InlineData("OPTRETURN 0, 1.2.3")]
    [InlineData("OPTRETURN 0, 1e999")]
    [InlineData("NEXT")]
    [InlineData("FOR i,1,2,1\ni=1\nNEXT")]
    public void EntireSourceIsValidatedIncludingUnexecutedBranches(string source)
        => Assert.ThrowsAny<Exception>(() => ZplMeritProgram.Compile(source));

    [Fact]
    public void BudgetAndCancellationStopExecutionWithoutChangingTheOptic()
    {
        var optic = Optic.CreateCookeTriplet(); var original = optic.SurfaceGroup.Items[1].Radius;
        var huge = ZplMeritProgram.Compile("FOR i,1,1e20,1\nNEXT\nOPTRETURN 0,1");
        Assert.Throws<InvalidOperationException>(() => huge.Execute(optic, [0, 0, 0, 0, 0, 0]));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        using (ComputationCancellation.Push(cancellation.Token))
            Assert.Throws<OperationCanceledException>(() => huge.Execute(optic, [0, 0, 0, 0, 0, 0]));
        Assert.Equal(original, optic.SurfaceGroup.Items[1].Radius);
    }
}
