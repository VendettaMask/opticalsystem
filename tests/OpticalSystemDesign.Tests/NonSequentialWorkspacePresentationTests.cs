using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialWorkspacePresentationTests
{
    [Fact]
    public async Task PaneHeadersStatusAndDraftActionsFollowTheActiveSelection()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialSceneWorkspaceTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            UiLocalization.Apply(UiLocalization.Chinese);
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization,
                app.NonSequentialAnalysis, app.Documents, openSceneSettings: () => { });
            var window = new Window { Width = 1480, Height = 860, Content = panel };
            T Field<T>(string name) where T : Control => panel.GetVisualDescendants()
                .Concat(window.OwnedWindows.SelectMany(w => w.GetVisualDescendants())).OfType<T>()
                .Single(control => control.Name == "nsc-" + name);
            void Tick()
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var owned in window.OwnedWindows) owned.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            void Click(string name) { Field<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
            Rect Bounds(Control control) => new(control.TranslatePoint(default, TopLevel.GetTopLevel(control)!)!.Value, control.Bounds.Size);
            void RightClick(Control control, Point point)
            {
                var p = control.TranslatePoint(point, window)!.Value;
                window.MouseMove(p); window.MouseDown(p, MouseButton.Right); window.MouseUp(p, MouseButton.Right); Tick();
            }
            Window Inspect(ContextMenu menu)
            {
                Assert.True(menu.IsOpen);
                ScientificIconTests.CheckPopup(menu, ReferenceEquals(menu, panel.ObjectMenu) ? "table-menu" : "tree-menu");
                var edit = menu.Items.OfType<MenuItem>().Single(i => i.Name == "nsc-edit-properties");
                edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close(); Tick();
                return Assert.Single(window.OwnedWindows);
            }
            try
            {
                window.Show(); Tick(); await panel.SceneRefresh; Tick();
                Assert.Empty(window.OwnedWindows);
                Assert.Null(panel.OpenObjectProperties());
                Assert.False(Field<Button>("delete").IsEnabled);
                Assert.False(Field<Button>("paste").IsEnabled);
                Assert.True(Field<Border>("empty-scene").IsVisible);
                var first = Field<Button>("add-first");
                Assert.Same(Field<Button>("add-menu").Flyout, first.Flyout);
                Capture(panel, "empty");
                first.Flyout!.ShowAt(first); Tick();
                Assert.True(first.Flyout.IsOpen);
                ScientificIconTests.CheckActionFlyout(first, 1, "nsc-add");
                var options = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(first.Flyout).Content);
                var kind = Assert.Single(options.Children.OfType<ComboBox>());
                var choice = kind.GetVisualDescendants().OfType<TextBlock>().First(t => !string.IsNullOrEmpty(t.Text));
                Assert.NotEqual(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(choice.Foreground).Color);
                first.Flyout.Hide(); Tick();
                var addMenu = Field<Button>("add-menu");
                addMenu.Flyout!.ShowAt(addMenu); Tick();
                ScientificIconTests.CheckActionFlyout(addMenu, 1, "nsc-add-toolbar");
                addMenu.Flyout.Hide(); Tick();
                var moreMenu = Field<Button>("more-menu");
                moreMenu.Flyout!.ShowAt(moreMenu); Tick();
                ScientificIconTests.CheckActionFlyout(moreMenu, 5, "nsc-more");
                moreMenu.Flyout.Hide(); Tick();
                panel.ShowObjectTable(true); Tick();
                Assert.False(Field<Border>("empty-scene").IsVisible);
                panel.ShowObjectTable(false); Tick();
                var file = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceFile);
                var lens = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.StandardLens);
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.Box);
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
                Tick(); await panel.SceneRefresh; Tick();
                panel.SelectObjects([file]); Tick();
                Assert.False(Field<Border>("empty-scene").IsVisible);
                var revision = app.Events.Revision;
                Assert.Empty(window.OwnedWindows);
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Control>(), c => c.Name == "nsc-object-inspector");
                var icons = Field<TreeView>("tree").GetVisualDescendants().OfType<LocalIcon>().Where(i => i.Name == "nsc-category-icon").ToArray();
                Assert.Equal(4, icons.Select(i => i.IconName).Distinct().Count());
                Assert.Equal(4, icons.Select(i => Assert.IsAssignableFrom<ISolidColorBrush>(i.Stroke).Color).Distinct().Count());
                foreach (var icon in icons) ScientificIconTests.AssertVisibleInks(icon, icon.IconName);
                Capture(panel, "categories");
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Dark"); Tick();
                Assert.Equal(4, icons.Select(i => Assert.IsAssignableFrom<ISolidColorBrush>(i.Stroke).Color).Distinct().Count());
                foreach (var icon in icons) ScientificIconTests.AssertVisibleInks(icon, icon.IconName);
                Capture(panel, "categories-dark");
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); Tick();
                var header = Bounds(Field<Border>("navigation-header"));
                var other = Bounds(Field<Border>("view-header"));
                Assert.Equal(header.Top, other.Top, 1);
                Assert.Equal(header.Bottom, other.Bottom, 1);
                var model = Bounds(Field<OpticSceneControl>("model"));
                Assert.Equal(header.Bottom, model.Top, 1);
                Assert.InRange(Bounds(Field<Grid>("status")).Top - model.Bottom, 0, 1);
                Assert.Equal(panel.Bounds.Width, model.Right, 1);
                var fileItem = Field<TreeView>("tree").GetVisualDescendants().OfType<TreeViewItem>()
                    .Single(i => AutomationProperties.GetAutomationId(i) == "nsc-node-object-" + file);
                Assert.True(fileItem.Focus()); Tick();
                window.KeyPress(Key.Enter, RawInputModifiers.Alt, PhysicalKey.Enter, null);
                window.KeyRelease(Key.Enter, RawInputModifiers.Alt, PhysicalKey.Enter, null); Tick();
                var fromKeyboard = Assert.Single(window.OwnedWindows);
                panel.SelectPropertyTab("basic"); Tick();
                Assert.True(Field<TextBox>("field-objectName").Focus()); Tick();
                fromKeyboard.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Tick();
                Assert.Empty(window.OwnedWindows);
                panel.SelectObjects([lens]); Tick();
                RightClick(fileItem, new Point(120, 12));
                Assert.Empty(window.OwnedWindows);
                var floating = Inspect(fileItem.ContextMenu!);
                Assert.Equal(file, Assert.Single(panel.SelectedObjectIds));
                Assert.True(floating.CanResize && window.IsEnabled);
                Assert.Equal(model, Bounds(Field<OpticSceneControl>("model")));
                Assert.Same(floating, panel.OpenObjectProperties());
                var original = Field<TextBox>("field-objectName").Text;
                ScientificIconTests.CheckPopup(floating, "properties");
                Capture(floating, "properties");
                Click("copy"); Assert.True(Field<Button>("paste").IsEnabled);
                Field<TextBox>("field-objectName").Text = "draft";
                Field<TextBox>("search").Text = "no match"; Tick();
                Assert.Empty(Field<TreeView>("tree").Items);
                Field<TextBox>("search").Text = ""; Tick();
                Assert.Equal("draft", Field<TextBox>("field-objectName").Text);
                panel.ShowObjectTable(true); Tick();
                Assert.Equal("draft", Field<TextBox>("field-objectName").Text);
                panel.ShowObjectTable(false);
                panel.SelectObjects([lens]); Tick();
                Assert.Equal(lens, Assert.Single(panel.SelectedObjectIds));
                panel.SelectObjects([file]); Tick();
                Field<TextBox>("field-objectName").Text = "another draft";
                Click("revert"); Assert.Equal(original, Field<TextBox>("field-objectName").Text);
                panel.SelectObjects([file, lens]); Tick();
                var selectedItem = Field<TreeView>("tree").GetVisualDescendants().OfType<TreeViewItem>()
                    .Single(i => AutomationProperties.GetAutomationId(i) == "nsc-node-object-" + file);
                RightClick(selectedItem, new Point(120, 12));
                Assert.Same(floating, Inspect(selectedItem.ContextMenu!));
                Assert.Equal(2, panel.SelectedObjectIds.Count);
                Assert.False(Field<Button>("copy").IsEnabled);
                Field<CheckBox>("batch-visible").IsChecked = false;
                Click("revert"); Assert.True(Field<CheckBox>("batch-visible").IsChecked);
                Assert.Equal(revision, app.Events.Revision);
                panel.SelectObjects([lens]); Tick();
                var workspace = Field<Grid>("workspace");
                Assert.Equal(3, workspace.ColumnDefinitions.Count);
                floating.Width = 740;
                window.Width = 940; window.Height = 650; Tick();
                Assert.True(Bounds(Field<OpticSceneControl>("model")).Height > 400);
                Assert.True(Field<Avalonia.Controls.Primitives.ToggleButton>("tab-geometry").IsChecked);
                panel.SelectPropertyTab("basic"); Tick();
                Capture(panel, "compact");
                Field<TextBox>("field-objectName").Text = "unsaved";
                floating.Width = 400; window.Width = 1480; window.Height = 860; Tick();
                Assert.Equal("unsaved", Field<TextBox>("field-objectName").Text);
                Assert.True(Field<StackPanel>("common-fields").IsEffectivelyVisible);
                floating.Close(); Tick();
                Assert.Empty(window.OwnedWindows);
                panel.ShowObjectTable(true); Tick();
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var cell = grid.Columns[3].GetCellContent(grid.SelectedItem!)!;
                RightClick(cell, new Point(8, 8));
                floating = Inspect(panel.ObjectMenu);
                Assert.NotEqual("unsaved", Field<TextBox>("field-objectName").Text);
                Assert.Equal(revision, app.Events.Revision);

                const string fullValue = "17.699314890123";
                Assert.DoesNotContain(floating.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "nsc-field-objectX");
                var table = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var x = table.Columns[4];
                Field<TextBox>("field-objectName").Text = "Pending name";
                table.CurrentColumn = x; table.Focus(); Tick();
                Assert.True(table.BeginEdit()); Tick();
                Assert.IsType<TextBox>(x.GetCellContent(table.SelectedItem!)).Text = fullValue;
                Assert.True(table.CommitEdit()); Tick();
                Assert.Equal("Pending name", Field<TextBox>("field-objectName").Text);
                Capture(panel, "object-table");
                Capture(floating, "lens");
                var selected = Assert.Single(table.SelectedItems.Cast<object>());
                Assert.Equal("17.699315", Assert.IsType<TextBlock>(x.GetCellContent(selected)).Text);
                table.CurrentColumn = x; table.Focus(); Tick();
                Assert.True(table.BeginEdit()); Tick();
                Assert.Equal(fullValue, Assert.IsType<TextBox>(x.GetCellContent(selected)).Text);
                table.CancelEdit(); Tick();
                Assert.Equal(17.699314890123, app.NonSequential.GetDocument().Objects.Single(o => o.Id == lens).X);
                panel.ShowObjectTable(false); Tick();
                app.Documents.NewBlank(); Tick(); await panel.SceneRefresh; Tick();
                Assert.Empty(window.OwnedWindows);
                Assert.Empty(panel.SelectedObjectIds);
                Assert.Empty(Field<OpticSceneControl>("model").Scene!.ThreeDimensional!.Surfaces);
                Assert.True(Field<Border>("empty-scene").IsEffectivelyVisible);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ObjectPagesAndTransformCommandsFollowTheOpenDocument()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            if (Environment.GetEnvironmentVariable("OPTICAL_NSC_INSPECT_PROJECT") is { Length: > 0 } path)
                await app.Documents.OpenAsync(path);
            else
            {
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceFile);
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.StandardLens);
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
            }
            var rows = app.NonSequential.GetDocument().Objects;
            var identity = app.NonSequential.GetDesignSceneIdentity();
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var owner = new Window { Width = 1630, Height = 860, Content = panel };
            void Tick()
            {
                Dispatcher.UIThread.RunJobs(); owner.UpdateLayout();
                foreach (var child in owner.OwnedWindows) child.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            try
            {
                owner.Show(); panel.ShowObjectTable(true); Tick();
                var source = rows.Last(r => r.Kind == Dto.NonSequentialObjectKind.SourceFile);
                var lens = rows.First(r => r.Kind == Dto.NonSequentialObjectKind.StandardLens);
                var detector = rows.First(r => r.Kind == Dto.NonSequentialObjectKind.DetectorRectangle);
                foreach (var (item, page) in new[] { (source, "source"), (lens, "geometry"), (detector, "detector") })
                {
                    panel.SelectObjects([item.Id]); Tick();
                    var properties = panel.OpenObjectProperties()!;
                    Tick();
                    Capture(properties, "project-" + page);
                    if (item == source) Capture(panel, "project-table");
                    var tabs = NonSequentialPropertiesTestExtensions.Tabs(properties);
                    Assert.True(tabs.Single(t => t.IsChecked == true).Name == "nsc-tab-" + (item == source ? "source" : "geometry"));
                    Assert.DoesNotContain(properties.GetVisualDescendants().OfType<TextBox>(), box => box.Name is "nsc-field-objectX" or "nsc-field-objectTiltY");
                    panel.SelectPropertyTab("basic");
                    Assert.Equal(item.Name, properties.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "nsc-field-objectName").Text);
                    properties.Close(); Tick();
                }
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
                panel.SelectObjects([source.Id, lens.Id]); Tick();
                var before = app.NonSequential.GetWorldOrigin(source.Id);
                var grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var cell = grid.Columns[3].GetCellContent(grid.SelectedItems[0]!)!;
                var point = cell.TranslatePoint(new Point(5, 6), owner)!.Value;
                owner.MouseMove(point); owner.MouseDown(point, MouseButton.Right); owner.MouseUp(point, MouseButton.Right); Tick();
                var command = panel.ObjectMenu.Items.OfType<MenuItem>().Single(m => m.Name == "nsc-move");
                ScientificIconTests.CheckPopup(panel.ObjectMenu, "selection-menu");
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); panel.ObjectMenu.Close(); Tick();
                var move = Assert.Single(owner.OwnedWindows);
                ScientificIconTests.CheckPopup(move, "move-window");
                move.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "nsc-transform-delta-x").Text = "0.125";
                move.GetVisualDescendants().OfType<Button>().Single(t => t.Name == "nsc-transform-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(before.X + 0.125, app.NonSequential.GetWorldOrigin(source.Id).X, 10);
                Assert.True(app.Documents.Undo()); Tick();
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
            }
            finally { owner.Close(); }
        }, CancellationToken.None);
    }

    internal static void Capture(Control panel, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_PICTURE_EVIDENCE") is not { } folder) return;
        Directory.CreateDirectory(folder);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)panel.Bounds.Width, (int)panel.Bounds.Height), new Vector(96, 96));
        bitmap.Render(panel);
        bitmap.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
