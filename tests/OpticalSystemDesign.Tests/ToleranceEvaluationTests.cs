using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Tests;

public sealed class ToleranceEvaluationTests
{
    [Fact]
    public async Task AllocationPreservesControlRowsAndChecksActualEndpointsBeforeApplication()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var source = app.Tolerancing.GetImportedOperands().Take(7).ToArray();
        var request = new TolerancingRequestDto(1, 0, 0, 0, 52, 0, source.Skip(1).ToArray());
        var first = await app.Tolerancing.RunAsync(request);
        var original = double.Parse(first.SensitivityStatistics!.RssEstimatedChange, CultureInfo.InvariantCulture);
        var budget = original * .8;
        var result = await ToleranceAllocation.VerifyAsync(app.Tolerancing, request, budget, .02, [new(4, 5, .1)]);
        Assert.Equal(source[1], result.Operands[0]);
        Assert.Equal(5, result.Rows.Count);
        Assert.InRange(result.VerifiedRss, 0, budget);
        Assert.Contains(result.Rows, r => r.AddedCost > 0);
        Assert.All(result.Rows, r => Assert.InRange(r.Fraction, r.Row == 4 ? .1 : .02, 1));
        var check = await app.Tolerancing.RunAsync(request with { Operands = result.Operands });
        Assert.Equal(result.VerifiedRss, double.Parse(check.SensitivityStatistics!.RssEstimatedChange, CultureInfo.InvariantCulture));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ToleranceAllocation.VerifyAsync(app.Tolerancing, request, budget, 1, []));
        Assert.Equal(source.Select(r => r.Minimum), app.Tolerancing.GetImportedOperands().Take(7).Select(r => r.Minimum));
    }

    [Theory]
    [InlineData(ToleranceOperandKind.IsoPower, 100, -.005555780915, .005583902990)]
    [InlineData(ToleranceOperandKind.IsoIrregularityPv, 100, .000368943731, .000368943731)]
    [InlineData(ToleranceOperandKind.IsoRotationalIrregularityPv, 100, -.100659820896, -.100659820896)]
    [InlineData(ToleranceOperandKind.IsoIrregularityRms, 100, .048025359301, .047624085507)]
    [InlineData(ToleranceOperandKind.FringeZernikeIrregularity, 1, .484259908206, -.238299658170)]
    [InlineData(ToleranceOperandKind.StandardZernikeIrregularity, .0001, -.006820199905, .253315259015)]
    public async Task SurfaceFormEndpointsMatchNativeChangesInMicrometers(ToleranceOperandKind kind, double limit,
        double nativeMinus, double nativePlus)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var result = await app.Tolerancing.RunAsync(new(1, 0, 0, 0, 1234, 0,
            [new(1, true, kind, 1, -limit, limit, MinimumZernikeTerm: 5, MaximumZernikeTerm: 37)]));
        var nominal = double.Parse(result.SensitivityStatistics!.Nominal, CultureInfo.InvariantCulture);
        var row = Assert.Single(result.SensitivityRows);
        double Change(string value) => (double.Parse(value, CultureInfo.InvariantCulture) - nominal) * 1000;
        Assert.InRange(Math.Abs(Change(row.NegativeMerit) - nativeMinus), 0, 1e-7);
        Assert.InRange(Math.Abs(Change(row.PositiveMerit) - nativePlus), 0, 1e-7);
    }

    [Theory]
    [InlineData(15, 0.03974681960906524)]
    [InlineData(24, 0.02645619497498664)]
    [InlineData(28, 0)]
    [InlineData(36, 0.03411175754752083)]
    public async Task LowSamplingDiffractionMatchesNativeFourthFieldForLargeAberrations(int position, double expected)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        var result = await app.Tolerancing.RunAsync(new(1, 0, 0, 0, 1234, 0, [rows[1], rows[position + 1]],
            ToleranceCriterion.Mtf, MtfSettings: new(50, 1, 0, ToleranceMtfMethod.Fourier,
                OpticalSystemDesign.Application.Contracts.ToleranceMtfDirection.Average, false), Evaluation: new(1)));
        var field = Assert.Single(result.SensitivityRows).NegativeFields!.Single(f => f.FieldNumber == 4);
        Assert.InRange(Math.Abs(field.Value - expected), 0, 1e-7);
    }

    [Fact]
    public async Task CacheRecomputesOnlyModifiedRangesAndNeverExtrapolatesOrReusesAnotherSampling()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands().Take(4).ToArray();
        var request = new TolerancingRequestDto(1, 0, 0, 0, 52, 1, rows, PolynomialTerms: 3);
        var original = await app.Tolerancing.RunAsync(request);
        Assert.Equal(new ToleranceCacheStatisticsDto(2, 0, 0), original.CacheStatistics);
        var changed = request with { Cache = ToleranceCacheMode.RecomputeChanged };
        var same = await app.Tolerancing.RunAsync(changed with { Seed = 148 });
        Assert.Equal(new ToleranceCacheStatisticsDto(0, 2, 0), same.CacheStatistics);
        Assert.Equal(original.SensitivityRows.Select(s => s.DeltaMerit), same.SensitivityRows.Select(s => s.DeltaMerit));
        rows[2] = rows[2] with { Minimum = rows[2].Minimum / 2, Maximum = rows[2].Maximum / 2 };
        var estimate = await app.Tolerancing.RunAsync(changed with { Cache = ToleranceCacheMode.UsePolynomial });
        Assert.Equal(new ToleranceCacheStatisticsDto(0, 1, 1), estimate.CacheStatistics);
        var exact = await app.Tolerancing.RunAsync(changed);
        Assert.Equal(new ToleranceCacheStatisticsDto(1, 1, 0), exact.CacheStatistics);
        rows[2] = rows[2] with { Minimum = 3 * rows[2].Minimum };
        var outside = await app.Tolerancing.RunAsync(changed with { Cache = ToleranceCacheMode.UsePolynomial });
        Assert.Equal(new ToleranceCacheStatisticsDto(1, 1, 0), outside.CacheStatistics);
        var higher = await app.Tolerancing.RunAsync(changed with { Evaluation = new(6) });
        Assert.Equal(new ToleranceCacheStatisticsDto(2, 0, 0), higher.CacheStatistics);
        var fresh = await app.Tolerancing.RunAsync(request);
        Assert.Equal(new ToleranceCacheStatisticsDto(2, 0, 0), fresh.CacheStatistics);
        Assert.Equal(outside.SensitivityRows.Select(s => s.DeltaMerit), fresh.SensitivityRows.Select(s => s.DeltaMerit));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(20)]
    public void FullPupilUsesTwiceTheRingCountForArms(int rings)
    {
        var optic = new ZemaxZmxImporter().Import(File.ReadAllText(ZmxToleranceImportTests.Manufacturing));
        var raySet = MeritFunctionCatalog.CreateToleranceRms(optic, MeritImageQuality.RmsSpot, rings, true, false)
            .Where(r => r.Enabled && r.Field == 1 && r.Wavelength == 1).ToArray();
        Assert.Equal(2 * rings * rings, raySet.Length);
        if (rings % 2 == 0)
        {
            Assert.DoesNotContain(raySet, r => Math.Abs(r.Px) < 1e-14 || Math.Abs(r.Py) < 1e-14);
            Assert.Equal(Math.PI / (2 * rings), Math.Atan2(raySet[0].Py, raySet[0].Px), 12);
        }
        Assert.All(raySet, r => Assert.Equal("TRCX", r.Type));
        Assert.InRange(Math.Abs(raySet.Sum(r => r.Weight * r.Px)), 0, 1e-13);
    }

    [Theory]
    [InlineData(ToleranceFieldMode.UserDefined, 4, 0.01330224586481942)]
    [InlineData(ToleranceFieldMode.YSymmetric, 5, 0.014388843538910717)]
    [InlineData(ToleranceFieldMode.XYSymmetric, 9, 0.014388911076895815)]
    public async Task SharedFocusUsesSymmetricFieldsWithoutChangingTheDesign(ToleranceFieldMode mode, int count, double expected)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var revision = app.Events.Revision;
        var request = new TolerancingRequestDto(1, 0, 0, 2, 1234, 1, app.Tolerancing.GetImportedOperands().Take(3).ToArray(),
            YieldLimit: .017, Evaluation: new(3, mode, true, 4));
        var result = await app.Tolerancing.RunAsync(request);
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(count, result.NominalFields!.Count);
        Assert.Equal(count, result.FieldStatistics!.Count);
        var check = Assert.IsType<ToleranceSamplingCheckDto>(result.SamplingCheck);
        Assert.Equal(3, check.Sampling);
        Assert.Equal(4, check.ComparisonSampling);
        Assert.InRange(Math.Abs(check.Nominal - expected), 0, 1e-8);
        Assert.Single(check.Rows);
        Assert.All(result.TrialRows, trial =>
        {
            Assert.Equal(count, trial.Fields!.Count);
            Assert.Equal(trial.Fields.All(field => field.Value <= .017), trial.Passed);
            Assert.Equal(.017 - trial.Fields.Max(field => field.Value), trial.AcceptanceMargin!.Value, 12);
        });
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        var path = temp.Path("sample.json");
        await app.Tolerancing.SaveSampleAsync(result.WorstSample!, path);
        var replay = await app.Tolerancing.ReplaySampleAsync(path);
        Assert.True(replay.MatchesRecorded);
        Assert.Equal(9, replay.Sample.SchemaVersion);
        Assert.Equal(mode, replay.Sample.Request.Evaluation!.Fields);
        Assert.Equal(0, replay.Sample.Request.Evaluation.CheckSampling);
    }

    [Theory]
    [InlineData(ToleranceCriterion.RmsWavefront, 0.30816983687234384, 0.00016345237769227472)]
    [InlineData(ToleranceCriterion.RmsSpotX, 0.007351265990746392, -0.00027656637408467514)]
    [InlineData(ToleranceCriterion.RmsSpotY, 0.011317867700013598, 7.962846830912931e-06)]
    [InlineData(ToleranceCriterion.RmsAngularRadius, 0.04414387891670094, 5.379260822585552e-06)]
    [InlineData(ToleranceCriterion.RmsAngularX, 0.031207851869108287, 3.804630026447292e-06)]
    [InlineData(ToleranceCriterion.RmsAngularY, 0.031221019002078496, 3.8027941407399457e-06)]
    [InlineData(ToleranceCriterion.Boresight, 0, 0)]
    public async Task NativeManufacturingFirstSurface(ToleranceCriterion criterion, double nominal, double negativeChange)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var result = await app.Tolerancing.RunAsync(new(1, 0, 0, 0, 1234, 0, [app.Tolerancing.GetImportedOperands()[2]], criterion));
        var sensitivity = Assert.Single(result.SensitivityRows);
        var baseline = double.Parse(result.SensitivityStatistics!.Nominal, CultureInfo.InvariantCulture);
        Assert.InRange(Math.Abs(baseline - nominal), 0, 1e-8);
        Assert.InRange(Math.Abs(double.Parse(sensitivity.NegativeMerit, CultureInfo.InvariantCulture) - baseline - negativeChange), 0, 1e-8);
    }

    [Theory]
    [InlineData(ToleranceCompensationAlgorithm.ParaxialFocus, 0.013495748995210148, -0.00014188018344516492)]
    [InlineData(ToleranceCompensationAlgorithm.OrthogonalDescent, 0.01330224580263404, -0.00007326866735634643)]
    public async Task FocusMatchesNativeWithTheMarginalHeightSolveRemoved(
        ToleranceCompensationAlgorithm algorithm, double expected, double delta)
    {
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        var path = temp.Path("fixed.zmx");
        File.WriteAllLines(path, File.ReadLines(ZmxToleranceImportTests.Manufacturing)
            .Where(line => !line.TrimStart().StartsWith("MAZH ", StringComparison.Ordinal)), System.Text.Encoding.Unicode);
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(path);
        var rows = app.Tolerancing.GetImportedOperands().Take(3).ToArray();
        var result = await app.Tolerancing.RunAsync(new(1, 0, 0, 0, 1234, 1, rows, CompensationAlgorithm: algorithm));
        var sensitivity = Assert.Single(result.SensitivityRows);
        Assert.InRange(Math.Abs(double.Parse(result.SensitivityStatistics!.Nominal, CultureInfo.InvariantCulture) - expected), 0, 1e-8);
        Assert.InRange(Math.Abs(double.Parse(sensitivity.NegativeMerit, CultureInfo.InvariantCulture) - expected - delta), 0, 1e-8);
        Assert.Single(sensitivity.NegativeCompensators!);
    }

    [Theory]
    [InlineData(6, ToleranceMtfMethod.Geometric, .21785211958919692, .099341090122428977, -.027299758500323734)]
    [InlineData(6, ToleranceMtfMethod.Fourier, .31597458342465834, .054090438452151668, -.09010285566389642)]
    [InlineData(7, ToleranceMtfMethod.Fourier, .31597458342465834, -.09411261873258503, .05478943607024089)]
    public async Task SingleImageCompensatorSelectsNativeMtfPeakAfterThicknessError(
        int position, ToleranceMtfMethod method, double nominal, double lower, double upper)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        var revision = app.Events.Revision;
        var result = await app.Tolerancing.RunAsync(new(1, 0, 0, 0, 1234, 1, [rows[0], rows[1], rows[position + 1]],
            ToleranceCriterion.Mtf, MtfSettings: new(50, 2, 0, method,
                OpticalSystemDesign.Application.Contracts.ToleranceMtfDirection.Average, false)));
        var pair = Assert.Single(result.SensitivityRows);
        var value = double.Parse(result.SensitivityStatistics!.Nominal, CultureInfo.InvariantCulture);
        Assert.InRange(Math.Abs(value - nominal), 0, 1e-8);
        Assert.InRange(Math.Abs(double.Parse(pair.NegativeMerit, CultureInfo.InvariantCulture) - value - lower), 0, 1e-5);
        Assert.InRange(Math.Abs(double.Parse(pair.PositiveMerit, CultureInfo.InvariantCulture) - value - upper), 0, 1e-5);
        Assert.Equal(revision, app.Events.Revision);
    }

    [Theory]
    [InlineData(14, ToleranceCompensationAlgorithm.DampedLeastSquares, .10115533985111113)]
    [InlineData(24, ToleranceCompensationAlgorithm.DampedLeastSquares, .07155045042598884)]
    [InlineData(24, ToleranceCompensationAlgorithm.OrthogonalDescent, .07155576761563842)]
    [InlineData(28, ToleranceCompensationAlgorithm.DampedLeastSquares, .07633344832189115)]
    public async Task DecenteredAndTiltedGroupsSelectNativeTransferPeak(
        int position, ToleranceCompensationAlgorithm algorithm, double endpoint)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var rows = app.Tolerancing.GetImportedOperands();
        var result = await app.Tolerancing.RunAsync(new(1, 0, 0, 0, 1234, 1,
            [rows[0], rows[1], rows[position + 1]], ToleranceCriterion.Mtf, CompensationAlgorithm: algorithm,
            MtfSettings: new(50, 2, 0, ToleranceMtfMethod.Geometric, OpticalSystemDesign.Application.Contracts.ToleranceMtfDirection.Average, false)));
        var pair = Assert.Single(result.SensitivityRows);
        foreach (var value in new[] { pair.NegativeMerit, pair.PositiveMerit })
            Assert.InRange(Math.Abs(double.Parse(value, CultureInfo.InvariantCulture) - endpoint), 0, 1e-5);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Objectives/Cooke 40 degree field.zmx")]
    public void PlanarFocusPropagatesEachPupilFromItsOwnReferencePlane(string? example)
    {
        var file = example is null ? ZmxToleranceImportTests.Manufacturing
            : Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
                "src/OpticalSystemDesign.App/Assets/SequentialExamples", example);
        var optic = new ZemaxZmxImporter().Import(File.ReadAllText(file));
        var last = optic.SurfaceGroup.Items[^2];
        RealRayBundle Launch(int n) => optic.SequentialRayTracer.RayGenerator.GenerateNormalizedPupilSamples(
            0, .5, optic.Wavelengths[0].Micrometers, ApertureSampler.GenerateGaussianQuadrature(n, 2 * n), false);
        using (var trace = PlanarFocusTrace.Start(optic))
        {
            Assert.NotNull(trace);
            var initial = Launch(3);
            var hits = PlanarFocusTrace.Trace(optic, initial, false, () => optic.SequentialRayTracer.TraceFinalSamples(initial));
            last.Thickness += .2;
            optic.SurfaceGroup.Renumber();
            var fine = Launch(5);
            PlanarFocusTrace.Trace(optic, fine, false, () => optic.SequentialRayTracer.TraceFinalSamples(fine));
            last.Thickness -= .3;
            optic.SurfaceGroup.Renumber();
            foreach (var bundle in new[] { initial, fine })
            {
                var expected = optic.SequentialRayTracer.TraceFinalSamples(bundle);
                var actual = PlanarFocusTrace.Trace(optic, bundle, false, () => throw new InvalidOperationException());
                for (int i = 0; i < expected.Count; i++)
                {
                    Assert.InRange((actual[i]!.Position - expected[i]!.Position).Length, 0, 1e-10);
                    Assert.Equal(expected[i]!.CumulativeOpticalPathLength, actual[i]!.CumulativeOpticalPathLength, 9);
                    Assert.Equal(expected[i]!.PhaseInclusiveOpticalPathLength ?? double.NaN, actual[i]!.PhaseInclusiveOpticalPathLength ?? double.NaN, 9);
                }
            }
            var modified = initial.Rays.ToArray();
            modified[3] = modified[3] with { Intensity = .5 };
            var changed = RealRayBundle.CopyNormalized(modified);
            Assert.Same(hits, PlanarFocusTrace.Trace(optic, changed, false, () => hits));
        }
        Assert.False(PlanarFocusTrace.Active(optic));
    }

    [Fact]
    public async Task NativeTablesAreReadWithoutChangingTheOpenDesign()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var revision = app.Events.Revision;
        var path = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation", "rechecks", "2026-12-30", "tolerancing", "Manufacturing.TOL");
        var imported = await app.Tolerancing.ReadToleranceTableAsync(path);
        Assert.Equal(50, imported.Count);
        Assert.Equal(app.Tolerancing.GetImportedOperands(), imported);
        Assert.Equal(revision, app.Events.Revision);
        using var temp = new CameraSensorFileTests.TemporaryFiles();
        var bad = temp.Path("binary.TOL");
        await File.WriteAllBytesAsync(bad, new byte[512]);
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => app.Tolerancing.ReadToleranceTableAsync(bad));
        var mf = temp.Path("focus.MF");
        await File.WriteAllTextAsync(mf, "VERS 260127\r\nBLNK alignment\r\nREAY 0 1 0 0 0 1 0 0 0.02 0.5 999\r\n", System.Text.Encoding.Unicode);
        var table = await new ZemaxZmxImporter().ReadMeritTableAsync(mf, 7);
        var ray = table.Last().ToDefinition();
        Assert.Equal("REAY", ray.Type);
        Assert.Equal(.02, ray.Target);
        Assert.Equal(.5, ray.Weight);
    }

    [Fact]
    public async Task InvalidSamplingAndFieldModesAreRejectedBeforeStarting()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var request = new TolerancingRequestDto(1, 0, 0, 1, 22, 0, [app.Tolerancing.GetImportedOperands()[2]]);
        foreach (var invalid in new ToleranceEvaluationSettingsDto[] { new(0), new(21), new(4, CheckSampling: 4), new(2, CheckSampling: 21), new(3, (ToleranceFieldMode)99) })
            Assert.False(app.Tolerancing.ValidateStudy(request with { Evaluation = invalid }).IsValid);
        Assert.False(app.Tolerancing.ValidateStudy(request with { Evaluation = new(3, SeparateFields: true), Criterion = ToleranceCriterion.Boresight }).IsValid);
    }
}
