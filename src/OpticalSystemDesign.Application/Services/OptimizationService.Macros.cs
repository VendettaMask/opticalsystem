using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class OptimizationService
{
    public async Task<MeritMacroPreviewDto> PreviewMeritMacroAsync(string source, IReadOnlyList<double> arguments, CancellationToken cancellationToken = default)
    {
        var program = ZplMeritProgram.Compile(source); var frozen = arguments.ToArray();
        Core.Optic optic; lock (Gate) optic = Runtime.CurrentOptic.Clone();
        return await Task.Run(() =>
        {
            using var scope = Core.Services.ComputationCancellation.Push(cancellationToken);
            var result = program.ExecuteDetailed(optic, frozen);
            if (!result.Results.ContainsKey(0)) throw new InvalidOperationException("This macro did not write OPTRETURN 0.");
            return new MeritMacroPreviewDto(result.Results, result.Output);
        }, cancellationToken).ConfigureAwait(false);
    }
    public IReadOnlyList<MeritMacroDto> GetMeritMacros()
    {
        lock (Gate) return Runtime.CurrentOptic.MeritAnalysisContext?.ZplMacros?.OrderBy(macro => macro.Number)
            .Select(macro => new MeritMacroDto(macro.Number, macro.Source)).ToArray() ?? [];
    }

    public void SaveMeritMacro(int number, string source)
    {
        var macro = new SavedMeritMacro(number, source); macro.Validate();
        ChangeMacro(number, macro);
    }

    public void RemoveMeritMacro(int number)
    {
        if (number is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(number));
        ChangeMacro(number, null);
    }

    private void ChangeMacro(int number, SavedMeritMacro? replacement)
    {
        lock (Gate)
        {
            var configurations = Runtime.CreateMeritConfigurationContext().Configurations;
            var changed = configurations.Select(optic =>
            {
                var original = optic.MeritAnalysisContext?.ZplMacros ?? [];
                var macros = original.Where(macro => macro.Number != number).ToList();
                if (replacement is not null) macros.Add(replacement);
                macros.Sort((a, b) => a.Number.CompareTo(b.Number));
                MeritAnalysisContext? context = (optic.MeritAnalysisContext ?? new()) with { ZplMacros = macros.Count == 0 ? null : macros.AsReadOnly() };
                context.Validate();
                if (context is { ExtendedSourceEnergy: null, Foucault: null, TolerancePlans: null, GeometricImage: null, PhysicalOptics: null, ZplMacros: null }) context = null;
                return (Optic: optic, Context: context, Changed: !original.OrderBy(macro => macro.Number).SequenceEqual(macros));
            }).ToArray();
            if (changed.All(item => !item.Changed)) return;
            MutateTransactional(WorkspaceChangeCategory.Optimization, () =>
            {
                Runtime.CaptureCurrentState();
                foreach (var item in changed.Where(item => item.Changed)) item.Optic.MeritAnalysisContext = item.Context;
                Runtime.NotifyMeritContextChanged();
            });
        }
    }
}
