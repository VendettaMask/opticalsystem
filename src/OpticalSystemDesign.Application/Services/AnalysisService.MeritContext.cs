using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class AnalysisService
{
    public void SaveMeritAnalysisSettings(string analysisName, IReadOnlyDictionary<string, string> settings)
    {
        var key = CanonicalKey(analysisName);
        if (key is not ("Extended Source Encircled Energy" or "Foucault Analysis" or "Geometric Image Analysis" or "Physical Optics Propagation")) return;
        lock (Gate)
        {
            var configurations = Runtime.CreateMeritConfigurationContext().Configurations;
            var codes = key == "Physical Optics Propagation" ? new[] { "POPD", "POPI", "FICP" }
                : key == "Foucault Analysis" ? new[] { "FOUC" } : key == "Geometric Image Analysis" ? new[] { "IMAE" } : new[] { "XENC", "XENF" };
            if (!configurations.Any(optic => optic.MeritFunctionOperands.Any(row =>
                codes.Contains(row.Type, StringComparer.Ordinal)))) return;
            var normalized = NormalizeAnalysisSettings(Runtime, key, settings);
            var saved = key == "Extended Source Encircled Energy" ? Runtime.CaptureExtendedEnergySettings(normalized) : null;
            var foucault = key == "Foucault Analysis" ? Runtime.CaptureFoucaultSettings(normalized) : null;
            var image = key == "Geometric Image Analysis" ? Runtime.CaptureGeometricImageSettings(normalized) : null;
            var physical = key == "Physical Optics Propagation" ? Runtime.CapturePhysicalOpticsSettings(normalized) : null;
            if (configurations.All(optic => saved is not null
                ? saved.EquivalentTo(optic.MeritAnalysisContext?.ExtendedSourceEnergy)
                : foucault is not null ? foucault.EquivalentTo(optic.MeritAnalysisContext?.Foucault)
                : physical is not null ? physical == optic.MeritAnalysisContext?.PhysicalOptics
                : image!.EquivalentTo(optic.MeritAnalysisContext?.GeometricImage))) return;
            MutateTransactional(WorkspaceChangeCategory.Optimization, () =>
            {
                Runtime.CaptureCurrentState();
                foreach (var optic in configurations)
                {
                    optic.MeritAnalysisContext = saved is not null
                        ? (optic.MeritAnalysisContext ?? new()) with { ExtendedSourceEnergy = saved }
                        : foucault is not null ? (optic.MeritAnalysisContext ?? new()) with { Foucault = foucault }
                        : physical is not null ? (optic.MeritAnalysisContext ?? new()) with { PhysicalOptics = physical }
                        : (optic.MeritAnalysisContext ?? new()) with { GeometricImage = image };
                    foreach (var row in optic.MeritFunctionOperands.Where(row => codes.Contains(row.Type, StringComparer.Ordinal)
                        && physical is null && optic.MeritAnalysisContext.Supports(row.Type)))
                        row.CompatibilityOnly = false;
                }
                Runtime.NotifyMeritContextChanged();
            });
        }
    }
}
