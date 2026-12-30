using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm.Controls;
using Dock.Model.Mvvm.Core;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Manufacturing;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class WorkspaceDockModelTests
{
    private static async Task WithUi(Action action)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(action, CancellationToken.None);
    }

    private static async Task WithUi(Func<Task> action)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(action, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, "main")]
    [InlineData(false, "floating")]
    [InlineData(true, "main")]
    [InlineData(true, "hidden")]
    [InlineData(true, "floating")]
    public async Task LegacyGlassLayoutsRestoreOneMaterialLibrary(bool hasMaterialLibrary, string glassLocation)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), $"optical-material-dock-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                using var application = WorkbenchApplication.Create("cooke");
                var store = new WorkspaceSessionStore(directory);
                var legacy = new WorkspaceDocumentDescriptor("document:glass-catalog", WorkspaceDocumentTypes.GlassCatalog, "玻璃");
                using (var previous = new PanelManager(application, new AppSettings(), store))
                {
                    if (hasMaterialLibrary) previous.ShowMaterialLibrary();
                    var glass = new Document { Id = legacy.Id, Title = legacy.Title };
                    if (glassLocation == "hidden")
                    {
                        previous.Layout.HiddenDockables = previous.Factory.CreateList<IDockable>(glass);
                        glass.Owner = previous.Layout;
                    }
                    else if (glassLocation == "floating")
                    {
                        var floatingDock = new DocumentDock
                        {
                            Id = "floating:material-documents",
                            VisibleDockables = previous.Factory.CreateList<IDockable>(glass),
                            ActiveDockable = glass,
                            DefaultDockable = glass,
                            FocusedDockable = glass
                        };
                        glass.Owner = floatingDock;
                        var root = new RootDock
                        {
                            Id = "floating:material-root",
                            VisibleDockables = previous.Factory.CreateList<IDockable>(floatingDock),
                            ActiveDockable = floatingDock
                        };
                        var window = new DockWindow { X = 120, Y = 80, Width = 900, Height = 640, Layout = root };
                        root.Window = window;
                        previous.Layout.Windows = previous.Factory.CreateList<IDockWindow>(window);
                    }
                    else
                    {
                        previous.Factory.AddDockable(previous.Factory.PrimaryDocumentDock!, glass);
                        previous.Factory.SetActiveDockable(glass);
                        previous.Factory.SetFocusedDockable(previous.Factory.PrimaryDocumentDock!, glass);
                        previous.Factory.PrimaryDocumentDock!.DefaultDockable = glass;
                    }

                    await store.SaveSlotAsync(1, new WorkspaceSession(
                        WorkspaceSessionStore.CurrentVersion,
                        new WorkspaceDockLayoutSerializer().Serialize(previous.Layout),
                        previous.Factory.SnapshotDescriptors().Append(legacy).ToArray(),
                        legacy.Id));
                }

                using var manager = new PanelManager(application, new AppSettings(), store);
                await manager.LoadLayoutSlotAsync(1);
                var material = Assert.Single(manager.Factory.OpenDocuments(), document =>
                    manager.Factory.Descriptor(document.Id)?.TypeId == WorkspaceDocumentTypes.MaterialLibrary);
                Assert.Equal(hasMaterialLibrary ? "document:material-library" : legacy.Id, material.Id);
                Assert.Equal("材料库", material.Title);
                Assert.IsType<MaterialLibraryPanel>(material.Context);
                Assert.Equal(3, manager.Factory.OpenDocuments().Count);
                Assert.Equal(3, manager.Factory.Descriptors.Count);
                Assert.DoesNotContain(manager.Factory.Descriptors, descriptor => descriptor.TypeId == WorkspaceDocumentTypes.GlassCatalog);
                Assert.Same(material, Assert.IsAssignableFrom<IDock>(material.Owner).ActiveDockable);
                Assert.DoesNotContain(WorkspaceDockFactory.EnumerateDockables(manager.Layout), dockable => dockable.Title == "玻璃");
                if (glassLocation == "floating")
                {
                    if (hasMaterialLibrary)
                    {
                        Assert.Empty(manager.Layout.Windows!);
                    }
                    else
                    {
                        var window = Assert.Single(manager.Layout.Windows!);
                        Assert.Equal(120, window.X);
                        Assert.Equal(80, window.Y);
                        Assert.Equal(900, window.Width);
                        Assert.Equal(640, window.Height);
                    }
                }

                manager.ShowMaterialLibrary();
                Assert.Equal(3, manager.Factory.OpenDocuments().Count);
                Assert.Equal(3, manager.Factory.Descriptors.Count);
                Assert.Same(material, manager.Factory.OpenDocument(legacy));
                await manager.SaveLayoutSlotAsync(2);
                var migrated = (await store.LoadSlotAsync(2))!;
                Assert.Single(migrated.Documents, descriptor => descriptor.TypeId == WorkspaceDocumentTypes.MaterialLibrary);
                Assert.DoesNotContain(migrated.Documents, descriptor => descriptor.TypeId == WorkspaceDocumentTypes.GlassCatalog);
                await manager.LoadLayoutSlotAsync(2);
                Assert.Equal(3, manager.Factory.OpenDocuments().Count);
                Assert.Single(manager.Factory.OpenDocuments(), document => document.Context is MaterialLibraryPanel);
                return true;
            }
            finally { Directory.Delete(directory, recursive: true); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NonSequentialModeCreatesIndependentObjectWorkspace()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            application.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var factory = new WorkspaceDockFactory(application, new AppSettings());

            var layout = factory.CreateLayout();
            factory.InitLayout(layout);

            var primary = Assert.Single(factory.OpenDocuments());
            Assert.Equal(WorkspaceDockFactory.NonSequentialObjectDocumentId, primary.Id);
            Assert.IsType<NonSequentialObjectEditorPanel>(primary.Context);
            Assert.DoesNotContain(WorkspaceDockFactory.EnumerateDockables(layout), dockable => dockable.Id == WorkspaceDockFactory.SystemToolId);
            factory.DisposeContent();
        }, CancellationToken.None);
    }

    [Fact]
    public Task LensLibraryOpenUsesHostUnsavedChangesWorkflowAndHonorsCancellation() => WithUi(async () =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        var requestedPath = string.Empty;
        var factory = new WorkspaceDockFactory(
            application,
            new AppSettings(),
            path =>
            {
                requestedPath = path;
                return Task.FromResult(false);
            });
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        var documentsBefore = factory.OpenDocuments().Count;

        await factory.OpenLensLibraryProjectAsync("blocked.staropt");

        Assert.Equal("blocked.staropt", requestedPath);
        Assert.Equal(documentsBefore, factory.OpenDocuments().Count);
        factory.DisposeContent();
    });

    [Theory]
    [InlineData("Light")]
    [InlineData("Isekai")]
    public async Task ClosingDirtyTolerancingDocumentPreservesItForTheGlobalSaveGuard(string theme)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(global::Avalonia.Application.Current!, theme);
            using var application = WorkbenchApplication.Create("cooke");
            var directory = Directory.CreateTempSubdirectory("optical-tolerance-dock-");
            using var manager = new PanelManager(application, new AppSettings(), new WorkspaceSessionStore(directory.FullName));
            var window = new Window { Width = 1024, Height = 760, Content = manager.WorkspaceControl };
            var path = Path.Combine(directory.FullName, "study.startol.json");
            try
            {
                window.Show();
                manager.Show(WorkspacePanelId.Tolerancing);
                var document = Assert.Single(manager.Factory.OpenDocuments(), item => item.Context is TolerancingPanel);
                var panel = Assert.IsType<TolerancingPanel>(document.Context);
                var operands = Assert.IsType<ObservableCollection<ToleranceOperandEditorRow>>(
                    typeof(TolerancingPanel).GetField("_operands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel));
                const string comment = "关闭面板后仍需保存";
                operands[0].Comment = comment;
                Assert.True(manager.HasUnsavedToleranceChanges);

                var canceledRun = manager.RunTolerancingAsync(window);
                Assert.Single(window.OwnedWindows.OfType<TolerancingRunWindow>()).Close();
                await canceledRun;
                Assert.DoesNotContain(manager.Factory.OpenDocuments(), item => item.Context is ToleranceResultsPanel);

                var run = manager.RunTolerancingAsync(window);
                var dialog = Assert.Single(window.OwnedWindows.OfType<TolerancingRunWindow>());
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                var runButton = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(),
                    button => button.IsEffectivelyVisible && Equals(button.Content, UiLocalization.Text("运行")));
                Assert.True(runButton.IsEnabled);
                runButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await run;
                var result = Assert.IsType<TolerancingResultDto>(panel.CurrentResult);
                var viewer = Assert.Single(manager.Factory.OpenDocuments(), item => item.Context is ToleranceResultsPanel);
                Assert.Same(viewer, manager.Factory.PrimaryDocumentDock!.ActiveDockable);

                manager.Factory.CloseDockable(document);
                Assert.DoesNotContain(document, manager.Factory.OpenDocuments());
                Assert.True(manager.HasUnsavedToleranceChanges);
                Assert.Contains(viewer, manager.Factory.OpenDocuments());
                Assert.Same(result, panel.CurrentResult);

                var file = DispatchProxy.Create<IStorageFile, AnalysisImageExportTests.StorageProxy>();
                ((AnalysisImageExportTests.StorageProxy)(object)file).Handler = method => method.Name == "get_Path" ? new Uri(path) : null;
                var provider = DispatchProxy.Create<IStorageProvider, AnalysisImageExportTests.StorageProxy>();
                var cancelSave = true;
                ((AnalysisImageExportTests.StorageProxy)(object)provider).Handler = method => method.Name switch
                {
                    "get_CanSave" => true,
                    "SaveFilePickerAsync" => Task.FromResult<IStorageFile?>(cancelSave ? null : file),
                    _ => throw new InvalidOperationException(method.Name)
                };
                typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, provider);

                Assert.False(await manager.SaveUnsavedToleranceChangesAsync(window));
                Assert.True(manager.HasUnsavedToleranceChanges);
                Assert.False(File.Exists(path));
                cancelSave = false;
                Assert.True(await manager.SaveUnsavedToleranceChangesAsync(window));
                Assert.False(manager.HasUnsavedToleranceChanges);
                Assert.Equal(comment, panel.ParseStudyFile(await File.ReadAllTextAsync(path)).Operands[0].Comment);

                manager.Show(WorkspacePanelId.Tolerancing);
                var reopened = Assert.Single(manager.Factory.OpenDocuments(), item => item.Context is TolerancingPanel);
                Assert.Same(panel, reopened.Context);
                Assert.Same(result, panel.CurrentResult);
            }
            finally
            {
                window.Close();
                manager.Dispose();
                directory.Delete(recursive: true);
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1, 1600, 900, 1, 1)]
    [InlineData(2, 1600, 900, 1, 2)]
    [InlineData(3, 1600, 900, 2, 2)]
    [InlineData(4, 1600, 900, 2, 2)]
    [InlineData(5, 1600, 900, 2, 3)]
    [InlineData(6, 1600, 900, 2, 3)]
    [InlineData(8, 1600, 900, 3, 3)]
    public void AdaptiveTilePlansBalancedGrid(
        int documentCount,
        double width,
        double height,
        int expectedRows,
        int expectedColumns)
    {
        var plan = AdaptiveMdiLayout.Plan(documentCount, width, height);

        Assert.Equal(expectedRows, plan.Rows);
        Assert.Equal(expectedColumns, plan.Columns);
    }

    [Fact]
    public void AdaptiveTileAppliesEqualNormalAspectBoundsAndCentersLastRow()
    {
        var documents = Enumerable.Range(1, 5)
            .Select(index => new Document { Id = $"document:{index}" })
            .ToArray();
        var dock = new DocumentDock
        {
            VisibleDockables = documents.Cast<IDockable>().ToList()
        };
        dock.SetVisibleBounds(0, 0, 1600, 900);

        AdaptiveMdiLayout.TileDocuments(dock);

        Assert.All(documents, document =>
        {
            Assert.Equal(MdiWindowState.Normal, document.MdiState);
            Assert.Equal(1600.0 / 3, document.MdiBounds.Width, 6);
            Assert.Equal(450, document.MdiBounds.Height, 6);
            Assert.InRange(
                document.MdiBounds.Width / document.MdiBounds.Height,
                1.1,
                1.3);
        });
        Assert.Equal(0, documents[0].MdiBounds.X, 6);
        Assert.Equal(1600.0 / 6, documents[3].MdiBounds.X, 6);
        Assert.Equal(1600.0 / 2, documents[4].MdiBounds.X, 6);
    }

    [Fact]
    public Task TileAndCascadeReturnAllDocumentsToPrimaryMdiArea() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        using var manager = new PanelManager(application, new AppSettings());
        UseTestHostWindows(manager.Factory);
        manager.Factory.OpenDocument(new WorkspaceDocumentDescriptor(
            "document:viewer-2d",
            WorkspaceDocumentTypes.Viewer2D,
            "二维视图"));
        manager.Factory.OpenDocument(new WorkspaceDocumentDescriptor(
            "analysis:spot",
            WorkspaceDocumentTypes.Analysis,
            "Spot Diagram",
            "Spot Diagram"));

        manager.FloatAllWindows();
        Assert.NotEmpty(manager.Layout.Windows!);
        manager.TileAllWindows();

        var target = Assert.IsAssignableFrom<IDocumentDock>(manager.Factory.PrimaryDocumentDock);
        Assert.Empty(manager.Layout.Windows!);
        Assert.Equal(DocumentLayoutMode.Mdi, target.LayoutMode);
        Assert.Equal(3, manager.Factory.OpenDocuments().Count);
        Assert.All(manager.Factory.OpenDocuments(), document => Assert.Same(target, document.Owner));

        manager.FloatAllWindows();
        Assert.NotEmpty(manager.Layout.Windows!);
        manager.CascadeAllWindows();

        Assert.Empty(manager.Layout.Windows!);
        Assert.Equal(DocumentLayoutMode.Mdi, target.LayoutMode);
        Assert.All(manager.Factory.OpenDocuments(), document => Assert.Same(target, document.Owner));
    });

    [Fact]
    public async Task MergeSinglePaneReturnsAllDocumentsAndUsesTabbedLayout()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            using var manager = new PanelManager(application, new AppSettings());
            var window = new Window
            {
                Width = 1200,
                Height = 800,
                Content = manager.WorkspaceControl
            };

            try
            {
                window.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                manager.Factory.OpenDocument(new WorkspaceDocumentDescriptor(
                    "document:viewer-2d",
                    WorkspaceDocumentTypes.Viewer2D,
                    "二维视图"));
                manager.FloatAllWindows();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Assert.NotEmpty(manager.Layout.Windows!);

                manager.DockToSinglePane();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                var target = Assert.IsAssignableFrom<IDocumentDock>(manager.Factory.PrimaryDocumentDock);
                Assert.Empty(manager.Layout.Windows!);
                Assert.Equal(DocumentLayoutMode.Tabbed, target.LayoutMode);
                Assert.Equal(2, manager.Factory.OpenDocuments().Count);
                Assert.All(manager.Factory.OpenDocuments(), document => Assert.Same(target, document.Owner));
                Assert.DoesNotContain(
                    window.GetVisualDescendants(),
                    visual => visual is MdiDocumentControl { IsVisible: true });
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public Task BulkWindowCommandsRemoveEmptyFloatingHosts() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        using var manager = new PanelManager(application, new AppSettings());
        UseTestHostWindows(manager.Factory);
        var mainDocumentDock = Assert.IsAssignableFrom<IDocumentDock>(manager.Factory.PrimaryDocumentDock);
        var floatingDocument = new Document
        {
            Id = "document:floating-restored",
            Title = "恢复的浮动页面"
        };
        var floatingDocumentDock = new DocumentDock
        {
            Id = WorkspaceDockFactory.DocumentDockId,
            VisibleDockables = manager.Factory.CreateList<IDockable>(floatingDocument),
            ActiveDockable = floatingDocument
        };
        floatingDocument.Owner = floatingDocumentDock;
        var floatingRoot = new RootDock
        {
            VisibleDockables = manager.Factory.CreateList<IDockable>(floatingDocumentDock),
            ActiveDockable = floatingDocumentDock
        };
        manager.Layout.Windows = manager.Factory.CreateList<IDockWindow>(
            new DockWindow(),
            new DockWindow
            {
                Layout = new RootDock
                {
                    VisibleDockables = manager.Factory.CreateList<IDockable>(new DocumentDock())
                }
            },
            new DockWindow { Layout = floatingRoot });

        manager.Factory.InitLayout(manager.Layout);

        Assert.Same(mainDocumentDock, manager.Factory.PrimaryDocumentDock);

        manager.DockAllWindows();

        Assert.Empty(manager.Layout.Windows);
        Assert.Same(mainDocumentDock, floatingDocument.Owner);
    });

    [Fact]
    public async Task DefaultLayoutContainsToolDockAndOnlyLensAndTwoDimensionalDocuments()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            var factory = new WorkspaceDockFactory(application, new AppSettings());
            var layout = factory.CreateLayout();
            factory.InitLayout(layout);

            var documents = factory.OpenDocuments();

            Assert.Equal(new[] { WorkspaceDockFactory.LensDocumentId, WorkspaceDockFactory.Viewer2DDocumentId },
                documents.Select(document => document.Id));
            var document = documents[0];
            Assert.Equal(WorkspaceDockFactory.LensDocumentId, document.Id);
            Assert.Same(document, factory.PrimaryDocumentDock!.ActiveDockable);
            Assert.IsType<ViewerPanel>(documents[1].Context);
            var viewLocator = new WorkspaceViewLocator();
            var firstTemplateRoot = viewLocator.Build(document);
            var secondTemplateRoot = viewLocator.Build(document);
            Assert.NotSame(document.Context, firstTemplateRoot);
            Assert.NotSame(firstTemplateRoot, secondTemplateRoot);
            Assert.Contains(
                WorkspaceDockFactory.EnumerateDockables(layout),
                dockable => dockable.Id == WorkspaceDockFactory.ToolDockId && dockable is IToolDock);
            factory.DisposeContent();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SequentialStartupAndFileOpeningUseTwoPagesButExplicitLayoutsStillRestore()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), $"optical-startup-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                using var application = WorkbenchApplication.Create("cooke");
                var store = new WorkspaceSessionStore(directory);
                using (var previous = new PanelManager(application, new AppSettings(), store))
                {
                    previous.ShowViewer(OpticSceneViewMode.ThreeDimensional);
                    previous.ShowAnalysis("Spot Diagram");
                    await previous.SaveDefaultLayoutAsync();
                    await previous.SaveLayoutSlotAsync(1);
                }
                var savedDefault = await File.ReadAllTextAsync(store.DefaultLayoutPath);
                var path = Path.Combine(directory, "lens.staropt");
                await application.Documents.SaveAsync(path);
                // A per-file session containing extra pages must also stay dormant.
                await store.SaveAsync(path, (await store.LoadAsync(null))!);
                using var manager = new PanelManager(application, new AppSettings(), store);
                await manager.InitializeAsync();
                AssertInitialDocuments(manager);
                Assert.Equal(savedDefault, await File.ReadAllTextAsync(store.DefaultLayoutPath));
                await manager.RestoreCurrentSessionAsync();
                AssertInitialDocuments(manager);

                await manager.LoadLayoutSlotAsync(1);
                Assert.Equal(4, manager.Factory.OpenDocuments().Count);
                Assert.Contains(manager.Factory.OpenDocuments(), document => document.Id == "document:viewer-3d");
                Assert.Contains(manager.Factory.Descriptors, descriptor => descriptor.TypeId == WorkspaceDocumentTypes.Analysis);
                manager.ResetLayout();
                AssertInitialDocuments(manager);
                await manager.RestoreDefaultLayoutAsync();
                Assert.Equal(4, manager.Factory.OpenDocuments().Count);

                application.Documents.NewBlank();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AssertInitialDocuments(manager);
                manager.ShowViewer(OpticSceneViewMode.ThreeDimensional);
                await application.Documents.OpenAsync(path);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                AssertInitialDocuments(manager);

                manager.ShowViewer(OpticSceneViewMode.TwoDimensional);
                Assert.Equal(2, manager.Factory.OpenDocuments().Count);
                Assert.Equal(WorkspaceDockFactory.Viewer2DDocumentId, manager.Factory.PrimaryDocumentDock!.ActiveDockable!.Id);
                return true;
            }
            finally { Directory.Delete(directory, recursive: true); }
        }, CancellationToken.None);
    }

    private static void AssertInitialDocuments(PanelManager manager)
    {
        Assert.Equal(new[] { WorkspaceDockFactory.LensDocumentId, WorkspaceDockFactory.Viewer2DDocumentId },
            manager.Factory.OpenDocuments().Select(document => document.Id));
        Assert.Equal(WorkspaceDockFactory.LensDocumentId, manager.Factory.PrimaryDocumentDock!.ActiveDockable!.Id);
        Assert.Equal(2, manager.Factory.Descriptors.Count);
        Assert.Single(WorkspaceDockFactory.EnumerateDockables(manager.Layout),
            dockable => dockable.Id == WorkspaceDockFactory.SystemToolId);
    }

    [Fact]
    public Task ReopeningStableAnalysisFocusesExistingDocumentAndCloneIsIndependent() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        var factory = new WorkspaceDockFactory(application, new AppSettings());
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        var stable = new WorkspaceDocumentDescriptor(
            "analysis:spot-diagram",
            WorkspaceDocumentTypes.Analysis,
            "点列图",
            "Spot Diagram",
            Guid.NewGuid());

        var first = factory.OpenDocument(stable);
        var reopened = factory.OpenDocument(stable);
        var cloneId = Guid.NewGuid();
        var clone = factory.OpenDocument(stable with
        {
            Id = $"analysis:spot-diagram:{cloneId:N}",
            InstanceId = cloneId,
            Title = "点列图（副本）"
        });

        Assert.Same(first, reopened);
        Assert.NotSame(first, clone);
        Assert.Equal(4, factory.OpenDocuments().Count);
        factory.DisposeContent();
    });

    [Fact]
    public async Task NonSequentialDetectorsOpenIndependentlyWhileViewsReuseTheObjectEditor()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            application.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            using var manager = new PanelManager(application, new AppSettings());

            manager.ShowNonSequentialDetectorViewer();
            manager.ShowNonSequentialDetectorViewer();

            var document = Assert.Single(
                manager.Factory.OpenDocuments(),
                item => item.Id == WorkspaceDockFactory.NonSequentialDetectorViewerDocumentId);
            Assert.Equal("探测器查看器", document.Title);
            Assert.IsType<NonSequentialDetectorViewerPanel>(document.Context);
            Assert.IsAssignableFrom<IDocumentDock>(document.Owner);
            var second = Assert.Single(manager.Factory.OpenDocuments(), item => item.Title == "探测器查看器 2");
            Assert.IsType<NonSequentialDetectorViewerPanel>(second.Context);
            Assert.NotSame(document.Context, second.Context);
            var editor = manager.Factory.OpenDocuments().Single(item => item.Id == WorkspaceDockFactory.NonSequentialObjectDocumentId);
            var panel = Assert.IsType<NonSequentialObjectEditorPanel>(editor.Context);
            var model = Assert.IsType<Avalonia.Controls.DockPanel>(panel.Content).GetVisualDescendants().OfType<OpticSceneControl>().Single();
            manager.ShowSolidModel();
            Assert.Same(editor, manager.Factory.PrimaryDocumentDock!.ActiveDockable);
            Assert.Equal(OpticSceneVisualStyle.SolidModel, model.VisualStyle);
            manager.ShowViewer(OpticSceneViewMode.ThreeDimensional);
            manager.ShowViewer(OpticSceneViewMode.ThreeDimensional);
            Assert.Equal(OpticSceneVisualStyle.OpticalLayout, model.VisualStyle);
            Assert.Same(editor, manager.Factory.PrimaryDocumentDock.ActiveDockable);
            Assert.Equal(3, manager.Factory.OpenDocuments().Count);
            Assert.DoesNotContain(manager.Factory.Descriptors, d => d.TypeId is WorkspaceDocumentTypes.Viewer3D or WorkspaceDocumentTypes.SolidModel);
        }, CancellationToken.None);
    }

    [Fact]
    public Task NonSequentialSavedViewerTabsCollapseIntoTheEditorAndRestoreSolidMode() => WithUi(async () =>
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        var store = new WorkspaceSessionStore(files.Path("workspace"));
        using var manager = new PanelManager(app, new AppSettings(), store);
        manager.ShowNonSequentialDetectorViewer();
        var dock = manager.Factory.PrimaryDocumentDock!;
        var layout = new WorkspaceDocumentDescriptor("document:viewer-3d", WorkspaceDocumentTypes.Viewer3D, "三维视图");
        var solid = new WorkspaceDocumentDescriptor("document:solid-model", WorkspaceDocumentTypes.SolidModel, "实体模型");
        foreach (var page in new[] { layout, solid })
        {
            var item = new Document { Id = page.Id, Title = page.Title, Owner = dock };
            dock.VisibleDockables!.Add(item);
            dock.ActiveDockable = item;
        }
        await store.SaveSlotAsync(1, new WorkspaceSession(WorkspaceSessionStore.CurrentVersion,
            new WorkspaceDockLayoutSerializer().Serialize(manager.Layout),
            [.. manager.Factory.SnapshotDescriptors(), layout, solid], solid.Id));
        await manager.LoadLayoutSlotAsync(1);
        Assert.Equal(2, manager.Factory.OpenDocuments().Count);
        Assert.Contains(manager.Factory.OpenDocuments(), d => d.Context is NonSequentialDetectorViewerPanel);
        var active = manager.Factory.PrimaryDocumentDock!.ActiveDockable!;
        Assert.Equal(WorkspaceDockFactory.NonSequentialObjectDocumentId, active.Id);
        var panel = Assert.IsType<NonSequentialObjectEditorPanel>(active.Context);
        var content = Assert.IsType<Avalonia.Controls.DockPanel>(panel.Content);
        Assert.Equal(OpticSceneVisualStyle.SolidModel, content.GetVisualDescendants().OfType<OpticSceneControl>().Single().VisualStyle);
    });

    [Fact]
    public async Task NonSequentialThreeDimensionalViewerPreparesLayoutRaysAutomatically()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var application = WorkbenchApplication.Create("blank");
            var sourceId = application.NonSequential.AddObject(NonSequentialObjectKind.SourcePoint);
            var detectorId = application.NonSequential.AddObject(NonSequentialObjectKind.DetectorRectangle);
            var detector = application.NonSequential.GetDocument().Objects.Single(item => item.Id == detectorId);
            application.NonSequential.UpdateObject(new NonSequentialObjectUpdateDto(
                detector.Id,
                detector.Enabled,
                detector.Visible,
                detector.Kind,
                detector.Name,
                detector.ReferenceObjectId,
                detector.ContainingObjectId,
                detector.X,
                detector.Y,
                20,
                detector.TiltXDegrees,
                detector.TiltYDegrees,
                detector.TiltZDegrees,
                detector.Parameters));
            application.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            using var manager = new PanelManager(application, new AppSettings());

            manager.ShowViewer(OpticSceneViewMode.ThreeDimensional);
            Assert.Equal(WorkspaceDockFactory.NonSequentialObjectDocumentId, Assert.Single(manager.Factory.OpenDocuments()).Id);

            Assert.Null(application.NonSequentialAnalysis.GetCurrentSession());
            var session = await WaitForFreshLayoutSessionAsync(application);
            Assert.True(session.BranchCount > 0);
            Assert.False(session.IsStale);
            var scene = await application.Visualization.BuildSceneAsync(SceneDimension.ThreeDimensional);
            Assert.NotEmpty(Assert.IsType<Scene3Dto>(scene.ThreeDimensional).Rays);
            Assert.True(Assert.IsType<NonSequentialLayoutResultDto>(
                scene.NonSequentialLayoutResult).HasResult);

            var reused = await application.NonSequentialAnalysis.PrepareLayoutSessionAsync();
            Assert.Equal(session.Id, reused.Id);

            var source = application.NonSequential.GetDocument().Objects.Single(item => item.Id == sourceId);
            application.NonSequential.UpdateObject(new NonSequentialObjectUpdateDto(
                source.Id,
                source.Enabled,
                source.Visible,
                source.Kind,
                source.Name,
                source.ReferenceObjectId,
                source.ContainingObjectId,
                source.X + 1,
                source.Y,
                source.Z,
                source.TiltXDegrees,
                source.TiltYDegrees,
                source.TiltZDegrees,
                source.Parameters));
            Assert.True(application.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
            Assert.Equal(session.Id, application.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
            Assert.True(File.Exists(session.RayDatabasePath));
            var staleScene = await application.Visualization.BuildSceneAsync(SceneDimension.ThreeDimensional);
            Assert.Empty(Assert.IsType<Scene3Dto>(staleScene.ThreeDimensional).Rays);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OpeningViewerRefreshesExistingStaleManagedLayoutDatabase()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var application = WorkbenchApplication.Create("blank");
            var sourceId = application.NonSequential.AddObject(NonSequentialObjectKind.SourcePoint);
            application.NonSequential.AddObject(NonSequentialObjectKind.DetectorRectangle);
            application.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var session = await application.NonSequentialAnalysis.PrepareLayoutSessionAsync();
            var source = application.NonSequential.GetDocument().Objects.Single(item => item.Id == sourceId);
            application.NonSequential.UpdateObject(new NonSequentialObjectUpdateDto(
                source.Id,
                source.Enabled,
                source.Visible,
                source.Kind,
                source.Name,
                source.ReferenceObjectId,
                source.ContainingObjectId,
                source.X + 1,
                source.Y,
                source.Z,
                source.TiltXDegrees,
                source.TiltYDegrees,
                source.TiltZDegrees,
                source.Parameters));
            Assert.True(application.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);

            using var manager = new PanelManager(application, new AppSettings());
            manager.ShowViewer(OpticSceneViewMode.ThreeDimensional);

            var afterOpen = await WaitForFreshLayoutSessionAsync(application, session.Id);
            Assert.NotEqual(session.RayDatabasePath, afterOpen.RayDatabasePath);
            Assert.True(File.Exists(afterOpen.RayDatabasePath));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ManufacturingDocumentsCreateTheirExpectedPanels()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            var factory = new WorkspaceDockFactory(application, new AppSettings());
            var layout = factory.CreateLayout();
            factory.InitLayout(layout);

            var manufacturability = factory.OpenDocument(new WorkspaceDocumentDescriptor(
                "document:manufacturability",
                WorkspaceDocumentTypes.Manufacturability,
                "可加工性评估"));
            var drawing = factory.OpenDocument(new WorkspaceDocumentDescriptor(
                "document:optical-drawing",
                WorkspaceDocumentTypes.OpticalDrawing,
                "光学制图"));

            Assert.IsType<ManufacturabilityPanel>(manufacturability.Context);
            Assert.IsType<OpticalDrawingPanel>(drawing.Context);
            factory.DisposeContent();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OpticalDrawingEntryReusesOneEditorAndItsSelectedStandard()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            using var manager = new PanelManager(application, new AppSettings());

            manager.ShowOpticalDrawing();
            var document = Assert.Single(manager.Factory.OpenDocuments(), item => item.Context is OpticalDrawingPanel);
            var panel = Assert.IsType<OpticalDrawingPanel>(document.Context);
            var picker = (ComboBox)typeof(OpticalDrawingPanel).GetField("_standardPicker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
            picker.SelectedIndex = 1;
            manager.ShowOpticalDrawing();

            Assert.Same(document, Assert.Single(manager.Factory.OpenDocuments(), item => item.Context is OpticalDrawingPanel));
            Assert.Equal("document:optical-drawing", document.Id);
            Assert.Equal("光学制图", document.Title);
            Assert.Equal(OpticalDrawingStandard.GbT13323_1991, panel.DrawingStandard);
            Assert.Equal(nameof(OpticalDrawingStandard.GbT13323_1991), manager.Factory.Descriptor(document.Id)!.Settings!["standard"]);
            Assert.Equal(nameof(OpticalDrawingStandard.GbT13323_1991),
                manager.Factory.SnapshotDescriptors().Single(item => item.Id == document.Id).Settings!["standard"]);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("GbT13323_2009")]
    [InlineData("GB/T 13323—2009")]
    [InlineData("GB/T 13323-2009")]
    [InlineData("GbT13323")]
    [InlineData("2")]
    public async Task RemovedDrawingStandardRestoresAsIsoAndPreservesOtherSettings(string savedStandard)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var application = WorkbenchApplication.Create("cooke");
            using var manager = new PanelManager(application, new AppSettings());
            var saved = new WorkspaceDocumentDescriptor(
                "document:optical-drawing-gb",
                WorkspaceDocumentTypes.OpticalDrawing,
                "光学制图 · GB/T 13323—2009",
                Settings: new Dictionary<string, string>
                {
                    ["standard"] = savedStandard,
                    ["custom-setting"] = "retained"
                });

            // Exercise the saved-layout path as well as opening the page directly.
            manager.Factory.RegisterDescriptors(new[] { saved });
            var restored = manager.Factory.OpenDocument(saved);
            var descriptor = manager.Factory.SnapshotDescriptors().Single(item => item.Id == saved.Id);
            var panel = Assert.IsType<OpticalDrawingPanel>(restored.Context);

            Assert.Equal("光学制图", restored.Title);
            Assert.Equal(nameof(OpticalDrawingStandard.Iso10110), descriptor.Settings!["standard"]);
            Assert.Equal("retained", descriptor.Settings["custom-setting"]);
            Assert.Equal(OpticalDrawingStandard.Iso10110, panel.DrawingStandard);
            Assert.Equal(savedStandard, saved.Settings!["standard"]);
        }, CancellationToken.None);
    }

    [Fact]
    public Task DockLayoutSerializesAndRestoresStableDocumentIds() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        var settings = new AppSettings();
        var factory = new WorkspaceDockFactory(application, settings);
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        var viewer = factory.OpenDocument(new WorkspaceDocumentDescriptor(
            "document:viewer-2d",
            WorkspaceDocumentTypes.Viewer2D,
            "二维视图"));
        var previousOwner = Assert.IsAssignableFrom<IDock>(viewer.Owner);
        Assert.True(previousOwner.VisibleDockables!.Remove(viewer));
        viewer.Owner = layout;
        layout.HiddenDockables = factory.CreateList<IDockable>(viewer);
        var serializer = new WorkspaceDockLayoutSerializer();

        var json = serializer.Serialize(layout);
        var restored = serializer.Deserialize(json);

        Assert.NotNull(restored);
        factory.RegisterDescriptors(new[]
        {
            new WorkspaceDocumentDescriptor(
                WorkspaceDockFactory.LensDocumentId,
                WorkspaceDocumentTypes.LensEditor,
                "镜头数据"),
            new WorkspaceDocumentDescriptor(
                "document:viewer-2d",
                WorkspaceDocumentTypes.Viewer2D,
                "二维视图")
        });
        factory.InitLayout(restored!);
        Assert.Contains(restored!.HiddenDockables!, document => document.Id == "document:viewer-2d");
        Assert.Contains(factory.OpenDocuments(), document => document.Id == "document:viewer-2d");
        Assert.NotNull(factory.OpenDocuments().Single(document => document.Id == "document:viewer-2d").Context);
        factory.DisposeContent();
    });

    [Fact]
    public Task DockLayoutRoundTripsFloatingWindowWithoutDuplicateDocuments() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        var factory = new WorkspaceDockFactory(application, new AppSettings());
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        var viewer = factory.OpenDocument(new WorkspaceDocumentDescriptor(
            "document:viewer-3d",
            WorkspaceDocumentTypes.Viewer3D,
            "三维视图"));
        var previousOwner = Assert.IsAssignableFrom<IDock>(viewer.Owner);
        Assert.True(previousOwner.VisibleDockables!.Remove(viewer));

        var floatingDock = new DocumentDock
        {
            Id = "floating:documents",
            VisibleDockables = factory.CreateList<IDockable>(viewer),
            ActiveDockable = viewer
        };
        viewer.Owner = floatingDock;
        var floatingRoot = new RootDock
        {
            Id = "floating:root",
            VisibleDockables = factory.CreateList<IDockable>(floatingDock),
            ActiveDockable = floatingDock
        };
        var window = new DockWindow
        {
            X = 120,
            Y = 80,
            Width = 900,
            Height = 640,
            Layout = floatingRoot
        };
        floatingRoot.Window = window;
        layout.Windows = factory.CreateList<IDockWindow>(window);
        var serializer = new WorkspaceDockLayoutSerializer();

        var restored = serializer.Deserialize(serializer.Serialize(layout));

        Assert.NotNull(restored);
        var restoredWindow = Assert.Single(restored!.Windows!);
        Assert.Equal(120, restoredWindow.X);
        Assert.Equal(80, restoredWindow.Y);
        Assert.Equal(900, restoredWindow.Width);
        Assert.Equal(640, restoredWindow.Height);
        Assert.Same(restoredWindow, restoredWindow.Layout!.Window);
        Assert.Single(
            WorkspaceDockFactory.EnumerateDockables(restored),
            document => document.Id == "document:viewer-3d");
        factory.DisposeContent();
    });

    [Fact]
    public Task DockLayoutSerializationFiltersEmptyFloatingHosts() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        var factory = new WorkspaceDockFactory(application, new AppSettings());
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        layout.Windows = factory.CreateList<IDockWindow>(
            new DockWindow(),
            new DockWindow
            {
                Layout = new RootDock
                {
                    VisibleDockables = factory.CreateList<IDockable>(new DocumentDock())
                }
            });
        var serializer = new WorkspaceDockLayoutSerializer();

        var restored = serializer.Deserialize(serializer.Serialize(layout));

        Assert.NotNull(restored);
        Assert.Empty(restored!.Windows!);
        factory.DisposeContent();
    });

    [Fact]
    public void DockLayoutDeserializationFiltersLegacyEmptyFloatingHosts()
    {
        var layout = new RootDock
        {
            Windows = new List<IDockWindow>
            {
                new DockWindow
                {
                    Layout = new RootDock
                    {
                        VisibleDockables = new List<IDockable> { new DocumentDock() }
                    }
                }
            }
        };
        var rawSerializer = new Dock.Serializer.SystemTextJson.DockSerializer();
        var serializer = new WorkspaceDockLayoutSerializer();

        var restored = serializer.Deserialize(rawSerializer.Serialize(layout));

        Assert.NotNull(restored);
        Assert.Empty(restored!.Windows!);
    }

    [Fact]
    public Task DockLayoutSerializationPrunesRepeatedAndCyclicStructuralReferences() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        var factory = new WorkspaceDockFactory(application, new AppSettings());
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        var toolDock = Assert.IsType<ToolDock>(
            WorkspaceDockFactory.EnumerateDockables(layout)
                .Single(dockable => dockable.Id == WorkspaceDockFactory.ToolDockId));
        var lens = factory.OpenDocuments().Single(document => document.Id == WorkspaceDockFactory.LensDocumentId);
        var documentDock = Assert.IsAssignableFrom<IDock>(lens.Owner);
        toolDock.VisibleDockables!.Add(toolDock);
        documentDock.VisibleDockables!.Add(lens);
        var serializer = new WorkspaceDockLayoutSerializer();

        var restored = serializer.Deserialize(serializer.Serialize(layout));

        Assert.NotNull(restored);
        Assert.Single(
            WorkspaceDockFactory.EnumerateDockables(restored),
            dockable => dockable.Id == WorkspaceDockFactory.ToolDockId);
        Assert.Single(
            WorkspaceDockFactory.EnumerateDockables(restored),
            dockable => dockable.Id == WorkspaceDockFactory.LensDocumentId);
        var restoredToolDock = Assert.IsType<ToolDock>(
            WorkspaceDockFactory.EnumerateDockables(restored)
                .Single(dockable => dockable.Id == WorkspaceDockFactory.ToolDockId));
        Assert.DoesNotContain(restoredToolDock, restoredToolDock.VisibleDockables!);
        factory.DisposeContent();
    });

    [Fact]
    public Task ActiveDocumentLockCommandTogglesOneState() => WithUi(() =>
    {
        using var application = WorkbenchApplication.Create("cooke");
        using var manager = new PanelManager(application, new AppSettings());
        var viewer = manager.Factory.OpenDocument(new WorkspaceDocumentDescriptor(
            "document:viewer-2d",
            WorkspaceDocumentTypes.Viewer2D,
            "二维视图"));
        manager.Factory.SetActiveDockable(viewer);

        manager.ToggleActiveDocumentLocked();
        Assert.True(manager.Factory.Descriptor(viewer.Id)!.IsLocked);

        manager.ToggleActiveDocumentLocked();
        Assert.False(manager.Factory.Descriptor(viewer.Id)!.IsLocked);
    });

    private static void UseTestHostWindows(WorkspaceDockFactory factory)
    {
        factory.HostWindowLocator = new Dictionary<string, Func<IHostWindow?>>
        {
            [nameof(IDockWindow)] = () => new TestHostWindow()
        };
    }

    private static async Task<NonSequentialTraceSessionDto> WaitForFreshLayoutSessionAsync(
        WorkbenchApplication application,
        Guid? differentFrom = null)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var current = application.NonSequentialAnalysis.GetCurrentLayoutSession();
            if (current is { IsStale: false }
                && (differentFrom is not Guid id || current.Id != id))
            {
                return current;
            }

            await Task.Delay(50);
        }

        var final = application.NonSequentialAnalysis.GetCurrentLayoutSession();
        Assert.NotNull(final);
        Assert.False(final!.IsStale);
        if (differentFrom is Guid expectedDifferent)
        {
            Assert.NotEqual(expectedDifferent, final.Id);
        }

        return final;
    }

    private sealed class TestHostWindow : IHostWindow
    {
        public IHostWindowState HostWindowState => null!;

        public bool IsTracked { get; set; }

        public IDockWindow? Window { get; set; }

        public void Present(bool isDialog)
        {
        }

        public void Exit()
        {
        }

        public void SetPosition(double x, double y)
        {
        }

        public void GetPosition(out double x, out double y)
        {
            x = 0;
            y = 0;
        }

        public void SetSize(double width, double height)
        {
        }

        public void GetSize(out double width, out double height)
        {
            width = 0;
            height = 0;
        }

        public void SetWindowState(DockWindowState windowState)
        {
        }

        public DockWindowState GetWindowState() => DockWindowState.Normal;

        public void SetTitle(string? title)
        {
        }

        public void SetLayout(IDock layout)
        {
        }

        public void SetActive()
        {
        }
    }

}
