namespace OpticalSystemDesign.App.Services;

public sealed partial class WorkspaceDockFactory
{
    internal void RestoreViewerSettings(IEnumerable<WorkspaceDocumentDescriptor> descriptors)
    {
        _savedViewerSettings.Clear();
        foreach (var descriptor in descriptors.Where(d => d.TypeId == WorkspaceDocumentTypes.Viewer3D
                     && d.Settings?.GetValueOrDefault("ViewerSettingsVersion") == "1"))
            _savedViewerSettings[descriptor.Id] = new(descriptor.Settings!);
    }

    private IReadOnlyDictionary<string, string>? ViewerSettings(WorkspaceDocumentDescriptor descriptor)
    {
        if (!_savedViewerSettings.TryGetValue(descriptor.Id, out var saved)) return descriptor.Settings;
        var result = new Dictionary<string, string>(descriptor.Settings ?? []);
        foreach (var pair in saved) result[pair.Key] = pair.Value;
        return result;
    }
}
