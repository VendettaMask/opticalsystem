using Dock.Model.Controls;
using Dock.Model.Core;

namespace OpticalSystemDesign.App.Services;

public sealed partial class WorkspaceDockFactory
{
    public void OpenNonSequentialSceneSettings()
    {
        var existing = OpenDocuments().FirstOrDefault(d => d.Id == NonSequentialSceneSettingsDocumentId);
        var editor = OpenDocuments().FirstOrDefault(d => d.Id == NonSequentialObjectDocumentId);
        var settings = OpenDocument(new(NonSequentialSceneSettingsDocumentId,
            WorkspaceDocumentTypes.NonSequentialSceneSettings, "场景设置"));
        if (existing is not null || editor?.Owner is not IDocumentDock editorDock || settings.Owner is not IDock source)
            return;

        // Only the initial opening chooses a side. Subsequent activations retain the
        // user's tab/split/floating arrangement and the panel's unapplied draft.
        var settingsDock = CreateDocumentDock();
        settingsDock.Id = DocumentDockId + ":scene-settings:" + Guid.NewGuid().ToString("N");
        settingsDock.MinWidth = 240;
        settingsDock.VisibleDockables = CreateList<IDockable>();
        SplitToDock(editorDock, settingsDock, DockOperation.Right);
        MoveDockable(source, settingsDock, settings, null);
        editorDock.Proportion = .7;
        settingsDock.Proportion = .3;
        SetActiveDockable(settings);
        SetFocusedDockable(settingsDock, settings);
        RaiseLayoutChanged();
    }
}
