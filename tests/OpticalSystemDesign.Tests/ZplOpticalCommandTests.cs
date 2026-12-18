using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Tests;

public sealed class ZplOpticalCommandTests
{
    [Fact]
    public void LogicalNotAtACommandExpressionStartIsNotSwallowedAsATrailingComment()
    {
        var result = ZplMeritProgram.Compile("a=0\nPRINT !a\nIF 1 THEN PRINT !a\nIF 1 THEN OPTRETURN !a,9\nOPTRETURN 0,1 ! trailing comment")
            .ExecuteDetailed(Optic.CreateCookeTriplet(), [0, 0, 0, 0, 0, 0]);
        Assert.Equal("1.000000\n1.000000\n", result.Output); Assert.Equal(1, result.Results[0]); Assert.Equal(9, result.Results[1]);
    }
    [Fact]
    public async Task DesktopPreviewReturnsRealOutputWithoutChangingTheDocument()
    {
        using var app = Application.Services.WorkbenchApplication.Create("cooke"); var revision = app.Events.Revision;
        var result = await app.Optimization.PreviewMeritMacroAsync("SURP 1,THIC,7\nPRINT THIC(1)\nOPTRETURN 0,THIC(1)", [0, 0, 0, 0, 0, 0]);
        Assert.Equal(7, result.Results[0]); Assert.Equal("7.000000\n", result.Output); Assert.Equal(revision, app.Events.Revision);
        Assert.NotEqual(7, app.Prescription.GetSurfaces()[1].Thickness);
    }
    [Fact]
    public void PrintFormatAndStrUseTheSameBoundedActualOutput()
    {
        var macro = ZplMeritProgram.Compile("""
            x=5
            FORMAT 5.3
            PRINT "A:",x
            FORMAT 12.2 EXP
            PRINT x
            FORMAT 6 INT
            PRINT -5.9
            FORMAT "%#06i" LIT
            PRINT x,
            PRINT ":end"
            s$=$STR(x)
            OPTRETURN 0,SLEN(s$)
            """);
        var result = macro.ExecuteDetailed(Optic.CreateCookeTriplet(), [0, 0, 0, 0, 0, 0]);
        Assert.Equal("A:5.000\n" + "5.00E+000".PadLeft(12) + "\n" + "-5".PadLeft(6) + "\n000005:end\n", result.Output);
        Assert.Equal(6, result.Results[0]);
        Assert.Throws<ArgumentException>(() => ZplMeritProgram.Compile("FORMAT \"%n\" LIT\nOPTRETURN 0,0"));
    }

    [Fact]
    public void SurfaceCommandsUpdateRealQueriesOnAnIsolatedLensAndRespectLensUnits()
    {
        var optic = Optic.CreateCookeTriplet(); optic.LensLengthUnit = LensLengthUnit.Inch;
        var original = optic.SurfaceGroup.Items[1].Radius;
        var macro = ZplMeritProgram.Compile("""
            SETSURFACEPROPERTY 1,CURV,.5
            SURP 1,THIC,.2
            SURP 1,COMM,"changed copy"
            SURP 1,CONI,-.25
            SURP 1,SDIA,.1
            UPDATE
            OPTRETURN 0,RADI(1)
            OPTRETURN 1,THIC(1)
            OPTRETURN 2,CONI(1)
            OPTRETURN 3,SDIA(1)
            """);
        var result = macro.Execute(optic, [0, 0, 0, 0, 0, 0]);
        Assert.Equal(2, result[0]); Assert.Equal(.2, result[1]); Assert.Equal(-.25, result[2]); Assert.Equal(.1, result[3]);
        Assert.Equal(original, optic.SurfaceGroup.Items[1].Radius); Assert.NotEqual("changed copy", optic.SurfaceGroup.Items[1].Label);
        Assert.Equal(result[0], macro.Execute(optic, [0, 0, 0, 0, 0, 0])[0]);
    }

    [Fact]
    public void UpdateUsesTheSharedPickupDependencyGraph()
    {
        var optic = Optic.CreateCookeTriplet(); optic.Pickups.LinkRadius(1, 2, 2, 3);
        var result = ZplMeritProgram.Compile("SURP 1,CURV,.02\nUPDATE\nOPTRETURN 0,RADI(2)").Execute(optic, [0, 0, 0, 0, 0, 0]);
        Assert.Equal(103, result[0]); Assert.NotEqual(50, optic.SurfaceGroup.Items[1].Radius);
    }

    [Fact]
    public void RayFunctionsReadActualSharedCoreCoordinatesAndInvalidateAfterMutation()
    {
        var optic = Optic.CreateCookeTriplet(); var last = optic.SurfaceGroup.Items.Count - 1;
        var source = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, .2, .55, aimAtStop: optic.RayAimingEnabled).Rays.Single();
        // Use the actual primary wavelength, not a guessed nominal wavelength.
        var wave = optic.Wavelengths.Single(w => w.IsPrimary); source = source with { WavelengthNanometers = wave.Nanometers };
        var ray = optic.SequentialRayTracer.TraceToSurface(source, last)!;
        var local = optic.SurfaceGroup.Items[^1].CoordinateSystem.ToLocalPoint(ray.Position);
        var macro = ZplMeritProgram.Compile($"RAYTRACE 0,0,0,.2\nOPTRETURN 0,RAYY({last})\nOPTRETURN 1,RAYM({last})\nOPTRETURN 2,RAGZ({last})\nOPTRETURN 3,RAYE()\nOPTRETURN 4,RAYV()");
        var result = macro.Execute(optic, [0, 0, 0, 0, 0, 0]);
        Assert.Equal(local.Y, result[0], 10); Assert.Equal(ray.Direction.Y, result[1], 10); Assert.Equal(ray.Position.Z, result[2], 10); Assert.Equal(0, result[3]); Assert.Equal(0, result[4]);
        Assert.Throws<InvalidOperationException>(() => ZplMeritProgram.Compile("OPTRETURN 0,RAYY(1)").Execute(optic, [0, 0, 0, 0, 0, 0]));
        Assert.Throws<InvalidOperationException>(() => ZplMeritProgram.Compile("RAYTRACE 0,0,0,.2\nSURP 1,CURV,.02\nOPTRETURN 0,RAYY(1)").Execute(optic, [0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void VignettingAndUnsupportedCommandsRemainExplicitAndOutputCannotGrowWithoutBound()
    {
        var optic = Optic.CreateCookeTriplet(); optic.SurfaceGroup.Items[1].PhysicalAperture = new CircularAperture(0);
        var values = ZplMeritProgram.Compile("RAYTRACE 0,0,0,.2\nOPTRETURN 0,RAYV()").Execute(optic, [0, 0, 0, 0, 0, 0]);
        Assert.Equal(1, values[0]);
        Assert.Throws<InvalidOperationException>(() => ZplMeritProgram.Compile("SURP 1,16,1\nOPTRETURN 0,0").Execute(optic, [0, 0, 0, 0, 0, 0]));
        Assert.Throws<InvalidOperationException>(() => ZplMeritProgram.Compile("SURP 1,SDIA,-1\nOPTRETURN 0,0").Execute(optic, [0, 0, 0, 0, 0, 0]));
        Assert.Throws<InvalidOperationException>(() => ZplMeritProgram.Compile($"s$=\"{new string('x', 360)}\"\nFOR i,1,1000,1\nPRINT s$\nNEXT\nOPTRETURN 0,0").Execute(optic, [0, 0, 0, 0, 0, 0]));
        Assert.Throws<ArgumentException>(() => ZplMeritProgram.Compile("CALLMACRO external.zpl\nOPTRETURN 0,0"));
    }
}
