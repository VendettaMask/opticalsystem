using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Services;

public sealed partial class PanelManager
{
    internal async Task<IReadOnlyList<ProjectArchiveFileDto>> CaptureArchiveAsync(string directory, CancellationToken token)
    {
        var files = new List<ProjectArchiveFileDto>
        {
            await ProjectArchiveArtifacts.WriteAsync(directory, "settings/workspace.json", "workspace", CaptureSession(), token: token)
        };
        files.AddRange(await Factory.CaptureArchiveAsync(directory, token));
        return files;
    }
    internal bool ApplyArchiveLayout(string path) => TryRestore(ProjectArchiveArtifacts.Read<WorkspaceSession>(path));
}

public sealed partial class WorkspaceDockFactory
{
    internal OptimizationArchiveInput LocalSettings { get; set; } = OptimizationArchiveInput.Default;
    internal async Task<IReadOnlyList<ProjectArchiveFileDto>> CaptureArchiveAsync(string directory, CancellationToken token)
    {
        var files = new List<ProjectArchiveFileDto>();
        var panel = TolerancingPanels().FirstOrDefault();
        if (panel is not null) files.AddRange(await panel.CaptureArchiveAsync(directory, token));
        var optimization = _content.Values.OfType<OptimizationPanel>().FirstOrDefault();
        if (optimization is not null) files.AddRange(await optimization.CaptureArchiveAsync(directory, LocalSettings, token));
        return files;
    }
    internal OptimizationPanel OptimizationEditor => _content.Values.OfType<OptimizationPanel>().FirstOrDefault()
        ?? throw new InvalidOperationException("Optimization editor is not open.");
    internal void OpenArchiveOptimization(string path) =>
        LocalSettings = ProjectArchiveArtifacts.Read<OptimizationArchiveInput>(path).Validate(_application.Optimization);
}
