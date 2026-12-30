using System.Globalization;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Tests;

public sealed class TolerancingWorkflowTests
{
    [Fact]
    public void TolerancingRejectsInvalidPerturbationInputs()
    {
        Assert.Throws<ArgumentException>(() => new DelegatePerturbation("", _ => { }, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new DelegatePerturbation("shift", null!, _ => { }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NormalSampler(0, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NormalSampler(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniformSampler(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConstantSampler(double.PositiveInfinity));

        var tolerancing = new Tolerancing();
        Assert.Throws<ArgumentNullException>(() => tolerancing.AddPerturbation(null!));
        Assert.Throws<ArgumentNullException>(() => tolerancing.AddOperand(null!));
        Assert.Throws<ArgumentNullException>(() => tolerancing.AddCompensator(null!));
    }

    [Fact]
    public void ToleranceHistogramUsesMonteCarloValuesToBuildRealBars()
    {
        var result = CreateChartResult("1", "2", "2", "3", "4", "5");

        var view = ToleranceChartBuilder.Histogram(result, ToleranceCriterion.RmsSpotRadius);

        var series = Assert.Single(view.Series);
        Assert.Equal(AnalysisSeriesKind.Bar, series.Kind);
        Assert.Equal("RMS 点列半径 (mm)", series.XAxisLabel);
        Assert.Equal(6, series.Points.Sum(point => point.Y));
        Assert.True(series.Points.Count >= 5);
        Assert.Equal(0, view.PlotOptions.YMinimum);
        Assert.Contains("样本数：6", view.Summary, StringComparison.Ordinal);
        Assert.Empty(view.EmptyMessage);
    }

    [Fact]
    public void ToleranceYieldUsesCumulativeDistributionAndLimitLine()
    {
        var result = CreateChartResult("4", "1", "3", "2");

        var view = ToleranceChartBuilder.Yield(result, ToleranceCriterion.RmsWavefront, 2.5);

        Assert.Equal(2, view.Series.Count);
        var cumulative = view.Series[0];
        Assert.Equal(AnalysisSeriesKind.Line, cumulative.Kind);
        Assert.Equal("RMS 波前误差 (waves)", cumulative.XAxisLabel);
        Assert.Equal(0, cumulative.Points[0].Y);
        Assert.Equal(100, cumulative.Points[^1].Y);
        Assert.True(cumulative.Points.Zip(cumulative.Points.Skip(1), (first, second) => first.Y <= second.Y).All(value => value));

        var limit = view.Series[1];
        Assert.Equal(new[] { 2.5, 2.5 }, limit.Points.Select(point => point.X));
        Assert.Equal(new[] { 0.0, 100.0 }, limit.Points.Select(point => point.Y));
        Assert.Contains("2 / 4", view.Summary, StringComparison.Ordinal);
        Assert.Contains("50%", view.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ToleranceWizardGeneratesEditableZemaxStyleOperands()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var surfaces = application.Prescription.GetSurfaces();

        var rows = application.Tolerancing.GenerateWizard(new ToleranceWizardSettingsDto(
            1,
            surfaces.Count - 2,
            IncludeRadius: true,
            RadiusToleranceMode.Fixed,
            RadiusTolerance: 0.05,
            IncludeThickness: true,
            ThicknessTolerance: 0.03,
            IncludeDecenter: true,
            DecenterTolerance: 0.01,
            IncludeTilt: true,
            TiltToleranceDegrees: 0.02,
            IncludeRefractiveIndex: true,
            RefractiveIndexTolerance: 0.0002,
            IncludeAbbeNumber: true,
            AbbeNumberTolerance: 0.2,
            IncludeImageCompensator: true,
            CompensatorMinimum: -2,
            CompensatorMaximum: 2,
            IncludeConic: true,
            ConicTolerance: 0.01));

        Assert.NotEmpty(rows);
        Assert.Equal(Enumerable.Range(1, rows.Count), rows.Select(row => row.Index));
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.Radius);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.Conic);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.Thickness);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.DecenterX);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.DecenterY);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.TiltX);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.TiltY);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.RefractiveIndex);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.AbbeNumber);
        Assert.Equal(ToleranceOperandKind.Compensator, rows[^1].Kind);
        Assert.Equal(surfaces.Count - 2, rows[^1].SurfaceNumber);
        Assert.Contains("像面前间隔", rows[^1].Comment, StringComparison.Ordinal);
        Assert.All(
            rows.Where(row => row.Kind is ToleranceOperandKind.DecenterX
                or ToleranceOperandKind.DecenterY
                or ToleranceOperandKind.TiltX
                or ToleranceOperandKind.TiltY),
            row => Assert.Contains("表面", row.Comment, StringComparison.Ordinal));
        Assert.True(application.Tolerancing.ValidateOperands(rows).IsValid);
    }

    [Fact]
    public void ToleranceWizardCanGenerateExplicitElementRigidBodyOperands()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var surfaces = application.Prescription.GetSurfaces();

        var rows = application.Tolerancing.GenerateWizard(new ToleranceWizardSettingsDto(
            1,
            surfaces.Count - 2,
            IncludeRadius: false,
            RadiusToleranceMode.Fixed,
            RadiusTolerance: 0,
            IncludeThickness: false,
            ThicknessTolerance: 0,
            IncludeDecenter: true,
            DecenterTolerance: 0.01,
            IncludeTilt: true,
            TiltToleranceDegrees: 0.02,
            IncludeRefractiveIndex: false,
            RefractiveIndexTolerance: 0,
            IncludeAbbeNumber: false,
            AbbeNumberTolerance: 0,
            IncludeImageCompensator: false,
            CompensatorMinimum: 0,
            CompensatorMaximum: 0,
            UseElementGroups: true));

        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.True(row.EndSurfaceNumber > row.SurfaceNumber));
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.ElementDecenterX);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.ElementDecenterY);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.ElementTiltX);
        Assert.Contains(rows, row => row.Kind == ToleranceOperandKind.ElementTiltY);
        Assert.True(application.Tolerancing.ValidateOperands(rows).IsValid);
    }

    [Fact]
    public void ElementRigidBodyAndAsphereParameterSensitivityRestoreThePrescription()
    {
        var optic = Optic.CreateDemo();
        var elementStart = optic.SurfaceGroup.Items[1];
        var elementEnd = optic.SurfaceGroup.Items[2];
        elementStart.Geometry = new EvenAsphereGeometry(
            elementStart.Radius,
            elementStart.Conic,
            new[] { 1e-6, -2e-8 });
        var originalSnapshot = optic.ToSnapshot();
        var runtime = new WorkbenchRuntime(optic);
        var operands = new[]
        {
            new ToleranceOperandDto(
                1,
                true,
                ToleranceOperandKind.ElementTiltY,
                elementStart.Number,
                -0.01,
                0.01,
                EndSurfaceNumber: elementEnd.Number),
            new ToleranceOperandDto(
                2,
                true,
                ToleranceOperandKind.AsphereCoefficient,
                elementStart.Number,
                -1e-7,
                1e-7,
                ParameterIndex: 1)
        };

        var view = runtime.RunTolerancing(
            elementStart,
            0,
            0,
            trials: 0,
            seed: 42,
            compensationIterations: 0,
            operands: operands);

        Assert.Equal(2, view.SensitivityRows.Count);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(originalSnapshot),
            System.Text.Json.JsonSerializer.Serialize(runtime.CurrentOptic.ToSnapshot()));
    }

    [Theory]
    [InlineData(ToleranceOperandKind.Compensator, 1, .0001)]
    [InlineData(ToleranceOperandKind.Compensator, 2, .01)]
    [InlineData(ToleranceOperandKind.ParameterCompensator, 1, .0000001)]
    public void NonGapCompensatorsAndReciprocalParameterRestoreThePrescription(ToleranceOperandKind kind, int parameter, double travel)
    {
        var optic = Optic.CreateDemo();
        var first = optic.SurfaceGroup.Items[1];
        first.Geometry = new EvenAsphereGeometry(first.Radius, first.Conic, [1e-6, -2e-8]);
        var original = System.Text.Json.JsonSerializer.Serialize(optic.ToSnapshot());
        var runtime = new WorkbenchRuntime(optic);
        ToleranceOperandDto[] rows =
        [
            new(1, true, ToleranceOperandKind.InverseParameter, first.Number, -10000, 10000, ParameterIndex: 1),
            new(2, true, kind, first.Number, -travel, travel, ParameterIndex: parameter)
        ];
        var view = runtime.RunTolerancing(first, 0, 0, trials: 0, seed: 12, compensationIterations: 2, operands: rows);
        Assert.Single(view.SensitivityRows);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(runtime.CurrentOptic.ToSnapshot()));
    }

    private static TolerancingResultDto CreateChartResult(params string[] values) => new(
        "完成",
        Array.Empty<TolerancingSensitivityRowDto>(),
        values.Select((value, index) => new TolerancingTrialRowDto(index + 1, value, value)).ToArray(),
        "");

    [Fact]
    public void EditableToleranceOperandRowExportsCurrentGridValues()
    {
        var row = new ToleranceOperandEditorRow(new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            1,
            -0.05,
            0.05,
            ToleranceDistribution.Normal,
            "initial"));

        row.Enabled = false;
        row.Code = "TRAD";
        row.SurfaceNumber = 3;
        row.Minimum = -0.2;
        row.Maximum = 0.3;
        row.DistributionText = "均匀";
        row.Comment = "edited in grid";

        var dto = row.ToDto();

        Assert.False(dto.Enabled);
        Assert.Equal(ToleranceOperandKind.Radius, dto.Kind);
        Assert.Equal("TRAD", row.Code);
        Assert.Equal(3, dto.SurfaceNumber);
        Assert.Equal(-0.2, dto.Minimum);
        Assert.Equal(0.3, dto.Maximum);
        Assert.Equal(ToleranceDistribution.Uniform, dto.Distribution);
        Assert.Equal("均匀", row.DistributionText);
        Assert.Equal("edited in grid", dto.Comment);
    }

    [Fact]
    public async Task ConfiguredToleranceAnalysisReturnsSensitivityTrialsAndStatistics()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var rows = application.Tolerancing.GenerateWizard(new ToleranceWizardSettingsDto(
                1,
                2,
                IncludeRadius: true,
                RadiusToleranceMode.Fixed,
                RadiusTolerance: 0.01,
                IncludeThickness: true,
                ThicknessTolerance: 0.01,
                IncludeDecenter: false,
                DecenterTolerance: 0,
                IncludeTilt: false,
                TiltToleranceDegrees: 0,
                IncludeRefractiveIndex: false,
                RefractiveIndexTolerance: 0,
                IncludeAbbeNumber: false,
                AbbeNumberTolerance: 0,
                IncludeImageCompensator: true,
                CompensatorMinimum: -1,
                CompensatorMaximum: 1))
            .ToArray();

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            1,
            0,
            0,
            Trials: 6,
            Seed: 42,
            CompensationIterations: 3,
            Operands: rows,
            Criterion: ToleranceCriterion.RmsSpotRadius,
            YieldLimit: 1));

        Assert.Equal(rows.Count(row => row.Kind != ToleranceOperandKind.Compensator), result.SensitivityRows.Count);
        Assert.All(result.SensitivityRows, row =>
        {
            Assert.False(string.IsNullOrWhiteSpace(row.NegativeMerit));
            Assert.False(string.IsNullOrWhiteSpace(row.PositiveMerit));
            Assert.False(string.IsNullOrWhiteSpace(row.WorstMerit));
        });
        Assert.Equal(6, result.TrialRows.Count);
        Assert.All(result.TrialRows, row => Assert.False(string.IsNullOrWhiteSpace(row.Degradation)));
        Assert.NotNull(result.Statistics);
        Assert.EndsWith("%", result.Statistics!.Yield, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SensitivityCanRunWithoutCreatingMonteCarloTrials()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var operand = new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            2,
            -0.01,
            0.01);

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            2,
            0,
            0,
            Trials: 0,
            Seed: 42,
            CompensationIterations: 0,
            Operands: new[] { operand },
            Mode: ToleranceAnalysisMode.Sensitivity));

        Assert.Single(result.SensitivityRows);
        Assert.Empty(result.TrialRows);
        Assert.Null(result.Statistics);
        Assert.NotNull(result.SensitivityStatistics);
        Assert.False(string.IsNullOrWhiteSpace(result.SensitivityStatistics!.Nominal));
        Assert.False(string.IsNullOrWhiteSpace(result.SensitivityStatistics.RssEstimatedChange));
        Assert.False(string.IsNullOrWhiteSpace(result.SensitivityStatistics.EstimatedCriterion));
    }

    [Fact]
    public async Task TolerancingResultRetainsRevisionOfItsImmutableOpticSnapshot()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var sourceRevision = application.Events.Revision;
        var operand = new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            2,
            -0.01,
            0.01);

        var running = application.Tolerancing.RunAsync(new TolerancingRequestDto(
            2,
            0,
            0,
            Trials: 0,
            Seed: 42,
            CompensationIterations: 0,
            Operands: new[] { operand },
            Mode: ToleranceAnalysisMode.Sensitivity));
        var surface = application.Prescription.GetSurfaces().First(item => item.Number == 2);
        application.Prescription.UpdateSurface(surface with { Thickness = surface.Thickness + 0.01 });

        var result = await running;

        Assert.Equal(sourceRevision, result.SourceRevision);
        Assert.NotEqual(application.Events.Revision, result.SourceRevision);
    }

    [Fact]
    public async Task HighNaZemaxLensKeepsValidRaysForToleranceCriterion()
    {
        using var application = WorkbenchApplication.Create();
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "zemax-ms-l7-high-na.ZMX");
        await application.Documents.OpenAsync(path);
        var operand = new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            1,
            -0.01,
            0.01);

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            1,
            0,
            0,
            Trials: 0,
            Seed: 42,
            CompensationIterations: 0,
            Operands: new[] { operand },
            Mode: ToleranceAnalysisMode.Sensitivity));

        Assert.Single(result.SensitivityRows);
        Assert.NotNull(result.SensitivityStatistics);
    }

    [Fact]
    public async Task SkipSensitivityRunsOnlyMonteCarlo()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var operand = new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            2,
            -0.01,
            0.01);

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            2,
            0,
            0,
            Trials: 2,
            Seed: 42,
            CompensationIterations: 0,
            Operands: new[] { operand },
            Mode: ToleranceAnalysisMode.SkipSensitivity));

        Assert.Empty(result.SensitivityRows);
        Assert.Equal(2, result.TrialRows.Count);
        Assert.NotNull(result.Statistics);
        Assert.Null(result.SensitivityStatistics);
    }

    [Fact]
    public void RangeSensitivityEvaluatesBothLimitsAndRestoresVariable()
    {
        var optic = new Optic();
        var value = 10.0;
        var variable = new DelegateVariable("x", () => value, next => value = next, -100, 100);
        var tolerancing = optic.CreateTolerancing();
        tolerancing.AddOperand(new Operand("target", 10, 1, () => value));
        tolerancing.SetCriterionEvaluator(() => value);
        tolerancing.AddPerturbation(new VariableRangePerturbation(
            "TTHI surface 1",
            variable,
            -2,
            3,
            normalDistribution: true));

        var result = new SensitivityAnalysis(optic, tolerancing).Run().Single();

        Assert.Equal(4, result.NegativeMerit, precision: 12);
        Assert.Equal(9, result.PositiveMerit, precision: 12);
        Assert.Equal(9, result.WorstMerit, precision: 12);
        Assert.Equal(9, result.DeltaMerit, precision: 12);
        Assert.Equal(8, result.NegativeCriterion, precision: 12);
        Assert.Equal(13, result.PositiveCriterion, precision: 12);
        Assert.Equal(13, result.WorstCriterion, precision: 12);
        Assert.Equal(3, result.DeltaCriterion, precision: 12);
        Assert.Equal(10, value, precision: 12);
    }

    [Fact]
    public void InverseSensitivityTightensEachEndpointWithoutChangingTheOptic()
    {
        var optic = new Optic();
        var value = 0.0;
        var variable = new DelegateVariable("x", () => value, next => value = next, -100, 100);
        var tolerancing = optic.CreateTolerancing();
        tolerancing.SetCriterionEvaluator(() => 1 + Math.Abs(value));
        tolerancing.AddPerturbation(new VariableRangePerturbation(
            "TTHI surface 1",
            variable,
            -5,
            5,
            normalDistribution: true));

        var result = new SensitivityAnalysis(optic, tolerancing)
            .RunInverse(targetCriterion: 3)
            .Single();

        Assert.Equal(-5, result.Minimum.OriginalTolerance);
        Assert.Equal(5, result.Maximum.OriginalTolerance);
        Assert.InRange(result.Minimum.AdjustedTolerance, -2.000001, -1.999999);
        Assert.InRange(result.Maximum.AdjustedTolerance, 1.999999, 2.000001);
        Assert.Equal(InverseToleranceEndpointStatus.Tightened, result.Minimum.Status);
        Assert.Equal(InverseToleranceEndpointStatus.Tightened, result.Maximum.Status);
        Assert.True(result.Minimum.Iterations > 0);
        Assert.True(result.Maximum.Iterations > 0);
        Assert.Equal(0, value, precision: 12);
    }

    [Fact]
    public void InverseSensitivityNeverLoosensAnEndpointAlreadyWithinTarget()
    {
        var optic = new Optic();
        var value = 0.0;
        var variable = new DelegateVariable("x", () => value, next => value = next, -100, 100);
        var tolerancing = optic.CreateTolerancing();
        tolerancing.SetCriterionEvaluator(() => 1 + Math.Abs(value));
        tolerancing.AddPerturbation(new VariableRangePerturbation(
            "TTHI surface 1",
            variable,
            -1,
            1,
            normalDistribution: false));

        var result = new SensitivityAnalysis(optic, tolerancing)
            .RunInverse(targetCriterion: 3)
            .Single();

        Assert.Equal(-1, result.Minimum.AdjustedTolerance);
        Assert.Equal(1, result.Maximum.AdjustedTolerance);
        Assert.Equal(InverseToleranceEndpointStatus.UnchangedWithinTarget, result.Minimum.Status);
        Assert.Equal(InverseToleranceEndpointStatus.UnchangedWithinTarget, result.Maximum.Status);
        Assert.Equal(0, value, precision: 12);
    }

    [Fact]
    public async Task InverseIncrementReturnsAdjustedOperandsAndVerifiedSensitivity()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var operand = new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            2,
            -0.01,
            0.01);

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            2,
            0,
            0,
            Trials: 0,
            Seed: 42,
            CompensationIterations: 0,
            Operands: new[] { operand },
            Mode: ToleranceAnalysisMode.InverseIncrement,
            InverseValue: 1000));

        var inverse = Assert.Single(result.InverseRows!);
        Assert.Equal(ToleranceInverseEndpointStatus.UnchangedWithinTarget, inverse.Minimum.Status);
        Assert.Equal(ToleranceInverseEndpointStatus.UnchangedWithinTarget, inverse.Maximum.Status);
        var adjusted = Assert.Single(result.AdjustedOperands!);
        Assert.Equal(operand.Minimum, adjusted.Minimum);
        Assert.Equal(operand.Maximum, adjusted.Maximum);
        Assert.Single(result.SensitivityRows);
        Assert.Empty(result.TrialRows);
        Assert.False(string.IsNullOrWhiteSpace(result.InverseTarget));
    }

    [Fact]
    public void ModifiedGaussianUsesToleranceMidpointWithoutEndpointClamping()
    {
        var optic = new Optic();
        var value = 0.0;
        var variable = new DelegateVariable("x", () => value, next => value = next, -100, 100);
        var perturbation = new VariableRangePerturbation(
            "asymmetric",
            variable,
            -1,
            3,
            normalDistribution: true);
        var random = new Random(12345);
        var samples = new double[20_000];

        for (var index = 0; index < samples.Length; index++)
        {
            perturbation.Apply(optic, random);
            samples[index] = value;
            perturbation.Revert(optic);
        }

        Assert.All(samples, sample => Assert.InRange(sample, -1.0, 3.0));
        Assert.DoesNotContain(samples, sample => sample == -1.0 || sample == 3.0);
        Assert.InRange(samples.Average(), 0.98, 1.02);
        var standardDeviation = Math.Sqrt(samples.Select(sample => Math.Pow(sample - samples.Average(), 2)).Average());
        Assert.InRange(standardDeviation, 0.85, 0.91);
    }

    [Fact]
    public async Task MonteCarloRowsAndStatisticsUseActualCriterion()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var operand = new ToleranceOperandDto(
            1,
            true,
            ToleranceOperandKind.Thickness,
            2,
            0.01,
            0.01,
            ToleranceDistribution.Uniform,
            "fixed spacing change");

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            2,
            0,
            0,
            Trials: 1,
            Seed: 42,
            CompensationIterations: 0,
            Operands: new[] { operand },
            Criterion: ToleranceCriterion.RmsSpotRadius,
            YieldLimit: 0));

        var nominal = Parse(result.Statistics!.Nominal);
        var criterion = Parse(result.TrialRows.Single().CompensatedMerit);
        var degradation = Parse(result.TrialRows.Single().Degradation);
        var mean = Parse(result.Statistics.Mean);

        Assert.InRange(Math.Abs((criterion - nominal) - degradation), 0, 2e-6);
        Assert.Equal(criterion, mean, precision: 10);
        Assert.True(criterion > 0);
    }

    [Fact]
    public async Task ImageSpacingCompensatorChangesRealOpticalCriterion()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var surfaces = application.Prescription.GetSurfaces();
        var operands = new[]
        {
            new ToleranceOperandDto(
                1,
                true,
                ToleranceOperandKind.Radius,
                2,
                0.5,
                0.5,
                ToleranceDistribution.Uniform,
                "fixed radius change"),
            new ToleranceOperandDto(
                2,
                true,
                ToleranceOperandKind.Compensator,
                surfaces.Count - 2,
                -5,
                5,
                ToleranceDistribution.Uniform,
                "image spacing")
        };

        var result = await application.Tolerancing.RunAsync(new TolerancingRequestDto(
            2,
            0,
            0,
            Trials: 1,
            Seed: 7,
            CompensationIterations: 20,
            Operands: operands,
            Criterion: ToleranceCriterion.RmsSpotRadius,
            YieldLimit: 0));

        var before = Parse(result.TrialRows.Single().Merit);
        var after = Parse(result.TrialRows.Single().CompensatedMerit);

        Assert.True(after <= before + 1e-9);
        Assert.True(Math.Abs(after - before) > 1e-8);
    }

    [Fact]
    public void InvalidCriterionMarksMonteCarloTrialAsInvalid()
    {
        var optic = new Optic();
        var value = 0.0;
        var variable = new DelegateVariable("x", () => value, next => value = next, -10, 10);
        var tolerancing = optic.CreateTolerancing();
        tolerancing.AddOperand(new Operand("target", 0, 1, () => value));
        tolerancing.AddPerturbation(new VariablePerturbation(
            "constant",
            variable,
            new ConstantSampler(1)));
        tolerancing.SetCriterionEvaluator(() => double.PositiveInfinity);

        var result = new MonteCarlo(optic, tolerancing).RunDetailed(1).Single();

        Assert.False(result.IsValid);
        Assert.True(double.IsPositiveInfinity(result.Criterion));
        Assert.True(double.IsPositiveInfinity(result.CompensatedCriterion));
    }

    [Fact]
    public void ValidationRejectsNegativePhysicalSpacingAndImageSurfaceCompensator()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var surfaces = application.Prescription.GetSurfaces();
        var spacingSurface = surfaces.Count - 2;
        var spacing = surfaces[spacingSurface].Thickness;
        var operands = new[]
        {
            new ToleranceOperandDto(
                1,
                true,
                ToleranceOperandKind.Thickness,
                spacingSurface,
                -spacing - 0.1,
                0.1),
            new ToleranceOperandDto(
                2,
                true,
                ToleranceOperandKind.Compensator,
                surfaces.Count - 1,
                0,
                1)
        };

        var result = application.Tolerancing.ValidateOperands(operands);

        Assert.False(result.IsValid);
        Assert.Contains(result.Messages, message => message.Contains("负的厚度/间隔", StringComparison.Ordinal));
        Assert.Contains(result.Messages, message => message.Contains("像面之前的间隔", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidationRejectsUnknownOperandKindsAndDistributions()
    {
        using var application = WorkbenchApplication.Create("cooke");
        var operands = new[]
        {
            new ToleranceOperandDto(
                1,
                true,
                (ToleranceOperandKind)999,
                2,
                -0.1,
                0.1,
                (ToleranceDistribution)999)
        };

        var result = application.Tolerancing.ValidateOperands(operands);

        Assert.False(result.IsValid);
        Assert.Contains(result.Messages, message => message.Contains("类型无效", StringComparison.Ordinal));
        Assert.Contains(result.Messages, message => message.Contains("概率分布无效", StringComparison.Ordinal));

        var oversized = Enumerable.Range(1, 1_001)
            .Select(index => new ToleranceOperandDto(
                index,
                false,
                ToleranceOperandKind.Radius,
                2,
                -0.1,
                0.1))
            .ToArray();
        var oversizedResult = application.Tolerancing.ValidateOperands(oversized);
        Assert.False(oversizedResult.IsValid);
        Assert.Contains(oversizedResult.Messages, message => message.Contains("不能超过", StringComparison.Ordinal));
    }

    [Fact]
    public void ServiceRejectsTrialsAboveThePublicMonteCarloLimit()
    {
        using var application = WorkbenchApplication.Create("cooke");

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = application.Tolerancing.RunAsync(new TolerancingRequestDto(
                SurfaceNumber: 2,
                RadiusSigma: 0.01,
                ThicknessSigma: 0.01,
                Trials: MonteCarlo.MaximumTrialCount + 1,
                Seed: 1,
                CompensationIterations: 0));
        });
    }

    private static double Parse(string value) =>
        double.Parse(value, NumberStyles.Float, CultureInfo.CurrentCulture);
}
