using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Tests;

public sealed class MechanicalToleranceTests
{
    [Fact]
    public void CollapsedPivotFailsOnlyTheAffectedPartAndRestoresTheNominalLens()
    {
        var optic = new ZemaxZmxImporter().Import(Lens(""));
        var study = optic.CreateTolerancing();
        var radius = optic.SurfaceGroup.Items[2].Radius;
        int count = 0;
        study.AddPerturbation(new DelegatePerturbation("radius", system =>
        {
            if (count++ == 0) system.SurfaceGroup.Items[2].Radius = 0;
        }, system => system.SurfaceGroup.Items[2].Radius = radius));
        study.AddPerturbation(new ElementAlignmentPerturbation("TARY", 1, 2, ElementAlignmentAxis.RollY,
            -.05, .05, ToleranceSampling.Uniform, rollSurface: 2));
        study.SetCriterionEvaluator(() => 1);
        var results = new MonteCarlo(optic, study).RunDetailed(3);
        Assert.Equal(3, results.Count);
        Assert.False(results[0].IsValid);
        Assert.True(double.IsPositiveInfinity(results[0].CompensatedCriterion));
        Assert.Contains("滚转", results[0].Error);
        Assert.All(results.Skip(1), result => Assert.True(result.IsValid));
        Assert.Equal(radius, optic.SurfaceGroup.Items[2].Radius);
    }

    [Fact]
    public void FloatingStopResolvesPowerAfterTheApertureChanges()
    {
        var optic = new ZemaxZmxImporter().Import(Lens("TOL TSDI 3 0 -0.025 0.025 0").Replace("ENPD 1.25", "FLOA"));
        var study = optic.CreateTolerancing();
        study.BindPrescriptionSolves(optic, []);
        study.SetCriterionEvaluator(optic.Paraxial.EstimateFNumber);
        Assert.Equal(8, study.Evaluate().Criterion, 8);
        var solved = optic.SurfaceGroup.Items[5].Radius;
        optic.SurfaceGroup.Items[3].SemiDiameter -= .25;
        Assert.Equal(8, study.Evaluate().Criterion, 8);
        Assert.NotEqual(solved, optic.SurfaceGroup.Items[5].Radius);
    }

    [Fact]
    public void TiltedGapMovesAlongLocalAxisUpToThePositionReturn()
    {
        var optic = new ZemaxZmxImporter().Import(Lens(""));
        var group = optic.SurfaceGroup;
        var tilted = group.InsertCoordinateBreak(4);
        tilted.Placement = tilted.Placement! with { Break = new(0, 0, 23, 7, 0, false) };
        var returned = group.InsertCoordinateBreak(6);
        returned.Placement = returned.Placement! with
        {
            Break = new(0, 0, 0, 0, 0, false)
            {
                Return = new(3, OpticalSystemDesign.Core.Coordinates.CoordinateReturnMode.PositionAndOrientation)
            }
        };
        group.Renumber();
        var initial = group.Items[5].CoordinateSystem;
        var after = group.Items[7].CoordinateSystem;
        var expected = initial.Origin + tilted.CoordinateSystem.ToGlobalDirection(new(0, 0, .125));
        group.SetAxialGap(4, .125);
        Assert.Equal(expected, group.Items[5].CoordinateSystem.Origin);
        Assert.Equal(after, group.Items[7].CoordinateSystem);
    }

    private static string Lens(string rows)
    {
        var source = File.ReadAllText(ZmxToleranceImportTests.Manufacturing);
        return source[..source.IndexOf("TOL COMP", StringComparison.Ordinal)] + rows;
    }

    [Fact]
    public async Task ImportedTiltIsEvaluatedAndUnsupportedMixedRowsCannotDisappear()
    {
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        var file = temp.Path("mixed.zmx");
        File.WriteAllText(file, Lens("""
            TOL TRAD 2 0 -0.002 0.002 0
            TOL TSTX 1 0 -0.1 0.1 0
            TOL UNKNOWN 2 0 -1 1 0
            """));
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(file);
        var rows = app.Tolerancing.GetImportedOperands();
        Assert.Equal(Kind.TiltX, rows[1].Kind);
        Assert.True(rows[1].Enabled);
        Assert.False(rows[2].Enabled);
        Assert.Contains(app.Tolerancing.ValidateOperands(rows).Messages, s => s.Contains("UNKNOWN"));
        var request = new TolerancingRequestDto(1, 0, 0, 2, 42, 0, rows);
        await Assert.ThrowsAsync<ArgumentException>(() => app.Tolerancing.RunAsync(request));
        var result = await app.Tolerancing.RunAsync(request with { Operands = rows.Take(2).ToArray() });
        Assert.Equal(2, result.SensitivityRows.Count);
        Assert.Contains(result.SensitivityRows, row => row.Perturbation.Contains("TSTX"));
    }

    [Fact]
    public void ImportConvertsLengthInverseLengthAndRollSurfaceOnlyOnce()
    {
        var optic = new ZemaxZmxImporter().Import(Lens("""
            TOL TCUR 1 0 -0.01 0.01 0
            TOL TIRY 1 0 -0.002 0.002 0
            TOL TSDI 2 0 -0.01 0.01 0
            TOL TRLY 1 2 -0.002 0.002 2
            TOL TARR 1 2 0 0.1 2
            TOL TETZ 1 2 -0.2 0.2 0
            """));
        var rows = optic.ImportedTolerances;
        Assert.All(rows, row => Assert.Null(row.UnmappedSource));
        Assert.Equal(.001, rows[0].Maximum, 12);
        Assert.Equal(.02, rows[1].Maximum, 12);
        Assert.Equal(.1, rows[2].Maximum, 12);
        Assert.Equal(.02, rows[3].Maximum, 12);
        Assert.Equal(2, rows[3].Third);
        Assert.Equal(.1, rows[4].Maximum);
        Assert.Equal(.2, rows[5].Maximum);
    }

    [Fact]
    public async Task PivotAndSeedControlOnlyFollowingRowsAndSampleReplays()
    {
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        var file = temp.Path("pivot.zmx");
        File.WriteAllText(file, Lens("""
            TOL SEED 912 0 0 0 0
            TOL MPVT 3 0 0 0 0
            TOL TETX 1 2 -0.08 0.08 0
            TOL MPVT 4 0 0 0 0
            TOL TETY 3 4 -0.05 0.05 0
            """));
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(file);
        var rows = app.Tolerancing.GetImportedOperands();
        var resolved = TolerancingService.ResolveControlRows(rows);
        Assert.Equal(2, resolved.Count);
        Assert.Equal(MechanicalPivot.RearEdge, resolved[0].MechanicalPivot);
        Assert.Equal(MechanicalPivot.Center, resolved[1].MechanicalPivot);
        Assert.All(resolved, r => Assert.Equal(912, r.SamplingSeed));
        var request = new TolerancingRequestDto(1, 0, 0, 4, 22, 0, rows,
            Mode: ToleranceAnalysisMode.SkipSensitivity, MaxDegreeOfParallelism: 1);
        var a = await app.Tolerancing.RunAsync(request);
        var b = await app.Tolerancing.RunAsync(request with { Seed = 88, MaxDegreeOfParallelism = 2 });
        Assert.Equal(a.TrialRows.Select(r => r.CriterionValue), b.TrialRows.Select(r => r.CriterionValue));
        Assert.True(a.TrialRows.Select(r => r.CriterionValue).Distinct().Count() > 1);
        var path = temp.Path("pivot.json");
        await app.Tolerancing.SaveSampleAsync(a.WorstSample!, path);
        var replay = await app.Tolerancing.ReplaySampleAsync(path);
        Assert.True(replay.MatchesRecorded);
        Assert.Equal(8, replay.Sample.SchemaVersion);
    }

    [Fact]
    public async Task RollValidationUsesTheNominalPivotShapeAndAllowsAnAsphericReadFace()
    {
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var source = Lens("TOL TARY 1 2 -0.1 0.1 2 0 0 0 0").ReplaceLineEndings("\n");
        var start = source.IndexOf("TYPE STANDARD", source.IndexOf("SURF 2\n", StringComparison.Ordinal), StringComparison.Ordinal);
        var end = source.IndexOf("  HIDE", start, StringComparison.Ordinal);
        var original = source[start..end];
        var variants = new[] { original, original + "  CONI -0.05\n",
            original.Replace("TYPE STANDARD", "TYPE EVENASPH\n  PARM 2 0.0002"),
            original.Replace("TYPE STANDARD", "TYPE TOROIDAL\n  PARM 1 -3.2"),
            original.Replace("TYPE STANDARD", "TYPE TOROIDAL\n  PARM 1 0"),
            System.Text.RegularExpressions.Regex.Replace(original, "CURV [^ ]+", "CURV 0")
                .Replace("TYPE STANDARD", "TYPE TOROIDAL\n  PARM 1 -3.2") };
        for (int i = 0; i < variants.Length; i++)
        {
            var file = temp.Path($"pivot-{i}.zmx");
            File.WriteAllText(file, source[..start] + variants[i] + source[end..]);
            await app.Documents.OpenAsync(file);
            var row = Assert.Single(app.Tolerancing.GetImportedOperands());
            Assert.True(app.Tolerancing.ValidateOperands([row with { ParameterIndex = 1 }]).IsValid);
            foreach (var kind in new[] { Kind.RollX, Kind.RollY, Kind.RollRadial, Kind.RollRunoutY })
            {
                var checkedRow = row with { Kind = kind, Minimum = kind == Kind.RollRadial ? 0 : -.02, Maximum = .02 };
                var result = app.Tolerancing.ValidateOperands([checkedRow]);
                Assert.Equal(i == 0, result.IsValid);
                if (i > 0) Assert.Contains(result.Messages, text => text.Contains("第 2 面不能作为滚转支点"));
            }
        }
    }

    [Fact]
    public async Task MechanicalValidationRejectsInvalidInputsBeforeTracing()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        foreach (var invalid in new ToleranceOperandDto[]
        {
            new(1,true,Kind.SurfaceRadialDecenter,1,-.002,.002),
            new(1,true,Kind.RollY,1,-.01,.01, EndSurfaceNumber:2, ParameterIndex:3),
            new(1,true,Kind.RollRunoutX,1,-.02,.02, EndSurfaceNumber:1, ParameterIndex:1),
            new(1,true,Kind.BreakTiltX,1,-.02,.02),
            new(1,true,Kind.ClearSemiDiameter,2,-9,1),
            new(1,true,Kind.MechanicalPivot,0,0,0, ParameterIndex:5)
        }) Assert.False(app.Tolerancing.ValidateOperands([invalid]).IsValid, invalid.Kind.ToString());
    }

    [Fact]
    public void RadialSamplingUsesUniformAzimuthAndSignedZeroMinimum()
    {
        var row = new ElementAlignmentPerturbation("TEDR", 1, 2, ElementAlignmentAxis.Radial, 0, 1, true);
        var random = new Random(247);
        var samples = Enumerable.Range(0, 10000).Select(_ => row.Draw(random)).ToArray();
        Assert.InRange(samples.Average(s => s.Value * s.Value), .18, .21);
        Assert.InRange(samples.Average(s => Math.Sin(s.Azimuth)), -.03, .03);
        Assert.InRange(samples.Average(s => Math.Cos(s.Azimuth)), -.03, .03);
        var annulus = new ElementAlignmentPerturbation("TSDR", 1, 1, ElementAlignmentAxis.SurfaceRadial, .5, 1, true);
        for (int i = 0; i < 100; i++) Assert.InRange(annulus.Draw(random).Value, .5, 1);
    }
}
