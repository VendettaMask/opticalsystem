using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Tests;

public sealed class ZplLanguageTests
{
    private static IReadOnlyDictionary<int, double> Run(string source) => ZplMeritProgram.Compile(source).Execute(Optic.CreateCookeTriplet(), [0, 0, 0, 0, 0, 0]);

    [Fact]
    public void DeclaredArraysAndSubroutinesShareGlobalStateAndRetainOneBasedIndices()
    {
        const string source = """
            DECLARE samples, DOUBLE, 2, 3, 2
            total = 0
            FOR row, 1, 3, 1
                FOR col, 1, 2, 1
                    samples(row,col) = row * 10 + col
                NEXT
            NEXT
            GOSUB accumulate
            OPTRETURN 0, total
            OPTRETURN 1, samples(3,2)
            RELEASE samples
            END
            SUB accumulate
                FOR index, 1, 3, 1
                    total = total + samples(index,1) + samples(index,2)
                NEXT
                RETURN
            """;
        var result = Run(source); Assert.Equal(129, result[0]); Assert.Equal(32, result[1]);
    }

    [Fact]
    public void StringFunctionsAndDynamicOperandCodesUseTheActualCoreQuery()
    {
        const string source = """
            name$ = "EF" + "FL"
            a$ = $LEFTSTRING(name$,6)
            b$ = $RIGHTSTRING(name$,6)
            IF (a$ $== "EFFL  ") & (b$ $== "  EFFL")
                value = OPEV(OCOD(name$),0,PWAV(),0,0,0,0)
            ELSE
                value = -1
            ENDIF
            words$ = "one two three"
            chosen$ = $GETSTRING(words$,2)
            IF chosen$ $!= "two" THEN value = -2
            numeric$ = "2.5e1"
            OPTRETURN 0, value
            OPTRETURN 1, SVAL(numeric$) + SLEN(name$)
            """;
        var result = Run(source);
        var expected = MeritFunctionCatalog.Evaluate(Optic.CreateCookeTriplet(), new() { Type = "EFFL", ZemaxIntegerParameters = [0, 1] });
        Assert.True(string.IsNullOrEmpty(expected.Error), expected.Error); Assert.Equal(expected.Value, result[0], 10); Assert.Equal(29, result[1]);
    }

    [Fact]
    public void GotoCanExitNestedForBlocksAndEnterConditionalLabels()
    {
        var result = Run("sum=0\nFOR i,1,5,1\n FOR j,1,5,1\n sum=sum+1\n IF sum==3 THEN GOTO done\n NEXT\nNEXT\nLABEL done\ni=20\nj=30\nGOTO inside\nIF 0\n LABEL inside\n sum=sum+i+j\nENDIF\nOPTRETURN 0,sum");
        Assert.Equal(53, result[0]);
    }

    [Fact]
    public void NestedSubroutineReturnsAndEndPreserveTheDocumentedCallOrder()
    {
        var result = Run("x=1\nGOSUB first\nOPTRETURN 0,x\nEND\nSUB first\n x=x+2\n GOSUB second\n x=x*2\n RETURN\nSUB second\n x=x+4\n RETURN");
        Assert.Equal(14, result[0]);
    }

    [Fact]
    public void LogicalNotAndInequalityAreNotMistakenForInlineComments()
    {
        var result = Run("! header\na=0\nIF !a & (2!=3) THEN a=1 ! explanation\ntext$=\"!#\"\nIF !(a==0) THEN OPTRETURN 0, SLEN(text$)\nOPTRETURN 1,(1|0)^(1&1)");
        Assert.Equal(2, result[0]); Assert.Equal(0, result[1]);
    }

    [Theory]
    [InlineData("GOTO missing\nOPTRETURN 0,1")]
    [InlineData("GOSUB missing\nEND")]
    [InlineData("LABEL a\nLABEL A\nEND")]
    [InlineData("LABEL 0\nEND")]
    [InlineData("SUB orphan\nRETURN")]
    [InlineData("DECLARE a,DOUBLE,5,1,1,1,1,1")]
    public void InvalidControlFlowAndDeclarationsAreRejectedBeforeExecution(string source)
        => Assert.ThrowsAny<ArgumentException>(() => ZplMeritProgram.Compile(source));

    [Theory]
    [InlineData("DECLARE a,DOUBLE,1,2\nOPTRETURN 0,a(0)")]
    [InlineData("DECLARE a,DOUBLE,1,2\nOPTRETURN 0,a(3)")]
    [InlineData("DECLARE a,DOUBLE,1,2\nOPTRETURN 0,a(1,1)")]
    [InlineData("DECLARE a,DOUBLE,1,2\nRELEASE a\nOPTRETURN 0,a(1)")]
    [InlineData("DECLARE a,DOUBLE,1,262144\nDECLARE b,INTEGER,1,1")]
    [InlineData("RETURN")]
    [InlineData("GOSUB recurse\nEND\nSUB recurse\nGOSUB recurse\nRETURN")]
    [InlineData("LABEL forever\nGOTO forever")]
    [InlineData("FOR counter,1,2,1\nGOSUB change\nNEXT\nEND\nSUB change\ncounter=10\nRETURN")]
    [InlineData("text$=\"not numeric\"\nOPTRETURN 0,SVAL(text$)")]
    [InlineData("text=\"invalid type\"")]
    public void InvalidRuntimeStateCannotReturnAFalseSuccessfulValue(string source)
        => Assert.Throws<InvalidOperationException>(() => Run(source));

    [Fact]
    public void VersionIdentityAndEvaluationStateDoNotDependOnPreviousExecutions()
    {
        Assert.Equal(1, ZplMeritProgram.Compile("OPTRETURN 0,OPEV(OCOD(\"EFFL\"),0,1,0,0,0,0)").LanguageVersion);
        var program = ZplMeritProgram.Compile("DECLARE a,DOUBLE,1,1\na(1)=a(1)+PVHX()\nOPTRETURN 0,a(1)");
        Assert.Equal(2, program.LanguageVersion);
        var optic = Optic.CreateCookeTriplet();
        Assert.Equal(3, program.Execute(optic, [3, 0, 0, 0, 0, 0])[0]);
        Assert.Equal(7, program.Execute(optic, [7, 0, 0, 0, 0, 0])[0]);
        var max = new string('x', 360);
        Assert.Equal(360, Run($"s$=\"{max}\"\nOPTRETURN 0,SLEN(s$)")[0]);
        Assert.Throws<InvalidOperationException>(() => Run($"s$=\"{max}\"\ns$=s$+\"x\""));
    }
}
