using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialHandleTests
{
    [Theory]
    [InlineData(OpticSceneVisualStyle.OpticalLayout)]
    [InlineData(OpticSceneVisualStyle.SolidModel)]
    public async Task DraggingSelectedBodyUsesActiveToolAndBackgroundOnlyNavigates(OpticSceneVisualStyle style)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var service = app.NonSequential;
            var box = service.AddObject(NonSequentialObjectKind.Box);
            using var panel = new NonSequentialObjectEditorPanel(service, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1320, Height = 820, Content = panel };
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task Refresh() { Tick(); await panel.SceneRefresh; Tick(); }
            try
            {
                window.Show(); await Refresh();
                panel.ShowModel(style); panel.SelectObjects([box]); await Refresh();
                var model = panel.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                model.SetViewPreset(OpticSceneViewPreset.Front); Tick();
                Point InWindow(Point p) => model.TranslatePoint(p, window)!.Value;
                void Tool(string name)
                {
                    var button = panel.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "nsc-handle-" + name);
                    var p = button.TranslatePoint(new Point(12, 12), window)!.Value;
                    window.MouseMove(p); window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Tick();
                    Assert.True(button.IsChecked);
                }
                var delta = new Vector(32, -18);
                void Drag(Point from, bool edit, bool cancel = false)
                {
                    var start = InWindow(from);
                    var revision = app.Events.Revision;
                    if (edit) Assert.Null(model.HandleAt(from));
                    window.MouseMove(start); window.MouseDown(start, MouseButton.Left);
                    window.MouseMove(start + delta); Tick();
                    Assert.Equal(edit, model.DraggingHandle);
                    Assert.Equal(revision, app.Events.Revision);
                    if (cancel)
                    {
                        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                        window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Tick();
                    }
                    window.MouseUp(start + delta, MouseButton.Left); Tick();
                    Assert.Equal(revision + (edit && !cancel ? 1 : 0), app.Events.Revision);
                }

                var original = service.GetDesignSceneIdentity();
                var origin = service.GetWorldOrigin(box);
                var basis = service.GetWorldBasis(box);
                Tool("move");
                var center = model.Handles[0].Center;
                var background = new Point(15, model.Bounds.Height - 35);
                Drag(background, false);
                Assert.Equal(OpticSceneViewPreset.Front, model.ActiveViewPreset);
                Assert.InRange(((Vector)(model.Handles[0].Center - center) - delta).Length, 0, .01);
                window.MouseWheel(InWindow(model.Handles[0].Center), new Vector(0, 2)); Tick();
                center = model.Handles[0].Center;
                var body = center + new Vector(33, 33);
                Drag(body, true, cancel: true);
                Assert.Equal(original, service.GetDesignSceneIdentity());
                Drag(body, true); await Refresh();
                Assert.Equal(OpticSceneViewPreset.Front, model.ActiveViewPreset);
                Assert.Equal(basis, service.GetWorldBasis(box));
                Assert.NotEqual(origin, service.GetWorldOrigin(box));
                Assert.Equal(origin.X, service.GetWorldOrigin(box).X, 8);
                Assert.InRange(((Vector)(model.Handles[0].Center - center) - delta).Length, 0, .01);
                Assert.True(app.Documents.Undo()); await Refresh();
                Assert.Equal(original, service.GetDesignSceneIdentity());

                Tool("rotate");
                Drag(model.Handles[0].Center + new Vector(33, 33), true); await Refresh();
                Assert.Equal(OpticSceneViewPreset.Front, model.ActiveViewPreset);
                Assert.Equal(origin, service.GetWorldOrigin(box));
                Assert.NotEqual(basis, service.GetWorldBasis(box));
                Assert.True(app.Documents.Undo()); await Refresh();
                Drag(background, false);
                Assert.Null(model.ActiveViewPreset);
                Assert.Equal(original, service.GetDesignSceneIdentity());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN", 1300, 1)]
    [InlineData("Dark", "en-US", 1050, 1.5)]
    [InlineData("Pixel", "ja-JP", 850, 2)]
    [InlineData("Isekai", "zh-CN", 1410, 1)]
    [InlineData("Lumen", "en-US", 1280, 1)]
    public async Task DraggingAnAxisOrRingPreviewsBeforeOneCommitAndKeepsCamera(string theme, string language, int width, double scale)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var service = app.NonSequential;
            var lens = service.AddObject(NonSequentialObjectKind.StandardLens);
            var part = service.AddObject(NonSequentialObjectKind.Box);
            var child = service.AddObject(NonSequentialObjectKind.DetectorRectangle);
            var reference = service.AddObject(NonSequentialObjectKind.Sphere);
            void Set(Guid id, double x, double z, Guid? parent = null, double tilt = 0)
            {
                var row = service.GetDocument().Objects.Single(o => o.Id == id);
                service.UpdateObject(NonSequentialOrganizationTests.Update(row) with
                { X = x, Y = 0, Z = z, ReferenceObjectId = parent, TiltZDegrees = tilt });
            }
            Set(lens, 0, 0, tilt: 90);
            Set(part, 10, 8);
            Set(child, 0, 20, lens);
            Set(reference, -12, -18);
            using var panel = new NonSequentialObjectEditorPanel(service, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = width, Height = 820, Content = panel };
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task WaitForScene() { Tick(); await panel.SceneRefresh; Tick(); }
            Point InWindow(Control c, Point p) => c.TranslatePoint(p, window)!.Value;
            ToggleButton Button(string name) => panel.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "nsc-" + name);
            void Click(string name)
            {
                var button = Button(name);
                var p = InWindow(button, new(button.Bounds.Width / 2, button.Bounds.Height / 2));
                window.MouseMove(p); window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Tick();
                Assert.True(button.IsChecked, name);
            }
            void Near(Vector3D expected, Guid id) => Assert.InRange((expected - service.GetWorldOrigin(id)).Length, 0, 1e-6);
            try
            {
                window.Show(); window.SetRenderScaling(scale); await WaitForScene();
                var model = panel.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                void Start(Point p)
                {
                    var point = InWindow(model, p);
                    window.MouseMove(point); window.MouseDown(point, MouseButton.Left); Tick();
                    Assert.True(model.DraggingHandle);
                }
                void Move(Point p) { window.MouseMove(InWindow(model, p)); Tick(); }
                void Release(Point p) { window.MouseUp(InWindow(model, p), MouseButton.Left); Tick(); }
                void Capture(string name) => NonSequentialWorkspacePresentationTests.Capture(panel, "handles-" + theme + "-" + name);

                panel.SelectObjects([lens, part]); Tick();
                var before = service.GetDesignSceneIdentity();
                var revision = app.Events.Revision;
                Assert.Empty(model.Handles);
                Click("handle-move");
                Assert.Equal(3, model.Handles.Count);
                Capture("move");
                var axis = model.Handles[0];
                var start = axis.Path[^1];
                var delta = axis.PixelsPerMm * 3;
                Start(start); Move(start + delta / 2); Move(start + delta);
                Assert.Equal(revision, app.Events.Revision);
                Assert.Equal(before, service.GetDesignSceneIdentity());
                Assert.InRange(((Vector)(model.Handles[0].Center - axis.Center) - delta).Length, 0, 1e-5);
                Capture("drag");
                Release(start + delta); await WaitForScene();
                Assert.Equal(revision + 1, app.Events.Revision);
                Assert.False(model.DraggingHandle);
                Assert.Null(model.PendingHandleRevision);
                Assert.InRange(((Vector)(model.Handles[0].Center - axis.Center) - delta).Length, 0, 1e-5);
                Near(new(3, 0, 0), lens); Near(new(13, 0, 8), part);
                Near(new(3, 0, 20), child); Near(new(-12, 0, -18), reference);
                Assert.True(app.Documents.Undo()); await WaitForScene();
                Assert.Equal(before, service.GetDesignSceneIdentity());
                Assert.True(app.Documents.Redo()); await WaitForScene(); Near(new(3, 0, 0), lens);
                Assert.True(app.Documents.Undo()); await WaitForScene();

                Click("handle-rotate");
                Assert.False(Button("handle-move").IsChecked);
                var ring = model.Handles[2];
                var angle = Enumerable.Range(0, 24).Select(i => (i + 0.5) * Math.PI / 12)
                    .First(a => model.HandleAt(ring.RingPoint(a))?.Index == 2);
                var end = ring.RingPoint(angle + Math.PI / 2);
                Capture("rotate");
                Start(ring.RingPoint(angle)); Move(ring.RingPoint(angle + 0.5)); Move(end);
                Assert.Equal(before, service.GetDesignSceneIdentity());
                Capture("turn");
                Release(end); await WaitForScene();
                Near(new(0, 0, 0), lens); Near(new(0, 10, 8), part);
                Near(new(0, 0, 20), child); Near(new(-12, 0, -18), reference);
                Assert.True(app.Documents.Undo()); await WaitForScene();
                Assert.Equal(before, service.GetDesignSceneIdentity());

                Click("handle-move"); Click("handle-local");
                axis = model.Handles[0];
                start = axis.Path[^1];
                end = start + axis.PixelsPerMm * 2;
                Start(start); Move(end); Release(end); await WaitForScene();
                Near(new(0, 2, 0), lens); Near(new(10, 2, 8), part);
                Assert.True(app.Documents.Undo()); await WaitForScene();

                model.SetViewPreset(OpticSceneViewPreset.Front); Tick();
                axis = model.Handles[1];
                Assert.True(axis.EndOn);
                start = axis.Center;
                end = start + axis.PixelsPerMm * 2;
                Start(start); Move(end);
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Tick();
                Assert.False(model.DraggingHandle);
                Release(end);
                Assert.Equal(before, service.GetDesignSceneIdentity());
                Start(start); Move(end); Release(end); await WaitForScene();
                Near(new(-2, 0, 0), lens);
                Assert.True(app.Documents.Undo()); await WaitForScene();

                Click("pan-view");
                Assert.Empty(model.Handles);
                Click("handle-rotate"); Assert.False(Button("pan-view").IsChecked);
                var edge = model.Handles.First(h => h.Tangent != default);
                Start(edge.Label); Move(edge.Label + edge.Tangent * .4);
                panel.SelectObjects([reference]); Tick();
                Assert.False(model.DraggingHandle);
                Release(edge.Label + edge.Tangent * .4);
                Assert.Equal(before, service.GetDesignSceneIdentity());
                panel.ShowObjectTable(true); Tick(); Assert.Empty(model.Handles);
            }
            finally
            {
                window.Close(); UiLocalization.Apply(previous);
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DraggingInALiveLayoutRebuildsRaysOnlyOnRelease()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var service = app.NonSequential;
            var path = Environment.GetEnvironmentVariable("OPTICAL_NSC_INSPECT_PROJECT");
            if (!string.IsNullOrWhiteSpace(path)) await app.Documents.OpenAsync(path);
            else
            {
                var source = service.AddObject(NonSequentialObjectKind.SourceEllipse);
                service.AddObject(NonSequentialObjectKind.StandardLens);
                var detector = service.AddObject(NonSequentialObjectKind.DetectorRectangle);
                foreach (var item in service.GetDocument().Objects)
                    service.UpdateObject(NonSequentialOrganizationTests.Update(item) with
                    { Z = item.Id == source ? -25 : item.Id == detector ? 35 : 0 });
            }
            var lens = service.GetDocument().Objects.First(o => o.Kind == NonSequentialObjectKind.StandardLens).Id;
            var before = service.GetDesignSceneIdentity();
            using var panel = new NonSequentialObjectEditorPanel(service, app.Events, app.Visualization,
                app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1510, Height = 900, Content = panel };
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            void Click(string mode)
            {
                var button = panel.GetVisualDescendants().OfType<ToggleButton>().Single(c => c.Name == "nsc-handle-" + mode);
                var p = button.TranslatePoint(new Point(12, 10), window)!.Value;
                window.MouseMove(p); window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Tick();
                Assert.True(button.IsChecked);
                NonSequentialWorkspacePresentationTests.Capture(panel, (string.IsNullOrWhiteSpace(path) ? "sample-" : "project-") + "handles-" + mode);
            }
            try
            {
                window.Show(); Tick(); await panel.SceneRefresh; Tick();
                var model = panel.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                panel.SelectObjects([lens]); Tick();
                var session = app.NonSequentialAnalysis.GetCurrentLayoutSession()!;
                Assert.False(session.IsStale);
                Assert.NotEmpty(model.Scene!.ThreeDimensional!.Rays);
                var original = service.GetWorldOrigin(lens);
                Click("rotate"); Click("move");
                var originalY = model.Handles[1];
                window.MouseWheel(model.TranslatePoint(originalY.Center, window)!.Value, new Vector(0, 5)); Tick();
                var y = model.Handles[1];
                Assert.True(y.PixelsPerMm.Length > originalY.PixelsPerMm.Length * 1.8);
                Assert.Equal(((Vector)(originalY.Label - originalY.Center)).Length, ((Vector)(y.Label - y.Center)).Length, 7);
                NonSequentialWorkspacePresentationTests.Capture(panel, (string.IsNullOrWhiteSpace(path) ? "sample-" : "project-") + "handles-zoom");
                var start = model.TranslatePoint(y.Path[^1], window)!.Value;
                var end = start + y.PixelsPerMm * 2;
                window.MouseMove(start); window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end); Tick();
                Assert.True(model.DraggingHandle);
                Assert.Equal(before, service.GetDesignSceneIdentity());
                Assert.Equal(session.Id, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
                window.MouseUp(end, MouseButton.Left); Tick(); await panel.SceneRefresh; Tick();
                Assert.InRange((service.GetWorldOrigin(lens) - original - new Vector3D(0, 2, 0)).Length, 0, 1e-6);
                Assert.Null(model.PendingHandleRevision);
                Assert.NotEqual(session.Id, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
                Assert.NotEmpty(model.Scene!.ThreeDimensional!.Rays);
                Assert.True(app.Documents.Undo()); Tick(); await panel.SceneRefresh; Tick();
                Assert.Equal(before, service.GetDesignSceneIdentity());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
