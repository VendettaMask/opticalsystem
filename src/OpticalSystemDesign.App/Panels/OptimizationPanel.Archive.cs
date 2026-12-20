using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

internal sealed record OptimizationArchiveInput(int Version, string Algorithm, int Iterations,
    int ProcessorCount = 0, bool AutoIterations = false, bool AutoUpdate = true)
{
    internal static OptimizationArchiveInput Default => new(1, "Damped Least Squares", 1000, AutoIterations: true);

    internal OptimizationArchiveInput Validate(IOptimizationService service)
    {
        if (Version != 1 || Iterations is < 1 or > 1000 || ProcessorCount < 0 || !service.OptimizerNames.Contains(Algorithm))
            throw new InvalidDataException(UiLocalization.Text("优化设置无效。"));
        return this with { ProcessorCount = Math.Min(ProcessorCount, Environment.ProcessorCount) };
    }
}

public sealed partial class OptimizationPanel
{
    internal string? LastResult { get; set; }

    internal async Task<IReadOnlyList<ProjectArchiveFileDto>> CaptureArchiveAsync(string directory,
        OptimizationArchiveInput settings, CancellationToken token)
    {
        var files = new List<ProjectArchiveFileDto>
        {
            await ProjectArchiveArtifacts.WriteAsync(directory, "settings/optimization.json", "optimization-input",
                settings, token: token)
        };
        if (!string.IsNullOrEmpty(LastResult))
            files.Add(await ProjectArchiveArtifacts.WriteAsync(directory, "results/optimization.json", "optimization-result", LastResult, true, token));
        return files;
    }
}
