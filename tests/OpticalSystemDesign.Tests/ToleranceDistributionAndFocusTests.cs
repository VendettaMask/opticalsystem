using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Tolerancing;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Tests;

public sealed class ToleranceDistributionAndFocusTests
{
    [Fact]
    public void NonuniformSpacingUsesIntegratedWeightsAndSkipsEmptyIntervals()
    {
        var table = new UserDefinedDistribution("test.udd", "0 0\n.5 1\n.75 2\n1 4");
        Assert.Equal(.25, table.Quantile(1d / 11), 12);
        Assert.Equal(.5, table.Quantile(2d / 11), 12);
        Assert.Equal(.75, table.Quantile(5d / 11), 12);
        Assert.Equal(.875, table.Quantile(8d / 11), 12);
        var gap = new UserDefinedDistribution("gap.UDD", "0 0\n.1 0\n.2 3\n.3 0\n.8 0\n.9 3\n1 0");
        Assert.Equal(.1, gap.Quantile(0));
        var random = new Random(123);
        for (var i = 0; i < 1000; i++)
        {
            var x = ToleranceSampling.UserDefined(gap).Draw(random, 5, 15);
            Assert.True(x is >= 6 and <= 8 or >= 13 and <= 15);
        }
    }

    [Theory]
    [InlineData("0 1\n0.9 2")]
    [InlineData("0.01 2\n1 1")]
    [InlineData("0 1\n.5 1\n.5 1\n1 2")]
    [InlineData("0 0\n1 0")]
    [InlineData("0 -1\n1 1")]
    [InlineData("0 1\n1 NaN")]
    [InlineData("0 1\n1 2 3")]
    public void MalformedInputsFailBeforeSampling(string data) =>
        Assert.Throws<ArgumentException>(() => new UserDefinedDistribution("bad.udd", data));

    [Fact]
    public void FileNamesAreLeafNamesAndTheLimitIsTwoHundredPoints()
    {
        foreach (var name in new[] { @"..\a.udd", "../a.udd", "a.txt", "C:a.udd", "x.udd\n" })
            Assert.Throws<ArgumentException>(() => UserDefinedDistribution.Load(name));
        string Points(int n) => string.Join("\n", Enumerable.Range(0, n)
            .Select(i => FormattableString.Invariant($"{(double)i / (n - 1):R} 1")));
        Assert.Equal(.25, new UserDefinedDistribution("a.udd", Points(200)).Quantile(.25), 12);
        Assert.Throws<ArgumentException>(() => new UserDefinedDistribution("a.udd", Points(201)));
    }

    [Fact]
    public async Task ImportedTablesAreOrderedAndSaveEnoughInformationForOfflineReplay()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var source = File.ReadAllText(ZmxToleranceImportTests.Manufacturing);
        var path = files.Path("user-distribution.zmx");
        var tablePath = files.Path("custom table.udd");
        File.WriteAllText(tablePath, "0 0\n.5 1\n1 10");
        File.WriteAllText(path, source[..source.IndexOf("TOL COMP", StringComparison.Ordinal)] + """
            TOL STAT 3 0 0 0 0 0 0 0 0
            TCMM custom table.udd
            TOL TETY 5 5 -1 1 0 0 0 0 0
            TCMM tilt
            TOL STAT 1 0 0 0 0 0 0 0 0
            TOL TRAD 2 0 -0.1 0.1 0 0 0 0 0
            """);
        await app.Documents.OpenAsync(path);
        var rows = app.Tolerancing.GetImportedOperands();
        Assert.Equal("custom table.udd", rows[0].Comment);
        Assert.Equal("tilt", rows[1].Comment);
        Assert.NotNull(rows[0].DistributionTable);
        var effective = TolerancingService.ResolveControlRows(rows);
        Assert.Same(rows[0].DistributionTable, effective[0].DistributionTable);
        Assert.Equal(ToleranceDistribution.UserDefined, effective[0].Distribution);
        Assert.Equal(ToleranceDistribution.Uniform, effective[1].Distribution);
        Assert.Null(effective[1].DistributionTable);
        Assert.False(app.Tolerancing.ValidateOperands([rows[0] with { Comment = "not-found-123456.udd" }, rows[1]]).IsValid);
        Assert.True(app.Tolerancing.ValidateOperands([rows[0] with { Enabled = false, Comment = "" }, rows[1]]).IsValid);
        var request = new TolerancingRequestDto(5, 0, 0, 5, 42, 0, rows, YieldLimit: .016,
            Mode: ToleranceAnalysisMode.SkipSensitivity);
        var run = await app.Tolerancing.RunAsync(request);
        var saved = files.Path("saved.staropt");
        var sample = files.Path("sample.json");
        await app.Documents.SaveAsync(saved);
        await app.Tolerancing.SaveSampleAsync(run.WorstSample!, sample);
        File.WriteAllText(tablePath, "broken");
        await app.Documents.OpenAsync(saved);
        Assert.Equal(rows, app.Tolerancing.GetImportedOperands());
        var replay = await app.Tolerancing.ReplaySampleAsync(sample);
        Assert.True(replay.MatchesRecorded);
        Assert.Equal(7, replay.Sample.SchemaVersion);
    }

    [Theory]
    [InlineData(8.55148558528007, 8.4707526742152055)]
    [InlineData(8.329472963510444, 8.47072444641125)]
    [InlineData(8.590407763769848, 8.470785109667444)]
    [InlineData(8.567278122173276, 8.470826359649227)]
    [InlineData(8.567347203920969, 8.470825517157516)]
    public async Task OneCycleRecoversTheImageGapInIndependentZemaxTrials(double startingGapCm, double expectedGapCm)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var shift = (startingGapCm - 8.46568960611416) * 10;
        var request = new TolerancingRequestDto(5, 0, 0, 1, 12, 1,
            [new(1, true, Kind.Compensator, 5, -5, 5), new(2, true, Kind.Thickness, 5, shift, shift, EndSurfaceNumber: 5)],
            Mode: ToleranceAnalysisMode.SkipSensitivity);
        var result = await app.Tolerancing.RunAsync(request);
        var gap = Assert.Single(Assert.Single(result.TrialRows).Compensators!).Value;
        Assert.InRange(Math.Abs(gap - expectedGapCm * 10) * 1000, 0, .025);
        var file = files.Path("gap.json");
        await app.Tolerancing.SaveSampleAsync(result.WorstSample!, file);
        Assert.True((await app.Tolerancing.ReplaySampleAsync(file)).MatchesRecorded);
    }

    [Fact]
    public void FocusSearchStaysWithinTravelAndRespectsCancellation()
    {
        double Score(double x) { Assert.InRange(x, 4.8, 5.2); return Math.Abs(x - 7); }
        Assert.Equal(5.2, RadialImageFocus.Search(Score, 5, 4.8, 5.2, default), 8);
        Assert.Throws<OperationCanceledException>(() =>
            RadialImageFocus.Search(Score, 5, 4.8, 5.2, new CancellationToken(true)));
    }
}
