using Avalonia.Controls;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm.Controls;
using OpticalSystemDesign.App.Laboratories.CoatingDesign;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using static OpticalSystemDesign.Tests.WindowBindingChecks;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class DockCapabilityBindingTests
{
    [Fact]
    public void EmptyPoliciesInheritAndExistingOverridesSurviveInitialization()
    {
        var root = new RootDock { RootDockCapabilityPolicy = new DockCapabilityPolicy { CanDrag = false } };
        var group = new DocumentDock { Owner = root };
        var page = new Document { Owner = group, CanDrag = true, CanClose = false };
        var capabilities = Enum.GetValues<DockCapability>();
        var before = capabilities.Select(c => DockCapabilityResolver.Evaluate(page, c).EffectiveValue).ToArray();
        DockCapabilityBindings.Initialize(root);
        DockCapabilityBindings.Initialize(group);
        DockCapabilityBindings.Initialize(page);
        Assert.NotNull(group.DockCapabilityPolicy);
        Assert.False(page.DockCapabilityOverrides!.HasAnyOverride);
        Assert.Equal(before, capabilities.Select(c => DockCapabilityResolver.Evaluate(page, c).EffectiveValue));
        Assert.False(DockCapabilityResolver.Evaluate(page, DockCapability.Drag).EffectiveValue);

        var policy = group.DockCapabilityPolicy = new DockCapabilityPolicy { CanDrag = true };
        var overrides = page.DockCapabilityOverrides = new DockCapabilityOverrides { CanClose = true };
        DockCapabilityBindings.Initialize(group);
        DockCapabilityBindings.Initialize(page);
        Assert.Same(policy, group.DockCapabilityPolicy);
        Assert.Same(overrides, page.DockCapabilityOverrides);
        Assert.True(DockCapabilityResolver.Evaluate(page, DockCapability.Drag).EffectiveValue);
        Assert.True(DockCapabilityResolver.Evaluate(page, DockCapability.Close).EffectiveValue);
    }

    [Fact]
    public Task MainWorkspaceBindsCleanlyOnStartupPageChangesRestoreAndClose() => CheckBindings(async window =>
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("cooke");
        using var manager = new PanelManager(app, new AppSettings(), new WorkspaceSessionStore(files.Path("layouts")));
        window.Content = manager.WorkspaceControl;
        window.Show();
        Render(window);
        var factory = manager.Factory;
        var lens = factory.OpenDocuments().Single(d => d.Id == WorkspaceDockFactory.LensDocumentId);
        var viewer = factory.OpenDocuments().Single(d => d.Id == WorkspaceDockFactory.Viewer2DDocumentId);
        Assert.False(DockCapabilityResolver.Evaluate(lens, DockCapability.Close).EffectiveValue);
        Assert.True(DockCapabilityResolver.Evaluate(viewer, DockCapability.Close).EffectiveValue);
        factory.SetActiveDockable(viewer);
        Render(window);
        manager.ShowSolidModel();
        Render(window);
        await manager.SaveLayoutSlotAsync(1);
        manager.TileAllWindows();
        Render(window);
        manager.DockToSinglePane();
        Render(window);
        manager.ResetLayout();
        Render(window);
        await manager.LoadLayoutSlotAsync(1);
        Render(window);
        Assert.Equal(3, factory.OpenDocuments().Count);
        Assert.All(factory.OpenDocuments(), page => Assert.NotNull(page.DockCapabilityOverrides));
        window.Close();
    });

    [Fact]
    public Task FloatingWindowFollowsFocusRenameAndTopmostAcrossRedockAndRestore() => CheckBindings(async window =>
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("cooke");
        using var manager = new PanelManager(app, new AppSettings(), new WorkspaceSessionStore(files.Path("layouts")));
        window.Content = manager.WorkspaceControl;
        window.Show();
        Render(window);
        var page = manager.Factory.OpenDocuments().Single(d => d.Id == WorkspaceDockFactory.Viewer2DDocumentId);
        var title = page.Title;
        manager.Factory.FloatDockable(page);
        Render(window);
        var model = Assert.Single(manager.Layout.Windows!);
        var host = Assert.IsType<HostWindow>(model.Host);
        var root = Assert.IsAssignableFrom<IRootDock>(host.DataContext);
        Assert.True(host.IsVisible);
        Assert.Same(page, root.FocusedDockable);
        Assert.Equal(title, host.Title);
        page.Title = "Renamed";
        model.Topmost = true;
        Render(host);
        Assert.Equal(page.Title, host.Title);
        Assert.True(host.Topmost);
        root.FocusedDockable = null;
        page.Title = title;
        Render(host);
        Assert.Equal(string.Empty, host.Title);
        root.FocusedDockable = page;
        model.Topmost = false;
        Render(host);
        Assert.Equal(title, host.Title);
        Assert.False(host.Topmost);
        await manager.SaveLayoutSlotAsync(1);
        manager.DockAllWindows();
        Render(window);
        Assert.False(host.IsVisible);
        Assert.Same(manager.Factory.PrimaryDocumentDock, page.Owner);
        await manager.LoadLayoutSlotAsync(1);
        Render(window);
        var firstRestore = Assert.IsType<HostWindow>(Assert.Single(manager.Layout.Windows!).Host);
        Assert.True(firstRestore.IsVisible);
        await manager.LoadLayoutSlotAsync(1);
        Render(window);
        Assert.False(firstRestore.IsVisible);
        var restored = Assert.IsType<HostWindow>(Assert.Single(manager.Layout.Windows!).Host);
        Assert.True(restored.IsVisible);
        Assert.NotNull(manager.Factory.Descriptor(page.Id));
        Assert.Equal(title, restored.Title);
        manager.DockAllWindows();
        Render(window);
        Assert.False(restored.IsVisible);
        Assert.Empty(manager.Layout.Windows!);
        window.Close();
    });

    [Fact]
    public Task LastToolCanHidePreviewPinAndFloatWithoutStaleHeaderBindings() => CheckBindings(window =>
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("cooke");
        using var manager = new PanelManager(app, new AppSettings(), new WorkspaceSessionStore(files.Path("layouts")));
        window.Content = manager.WorkspaceControl;
        window.Show();
        Render(window);
        var factory = manager.Factory;
        var tool = WorkspaceDockFactory.EnumerateDockables(manager.Layout).Single(d => d.Id == WorkspaceDockFactory.SystemToolId);
        var group = Assert.IsAssignableFrom<IToolDock>(tool.Owner);
        var header = VisibleHeader(window);
        TogglePin(header);
        Assert.Contains(tool, manager.Layout.LeftPinnedDockables!);
        Assert.Null(group.ActiveDockable);
        Assert.False(header.IsVisible);
        factory.PreviewPinnedDockable(tool);
        Render(window);
        Assert.True(VisibleHeader(window).IsPinned);
        factory.HidePreviewingDockables(manager.Layout);
        Render(window);
        Assert.Null(manager.Layout.PinnedDock);
        Assert.False(header.IsVisible);
        factory.PreviewPinnedDockable(tool);
        Render(window);
        TogglePin(VisibleHeader(window));
        Assert.Same(group, tool.Owner);
        Assert.Same(tool, group.ActiveDockable);
        Assert.False(VisibleHeader(window).IsPinned);
        Assert.Empty(manager.Layout.LeftPinnedDockables!);
        factory.FloatDockable(tool);
        Render(window);
        var host = Assert.IsType<HostWindow>(Assert.Single(manager.Layout.Windows!).Host);
        Render(host);
        Assert.True(VisibleHeader(host).IsFloating);
        manager.ResetLayout();
        Render(window);
        Assert.False(host.IsVisible);
        Assert.False(VisibleHeader(window).IsFloating);
        window.Close();
        return Task.CompletedTask;

        ToolChromeControl VisibleHeader(Window owner)
        {
            var chrome = Assert.Single(owner.GetVisualDescendants().OfType<ToolChromeControl>(), c => c.IsEffectivelyVisible);
            Assert.Equal(tool.Title, chrome.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Name == "PART_Title").Text);
            Assert.False(chrome.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "PART_CloseButton").IsVisible);
            return chrome;
        }

        void TogglePin(ToolChromeControl chrome)
        {
            var button = chrome.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "PART_PinButton");
            Assert.True(button.IsEffectivelyVisible);
            Assert.Same(tool, button.CommandParameter);
            Assert.True(button.Command!.CanExecute(tool));
            button.Command.Execute(tool);
            Render(window);
        }
    });

    [Fact]
    public Task CoatingLayoutSwitchRetainsEditorContentWithoutNullBindingPaths() => CheckBindings(window =>
    {
        var editor = new TextBox { Text = "draft" };
        using var workspace = new CoatingDockWorkspace(editor, new TextBlock(), window);
        window.Content = workspace;
        window.Show();
        Render(window);
        var extra = new TextBox { Text = "retained" };
        workspace.Open("extra", "Extra", extra);
        Render(window);
        var snapshot = workspace.CaptureLayout();
        workspace.FloatActive();
        Render(window);
        var host = Assert.IsType<HostWindow>(TopLevel.GetTopLevel(extra));
        Assert.Equal("Extra", host.Title);
        workspace.ApplyLayout(CoatingPaneLayout.Tabs);
        Render(window);
        Assert.False(host.IsVisible);
        Assert.Same(window, TopLevel.GetTopLevel(extra));
        workspace.ApplyLayout(CoatingPaneLayout.Columns, reset: true);
        Render(window);
        Assert.Null(workspace.DockFactory.Pages["extra"].Owner);
        workspace.Open("extra");
        Render(window);
        Assert.Same(extra, workspace.DockFactory.Pages["extra"].Context);
        workspace.RestoreLayout(snapshot);
        Render(window);
        Assert.Same(editor, workspace.DockFactory.Pages[CoatingDockWorkspace.EditorId].Context);
        Assert.Same(extra, workspace.DockFactory.Pages["extra"].Context);
        window.Close();
        return Task.CompletedTask;
    });
}
