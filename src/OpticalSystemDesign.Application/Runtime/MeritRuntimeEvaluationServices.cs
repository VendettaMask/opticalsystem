using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Runtime;

internal sealed class MeritRuntimeEvaluationServices(IReadOnlyDictionary<int, UserOperandProgramBinding> programs) : IMeritEvaluationServices
{
    private static readonly AsyncLocal<bool> EvaluatingTolerance = new();

    public IReadOnlyDictionary<int, double> EvaluateUserOperand(Optic current, int program, IReadOnlyList<double> arguments, int timeoutMilliseconds)
    {
        if (!programs.TryGetValue(program, out var binding)) throw new InvalidOperationException($"Bind a native user operand program to UDOC{program:00} before evaluation.");
        try { return UserOperandProcessHost.ExecuteAsync(binding, current, arguments, timeoutMilliseconds, ComputationCancellation.Current).GetAwaiter().GetResult(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or JsonException)
        { throw new InvalidOperationException($"UDOC native program failed: {exception.Message}", exception); }
    }

    public MeritToleranceResult EvaluateTolerance(MeritConfigurationContext configurations, Optic current, int fileNumber, int configuration)
    {
        if (EvaluatingTolerance.Value) throw new InvalidOperationException("Recursive TOLR evaluation is not allowed.");
        var plan = current.MeritAnalysisContext?.TolerancePlans?.SingleOrDefault(plan => plan.FileNumber == fileNumber)
            ?? throw new InvalidOperationException("Save the requested tolerance settings file before evaluating TOLR.");
        plan.Validate();
        if (configuration == -1) throw new NotSupportedException("TOLR Config=-1 joint sensitivity is not connected yet.");
        if (configuration < -2 || configuration > configurations.Configurations.Count)
            throw new ArgumentOutOfRangeException(nameof(configuration));
        var index = configuration == 0 ? plan.ConfigurationIndex : configuration - 1;
        var optic = configuration == -2 ? current : index >= 0 && index < configurations.Configurations.Count
            ? configurations.Configurations[index] : throw new ArgumentOutOfRangeException(nameof(configuration));
        var request = JsonSerializer.Deserialize<TolerancingRequestDto>(plan.RequestJson)
            ?? throw new InvalidDataException("The saved tolerance plan is empty.");
        if (request.Criterion == ToleranceCriterion.Mtf)
            throw new NotSupportedException("TOLR currently supports lower-is-better RMS and merit criteria.");
        request = request with { Trials = 0, Mode = ToleranceAnalysisMode.Sensitivity, ConfigurationSettings = null };
        using var detached = new WorkspaceCoordinator(new OpticContext(optic.Clone()));
        new TolerancingService(detached).ValidateRequest(request);
        TolerancingService.PrepareEvaluationFields(detached.Runtime.CurrentOptic, request);
        var worker = new WorkbenchRuntime(detached.Runtime.CurrentOptic) { ToleranceSettings = request.Evaluation ?? new() };
        foreach (var binding in programs.Values) worker.BindUserOperandProgram(binding);
        EvaluatingTolerance.Value = true;
        try
        {
            var view = worker.RunTolerancing(worker.Surfaces.FirstOrDefault(surface => surface.Number == request.SurfaceNumber),
                request.RadiusSigma, request.ThicknessSigma, 0, request.Seed, request.CompensationIterations, request.Operands,
                request.Criterion, request.YieldLimit, ComputationCancellation.Current, request.MaxDegreeOfParallelism,
                ToleranceAnalysisMode.Sensitivity, request.InverseValue, request.MtfSettings, request.CompensationAlgorithm,
                request.AdditionalCompensators, request.StageObjectives, request.MeritTable);
            return view.NumericSensitivity ?? throw new InvalidOperationException("The tolerance study produced no numeric sensitivity results.");
        }
        finally { EvaluatingTolerance.Value = false; }
    }
}
