using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialViewportNavigationTests
{
    [Theory]
    [InlineData("Light", "zh-CN", 1540, 1)]
    [InlineData("Pixel", "zh-CN", 1140, 1)]
    [InlineData("Dark", "ja-JP", 1090, 1.5)]
    [InlineData("Lumen", "en-US", 1350, 1)]
    [InlineData("Isekai", "en-US", 860, 2)]
    public async Task PanAndResetUseTheVisibleModelWithoutChangingTheScene(string theme, string language, int width, double scale)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var lens = app.NonSequential.AddObject(NonSequentialObjectKind.StandardLens);
            app.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
            var source = app.NonSequential.GetDocument().Objects.Last();
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(source) with { Z = -18 });
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = width, Height = 900, Content = panel };
            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            T Find<T>(string name) where T : Control => panel.GetVisualDescendants().OfType<T>().Single(v => v.Name == name);
            void Drag(Point a, Vector delta, MouseButton button, RawInputModifiers modifiers = RawInputModifiers.None)
            {
                window.MouseMove(a, modifiers);
                window.MouseDown(a, button, modifiers);
                window.MouseMove(a + delta, modifiers);
                window.MouseUp(a + delta, button, modifiers);
                Tick();
            }
            void Click(Control control) => Drag(control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value, default, MouseButton.Left);
            try
            {
                window.Show(); window.SetRenderScaling(scale); Tick(); await panel.SceneRefresh; Tick();
                var model = Find<OpticSceneControl>("nsc-model");
                var pan = Find<ToggleButton>("nsc-pan-view");
                var reset = Find<Button>("nsc-reset-view");
                Assert.Equal(UiLocalization.Text("平移"), AutomationProperties.GetName(pan));
                Assert.Equal(UiLocalization.Text("重置视图"), AutomationProperties.GetName(reset));
                var origin = model.TranslatePoint(default, window)!.Value;
                foreach (var name in new[] { "nsc-model-tab", "nsc-solid-tab", "nsc-table-tab", "nsc-pan-view", "nsc-reset-view", "nsc-view-settings" })
                {
                    var button = Find<Button>(name);
                    var p = button.TranslatePoint(default, window)!.Value;
                    Assert.InRange(p.X, origin.X - 1, origin.X + model.Bounds.Width - button.Bounds.Width + 1);
                    Assert.True(p.Y + button.Bounds.Height <= origin.Y + 1);
                }
                var initial = Assert.IsType<Rect>(model.ObjectPickingBounds);
                var center = origin + new Vector(model.Bounds.Width / 2, model.Bounds.Height / 2);
                var revision = app.Events.Revision;
                var session = app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id;
                var scene = model.Scene;
                panel.SelectObjects([lens]); Tick();
                Drag(center, new Vector(50, 12), MouseButton.Left);
                Assert.Null(model.ActiveViewPreset);
                window.MouseWheel(center, new Vector(0, 3)); Tick();
                var zoomed = model.ObjectPickingBounds!.Value;
                var solid = Find<ToggleButton>("nsc-solid-tab");
                var layout = Find<ToggleButton>("nsc-model-tab");
                Click(solid);
                Assert.True(solid.IsChecked);
                Assert.False(layout.IsChecked);
                Assert.Equal(OpticSceneVisualStyle.SolidModel, model.VisualStyle);
                Assert.Equal(OpticSceneRenderMode.Solid, model.RenderMode);
                Assert.Equal(zoomed, model.ObjectPickingBounds);
                Assert.Same(scene, model.Scene);
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                var settings = Find<Button>("nsc-view-settings");
                var menu = Assert.IsType<Flyout>(settings.Flyout);
                menu.ShowAt(settings); Tick();
                var controls = Assert.IsType<Grid>(menu.Content).GetVisualDescendants().ToArray();
                var cut = controls.OfType<CheckBox>().Single(c => c.Name == "nsc-cutaway");
                var shading = controls.OfType<ComboBox>().Single(c => c.Name == "nsc-render-mode");
                Assert.True(cut.IsEffectivelyVisible);
                cut.IsChecked = true;
                shading.SelectedIndex = 2;
                Assert.True(model.CutawayEnabled);
                Assert.Equal(OpticSceneRenderMode.Wireframe, model.RenderMode);
                menu.Hide(); Tick();
                Click(layout);
                Assert.Equal(OpticSceneVisualStyle.OpticalLayout, model.VisualStyle);
                Assert.Equal(OpticSceneRenderMode.Transparent, model.RenderMode);
                Assert.False(model.CutawayEnabled);
                Assert.False(cut.IsVisible);
                Click(Find<ToggleButton>("nsc-table-tab"));
                Click(solid);
                Assert.True(model.CutawayEnabled);
                Assert.Equal(OpticSceneRenderMode.Wireframe, model.RenderMode);
                Click(layout);
                Assert.Same(scene, model.Scene);
                Assert.Equal(zoomed, model.ObjectPickingBounds);
                Assert.Equal(session, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
                Click(pan); Assert.True(pan.IsChecked);
                Drag(center, new Vector(model.Bounds.Width * 2, 15), MouseButton.Left);
                Assert.True(model.ObjectPickingBounds!.Value.Left > model.Bounds.Width);
                Assert.Equal(zoomed.Width, model.ObjectPickingBounds.Value.Width, 2);
                Click(reset);
                Assert.Equal(OpticSceneViewPreset.Isometric, model.ActiveViewPreset);
                Assert.Equal(initial, model.ObjectPickingBounds);
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                Click(pan); Assert.False(pan.IsChecked);
                foreach (var b in new[] { MouseButton.Middle, MouseButton.Right, MouseButton.Left })
                {
                    Drag(center, new Vector(24, -18), b, b == MouseButton.Left ? RawInputModifiers.Shift : RawInputModifiers.None);
                    var moved = model.ObjectPickingBounds!.Value;
                    Assert.Equal(initial.Left + 24, moved.Left, 2);
                    Assert.Equal(initial.Top - 18, moved.Top, 2);
                    Assert.Equal(OpticSceneViewPreset.Isometric, model.ActiveViewPreset);
                    Click(reset); Assert.Equal(initial, model.ObjectPickingBounds);
                    Assert.False(panel.ObjectMenu.IsOpen);
                }
                panel.SelectObjects([]); Tick();
                var number = app.NonSequential.GetDocument().Objects.Single(o => o.Id == lens).ObjectNumber;
                var pick = model.ObjectPickPoint(number)!.Value;
                var cursor = model.TranslatePoint(pick, window)!.Value;
                window.MouseMove(cursor);
                window.MouseWheel(cursor, new Vector(0, 30)); Tick();
                var enlarged = model.ObjectPickingBounds!.Value.Width / initial.Width;
                Assert.Equal(Math.Pow(1.15, 30), enlarged, 3);
                Assert.Equal(number, model.PickObjectAt(pick));
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                Assert.True(model.Focus());
                window.KeyPress(Key.Add, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(Key.Add, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.Equal(enlarged * 1.25, model.ObjectPickingBounds!.Value.Width / initial.Width, 3);
                Click(reset); Assert.Equal(initial, model.ObjectPickingBounds);
                panel.SelectObjects([]); Tick();
                Drag(model.TranslatePoint(pick, window)!.Value, default, MouseButton.Left);
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                Assert.Empty(window.OwnedWindows);
                panel.SelectObjects([]); Tick();
                Drag(model.TranslatePoint(pick, window)!.Value, default, MouseButton.Right);
                Assert.True(panel.ObjectMenu.IsOpen);
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                foreach (var command in new[] { "move", "rotate", "align", "edit-placement" })
                    Assert.Contains(panel.ObjectMenu.Items.OfType<MenuItem>(), i => i.Name == "nsc-" + command);
                var properties = panel.ObjectMenu.Items.OfType<MenuItem>().Single(c => c.Name == "nsc-edit-properties");
                properties.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                panel.ObjectMenu.Close(); Tick();
                var floating = Assert.Single(window.OwnedWindows);
                Assert.Contains(floating.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "nsc-object-kind");
                floating.Close(); Tick();
                Assert.Same(scene, model.Scene);
                Assert.Equal(revision, app.Events.Revision);
                Assert.Equal(session, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_NAV_CAPTURE") is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder);
                    using var image = new RenderTargetBitmap(new PixelSize((int)(window.Bounds.Width * scale), (int)(window.Bounds.Height * scale)), new Vector(96 * scale, 96 * scale));
                    image.Render(window);
                    image.Save(Path.Combine(folder, theme + ".png"), PngBitmapEncoderOptions.Default);
                }
                Drag(model.TranslatePoint(pick, window)!.Value, default, MouseButton.Right);
                Assert.True(panel.ObjectMenu.IsOpen);
                var placement = panel.ObjectMenu.Items.OfType<MenuItem>().Single(c => c.Name == "nsc-edit-placement");
                placement.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                panel.ObjectMenu.Close(); Tick();
                var table = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                Assert.True(table.IsEffectivelyVisible);
                Assert.Same(table.Columns[4], table.CurrentColumn);
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                Assert.Equal(revision, app.Events.Revision);
            }
            finally
            {
                window.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(previous);
            }
        }, CancellationToken.None);
    }
}
