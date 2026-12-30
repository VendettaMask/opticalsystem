using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialPrismDesignTests
{
    [Fact]
    public async Task PairUsesNormalGapAndFaceSettingsAndUndoesTogether()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        var service = app.NonSequential;
        var pair = Dto.PrismPlacement.Rtir(17.6, 17, 1.25, 1.4);
        var a = pair[0]; var b = pair[1];
        var dx = b.X - (a.X - 9.5);
        Assert.Equal(.017, (b.Z - a.Z - dx) / Math.Sqrt(2), 12);
        var wedge = b.Design;
        var corners = wedge.Corners!;
        Assert.Throws<InvalidDataException>(() => (wedge with { Corners = corners with { B = corners.A } }).BuildAsset());
        Assert.Throws<InvalidDataException>(() => Dto.PrismPlacement.Rtir(12, 0, 0, 0));
        Assert.Throws<InvalidDataException>(() => Dto.PrismPlacement.Rtir(12, 5, -26, 0));
        var blackened = wedge with { Interactions = PrismInteractions.From(n => n is 1 or 3 ? MeshFacetInteraction.Inherit : MeshFacetInteraction.Absorb) };
        var first = service.AddPrisms(pair);
        var rows = service.GetDocument().Objects;
        Assert.Equal(2, rows.Count);
        Assert.Equal(first, rows[0].Id);
        Assert.All(rows, row =>
        {
            var p = Assert.IsType<Dto.MeshObjectParameters>(row.Parameters);
            Assert.Equal(service.GetDocument().AmbientMaterial, p.Material);
            Assert.Null(p.IdealCoatings);
            Assert.Equal(default, p.Prism!.Interactions);
        });
        Assert.True(app.Documents.Undo());
        Assert.Empty(service.GetDocument().Objects);
        Assert.True(app.Documents.Redo());
        var bare = Assert.IsType<Dto.MeshObjectParameters>(rows[1].Parameters);
        service.UpdateObject(NonSequentialOrganizationTests.Update(rows[1]) with
        {
            Parameters = bare with { Material = "H-K9L", Prism = blackened, IdealCoatings = new([new(1, .992), new(3, .992)]) }
        });
        var path = files.Path("prisms.staropt");
        await app.Documents.SaveAsync(path);
        await app.Documents.OpenAsync(path);
        var result = service.GetDocument().Objects;
        var mesh = Assert.IsType<Dto.MeshObjectParameters>(result[1].Parameters);
        Assert.Equal(blackened, mesh.Prism);
        Assert.Equal(new[] { 1, 3 }, mesh.IdealCoatings!.Faces.Select(f => f.FaceNumber));
        Assert.Equal("H-K9L", mesh.Material);
        Assert.Equal(b.X, result[1].X);
        Assert.Equal(b.Z, result[1].Z);
        var edited = blackened with { Corners = corners with { C = new(corners.C.X, 0, corners.C.Z + .1) } };
        service.UpdateObject(NonSequentialOrganizationTests.Update(result[1]) with { Parameters = mesh with { Prism = edited } });
        Assert.Equal(edited, Assert.IsType<Dto.MeshObjectParameters>(service.GetDocument().Objects[1].Parameters).Prism);
    }

    [Theory]
    [InlineData(MeshFacetInteraction.Absorb, NonSequentialTerminationReason.Absorbed)]
    [InlineData(MeshFacetInteraction.Reflect, NonSequentialTerminationReason.Escaped)]
    public void FacetOverridesAffectActualRays(MeshFacetInteraction interaction, NonSequentialTerminationReason termination)
    {
        var prism = new NonSequentialPrism
        {
            Interactions = PrismInteractions.From(n => n == 1 ? interaction : MeshFacetInteraction.Inherit)
        };
        var asset = prism.BuildAsset();
        Assert.Equal(prism, NonSequentialPrism.FromAsset(asset));
        var item = new NonSequentialObjectDefinition(Guid.NewGuid(), "Prism", NonSequentialObjectKind.Mesh, true, true,
            CoordinateSystem.Global, null, null, new MeshObjectParameters(asset.Id, NonSequentialSurfaceBehavior.Refractive, "N-BK7"));
        var doc = new NonSequentialDocument("test", [new("green", 550, 1, true)], [item], meshAssets: [asset]);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new(new(0, 1, -10), new(0, 0, 1), 550), SplittingMode: NonSequentialSplittingMode.None));
        var branch = Assert.Single(trace.Branches);
        Assert.Equal(termination, branch.TerminationReason);
        var hit = Assert.Single(branch.Segments, s => s.ObjectId == item.Id);
        Assert.Equal(1, hit.FaceNumber);
        if (interaction == MeshFacetInteraction.Reflect) Assert.Equal(-1, hit.OutgoingDirection.Z, 10);
    }

    [Theory]
    [InlineData(90, 45, 0, 20)]
    [InlineData(90, 30, 0, 11.547005383792515)]
    [InlineData(60, 60, 0, 17.32050807568877)]
    [InlineData(45, 45, 10, 5)]
    [InlineData(120, 30, 0, 17.32050807568877)]
    public void ProfileCreatesClosedGlassWithPhysicalFaces(double left, double right, double top, double height)
    {
        var design = new NonSequentialPrism(20, 12, left, right, top);
        var asset = design.BuildAsset();
        Assert.True(asset.IsClosed && asset.IsManifold && asset.IsConnected && asset.IsOrientable && !asset.HasSelfIntersections);
        Assert.Equal((20 + top) * height * 6, asset.SignedVolumeCubicMillimeters, 9);
        Assert.Equal(design, NonSequentialPrism.FromAsset(asset));
        Assert.Equal(top == 0 ? 8 : 12, asset.TriangleCount);
        Assert.Equal(Enumerable.Range(1, top == 0 ? 5 : 6), asset.GetGeometry().Triangles.Select(t => t.FaceNumber).Distinct().Order());
    }

    [Theory]
    [InlineData(90, 45, -1)]
    [InlineData(45, 90, 1)]
    public void RightAnglePrismTurnsRayByInternalReflection(double left, double right, int direction)
    {
        var asset = new NonSequentialPrism(LeftAngle: left, RightAngle: right).BuildAsset();
        var item = new NonSequentialObjectDefinition(Guid.NewGuid(), "Prism", NonSequentialObjectKind.Mesh, true, true,
            CoordinateSystem.Global, null, null, new MeshObjectParameters(asset.Id, NonSequentialSurfaceBehavior.Refractive, "N-BK7"));
        var doc = new NonSequentialDocument("test", [new("green", 550, 1, true)], [item], meshAssets: [asset]);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new(new(0, 1, -10), new(0, 0, 1), 550), SplittingMode: NonSequentialSplittingMode.None));
        var branch = Assert.Single(trace.Branches);
        Assert.Equal(NonSequentialTerminationReason.Escaped, branch.TerminationReason);
        var hits = branch.Segments.Where(s => s.ObjectId == item.Id).ToArray();
        Assert.Equal(direction < 0 ? new[] { 1, 2, 3 } : new[] { 1, 3, 2 }, hits.Select(h => h.FaceNumber));
        Assert.Equal(10, hits[1].End.Z, 9);
        Assert.Equal(10 * direction, hits[2].End.X, 9);
        Assert.Equal(direction, hits[2].OutgoingDirection.X, 10);
        Assert.Equal(0, hits[2].OutgoingDirection.Z, 10);
    }

    [Fact]
    public async Task EditUndoAndReopenDoNotChangeADuplicateOrAcceptBadDimensions()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        var service = app.NonSequential;
        var id = service.AddPrism(new(), "N-BK7", 14);
        var copy = service.DuplicateObject(id);
        Dto.NonSequentialObjectRowDto Row(Guid key) => service.GetDocument().Objects.Single(r => r.Id == key);
        Dto.MeshObjectParameters Glass(Guid key) => Assert.IsType<Dto.MeshObjectParameters>(Row(key).Parameters);
        var shape = new NonSequentialPrism(28, 9, 45, 45, 8);
        var update = NonSequentialOrganizationTests.Update(Row(id));
        void Edit(NonSequentialPrism design) =>
            service.UpdateObject(update with { Parameters = Glass(id) with { Prism = design } });
        var revision = app.Events.Revision;
        foreach (var invalid in new[] { shape with { BaseWidth = -1 }, shape with { Depth = 0 },
            shape with { TopWidth = 28 }, shape with { LeftAngle = 135 }, shape with { RightAngle = double.NaN } })
            Assert.Throws<InvalidDataException>(() => Edit(invalid));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(Glass(id).MeshAssetId, Glass(copy).MeshAssetId);
        Edit(shape);
        Assert.NotEqual(Glass(id).MeshAssetId, Glass(copy).MeshAssetId);
        Assert.Equal(shape, Glass(id).Prism);
        Assert.True(app.Documents.Undo());
        Assert.Equal(Glass(id).MeshAssetId, Glass(copy).MeshAssetId);
        Assert.True(app.Documents.Redo());
        var file = files.Path("prism.staropt");
        await app.Documents.SaveAsync(file);
        await app.Documents.OpenAsync(file);
        Assert.Equal(shape, Glass(id).Prism);
        Assert.Equal(14, Row(id).Z);
        Assert.Equal(new NonSequentialPrism(), Glass(copy).Prism);
        var scene = (await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional)).ThreeDimensional!;
        var faces = scene.Surfaces.Single(s => s.SurfaceNumber == Row(id).ObjectNumber).Faces;
        Assert.Equal(6, faces.Count);
        Assert.All(faces, f => Assert.Equal(4, f.Points.Count));
        Edit(shape with { Depth = 15 });
        Assert.Equal(15, Glass(id).Prism!.Depth);
    }

    [Fact]
    public async Task ReopenedPrismDeliversPowerToTheSideDetectorAndDrawsTheFoldedPath()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            UiLocalization.Apply("zh-CN");
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var service = app.NonSequential;
            service.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            var id = service.AddPrism(new(), "N-BK7", 10);
            var detector = service.AddObject(Dto.NonSequentialObjectKind.DetectorRectangle);
            var row = service.GetDocument().Objects.Single(r => r.Id == detector);
            service.UpdateObject(NonSequentialOrganizationTests.Update(row) with
            {
                X = -22,
                Z = 20,
                TiltYDegrees = -90,
                Parameters = new Dto.DetectorRectangleParameters(12, 12, 20, 20, false, true)
            });
            var path = files.Path("turn.staropt");
            await app.Documents.SaveAsync(path);
            await app.Documents.OpenAsync(path);
            var trace = await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: files.Path("turn.starrdb")));
            Assert.InRange(trace.DetectorPowerWatts / trace.SourcePowerWatts, .9, 1);
            using var panel = new NonSequentialObjectEditorPanel(service, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1200, Height = 800, Content = panel };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                await panel.SceneRefresh;
                panel.SelectObjects([id]);
                var model = window.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                model.ResetView();
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var scene = model.Scene!.ThreeDimensional!;
                var faces = scene.Surfaces.Single(s => s.SurfaceNumber == 2).Faces;
                Assert.Equal(5, faces.Count);
                Assert.Equal(2, faces.Count(f => f.Points.Count == 3));
                Assert.Equal(3, faces.Count(f => f.Points.Count == 4));
                Assert.Contains(scene.Rays.SelectMany(r => r.Segments), segment => segment.TargetSurfaceNumber == 3);
                if (Environment.GetEnvironmentVariable("OPTICAL_PRISM_CAPTURE") is { } directory)
                {
                    using var bitmap = new RenderTargetBitmap(new PixelSize(1200, 800), new Vector(96, 96));
                    bitmap.Render(window);
                    bitmap.Save(Path.Combine(directory, "Light-scene.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OrbitKeepsProjectedScaleAndPannedCenterWhenTheLongSideTurnsAway()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            var preview = new NonSequentialPrismPreview();
            var prism = new NonSequentialPrism(Depth: 8)
            {
                Corners = new(new(-30, 0, 0), new(30, 0, 0), new(30, 0, 20), new(-30, 0, 20))
            };
            preview.Present([new(prism, 7, -5, 13)], new(0, 2), PrismView.Model, 0);
            var window = new Window { Width = 600, Height = 460, Content = preview };
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            void Drag(Vector delta, MouseButton button = MouseButton.Left)
            {
                var start = preview.TranslatePoint(new Point(240, 200), window)!.Value;
                window.MouseMove(start); window.MouseDown(start, button);
                window.MouseMove(start + delta); window.MouseUp(start + delta, button); Tick();
            }
            // Measure the actual painted face outlines, independently of the zoom readout.
            int HeightAt(Point pivot)
            {
                var rows = Enumerable.Range(0, (int)preview.Bounds.Height)
                    .Where(y => preview.Hit(new Point(pivot.X, y)) != null).ToArray();
                Assert.NotEmpty(rows);
                Assert.InRange(Math.Abs((rows[0] + rows[^1]) * .5 - pivot.Y), 0, 1);
                return rows.Length;
            }
            try
            {
                window.Show(); Tick();
                Drag(new(34 / .52, -23 / .52)); // Look squarely at the 60 x 20 face.
                var center = new Point(preview.Bounds.Width / 2, preview.Bounds.Height / 2);
                var height = HeightAt(center);
                Drag(new(-90 / .52, 0)); // Now the 8 x 20 face. Z is still vertical.
                Assert.InRange(Math.Abs(HeightAt(center) - height), 0, 2);
                preview.ZoomBy(1.25); Tick();
                var pan = new Vector(28, -19);
                Drag(pan, MouseButton.Middle);
                Drag(new(90 / .52, 0));
                Assert.InRange(Math.Abs(HeightAt(center + pan) - height * 1.25), 0, 2);
                preview.Fit(); Tick();
                Drag(new(34 / .52, -23 / .52));
                Assert.Equal(height, HeightAt(center));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Pixel", "zh-CN")]
    [InlineData("Isekai", "en-US")]
    [InlineData("Lumen", "ja-JP")]
    public async Task DesignerAndPropertiesUseTheSameEditableProfile(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Content = panel, Width = 1240, Height = 850 };
            static void Tick(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            static T Field<T>(Window w, string name) where T : Control =>
                w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            static void Click(Window w, string name) => Field<Button>(w, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Capture(Window w, string name)
            {
                if (Environment.GetEnvironmentVariable("OPTICAL_PRISM_CAPTURE") is not { } path) return;
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width, (int)w.Bounds.Height), new Vector(96, 96));
                bitmap.Render(w);
                bitmap.Save(Path.Combine(path, $"{theme}-{name}.png"), PngBitmapEncoderOptions.Default);
            }
            try
            {
                window.Show(); Tick(window);
                var before = app.Events.Revision;
                _ = panel.ShowPrismDesignerAsync(window); Tick(window);
                var dialog = Assert.Single(window.OwnedWindows.OfType<NonSequentialPrismWindow>());
                Tick(dialog);
                Click(dialog, "nsc-prism-cancel"); Tick(window);
                Assert.Equal(before, app.Events.Revision);
                _ = panel.ShowPrismDesignerAsync(window); Tick(window);
                dialog = Assert.Single(window.OwnedWindows.OfType<NonSequentialPrismWindow>());
                Tick(dialog);
                Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Control>(), c => c.Name is "nsc-prism-material" or "nsc-prism-material-b" or "nsc-prism-transmission");
                Assert.True(Field<Button>(dialog, "nsc-prism-create").IsEnabled);
                Capture(dialog, "right");
                var preview = Field<NonSequentialPrismPreview>(dialog, "nsc-prism-profile");
                var face = Field<ComboBox>(dialog, "nsc-prism-face");
                var preset = Field<ComboBox>(dialog, "nsc-prism-preset");
                preset.SelectedIndex = 4;
                Field<TextBox>(dialog, "nsc-prism-left").Text = "76";
                Field<TextBox>(dialog, "nsc-prism-right").Text = "56";
                Field<TextBox>(dialog, "nsc-prism-top").Text = "4";
                Tick(dialog);
                Capture(dialog, "section");
                Click(dialog, "nsc-prism-3d"); Tick(dialog);
                Assert.Equal(PrismView.Model, preview.View);
                Assert.Equal(6, face.ItemCount);
                Capture(dialog, "model");
                var middle = preview.TranslatePoint(new Point(preview.Bounds.Width / 2, preview.Bounds.Height / 2), dialog)!.Value;
                var picked = preview.Hit(new Point(preview.Bounds.Width / 2, preview.Bounds.Height / 2));
                Assert.NotNull(picked);
                face.SelectedIndex = 0; Tick(dialog);
                dialog.MouseMove(middle); dialog.MouseDown(middle, MouseButton.Left); dialog.MouseUp(middle, MouseButton.Left); Tick(dialog);
                Assert.Equal(picked.Value.Number - 1, face.SelectedIndex);
                var selected = face.SelectedIndex;
                dialog.MouseDown(middle, MouseButton.Left);
                dialog.MouseMove(middle + new Vector(49, 22));
                dialog.MouseUp(middle + new Vector(49, 22), MouseButton.Left); Tick(dialog);
                Assert.Equal(selected, face.SelectedIndex);
                Click(dialog, "nsc-prism-plus"); Tick(dialog);
                Assert.True(preview.Zoom > 1);
                Field<CheckBox>(dialog, "nsc-prism-transparent").IsChecked = false;
                Tick(dialog);
                Assert.False(preview.IsTransparent);
                Click(dialog, "nsc-prism-2d"); Tick(dialog);
                Assert.Equal(PrismView.Section, preview.View);
                Assert.Equal(selected, face.SelectedIndex);
                Click(dialog, "nsc-prism-3d"); Tick(dialog);
                Assert.True(preview.Zoom > 1);
                Click(dialog, "nsc-prism-fit"); Tick(dialog);
                Assert.Equal(1, preview.Zoom);
                Click(dialog, "nsc-prism-2d"); Tick(dialog);
                preset.SelectedIndex = 6; Tick(dialog);
                Assert.Equal(11, face.ItemCount);
                Capture(dialog, "pair");
                Assert.True(Field<Button>(dialog, "nsc-prism-create").IsEnabled, Field<TextBlock>(dialog, "nsc-prism-validation").Text);
                Field<TextBox>(dialog, "nsc-prism-gap").Text = "0"; Tick(dialog);
                Assert.False(Field<Button>(dialog, "nsc-prism-create").IsEnabled);
                Field<TextBox>(dialog, "nsc-prism-gap").Text = "5"; Tick(dialog);
                Click(dialog, "nsc-prism-detail"); Tick(dialog);
                Assert.Equal(PrismView.Gap, preview.View);
                Capture(dialog, "gap");
                var pair = Assert.Single(dialog.GetVisualDescendants().OfType<NonSequentialPrismEditor>()).Placements();
                Assert.Equal(2, pair.Length);
                Assert.All(pair, p => Assert.Equal(default, p.Design.Interactions));
                preset.SelectedIndex = 5; Tick(dialog);
                Capture(dialog, "vertices");
                preset.SelectedIndex = 0; Tick(dialog);
                Click(dialog, "nsc-prism-flip"); Tick(dialog);
                Assert.Equal("45", Field<TextBox>(dialog, "nsc-prism-left").Text);
                Assert.Equal("90", Field<TextBox>(dialog, "nsc-prism-right").Text);
                Assert.Equal(0, Field<ComboBox>(dialog, "nsc-prism-preset").SelectedIndex);
                Field<ComboBox>(dialog, "nsc-prism-preset").SelectedIndex = 2; Tick(dialog);
                Assert.False(Field<Button>(dialog, "nsc-prism-flip").IsEnabled);
                Assert.Equal("60", Field<TextBox>(dialog, "nsc-prism-left").Text);
                Field<TextBox>(dialog, "nsc-prism-right").Text = "53.5"; Tick(dialog);
                Assert.Equal(4, Field<ComboBox>(dialog, "nsc-prism-preset").SelectedIndex);
                Field<ComboBox>(dialog, "nsc-prism-preset").SelectedIndex = 3;
                Tick(dialog);
                Assert.Equal("10", Field<TextBox>(dialog, "nsc-prism-top").Text);
                Field<TextBox>(dialog, "nsc-prism-top").Text = "20"; Tick(dialog);
                Assert.False(Field<Button>(dialog, "nsc-prism-create").IsEnabled);
                Assert.True(Field<TextBlock>(dialog, "nsc-prism-validation").IsEffectivelyVisible);
                Field<TextBox>(dialog, "nsc-prism-top").Text = "8"; Tick(dialog);
                Assert.True(Field<Button>(dialog, "nsc-prism-create").IsEnabled);
                Capture(dialog, "dove");
                dialog.Width = 388; dialog.Height = 700; Tick(dialog);
                Assert.True(Field<Control>(dialog, "nsc-prism-profile").Bounds.Width > 190);
                Capture(dialog, "narrow");
                Click(dialog, "nsc-prism-create"); Tick(window);
                var row = Assert.Single(app.NonSequential.GetDocument().Objects);
                Assert.Equal(10, row.Z);
                Assert.Equal(8, Assert.IsType<Dto.MeshObjectParameters>(row.Parameters).Prism!.TopWidth);
                var properties = Assert.IsAssignableFrom<Window>(panel.OpenObjectProperties());
                Tick(properties);
                Assert.Equal("Air", Assert.IsType<Dto.MeshObjectParameters>(row.Parameters).Material);
                Assert.False(Field<ComboBox>(properties, "nsc-field-material").IsEffectivelyVisible);
                Assert.False(Field<TextBox>(properties, "nsc-prism-transmission").IsEffectivelyVisible);
                Field<ComboBox>(properties, "nsc-prism-face").SelectedIndex = 1;
                Click(properties, "nsc-tab-material"); Tick(properties);
                var material = Field<ComboBox>(properties, "nsc-field-material");
                Assert.True(material.IsEffectivelyVisible);
                material.SelectedItem = "N-BK7";
                Assert.Equal(1, Field<ComboBox>(properties, "nsc-prism-material-face").SelectedIndex);
                var transmission = Field<TextBox>(properties, "nsc-prism-transmission");
                Assert.True(transmission.IsEffectivelyVisible);
                transmission.Text = "99.2"; Tick(properties);
                Capture(properties, "material");
                transmission.Text = "100"; Tick(properties);
                var revision = app.Events.Revision;
                Click(properties, "nsc-apply"); Tick(properties);
                Assert.Equal(revision, app.Events.Revision);
                transmission.Text = "99.2"; Tick(properties);
                Click(properties, "nsc-apply"); Tick(properties);
                Click(properties, "nsc-tab-geometry"); Tick(properties);
                Field<TextBox>(properties, "nsc-prism-depth").Text = "12";
                Click(properties, "nsc-apply"); Tick(properties);
                var changed = Assert.Single(app.NonSequential.GetDocument().Objects);
                Assert.Equal(12, Assert.IsType<Dto.MeshObjectParameters>(changed.Parameters).Prism!.Depth);
                var saved = Assert.IsType<Dto.MeshObjectParameters>(changed.Parameters);
                Assert.Equal("N-BK7", saved.Material);
                Assert.Equal(.992, Assert.Single(saved.IdealCoatings!.Faces).Transmittance, 10);
                Assert.Equal(row.Id, changed.Id);
                Capture(properties, "properties");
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
