using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Tests;

public sealed class TolerancePrescriptionTests
{
    [Fact]
    public async Task OrderedStatisticsControlTheFollowingRowsAndSurviveRoundTrip()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var source = File.ReadAllText(ZmxToleranceImportTests.Manufacturing);
        var path = files.Path("stats.zmx");
        File.WriteAllText(path, source[..source.IndexOf("TOL COMP", StringComparison.Ordinal)] + """
            TOL STAT 1 0 0 0 0
            TOL TETY 5 5 -1.04248402 1.04248402 0
            TOL STAT 0 3 0 0 0
            TOL TWAV 0 0 0.546 0 0
            TOL TFRN 1 0 -1 1 0
            TOL STAT 2 0 0 0 0
            TOL TRAD 2 0 -0.1 0.1 0
            TOL STAT 3 0 0 0 0
            """);
        await app.Documents.OpenAsync(path);
        var rows = app.Tolerancing.GetImportedOperands();
        Assert.Equal(Kind.Statistics, rows[0].Kind);
        Assert.Equal(Kind.Statistics, rows[^1].Kind);
        Assert.Equal(ToleranceDistribution.UserDefined, rows[^1].Distribution);
        Assert.Contains("STAT", Assert.Single(app.Tolerancing.ValidateOperands(rows).Messages));
        var resolved = TolerancingService.ResolveControlRows(rows.Take(7).ToArray());
        Assert.Equal(new[] { 2, 5, 7 }, resolved.Select(r => r.Index));
        Assert.Equal(ToleranceDistribution.Uniform, resolved[0].Distribution);
        Assert.Equal(ToleranceDistribution.Normal, resolved[1].Distribution);
        Assert.Equal(3, resolved[1].NormalSigmaSpan);
        Assert.Equal(.546, resolved[1].TestWavelengthMicrometers);
        Assert.Equal(ToleranceDistribution.Parabolic, resolved[2].Distribution);
        Assert.Equal(10, TolerancingService.ResolveControlRows([rows[2] with { ParameterIndex = 12 }, rows[1]])[0].NormalSigmaSpan);
        Assert.Equal(ToleranceDistribution.Normal,
            TolerancingService.ResolveControlRows([rows[0] with { Enabled = false }, rows[1]])[0].Distribution);
        var imported = await app.Tolerancing.RunAsync(Study([rows[0], rows[1]], 6));
        var manual = await app.Tolerancing.RunAsync(Study([rows[1] with { Distribution = ToleranceDistribution.Uniform }], 6));
        Assert.Equal(manual.TrialRows.Select(r => r.CriterionValue), imported.TrialRows.Select(r => r.CriterionValue));
        var saved = files.Path("stats.staropt");
        await app.Documents.SaveAsync(saved);
        await app.Documents.OpenAsync(saved);
        Assert.Equal(rows, app.Tolerancing.GetImportedOperands());
    }

    [Fact]
    public void SamplingHasTheSpecifiedSupportAndSecondMoment()
    {
        var random = new Random(962);
        foreach (var (law, secondMoment) in new[] { (ToleranceSampling.Uniform, 1.0 / 3),
            (ToleranceSampling.Normal(3), .10815), (ToleranceSampling.Parabolic, .6) })
        {
            var samples = Enumerable.Range(0, 30000).Select(_ => law.Draw(random, 1, 5)).ToArray();
            Assert.InRange(samples.Min(), 1, 1.1);
            Assert.InRange(samples.Max(), 4.9, 5);
            Assert.InRange(Math.Abs(samples.Average() - 3), 0, .04);
            Assert.InRange(Math.Abs(samples.Average(x => Math.Pow((x - 3) / 2, 2)) - secondMoment), 0, .012);
        }
    }

    [Fact]
    public async Task TraceFailuresCountAgainstYieldAndReproduceByTrial()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var row = app.Tolerancing.GetImportedOperands()[19] with
            { Minimum = 0, Maximum = 5, Distribution = ToleranceDistribution.Uniform };
        var request = Study([row], 12);
        var result = await app.Tolerancing.RunAsync(request);
        Assert.Equal(12, result.TrialRows.Count);
        Assert.Equal(9, result.TrialRows.Count(r => r.Passed == true));
        var failed = result.TrialRows.Where(r => r.Passed == false).ToArray();
        Assert.Equal(new[] { 1, 3, 6 }, failed.Select(r => r.Trial));
        Assert.All(failed, trial => Assert.Contains("TRCX", trial.Error));
        Assert.Equal("75.0%", result.Statistics!.Yield);
        var sample = files.Path("failed.json");
        await app.Tolerancing.SaveSampleAsync(result.WorstSample!, sample);
        var replay = await app.Tolerancing.ReplaySampleAsync(sample);
        Assert.True(replay.MatchesRecorded);
        Assert.Equal(failed[0].Error, replay.Replayed.Error);
        var serial = await app.Tolerancing.RunAsync(request with { MaxDegreeOfParallelism = 1 });
        Assert.Equal(result.TrialRows.Select(r => r.CriterionValue), serial.TrialRows.Select(r => r.CriterionValue));
    }

    [Fact]
    public async Task BothDirectAndLinkedGapsMustStayFiniteAndNonnegative()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var table = app.Tolerancing.GetImportedOperands();
        var first = table[7] with { Minimum = -1.4, Maximum = 1.4 };
        var second = table[8] with { Minimum = -1.4, Maximum = 1.4 };
        Assert.True(app.Tolerancing.ValidateOperands([first]).IsValid);
        Assert.True(app.Tolerancing.ValidateOperands([second]).IsValid);
        Assert.True(app.Tolerancing.ValidateOperands([first, second with { Enabled = false }]).IsValid);
        Assert.False(app.Tolerancing.ValidateOperands([first, second]).IsValid);
        Assert.False(app.Tolerancing.ValidateOperands([first with { Maximum = 2.6 }]).IsValid);
        Assert.False(app.Tolerancing.ValidateOperands([first with { EndSurfaceNumber = 0 }]).IsValid);
        foreach (var number in new[] { 0, 6 })
        {
            Assert.False(app.Tolerancing.ValidateOperands([first with { SurfaceNumber = number }]).IsValid);
            Assert.False(app.Tolerancing.ValidateOperands([first, table[0] with { SurfaceNumber = number }]).IsValid);
        }
    }

    [Fact]
    public async Task FreezingAConflictingSolveAffectsOnlyTheRequestedStudy()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        var revision = app.Events.Revision;
        var radius = rows[6];
        var live = Study([rows[0], radius], 0) with { Mode = ToleranceAnalysisMode.Sensitivity, CompensationIterations = 1 };
        Assert.Contains("F/8", Assert.Single(app.Tolerancing.ValidateStudy(live).Warnings));
        Assert.Contains("MAZH", Assert.Single(app.Tolerancing.ValidateStudy(Study([rows[8]], 1)).Warnings));
        var frozen = await app.Tolerancing.RunAsync(live with { Operands = [rows[0], radius with { FreezeSolve = true }] });
        var normal = await app.Tolerancing.RunAsync(live);
        Assert.Equal(normal.Statistics?.Nominal, frozen.Statistics?.Nominal);
        var fixedValue = Assert.Single(frozen.SensitivityRows);
        var nominal = Assert.Single(normal.SensitivityRows);
        Assert.Equal(nominal.NegativeMerit, nominal.PositiveMerit);
        Assert.InRange(double.Parse(fixedValue.NegativeMerit, CultureInfo.InvariantCulture)
            - double.Parse(nominal.NegativeMerit, CultureInfo.InvariantCulture), .0000044, .0000046);
        Assert.Equal(revision, app.Events.Revision);
    }

    [Theory]
    [InlineData(11, false)] // TEDX 1..2 leaves MAZH on S5.
    [InlineData(15, true)]  // TEDX 3..5 moves the air gap after the return break.
    [InlineData(37, true)]  // TETY 5..5 still gets an element frame.
    public async Task ElementReturnBreakOnlyReleasesTheRearGapDuringMonteCarlo(int index, bool moved)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        var revision = app.Events.Revision;
        var normal = await app.Tolerancing.RunAsync(Study([rows[8], rows[index]], 4));
        var fixedGap = await app.Tolerancing.RunAsync(Study([rows[8] with { FreezeSolve = true }, rows[index]], 4));
        Assert.Equal(4, normal.TrialRows.Count);
        foreach (var (actual, frozen) in normal.TrialRows.Zip(fixedGap.TrialRows))
            Assert.Equal(moved, actual.CriterionValue == frozen.CriterionValue);
        Assert.Equal(revision, app.Events.Revision);
    }

    private static TolerancingRequestDto Study(ToleranceOperandDto[] rows, int trials) =>
        new(1, 0, 0, trials, 20261227, 0, rows, YieldLimit: .05, MaxDegreeOfParallelism: 4,
            Mode: ToleranceAnalysisMode.SkipSensitivity);
}
