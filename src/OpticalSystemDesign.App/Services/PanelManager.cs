using Avalonia.Controls;
using Avalonia.Threading;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm.Controls;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Services;

public enum WorkspacePanelId
{
    LensEditor,
    NonSequentialObjectEditor,
    SystemProperties,
    Viewer,
    Analysis,
    Optimization,
    Tolerancing,
    MultiConfiguration,
    FieldEditor
}

public sealed partial class PanelManager : IDisposable
{
    private readonly IWorkbenchApplication _application;
    private readonly AppSettings _settings;
    private readonly WorkspaceSessionStore _sessionStore;
    private readonly Func<Func<Task>, Task> _runWorkspaceLoad;
    private readonly WorkspaceDockLayoutSerializer _layoutSerializer = new();
    private readonly DispatcherTimer _saveTimer;
    private readonly SemaphoreSlim _sessionSaveGate = new(1, 1);
    private long _restoreGeneration;
    private bool _restoring;
    private bool _initialized;
    private int _pendingDocumentOpens;
    private bool _disposed;
    private (string? Path, WorkspaceSession Session)? _pendingViewerSession;

    public PanelManager(
        IWorkbenchApplication application,
        AppSettings settings,
        WorkspaceSessionStore? sessionStore = null,
        Func<string, Task<bool>>? openProjectAsync = null,
        Func<IReadOnlyList<AppAction>>? userGuideActions = null,
        Func<string, Task<bool>>? openStockLensAsync = null,
        Func<Func<Task>, Task>? runWorkspaceLoad = null)
    {
        _application = application;
        _settings = settings;
        _sessionStore = sessionStore ?? new WorkspaceSessionStore();
        _runWorkspaceLoad = runWorkspaceLoad ?? (operation => operation());
        Factory = new WorkspaceDockFactory(application, settings, openProjectAsync, userGuideActions, openStockLensAsync)
        {
            OpenDetectorViewer = ShowNonSequentialDetectorViewer
        };
        Layout = Factory.CreateLayout();
        Factory.InitLayout(Layout);
        WorkspaceControl = new DockControl
        {
            InitializeFactory = true,
            InitializeLayout = false,
            Factory = Factory,
            Layout = Layout,
            IsDockingEnabled = true
        };
        WorkspaceControl.Classes.Add("optical-workspace");
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += OnSaveTimerTick;
        Factory.LayoutChanged += OnLayoutChanged;
        Factory.ViewerParametersChanged += OnViewerParametersChanged;
        _application.Events.Changed += OnWorkspaceChanged;
    }

    public WorkspaceDockFactory Factory { get; }
    internal string LayoutFilePath => _sessionStore.DefaultLayoutPath;

    public event EventHandler<WorkspacePersistenceFailedEventArgs>? PersistenceFailed;

    public IRootDock Layout { get; private set; }

    public DockControl WorkspaceControl { get; }

    public Control WorkspaceGrid => WorkspaceControl;

    public bool HasUnsavedToleranceChanges => Factory.HasUnsavedToleranceChanges;

    public Task<bool> SaveUnsavedToleranceChangesAsync(TopLevel owner) =>
        Factory.SaveUnsavedToleranceChangesAsync(owner);

    public void ApplyDisplaySettings(double previousFontSize)
    {
        Factory.ApplyDisplaySettings(previousFontSize);
        WorkspaceControl.InvalidateVisual();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The sequential constructor already created the two initial documents.
        // Do not instantiate analysis/3D pages from the previous session at startup.
        if (_application.Modes.CurrentMode != OpticalWorkbenchMode.Sequential
            || !Factory.OpenDocuments().Any(document => document.Id == WorkspaceDockFactory.LensDocumentId)
            || SequentialExampleWorkspace.ForDocument(_application.Documents.CurrentPath) is not null)
        {
            await RestoreCurrentSessionAsync(cancellationToken);
        }
        _initialized = true;
    }

    public void Show(WorkspacePanelId id)
    {
        switch (id)
        {
            case WorkspacePanelId.NonSequentialObjectEditor:
                OpenStable(
                    WorkspaceDockFactory.NonSequentialObjectDocumentId,
                    WorkspaceDocumentTypes.NonSequentialObjectEditor,
                    "非序列对象数据");
                break;
            case WorkspacePanelId.SystemProperties:
                if (_application.Modes.CurrentMode == OpticalWorkbenchMode.NonSequential)
                    Factory.OpenNonSequentialSceneSettings();
                else FocusSystemTool();
                break;
            case WorkspacePanelId.Viewer:
                ShowViewer(OpticSceneViewMode.ThreeDimensional);
                break;
            case WorkspacePanelId.Analysis:
                ShowAnalysis(_application.Analyses.AnalysisNames.FirstOrDefault() ?? "表面数据报告");
                break;
            case WorkspacePanelId.Optimization:
                OpenStable("document:optimization", WorkspaceDocumentTypes.Optimization, "优化");
                break;
            case WorkspacePanelId.Tolerancing:
                OpenStable("document:tolerancing", WorkspaceDocumentTypes.Tolerancing, "公差数据编辑器");
                break;
            case WorkspacePanelId.MultiConfiguration:
                OpenStable("document:multi-configuration", WorkspaceDocumentTypes.MultiConfiguration, "多配置");
                break;
            case WorkspacePanelId.FieldEditor:
                Factory.OpenFieldEditor();
                break;
            default:
                OpenStable(WorkspaceDockFactory.LensDocumentId, WorkspaceDocumentTypes.LensEditor, "镜头数据");
                break;
        }
    }

    public void SwitchMode()
    {
        ReplaceLayout(Factory.CreateLayout());
        ScheduleSave();
    }

    public void ShowViewer(OpticSceneViewMode mode)
    {
        if (mode == OpticSceneViewMode.TwoDimensional)
        {
            OpenStable(WorkspaceDockFactory.Viewer2DDocumentId, WorkspaceDocumentTypes.Viewer2D, "二维视图");
        }
        else
        {
            OpenStable("document:viewer-3d", WorkspaceDocumentTypes.Viewer3D, "三维视图");
        }
    }

    public void ShowSolidModel()
    {
        OpenStable("document:solid-model", WorkspaceDocumentTypes.SolidModel, "实体模型");
    }

    public void ShowNonSequentialDetectorViewer()
    {
        OpenAnalysisInstance(new(
            WorkspaceDockFactory.NonSequentialDetectorViewerDocumentId,
            WorkspaceDocumentTypes.NonSequentialDetectorViewer,
            "探测器查看器"));
    }

    public void ShowTolerancingDataViewer() =>
        OpenStable("document:tolerance-results", WorkspaceDocumentTypes.ToleranceResults, "公差数据查看器");

    public void ShowTolerancingReport() =>
        OpenStable("document:tolerance-report", WorkspaceDocumentTypes.ToleranceReport, "1: 公差报告");

    public void ShowTolerancingHistogram() =>
        OpenStable("document:tolerance-histogram", WorkspaceDocumentTypes.ToleranceHistogram, "直方图");

    public void ShowTolerancingYield() =>
        OpenStable("document:tolerance-yield", WorkspaceDocumentTypes.ToleranceYield, "良率");

    internal async Task ShowTolerancingWizardAsync(Window owner)
    {
        var settings = await new ToleranceWizardWindow(_application.Prescription).ShowDialog<ToleranceWizardSettingsDto?>(owner);
        if (settings is null)
        {
            return;
        }

        Factory.TolerancingEditor().ApplyWizardSettings(settings);
        Show(WorkspacePanelId.Tolerancing);
    }

    public async Task RunTolerancingAsync(Window owner)
    {
        const string editorId = "document:tolerancing";
        OpenStable(editorId, WorkspaceDocumentTypes.Tolerancing, "公差数据编辑器");
        var editor = Factory.DocumentContent<TolerancingPanel>(editorId)
            ?? throw new InvalidOperationException("公差数据编辑器不可用。");
        if (!await editor.ShowAnalysisDialogAsync(owner))
        {
            return;
        }

        ShowTolerancingDataViewer();
    }

    public void ShowMaterialLibrary()
    {
        OpenStable("document:material-library", WorkspaceDocumentTypes.MaterialLibrary, "材料库");
    }

    public void ShowCoatingLibrary() =>
        OpenStable("document:coating-library", WorkspaceDocumentTypes.CoatingLibrary, "膜层库");

    public void ShowLensLibrary()
    {
        OpenStable("document:lens-library", WorkspaceDocumentTypes.LensLibrary, "镜头库");
    }

    public void ShowStockLensCatalog()
    {
        OpenStable(
            "document:stock-lens-catalog",
            WorkspaceDocumentTypes.StockLensCatalog,
            "库存镜头查看");
    }

    public void ShowStockLensMatching()
    {
        OpenStable(
            "document:stock-lens-matching",
            WorkspaceDocumentTypes.StockLensMatching,
            "库存镜头匹配");
    }

    public void ShowOperandHelp()
    {
        OpenStable("document:operand-help", WorkspaceDocumentTypes.OperandHelp, "操作数帮助");
    }

    public void ShowUserGuide()
    {
        OpenStable("document:user-guide", WorkspaceDocumentTypes.UserGuide, "用户指南");
    }

    public void ShowMaterialAnalysis(MaterialAnalysisKind kind)
    {
        OpenAnalysisInstance(new(
            $"document:material-analysis:{kind}",
            WorkspaceDocumentTypes.MaterialAnalysis,
            MaterialAnalysisPanel.Title(kind),
            Settings: new Dictionary<string, string>
            {
                ["MaterialAnalysisKind"] = kind.ToString()
            }));
    }

    public void ShowManufacturability()
    {
        OpenStable(
            "document:manufacturability",
            WorkspaceDocumentTypes.Manufacturability,
            "可加工性评估");
    }

    public void ShowOpticalDrawing()
    {
        var existing = Factory.Descriptors.FirstOrDefault(item => item.TypeId == WorkspaceDocumentTypes.OpticalDrawing);
        Factory.OpenDocument(existing ?? new WorkspaceDocumentDescriptor(
            "document:optical-drawing",
            WorkspaceDocumentTypes.OpticalDrawing,
            "光学制图"));
    }

    public void ShowAnalysis(string analysisName)
    {
        var canonical = _application.Analyses.CanonicalKey(analysisName);
        OpenAnalysisInstance(new(
            $"analysis:{canonical}",
            WorkspaceDocumentTypes.Analysis,
            WorkbenchAnalysisCatalog.DisplayName(canonical),
            analysisName));
    }

    public void CloneActiveAnalysis()
    {
        if (ActiveDocument() is not Document active
            || Factory.Descriptor(active.Id) is not { TypeId: WorkspaceDocumentTypes.Analysis } descriptor)
        {
            return;
        }

        if (active.Context is not AnalysisPanel source) return;
        OpenAnalysisInstance(descriptor with
        {
            Id = $"analysis:{source.AnalysisKey}",
            Title = $"{descriptor.Title}（副本）",
            Settings = source.CaptureParameterSettings(),
            IsLocked = source.IsLocked
        });
    }

    public void DockAllWindows()
    {
        if (Factory.PrimaryDocumentDock is not IDock target)
        {
            return;
        }

        foreach (var document in FloatingDocuments().Distinct().ToArray())
        {
            MoveDocumentToDock(document, target);
        }

        PruneEmptyFloatingWindows();
        ScheduleSave();
    }

    public void DockToSinglePane()
    {
        if (CollectDocumentsInPrimaryDock() is not { } target)
        {
            return;
        }

        MdiLayoutHelper.RestoreDocuments(target);
        Factory.SetDocumentDockLayoutModeTabbed(target);
        ActivateLastDocument(target);
        ScheduleSave();
    }

    public void CloseAllDocuments()
    {
        foreach (var document in Factory.OpenDocuments()
                     .Where(document => document.Id is not WorkspaceDockFactory.LensDocumentId
                         and not WorkspaceDockFactory.NonSequentialObjectDocumentId)
                     .ToArray())
        {
            Factory.CloseDockable(document);
        }

        PruneEmptyFloatingWindows();
    }

    public void FloatAllWindows()
    {
        PruneEmptyFloatingWindows();
        var floatingDocumentIds = FloatingDocuments()
            .Select(document => document.Id)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var document in Factory.OpenDocuments().ToArray())
        {
            if (!floatingDocumentIds.Contains(document.Id))
            {
                Factory.FloatDockable(document);
            }
        }

        CascadeFloatingWindows();
    }

    public void TileAllWindows()
    {
        if (CollectDocumentsInPrimaryDock() is not { } target)
        {
            return;
        }

        Factory.SetDocumentDockLayoutModeMdi(target);
        ArrangeMdiDocuments(target, AdaptiveMdiLayout.TileDocuments);
        ScheduleSave();
    }

    public void CascadeAllWindows()
    {
        if (CollectDocumentsInPrimaryDock() is not { } target)
        {
            return;
        }

        Factory.SetDocumentDockLayoutModeMdi(target);
        ArrangeMdiDocuments(target, MdiLayoutHelper.CascadeDocuments);
        ScheduleSave();
    }

    public void SetActiveDocumentLocked(bool locked)
    {
        if (ActiveDocument() is not Document document
            || Factory.Descriptor(document.Id) is not { } descriptor)
        {
            return;
        }

        Factory.UpdateDescriptor(descriptor with { IsLocked = locked });
        Factory.ApplyLock(document.Id, locked);
        ScheduleSave();
    }

    public void ToggleActiveDocumentLocked()
    {
        if (ActiveDocument() is not Document document
            || Factory.Descriptor(document.Id) is not { } descriptor)
        {
            return;
        }

        SetActiveDocumentLocked(!descriptor.IsLocked);
    }

    public WorkspaceLayoutState CaptureLayout()
    {
        var toolDock = WorkspaceDockFactory.EnumerateDockables(Layout)
            .OfType<ToolDock>()
            .FirstOrDefault(tool => tool.Id == WorkspaceDockFactory.ToolDockId);
        var width = toolDock is null || double.IsNaN(toolDock.Proportion)
            ? UiDensity.SystemOptionsPreferredWidth
            : Math.Clamp(toolDock.Proportion * 1440, UiDensity.SystemOptionsMinimumWidth, UiDensity.SystemOptionsMaximumWidth);
        return new WorkspaceLayoutState(width, 0, 0);
    }

    public void ApplyLayout(WorkspaceLayoutState layout)
    {
        var toolDock = WorkspaceDockFactory.EnumerateDockables(Layout)
            .OfType<ToolDock>()
            .FirstOrDefault(tool => tool.Id == WorkspaceDockFactory.ToolDockId);
        if (toolDock is not null)
        {
            toolDock.Proportion = Math.Clamp(layout.LeftPaneWidth,
                UiDensity.SystemOptionsMinimumWidth, UiDensity.SystemOptionsMaximumWidth) / 1440.0;
        }
    }

    public void ResetLayout()
    {
        ReplaceLayout(Factory.CreateLayout());
        ScheduleSave();
    }

    public async Task SaveDefaultLayoutAsync(CancellationToken cancellationToken = default)
    {
        await SaveSessionAsync(null, cancellationToken);
    }

    public async Task RestoreDefaultLayoutAsync(CancellationToken cancellationToken = default)
    {
        var session = await _sessionStore.LoadAsync(null, cancellationToken);
        if (!TryRestore(session))
        {
            if (session is not null)
            {
                _sessionStore.Quarantine(null);
            }

            ResetLayout();
        }
    }

    public async Task SaveLayoutSlotAsync(int slot, CancellationToken cancellationToken = default)
    {
        await _sessionSaveGate.WaitAsync(cancellationToken);
        try
        {
            if (_disposed)
            {
                return;
            }

            await _sessionStore.SaveSlotAsync(slot, CaptureSession(), cancellationToken);
        }
        finally
        {
            _sessionSaveGate.Release();
        }
    }

    public async Task LoadLayoutSlotAsync(int slot, CancellationToken cancellationToken = default)
    {
        var session = await _sessionStore.LoadSlotAsync(slot, cancellationToken);
        if (session is not null && !TryRestore(session))
        {
            _sessionStore.QuarantineSlot(slot);
        }
    }

    public async Task SaveCurrentSessionAsync(CancellationToken cancellationToken = default)
    {
        await FlushViewerSessionAsync(cancellationToken);
        await SaveSessionAsync(_application.Documents.CurrentPath, cancellationToken);
    }

    public Task RestoreCurrentSessionAsync(CancellationToken cancellationToken = default) =>
        _runWorkspaceLoad(() => RestoreCurrentSessionCoreAsync(cancellationToken));

    internal async Task OpenDocumentAsync(Func<Task> open, Action selectMode)
    {
        // FileSwitched is raised during the read, before the UI can select the
        // incoming mode. Restoring then could reject the new file's saved layout.
        Interlocked.Increment(ref _pendingDocumentOpens);
        try { await open(); }
        finally { Interlocked.Decrement(ref _pendingDocumentOpens); }
        if (_disposed) return;
        selectMode();
        if (_initialized) await RestoreCurrentSessionCoreAsync(default);
    }

    private async Task RestoreCurrentSessionCoreAsync(CancellationToken cancellationToken)
    {
        var generation = Interlocked.Increment(ref _restoreGeneration);
        _restoring = true;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed) return;
            if (_application.Modes.CurrentMode == OpticalWorkbenchMode.Sequential)
            {
                var sample = SequentialExampleWorkspace.ForDocument(_application.Documents.CurrentPath);
                await FlushViewerSessionAsync(cancellationToken);
                var saved = _application.Documents.CurrentPath is { } currentPath
                    ? await _sessionStore.LoadAsync(currentPath, cancellationToken) : null;
                if (_disposed || generation != Interlocked.Read(ref _restoreGeneration)) return;
                // Keep each prescription's independent window set and dock tree.
                // Restore only explicit, versioned per-viewer parameters from its own session.
                Factory.RestoreViewerSettings(saved?.Documents ?? []);
                ReplaceLayout(Factory.CreateLayout(sample), disposePrevious: false);
                return;
            }
            var path = _application.Documents.CurrentPath;
            var session = await _sessionStore.LoadAsync(path, cancellationToken);
            if (_disposed || generation != Interlocked.Read(ref _restoreGeneration))
            {
                return;
            }

            if (!TryRestore(session))
            {
                if (session is not null)
                {
                    _sessionStore.Quarantine(path);
                }

                if (path is null)
                {
                    ResetLayout();
                }
                else
                {
                    session = await _sessionStore.LoadAsync(null, cancellationToken);
                    if (_disposed || generation != Interlocked.Read(ref _restoreGeneration))
                    {
                        return;
                    }

                    if (!TryRestore(session))
                    {
                        if (session is not null)
                        {
                            _sessionStore.Quarantine(null);
                        }

                        ResetLayout();
                    }
                }
            }
        }
        finally
        {
            if (generation == Interlocked.Read(ref _restoreGeneration))
            {
                _restoring = false;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _restoreGeneration);
        _saveTimer.Stop();
        _saveTimer.Tick -= OnSaveTimerTick;
        Factory.LayoutChanged -= OnLayoutChanged;
        Factory.ViewerParametersChanged -= OnViewerParametersChanged;
        _application.Events.Changed -= OnWorkspaceChanged;
        Factory.ExitFloatingWindows(Layout);
        Factory.DisposeContent();
    }

    private void OpenStable(string id, string typeId, string title)
    {
        Factory.OpenDocument(new WorkspaceDocumentDescriptor(id, typeId, title));
    }

    private void FocusSystemTool()
    {
        var tool = WorkspaceDockFactory.EnumerateDockables(Layout)
            .FirstOrDefault(dockable => dockable.Id == WorkspaceDockFactory.SystemToolId);
        if (tool is null)
        {
            return;
        }

        Factory.SetActiveDockable(tool);
        if (tool.Owner is IDock owner)
        {
            Factory.SetFocusedDockable(owner, tool);
        }
    }

    private IDockable? ActiveDocument()
    {
        return Factory.OpenDocuments().FirstOrDefault(document => document.IsActive)
            ?? Factory.OpenDocuments().FirstOrDefault(document => document.Owner is IDock dock && dock.ActiveDockable == document);
    }

    private async Task SaveSessionAsync(string? path, CancellationToken cancellationToken)
    {
        await _sessionSaveGate.WaitAsync(cancellationToken);
        try
        {
            if (_restoring || _disposed)
            {
                return;
            }

            await _sessionStore.SaveAsync(path, CaptureSession(), cancellationToken);
        }
        finally
        {
            _sessionSaveGate.Release();
        }
    }

    private async void OnSaveTimerTick(object? sender, EventArgs args)
    {
        _saveTimer.Stop();
        try
        {
            PruneEmptyFloatingWindows();
            await SaveCurrentSessionAsync();
        }
        catch (Exception exception)
        {
            PersistenceFailed?.Invoke(this, new WorkspacePersistenceFailedEventArgs(exception));
        }
    }

    private WorkspaceSession CaptureSession() => new(
        WorkspaceSessionStore.CurrentVersion,
        _layoutSerializer.Serialize(Layout),
        Factory.SnapshotDescriptors(),
        ActiveDocument()?.Id);

    private bool TryRestore(WorkspaceSession? session)
    {
        if (session is null || string.IsNullOrWhiteSpace(session.DockLayoutJson))
        {
            return false;
        }

        var previousLayout = Layout;
        var previousDescriptors = Factory.SnapshotDescriptors();
        Action<bool>? completeContent = null;
        try
        {
            var requiredPrimaryType = _application.Modes.CurrentMode == OpticalWorkbenchMode.NonSequential
                ? WorkspaceDocumentTypes.NonSequentialObjectEditor
                : WorkspaceDocumentTypes.LensEditor;
            if (!session.Documents.Any(descriptor => descriptor.TypeId == requiredPrimaryType))
            {
                return false;
            }

            var knownAnalyses = _application.Analyses.AnalysisNames
                .Select(_application.Analyses.CanonicalKey)
                .ToHashSet(StringComparer.Ordinal);
            var descriptors = session.Documents.Where(descriptor =>
                WorkspaceDocumentTypes.IsKnown(descriptor.TypeId)
                && (descriptor.TypeId != WorkspaceDocumentTypes.Analysis
                    || knownAnalyses.Contains(_application.Analyses.CanonicalKey(descriptor.AnalysisName ?? descriptor.Title))))
                .ToArray();
            var restored = _layoutSerializer.Deserialize(session.DockLayoutJson);
            if (restored is null)
            {
                return false;
            }

            Factory.RegisterDescriptors(descriptors, session.ActiveDocumentId);
            completeContent = Factory.BeginContentReplacement();
            ReplaceLayout(restored, disposePrevious: false);
            var active = session.ActiveDocumentId is null
                ? null
                : Factory.OpenDocuments().FirstOrDefault(document => document.Id == session.ActiveDocumentId);
            if (active is null && requiredPrimaryType == WorkspaceDocumentTypes.NonSequentialObjectEditor
                && descriptors.FirstOrDefault(d => d.Id == session.ActiveDocumentId) is
                    { TypeId: WorkspaceDocumentTypes.Viewer3D or WorkspaceDocumentTypes.SolidModel } legacyView)
            {
                active = Factory.OpenDocument(legacyView);
            }
            if (active is null && descriptors.Any(descriptor => descriptor.Id == session.ActiveDocumentId
                    && descriptor.TypeId is WorkspaceDocumentTypes.MaterialLibrary or WorkspaceDocumentTypes.GlassCatalog))
            {
                active = Factory.OpenDocuments().FirstOrDefault(document =>
                    Factory.Descriptor(document.Id)?.TypeId == WorkspaceDocumentTypes.MaterialLibrary);
            }
            if (active is null && descriptors.Any(descriptor => descriptor.Id == session.ActiveDocumentId
                    && descriptor.TypeId == WorkspaceDocumentTypes.OpticalDrawing))
            {
                active = Factory.OpenDocuments().FirstOrDefault(document =>
                    Factory.Descriptor(document.Id)?.TypeId == WorkspaceDocumentTypes.OpticalDrawing);
            }
            if (active is not null)
            {
                Factory.SetActiveDockable(active);
                if (active.Owner is IDock owner)
                {
                    Factory.SetFocusedDockable(owner, active);
                }
            }

            completeContent(true);
            _pendingViewerSession = (_application.Documents.CurrentPath, CaptureSession());
            return true;
        }
        catch
        {
            completeContent?.Invoke(false);
            Factory.RegisterDescriptors(previousDescriptors);
            if (!ReferenceEquals(Layout, previousLayout))
                ReplaceLayout(previousLayout, disposePrevious: false);
            return false;
        }
    }

    private void ReplaceLayout(IRootDock layout, bool disposePrevious = true)
    {
        if (!ReferenceEquals(layout, Layout)) Factory.ExitFloatingWindows(Layout);
        if (disposePrevious) Factory.DisposeContent();
        ClampFloatingWindows(layout);
        Layout = layout;
        Factory.InitLayout(layout);
        WorkspaceControl.Layout = layout;
    }

    private void ClampFloatingWindows(IRootDock layout)
    {
        var screens = TopLevel.GetTopLevel(WorkspaceControl)?.Screens;
        var workingArea = screens?.Primary?.WorkingArea;
        if (workingArea is null || layout.Windows is null)
        {
            return;
        }

        foreach (var window in layout.Windows)
        {
            var bounds = WorkspaceSessionStore.ClampWindowBounds(
                window.X,
                window.Y,
                window.Width,
                window.Height,
                workingArea.Value.X,
                workingArea.Value.Y,
                workingArea.Value.Width,
                workingArea.Value.Height);
            window.X = bounds.X;
            window.Y = bounds.Y;
            window.Width = bounds.Width;
            window.Height = bounds.Height;
        }
    }

    private void CascadeFloatingWindows()
    {
        var windows = Layout.Windows?.ToArray() ?? Array.Empty<IDockWindow>();
        if (windows.Length == 0)
        {
            return;
        }

        var workArea = FloatingWorkArea();
        var width = Math.Min(920, Math.Max(360, workArea.Width * 0.72));
        var height = Math.Min(680, Math.Max(240, workArea.Height * 0.72));
        var availableX = Math.Max(0, workArea.Width - width - 48);
        var availableY = Math.Max(0, workArea.Height - height - 48);
        var stepX = windows.Length > 1 ? Math.Min(30, availableX / (windows.Length - 1)) : 0;
        var stepY = windows.Length > 1 ? Math.Min(28, availableY / (windows.Length - 1)) : 0;
        for (var index = 0; index < windows.Length; index++)
        {
            ApplyWindowBounds(
                windows[index],
                workArea.X + ((24 + (index * stepX)) * workArea.Scaling),
                workArea.Y + ((24 + (index * stepY)) * workArea.Scaling),
                width,
                height);
        }

        ScheduleSave();
    }

    private FloatingWindowWorkArea FloatingWorkArea()
    {
        var topLevel = TopLevel.GetTopLevel(WorkspaceControl);
        var screens = topLevel?.Screens;
        var screen = topLevel is null || screens is null
            ? null
            : screens.ScreenFromTopLevel(topLevel) ?? screens.Primary;
        if (screen is null)
        {
            return new FloatingWindowWorkArea(0, 0, 1440, 900, 1);
        }

        var scaling = Math.Max(0.1, screen.Scaling);
        return new FloatingWindowWorkArea(
            screen.WorkingArea.X,
            screen.WorkingArea.Y,
            screen.WorkingArea.Width / scaling,
            screen.WorkingArea.Height / scaling,
            scaling);
    }

    private static void ApplyWindowBounds(
        IDockWindow window,
        double x,
        double y,
        double width,
        double height)
    {
        window.WindowState = DockWindowState.Normal;
        window.X = x;
        window.Y = y;
        window.Width = width;
        window.Height = height;

        if (window.Host is not { } host)
        {
            return;
        }

        var wasTracked = host.IsTracked;
        host.IsTracked = false;
        try
        {
            host.SetWindowState(DockWindowState.Normal);
            host.SetPosition(x, y);
            host.SetSize(width, height);
        }
        finally
        {
            host.IsTracked = wasTracked;
        }
    }

    private void PruneEmptyFloatingWindows()
    {
        var emptyWindows = Layout.Windows?
            .Where(window => !WorkspaceDockLayoutSerializer.HasFloatingContent(window))
            .ToArray()
            ?? Array.Empty<IDockWindow>();
        foreach (var window in emptyWindows)
        {
            window.Host?.Exit();
            Factory.RemoveWindow(window);
            Layout.Windows?.Remove(window);
        }
    }

    private IDocumentDock? CollectDocumentsInPrimaryDock()
    {
        if (Factory.PrimaryDocumentDock is not IDocumentDock target)
        {
            return null;
        }

        foreach (var document in Factory.OpenDocuments().ToArray())
        {
            MoveDocumentToDock(document, target);
        }

        PruneEmptyFloatingWindows();
        ActivateLastDocument(target);
        return target;
    }

    private void MoveDocumentToDock(Document document, IDock target)
    {
        if (document.Owner is not IDock source || ReferenceEquals(source, target))
        {
            return;
        }

        Factory.MoveDockable(source, target, document, null);
    }

    private void ArrangeMdiDocuments(IDocumentDock target, Action<IDocumentDock> arrange)
    {
        arrange(target);
        Dispatcher.UIThread.Post(
            () =>
            {
                if (!_disposed
                    && ReferenceEquals(Factory.PrimaryDocumentDock, target)
                    && target.LayoutMode == DocumentLayoutMode.Mdi)
                {
                    arrange(target);
                }
            },
            DispatcherPriority.Background);
    }

    private void ActivateLastDocument(IDocumentDock target)
    {
        if (target.VisibleDockables?.LastOrDefault() is not { } document)
        {
            return;
        }

        Factory.SetActiveDockable(document);
        Factory.SetFocusedDockable(target, document);
    }

    private IEnumerable<Document> FloatingDocuments()
    {
        return Layout.Windows?
            .Where(window => window.Layout is not null)
            .SelectMany(window => WorkspaceDockLayoutSerializer.EnumerateStructuralDockables(window.Layout!))
            .OfType<Document>()
            ?? Enumerable.Empty<Document>();
    }

    private readonly record struct FloatingWindowWorkArea(
        double X,
        double Y,
        double Width,
        double Height,
        double Scaling);

    private void OnLayoutChanged(object? sender, EventArgs args) => ScheduleSave();

    private void OnViewerParametersChanged(object? sender, EventArgs args)
    {
        if (_restoring || _disposed) return;
        // Capture the owning path now: a rapid file switch must not write the
        // previous window's parameters to the newly opened prescription.
        _pendingViewerSession = (_application.Documents.CurrentPath, CaptureSession());
    }

    private async Task FlushViewerSessionAsync(CancellationToken token)
    {
        var pending = _pendingViewerSession;
        if (pending is null) return;
        _pendingViewerSession = null;
        try
        {
            await _sessionSaveGate.WaitAsync(token);
            try { await _sessionStore.SaveAsync(pending.Value.Path, pending.Value.Session, token); }
            finally { _sessionSaveGate.Release(); }
        }
        catch
        {
            _pendingViewerSession ??= pending;
            throw;
        }
    }

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        if (_initialized && args.FileSwitched && Volatile.Read(ref _pendingDocumentOpens) == 0)
        {
            Dispatcher.UIThread.Post(RestoreAfterFileSwitchAsync);
        }
    }

    private async void RestoreAfterFileSwitchAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await RestoreCurrentSessionAsync();
        }
        catch (Exception exception)
        {
            PersistenceFailed?.Invoke(this, new WorkspacePersistenceFailedEventArgs(exception));
        }
    }

    private void ScheduleSave()
    {
        if (_restoring || _disposed)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OpenAnalysisInstance(WorkspaceDocumentDescriptor template)
    {
        var instanceId = Guid.NewGuid();
        var id = Factory.Descriptor(template.Id) is null ? template.Id : $"{template.Id}:{instanceId:N}";
        var titles = Factory.Descriptors.Where(document => document.TypeId == template.TypeId)
            .Select(document => document.Title).ToHashSet(StringComparer.Ordinal);
        var title = template.Title;
        if (titles.Contains(title) || titles.Contains($"{title} 1"))
        {
            var number = 2;
            while (titles.Contains($"{template.Title} {number}")) number++;
            title = $"{template.Title} {number}";
        }

        Factory.OpenDocument(template with { Id = id, Title = title, InstanceId = instanceId });
    }
}

public sealed record WorkspacePersistenceFailedEventArgs(Exception Exception);
