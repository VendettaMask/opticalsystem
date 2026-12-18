using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class GradientIndexMonotonicityTests
{
    [Fact]
    public void PositiveEndpointSlopesCannotHideAnInteriorReversal()
    {
        // n'(z)=(z-.25)(z-.75), positive at both endpoints and negative inside.
        var optic = Lens(new(1.5, axial1: .1875, axial2: -.5, axial3: 1.0 / 3));
        Assert.Equal(.0625, Value(optic), 12);
        Assert.Equal(.0625, ZplMeritProgram.Compile("OPTRETURN 0,OPEV(OCOD(\"LPTD\"),1,0,0,0,0,0)").Execute(optic, [0, 0, 0, 0, 0, 0])[0], 12);
        Assert.Equal(.1875, ((Gradient5IndexProfile)((GradientIndexMaterial)optic.SurfaceGroup.Items[1].MaterialAfter).Profile).Evaluate(new(0, 0, 0), 550).Gradient.Z);
        optic.SurfaceGroup.Items[1].Thickness = .2; optic.SurfaceGroup.Renumber();
        Assert.Equal(0, Value(optic));
    }

    [Theory]
    [InlineData(.25, -.5, .333333333333333333, 0)] // zero-slope touch, no reversal
    [InlineData(-.25, .5, -.333333333333333333, 0)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(.1, .03, .01, .001)]
    [InlineData(-.1, -.03, -.01, -.001)]
    public void MonotoneAndFlatProfilesHaveZeroResidual(double a, double b, double c, double d)
        => Assert.InRange(Value(Lens(new(1.5, axial1: a, axial2: b, axial3: c, axial4: d))), 0, 1e-15);

    [Fact]
    public void QuarticSlopeInteriorExtremaAreIncludedAndLengthUnitsDoNotChangeTheResult()
    {
        // n'= (z-.1)(z-.4)(z-.8); interior extrema at roots of its derivative.
        var profile = new Gradient5IndexProfile(1.5, axial1: -.032, axial2: .22, axial3: -1.3 / 3, axial4: .25);
        var optic = Lens(profile); var result = Value(optic);
        var samples = Enumerable.Range(0, 10001).Select(i => profile.Evaluate(new(0, 0, i / 10000.0), 550).Gradient.Z).ToArray();
        Assert.InRange(Math.Abs(result - Math.Min(samples.Max(), -samples.Min())), 0, 1e-8);
        optic.LensLengthUnit = LensLengthUnit.Inch;
        Assert.Equal(result, Value(optic));
        var restored = Optic.FromSnapshot(optic.ToSnapshot()); Assert.Equal(result, Value(restored));
    }

    [Fact]
    public void FormalDlsRemovesTheActualInteriorSlopeReversal()
    {
        var optic = Lens(new(1.5, axial1: .1875, axial2: -.5, axial3: 1.0 / 3), true);
        optic.MeritFunctionOperands.Add(Row());
        var runtime = new WorkbenchRuntime(optic); var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 40);
        Assert.True(result.FinalMerit < result.InitialMerit * 1e-8);
        var profile = (Gradient5IndexProfile)((GradientIndexMaterial)runtime.CurrentOptic.SurfaceGroup.Items[1].MaterialAfter).Profile;
        Assert.True(profile.Evaluate(new(0, 0, .5), 550).Gradient.Z >= -1e-5);
    }

    [Fact]
    public async Task NativeDefinitionRoundtripsWithVersionGatesAndForeignRowsStayOpaque()
    {
        var optic = Lens(new(1.5, axial1: .1875, axial2: -.5, axial3: 1.0 / 3)); optic.MeritFunctionOperands.Add(Row());
        var snapshot = optic.ToSnapshot(); Assert.Throws<InvalidDataException>(() => Optic.FromSnapshot(snapshot with { SchemaVersion = 14 }));
        var path = Path.Combine(Path.GetTempPath(), $"lptd-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            Assert.Equal(Value(optic), Value((await StarOptProjectStore.LoadAsync(path)).Configurations[0]));
            await ZplMeritOperandTests.ForgeOlderPayload(path, 48, 47);
            await Assert.ThrowsAsync<InvalidDataException>(() => StarOptProjectStore.LoadAsync(path));
        }
        finally { File.Delete(path); }
        var imported = OpticalFormatCatalog.Import("MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 1\nSURF 2\n DISZ 0\nLPTD 1 0 0 0 0 0 0 1 0 0\n", ".zmx");
        Assert.True(Assert.Single(imported.MeritFunctionOperands).CompatibilityOnly);
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("ordinary", 1.5);
        Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, Row()).Error);
    }

    private static MeritOperandDefinition Row() => new() { Type = "LPTD", Weight = 1, ZemaxIntegerParameters = [1, 0], ZemaxDataParameters = [0, 0, 0, 0] };
    private static double Value(Optic optic)
    { var result = MeritFunctionCatalog.Evaluate(optic, Row()); Assert.True(string.IsNullOrEmpty(result.Error), result.Error); return result.Value; }
    private static Optic Lens(Gradient5IndexProfile profile, bool variable = false)
    {
        var material = new GradientIndexMaterial("axial", profile, 10, variables: variable ? new Dictionary<string, GradientIndexVariableRange> { ["nz1"] = new(.1, .4) } : null);
        var optic = new Optic(); optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() {Thickness=double.PositiveInfinity},
            new() {MaterialAfter=material,Thickness=1,SemiDiameter=.1},
            new() {MaterialBefore=material,IsStop=true,Thickness=5,SemiDiameter=.1},new()]);
        return optic;
    }
}
