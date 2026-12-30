using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;

namespace OpticalSystemDesign.Application.Runtime;

public sealed record AnalysisView(
    string Name,
    IReadOnlyList<AnalysisRow> Rows,
    string ReportText,
    AnalysisSeries? Series,
    IReadOnlyList<AnalysisSeries> SeriesList,
    AnalysisPlotOptions PlotOptions,
    IReadOnlyList<AnalysisPlotPane> PlotPanes,
    int PlotPaneColumns,
    AnalysisTable? Table = null,
    InterferogramSummaryDto? InterferogramSummary = null,
    Core.Analysis.AnalysisOutcome Outcome = Core.Analysis.AnalysisOutcome.Success,
    string? OutcomeReason = null,
    IReadOnlyList<AnalysisReportSection>? ReportSections = null)
{
    public ScalarMapDisplay? SurfaceDisplay { get; init; }
    public SurfaceAnalysisSummaryDto? SurfaceSummary { get; init; }
    public PolarizationInputDiagramDto? PolarizationInput { get; init; }
    public FullFieldSpotSummaryDto? FullFieldSpotSummary { get; init; }
    public ColorFocusShiftSummaryDto? ColorFocusShiftSummary { get; init; }
    public FoucaultSummaryDto? FoucaultSummary { get; init; }
    public PsfImageSummaryDto? PsfImageSummary { get; init; }
    public DiffractionEnergySummaryDto? DiffractionEnergySummary { get; init; }
    public TelecentricitySummaryDto? TelecentricitySummary { get; init; }
}

public sealed record AnalysisRow(string Metric, string Value);

public enum AnalysisParameterKind
{
    Integer,
    Double,
    Choice,
    Boolean,
    File,
    Text
}

public sealed record AnalysisParameterDescriptor(
    string Key,
    string DisplayName,
    AnalysisParameterKind Kind,
    string DefaultValue,
    double Minimum = 0,
    double Maximum = 1,
    double Increment = 1,
    IReadOnlyList<string>? Choices = null);

public sealed record TolerancingView(
    string Summary,
    IReadOnlyList<TolerancingSensitivityRow> SensitivityRows,
    IReadOnlyList<TolerancingTrialRow> TrialRows,
    string Details,
    TolerancingStatistics? Statistics = null,
    TolerancingSensitivityStatistics? SensitivityStatistics = null,
    IReadOnlyList<TolerancingInverseRow>? InverseRows = null,
    IReadOnlyList<ToleranceOperandDto>? AdjustedOperands = null,
    string InverseTarget = "",
    ToleranceMtfSettingsDto? MtfSettings = null,
    IReadOnlyList<ToleranceFieldValueDto>? NominalFields = null,
    IReadOnlyList<ToleranceFieldStatisticsDto>? FieldStatistics = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? NominalCompensators = null,
    IReadOnlyList<ToleranceStageValueDto>? NominalStages = null)
{
    public static TolerancingView Empty(string message)
    {
        return new TolerancingView(message, Array.Empty<TolerancingSensitivityRow>(), Array.Empty<TolerancingTrialRow>(), message);
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public OpticalSystemDesign.Core.Optimization.MeritToleranceResult? NumericSensitivity { get; init; }
}

public sealed record TolerancingSensitivityRow(
    string Perturbation,
    string DeltaMerit,
    string NegativeMerit = "",
    string PositiveMerit = "",
    string WorstMerit = "",
    IReadOnlyList<ToleranceFieldValueDto>? NegativeFields = null,
    IReadOnlyList<ToleranceFieldValueDto>? PositiveFields = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? NegativeCompensators = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? PositiveCompensators = null,
    IReadOnlyList<ToleranceStageValueDto>? NegativeStages = null,
    IReadOnlyList<ToleranceStageValueDto>? PositiveStages = null,
    SensitivityPolynomial? Polynomial = null,
    int EvaluationOrder = 0);

public sealed record TolerancingTrialRow(
    int Trial,
    string Merit,
    string CompensatedMerit,
    string Degradation = "",
    IReadOnlyList<ToleranceFieldValueDto>? Fields = null,
    IReadOnlyList<ToleranceFieldValueDto>? UncompensatedFields = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? Compensators = null,
    bool? Passed = null,
    double? AcceptanceMargin = null,
    double? CriterionValue = null,
    IReadOnlyList<ToleranceStageValueDto>? Stages = null,
    string Error = "");

public sealed record TolerancingStatistics(
    string Nominal,
    string Mean,
    string StandardDeviation,
    string Minimum,
    string Maximum,
    string Percentile50,
    string Percentile90,
    string Percentile95,
    string Yield,
    string Percentile05 = "");

public sealed record TolerancingSensitivityStatistics(
    string Nominal,
    string RssEstimatedChange,
    string EstimatedCriterion);

public sealed record TolerancingInverseEndpoint(
    string OriginalTolerance,
    string AdjustedTolerance,
    string Criterion,
    ToleranceInverseEndpointStatus Status,
    int Iterations);

public sealed record TolerancingInverseRow(
    string Perturbation,
    TolerancingInverseEndpoint Minimum,
    TolerancingInverseEndpoint Maximum);

public sealed record MultiConfigurationRow(int Index, string Name, bool Active, int SurfaceCount, string TotalTrack, string EffectiveFocalLength);
