using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    public void SaveMeritSettings(int fileNumber, TolerancingRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = FreezeRequest(request, DesignDirectory);
        lock (Gate)
        {
            if (request.ConfigurationSettings is { Scope: not ToleranceConfigurationScope.Current })
                throw new NotSupportedException("Saved TOLR plans currently support one selected configuration.");
            ValidateRequest(request);
            var plan = new SavedTolerancePlan(fileNumber, Runtime.GetMultiConfigurationNavigation().ActiveIndex,
                JsonSerializer.Serialize(request));
            plan.Validate();
            var configurations = Runtime.CreateMeritConfigurationContext().Configurations;
            if (configurations.All(optic => optic.MeritAnalysisContext?.TolerancePlans?.Contains(plan) == true)) return;
            MutateTransactional(WorkspaceChangeCategory.Optimization, () =>
            {
                Runtime.CaptureCurrentState();
                foreach (var optic in configurations)
                {
                    var context = optic.MeritAnalysisContext ?? new();
                    var plans = (context.TolerancePlans ?? []).Where(saved => saved.FileNumber != fileNumber).Append(plan).OrderBy(saved => saved.FileNumber).ToArray();
                    optic.MeritAnalysisContext = context with { TolerancePlans = plans };
                    foreach (var row in optic.MeritFunctionOperands.Where(row => row.Type == "TOLR")) row.CompatibilityOnly = false;
                }
                Runtime.NotifyMeritContextChanged();
            });
        }
    }
}
