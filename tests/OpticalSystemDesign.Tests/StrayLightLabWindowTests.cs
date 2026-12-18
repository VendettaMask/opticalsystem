using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class StrayLightLabWindowTests
{
    [Fact]
    public void SectionUsesDistinctPartColorsInBothThemeFamilies()
    {
        var kinds = Enum.GetValues<PartKind>();
        foreach (bool dark in new[] { false, true })
        {
            var paints = kinds.Select(k => SectionPartColors.Resolve(k).For(dark)).ToArray();
            Assert.Equal(kinds.Length, paints.Select(p => p.Fill.Color).Distinct().Count());
            Assert.Equal(kinds.Length, paints.Select(p => p.Ink.Color).Distinct().Count());
            Assert.NotEqual(SectionPartColors.Resolve(PartKind.Spacer).For(dark).Fill.Color,
                SectionPartColors.Resolve(PartKind.Spacer, 1).For(dark).Fill.Color);
        }
    }

    [Fact]
    public async Task OwnedLaboratoryRunsAndInvalidatesWithoutChangingScene()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(NonSequentialSceneWorkspaceTests));
        await session.Dispatch(async () =>
        {
            var language = UiLocalization.CurrentLanguage;
            using var app = WorkbenchApplication.Create("cooke");
            var revision = app.Events.Revision;
            var identity = app.NonSequential.GetDesignSceneIdentity();
            var w = new StrayLightWindow(app);
            try
            {
                T Find<T>(string name) where T : Control => w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
                void Tick() { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                void Capture(string name)
                {
                    Tick();
                    using var frame = w.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var folder = Environment.GetEnvironmentVariable("STRAY_LIGHT_CAPTURE");
                    if (!string.IsNullOrWhiteSpace(folder))
                    {
                        Directory.CreateDirectory(folder);
                        frame.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
                    }
                }
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply("zh-CN");
                w.Show(); Tick();
                for (int i = 0; i < 300 && !Find<Button>("stray-run").IsEnabled; i++) { await Task.Delay(10); Tick(); }
                Assert.True(w.Model != null, Find<TextBlock>("stray-status").Text);
                Capture("housing");
                var tables = Find<TabControl>("stray-tables");
                var sheet = Find<Grid>("stray-inspection");
                var workspace = Find<Grid>("stray-workspace");
                var initialHeight = sheet.RowDefinitions[0].ActualHeight;
                var initialWidth = workspace.ColumnDefinitions[0].ActualWidth;
                Assert.True(Find<GridSplitter>("stray-table-splitter").Focus());
                w.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.True(sheet.RowDefinitions[0].ActualHeight < initialHeight);
                w.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.True(Find<GridSplitter>("stray-sidebar-splitter").Focus());
                w.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.True(workspace.ColumnDefinitions[0].ActualWidth > initialWidth);
                w.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.True(Find<Button>("stray-locate").Focus());
                w.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.Equal(3, tables.SelectedIndex);
                Find<Button>("stray-fit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                tables.SelectedIndex = 1; Tick();
                Assert.Equal(w.Model.Section.Interfaces.Count, Find<DataGrid>("stray-stations").ItemsSource.Cast<object>().Count());
                Capture("stations");
                tables.SelectedIndex = 2; Tick();
                Assert.Equal(2, Find<DataGrid>("stray-gaps").ItemsSource.Cast<object>().Count());
                Capture("gaps");
                tables.SelectedIndex = 3; Tick();
                Assert.Single(Find<DataGrid>("stray-apertures").ItemsSource.Cast<object>());
                Capture("surface-stop");
                tables.SelectedIndex = 0; Tick();
                var section = Find<StrayLightPlot>("stray-section");
                var center = w.Model.Mounts[1];
                Find<DataGrid>("stray-mounts").SelectedIndex = 1;
                section.Inspect(center.Front, center.Back);
                Capture("seat");
                section.Fit();
                Assert.True(section.Focus());
                w.KeyPress(Key.Add, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.True(section.Zoom > 1);
                w.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.Equal(1, section.Zoom);
                var scanSettings = Find<Expander>("stray-group-scan");
                Assert.False(scanSettings.IsExpanded);
                scanSettings.IsExpanded = true; Tick();
                Find<TextBox>("stray-rays").Text = "128";
                Find<TextBox>("stray-cut").Text = "0.0001";
                Tick();
                Assert.Null(w.Model);
                Assert.False(Find<Button>("stray-locate").IsEnabled);
                Assert.True(Find<TextBlock>("stray-empty").IsVisible);
                Capture("pending");
                scanSettings.IsExpanded = false; Tick();
                await w.Compute(true); Tick();
                Assert.True(w.Results.Count == 7, Find<TextBlock>("stray-status").Text);
                var grid = Find<DataGrid>("stray-results");
                Assert.Equal(w.Results.MaxBy(x => x.Pst), grid.SelectedItem);
                Capture("scan");
                grid.SelectedIndex = 0;
                var tabs = Find<TabControl>("stray-tabs");
                tabs.SelectedIndex = 3; Tick();
                Assert.Equal(3, w.GetVisualDescendants().OfType<Image>().Count(i => i.Source is WriteableBitmap));
                Capture("image");
                tabs.SelectedIndex = 0;
                var full = Find<CheckBox>("stray-full");
                full.IsChecked = true;
                Capture("paths");
                Assert.True(section.Full);
                full.IsChecked = false;
                w.Width = 850; w.Height = 620;
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Dark");
                UiLocalization.Apply("en-US"); Tick();
                Capture("english");
                Assert.Equal(7, w.Results.Count); Assert.Equal(revision, app.Events.Revision);
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
                app.NonSequential.AddObject(Application.Contracts.NonSequentialObjectKind.Sphere);
                Tick(); Assert.Empty(w.Results); Assert.Null(w.Model);
                Assert.False(Find<Button>("stray-save").IsEnabled);
                UiLocalization.Apply("zh-CN"); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                w.Width = 1190; w.Height = 810; Tick();
                Find<CheckBox>("stray-gap-baffles").IsChecked = true; Tick();
                Assert.Null(w.Model);
                await w.Compute(false); Tick();
                tables.SelectedIndex = 3; Tick();
                Assert.True(w.Model?.Diaphragms.Count == 3, Find<TextBlock>("stray-status").Text);
                Capture("gap-baffles");
                Find<CheckBox>("stray-gap-baffles").IsChecked = false; Tick();
                Tick(); Assert.Empty(w.Results); Assert.Null(w.Model);
                Assert.False(Find<Button>("stray-save").IsEnabled);
                await app.Documents.OpenAsync(SequentialExampleCatalog.Examples.Single(example =>
                    example.RelativePath == "Objectives/Double Gauss 28 degree field.zmx").FilePath);
                Tick();
                Find<ComboBox>("stray-loading").SelectedIndex = (int)Loading.Both;
                await w.Compute(false); Tick();
                Assert.True(w.Model?.Section.HasLands, Find<TextBlock>("stray-status").Text);
                Assert.True(Find<Button>("stray-run").IsEnabled, Find<TextBlock>("stray-status").Text);
                Assert.True(Find<Button>("stray-save").IsEnabled);
                Capture("double-gauss");
                tables.SelectedIndex = 0; Tick();
                var shoulder = w.Model!.Mounts[w.Model.FrontCount - 1];
                section.Inspect(shoulder.Front, shoulder.Back);
                Capture("front-shoulder");
                shoulder = w.Model.Mounts[w.Model.FrontCount];
                section.Inspect(shoulder.Front, shoulder.Back);
                Capture("rear-shoulder");
                section.Fit(); tables.SelectedIndex = 3; Tick();
                var stop = Assert.Single(w.Model!.Diaphragms);
                Assert.Equal(ApertureMount.Plate, stop.Mount);
                section.Inspect(stop);
                Capture("stop-seats");
                section.Inspect(stop);
                Capture("stop-edge");
                section.Fit(); tables.SelectedIndex = 4; Tick();
                Capture("stop-parts");
                var style = Find<ComboBox>("stray-stop-style");
                var percent = Find<TextBox>("stray-iris");
                Assert.Equal((int)StopStyle.Original, style.SelectedIndex);
                Assert.False(percent.IsEnabled);
                w.Width = 1480; w.Height = 1080;
                Tick();
                var colors = SectionPartColors.Assign(w.Model.Parts);
                var swatches = w.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "stray-swatch").ToArray();
                Assert.True(swatches.Length >= 3);
                Assert.All(swatches, chip => Assert.Contains(colors.Values,
                    pair => pair.Light.Fill.Color == Assert.IsAssignableFrom<ISolidColorBrush>(chip.Background).Color));
                Capture("components");
                void ClickPlot(Point at)
                {
                    var p = section.TranslatePoint(at, w)!.Value;
                    w.MouseMove(p); w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left); Tick();
                }
                Assert.False(section.HasPopup);
                var barrel = w.Model.Parts.Single(p => p.Kind == PartKind.Barrel);
                var outer = barrel.Profile.Zip(barrel.Profile.Skip(1)).Where(e => e.First.R == barrel.MaxRadius && e.Second.R == barrel.MaxRadius)
                    .MaxBy(e => Math.Abs(e.Second.Z - e.First.Z));
                var bodyPoint = section.SectionPoint((outer.First.Z + outer.Second.Z) / 2, barrel.MaxRadius - .5);
                w.MouseMove(section.TranslatePoint(bodyPoint, w)!.Value); Tick();
                Assert.False(section.HasPopup);
                ClickPlot(bodyPoint);
                Assert.Contains("镜筒", section.PopupTitle);
                Capture("picked-barrel");
                ClickPlot(new Point(8, 8));
                Assert.False(section.HasPopup);
                var faces = w.Model.Section.Interfaces;
                ClickPlot(section.SectionPoint((faces[0].VertexZMillimeters + faces[1].VertexZMillimeters) / 2, 0));
                Assert.Contains("S1", section.PopupTitle);
                Capture("picked-glass");
                ClickPlot(section.SectionPoint(stop.Z, -stop.Radius!.Value));
                Assert.Contains("筒肩定位光阑片", section.PopupTitle);
                Capture("picked-plate");
                w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null); Tick();
                Assert.False(section.HasPopup);
                var from = section.TranslatePoint(bodyPoint, w)!.Value;
                w.MouseDown(from, MouseButton.Left); w.MouseMove(from + new Vector(24, 12));
                w.MouseUp(from + new Vector(24, 12), MouseButton.Left); Tick();
                Assert.False(section.HasPopup);
                section.Fit(); Tick();
                tables.SelectedIndex = 3; Tick();
                var folder = Environment.GetEnvironmentVariable("STRAY_LIGHT_CAPTURE");
                var size = new PixelSize((int)section.Bounds.Width, (int)section.Bounds.Height);
                using var preview = new RenderTargetBitmap(new(size.Width * 2 + 4, size.Height * 2 + 4));
                void Panel(int col, int row)
                {
                    if (string.IsNullOrWhiteSpace(folder)) return;
                    using var frame = w.CaptureRenderedFrame();
                    var origin = section.TranslatePoint(default, w)!.Value;
                    using var dc = preview.CreateDrawingContext(false);
                    dc.DrawImage(frame!, new Rect(origin, section.Bounds.Size),
                        new Rect((size.Width + 4) * col, (size.Height + 4) * row, size.Width, size.Height));
                }
                foreach (var variant in new[] { StopStyle.FixedFlare, StopStyle.Iris })
                {
                    style.SelectedIndex = (int)variant; Tick();
                    Assert.Null(w.Model);
                    Assert.Equal(variant == StopStyle.Iris, percent.IsEnabled);
                    await w.Compute(false); Tick();
                    Assert.True(w.Model != null, Find<TextBlock>("stray-status").Text);
                    var aperture = Assert.Single(w.Model.Diaphragms);
                    Assert.Equal(variant, aperture.Style);
                    if (variant == StopStyle.Iris)
                        Assert.Contains("开度抽检", Find<TextBlock>("stray-summary").Text);
                    string id = variant == StopStyle.FixedFlare ? "fixed" : "iris";
                    Capture(id);
                    Panel((int)variant - 1, 0);
                    ClickPlot(section.SectionPoint(aperture.Z, aperture.Radius!.Value));
                    Assert.Contains(StrayLightWindow.ApertureName(aperture), section.PopupTitle);
                    Capture("picked-" + id);
                    section.Inspect(aperture);
                    Capture(id + "-detail");
                    Assert.False(section.HasPopup);
                    Panel((int)variant - 1, 1);
                    if (variant == StopStyle.FixedFlare)
                    {
                        await w.Compute(true); Tick();
                        Assert.True(w.Results.Count == 7, Find<TextBlock>("stray-status").Text);
                        Assert.Equal(1, tabs.SelectedIndex);
                        Capture("gauss-scan");
                        var show = Find<Button>("stray-show-origins");
                        Assert.True(show.IsEnabled);
                        show.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                        Assert.Equal(2, tabs.SelectedIndex);
                        var origins = Find<DataGrid>("stray-origins");
                        var directions = Find<ComboBox>("stray-direction");
                        Assert.Equal(w.Results[directions.SelectedIndex].Sources.Count, origins.ItemsSource.Cast<object>().Count());
                        Assert.Equal(0, origins.SelectedIndex);
                        Capture("gauss-ghost");
                        directions.SelectedIndex = 2; Tick();
                        var sources = w.Results[2].Sources;
                        int mechanical = sources.ToList().FindIndex(s => s.Origin == StrayOrigin.Mechanical);
                        Assert.True(mechanical >= 0);
                        origins.SelectedIndex = mechanical;
                        origins.ScrollIntoView(origins.SelectedItem, null); Tick();
                        var part = w.Model!.Parts.Single(p => p.Number == sources[mechanical].PartNumber);
                        Assert.StartsWith($"{part.Number}   {StrayLightWindow.PartName(part.Kind)}", Find<TextBlock>("stray-route-info").Text);
                        Capture("gauss-mechanical");
                        w.Width = 760; w.Height = 570; Tick();
                        Capture("gauss-narrow");
                        w.Width = 1480; w.Height = 1080;
                        tabs.SelectedIndex = 3; Tick();
                        Capture("gauss-image");
                        tabs.SelectedIndex = 1; Tick();
                        Assert.Equal(2, Find<DataGrid>("stray-results").SelectedIndex);
                        tabs.SelectedIndex = 0; Tick();
                    }
                }
                if (!string.IsNullOrWhiteSpace(folder)) preview.Save(Path.Combine(folder, "comparison.png"), PngBitmapEncoderOptions.Default);
                var current = w.Model;
                tables.SelectedIndex = 0; section.Fit(); Tick();
                Find<Button>("stray-locate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(3, tables.SelectedIndex);
                Assert.True(section.Zoom > 1);
                Find<Button>("stray-fit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(1, section.Zoom);
                tables.SelectedIndex = 5; Tick();
                Assert.Equal(20, Find<DataGrid>("stray-openings").ItemsSource.Cast<object>().Count());
                Assert.Contains("开度抽检", Find<TextBlock>("stray-verification").Text);
                Capture("checks");
                tables.SelectedIndex = 0; Tick();
                foreach (var (theme, languageCode, width, height, dpi) in new[]{
                    ("Dark","en-US",850,620,1.25),("Pixel","zh-CN",1120,760,2.0),
                    ("Isekai","en-US",1280,850,1.0),("Lumen","ja-JP",1190,810,1.5),
                    ("Light","zh-CN",740,550,1.0),("Light","zh-CN",1280,850,1.0)})
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                    UiLocalization.Apply(languageCode);
                    w.SetRenderScaling(dpi); w.Width = width; w.Height = height; Tick();
                    Capture($"{theme}-{width}");
                    Assert.Same(current, w.Model);
                    Assert.True(section.Bounds.Height >= 140);
                    Assert.True(Find<GridSplitter>("stray-table-splitter").Bounds.Width > 300);
                    Assert.True(Find<GridSplitter>("stray-sidebar-splitter").Bounds.Height > 300);
                    if (width == 850 || width == 740)
                    {
                        var selector = Find<ComboBox>("stray-tables-selector");
                        Assert.True(selector.IsVisible);
                        selector.SelectedIndex = 3; Tick();
                        Assert.Equal(3, tables.SelectedIndex);
                        tables.SelectedIndex = 0; Tick();
                        Assert.Equal(0, selector.SelectedIndex);
                    }
                    Assert.True(Find<Button>("stray-run").IsEnabled);
                    Assert.Contains(UiLocalization.Text("光机结构已生成，可调整参数或开始扫描。"), Find<TextBlock>("stray-status").Text);
                    foreach (var name in new[] { "stray-build", "stray-run", "stray-fit", "stray-locate", "stray-save" })
                    {
                        var button = Find<Button>(name);
                        var corner = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), w)!.Value;
                        Assert.True(corner.X <= w.Bounds.Width + 1 && corner.Y <= w.Bounds.Height + 1, $"{theme} {name} {corner}");
                    }
                }
                Find<CheckBox>("stray-refit").IsChecked = true; Tick();
                Assert.Null(w.Model);
                Assert.True(Find<Button>("stray-run").IsEnabled);
            }
            finally
            {
                w.Close(); UiLocalization.Apply(language); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ExportedSceneReopensWithMechanicalFacesAndReplayableLight()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var lens = Optic.CreateCookeTriplet();
        var model = new Housing(lens, new());
        var doc = model.Illuminate(new(8, 90), 1, 32);
        var path = files.Path("model.staropt");
        await StarOptProjectStore.SaveAsync(new([lens], 0, NonSequentialDocument: doc), path);
        var loaded = await StarOptProjectStore.LoadAsync(path);
        Assert.Equal(doc.Objects.Count, loaded.NonSequentialDocument!.Objects.Count);
        var t = new NonSequentialDocumentTracer();
        var request = new NonSequentialDocumentTraceRequest(MinimumRelativeIntensity: .0001);
        Assert.Equal(t.Trace(doc, lens.Materials, request).EnergyBalance,
            t.Trace(loaded.NonSequentialDocument, loaded.Configurations[0].Materials, request).EnergyBalance);
        var stl = LabOutput.Stl(model.Parts);
        Assert.Equal(84 + 50 * 2 * 128 * model.Surfaces.Count, stl.Length);
        Assert.Equal((byte)183, LabOutput.Composite(183, 0, 1));
        Assert.Equal((byte)188, LabOutput.Composite(0, .5, 1));
        Assert.Equal((byte)255, LabOutput.Composite(0, 1, 1));
    }
}
