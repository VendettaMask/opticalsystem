using System.Buffers.Binary;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using Info = OpticalSystemDesign.Application.Services.NonSequentialRaySourceInfo;
using RayFile = OpticalSystemDesign.Core.NonSequential.RayFileData;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialRayLibraryTests
{
    [Fact]
    public void SpectralWeightsMatchEmitterPrecedenceAndArrayPower()
    {
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        var id = app.NonSequential.AddObject(NonSequentialObjectKind.SourceFile);
        var original = app.NonSequential.GetDocument();
        var row = original.Objects.Single(s => s.Id == id);
        var source = Assert.IsType<SourceFileParameters>(row.Parameters) with { WavelengthNumber = 0, Rows = 2, Columns = 2 };
        var doc = original with { Wavelengths = [new(0, "a", 555, 1, true), new(1, "b", 625, 3, false)] };
        Info Select(SourceFileParameters p) => Assert.Single(Info.FromDocument(doc with { Objects = [row with { Parameters = p }] }));
        Assert.Equal(.25, Select(source).Bands[0].RelativePower);
        source = source with { Physics = new() { Spectrum = [new(460, 2), new(505, 1)] } };
        Assert.Equal(2d / 3, Select(source).Bands[0].RelativePower, 10);
        source = source with { WavelengthNumber = 1 };
        var single = Select(source);
        Assert.Equal(555, Assert.Single(single.Bands).Nanometers);
        var xy = single.Chromaticity()!.Value;
        // CIE 1931 2° standard observer, 555 nm. Avoid rounding twice at a half-unit boundary.
        const double sum = .5120501 + 1 + .005749999;
        Assert.Equal(.5120501 / sum, xy.X, 10);
        Assert.Equal(1 / sum, xy.Y, 10);
        var entries = Info.FromDocument(doc with
        {
            Objects = [
            row with { Parameters = source }, row with { Id = Guid.NewGuid(), Parameters = source with { Columns = 1, WavelengthNumber = 2 } },
            row with { Id = Guid.NewGuid(), Parameters = source with { PowerWatts = 99 }, Enabled = false }]
        });
        Assert.Equal(6, entries[0].Watts);
        Assert.Equal(2d / 3, entries[0].Bands[0].RelativePower, 10);
        Assert.Null((single with { Bands = [new(1100, 1)] }).Chromaticity());
    }

    [Fact]
    public void FileHeaderAndSpectralTableAreExplicitDataSources()
    {
        var bytes = new byte[236];
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(116), .624f);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(136), 4);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(228), 1);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(232), 1);
        var file = new RayFile("input.dat", Convert.ToBase64String(bytes));
        Assert.Equal(624, Assert.Single(Info.FromFile(file).Bands).Nanometers, 3);
        var bands = Info.ReadSpectrum("nm,power\n610,2\n440,1\n610,1");
        Assert.Equal(2, bands.Count);
        Assert.Equal(.75, bands[1].RelativePower);
        foreach (var bad in new[] { "", "490,-1", "500,0", "NaN,1", "520,Infinity", "500,1,2" })
            Assert.Throws<InvalidDataException>(() => Info.ReadSpectrum(bad));
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Isekai", "ja-JP")]
    [InlineData("Pixel", "zh-CN")]
    [InlineData("Lumen", "zh-CN")]
    public async Task RibbonOpensDesignerAndIndependentSourceBrowser(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var settings = new AppSettings { Theme = theme, Language = language, WorkbenchMode = "NonSequential", WindowWidth = 1400, WindowHeight = 900 };
            var previousLanguage = UiLocalization.CurrentLanguage;
            var previousTheme = ThemeRegistry.FromActualVariant(Avalonia.Application.Current!.ActualThemeVariant);
            var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("workspace")));
            void Tick(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            T Field<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            void Capture(Window w, string name)
            {
                if (Environment.GetEnvironmentVariable("OPTICAL_RAY_LIBRARY_CAPTURE") is not { } folder) return;
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width, (int)w.Bounds.Height), new Vector(96, 96));
                bitmap.Render(w);
                bitmap.Save(Path.Combine(folder, $"{theme}-{name}.png"), PngBitmapEncoderOptions.Default);
            }
            try
            {
                var ready = false; main.StartupCompleted += (_, _) => ready = true;
                main.Show();
                for (int i = 0; i < 500 && !ready; i++) { await Task.Delay(10); Tick(main); }
                Assert.True(ready);
                var ribbon = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                void Open(string title, string command)
                {
                    ribbon.SelectedItem = ribbon.Items.OfType<TabItem>().Single(t => AutomationProperties.GetName(t) == title ||
                        AutomationProperties.GetName(t) == UiLocalization.Text(title));
                    Tick(main);
                    var button = ribbon.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-" + command);
                    Assert.True(button.IsEffectivelyVisible);
                    if (theme == "Light") Capture(main, command);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick(main);
                }
                Open("零件设计", "nsc-design-prism");
                var prism = Assert.Single(main.OwnedWindows.OfType<NonSequentialPrismWindow>());
                Tick(prism);
                Field<Button>(prism, "nsc-prism-create").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick(main);
                Assert.Contains(app.NonSequential.GetDocument().Objects, o => o.Parameters is MeshObjectParameters { Prism: not null });
                Open("数据库", "nsc-ray-library");
                var library = Assert.Single(main.OwnedWindows.OfType<NonSequentialRayLibraryWindow>());
                if (Environment.GetEnvironmentVariable("OPTICAL_SOURCE_LIBRARY_CHECK") == "1")
                {
                    Open("数据库", "nsc-source-library");
                    var catalog = Assert.Single(main.OwnedWindows.OfType<NonSequentialRayLibraryWindow>(), w => w.IsCatalog);
                    var before = app.NonSequential.GetDesignSceneIdentity();
                    foreach (var (model, revision, count, peak, x, y) in new[]
                    {
                        ("CG", "20231010", 156, 518d, .32869, .56691),
                        ("B", "20231009", 101, 457d, .14587, .03287),
                        ("A", "20231127", 101, 624d, .68409, .31574)
                    })
                    {
                        await catalog.RefreshLibraryAsync($"rayfile_LE_{model}_Q8WP_100k_{revision}_Zemax.DAT");
                        Tick(catalog);
                        var current = catalog.Current!;
                        Assert.Equal(100_000, current.RayCount);
                        Assert.Equal(count, current.Bands.Count);
                        Assert.Equal(peak, current.Bands.MaxBy(b => b.RelativePower)!.Nanometers, 6);
                        var xy = current.Chromaticity()!.Value;
                        Assert.Equal(x, xy.X, 5); Assert.Equal(y, xy.Y, 5);
                        Capture(catalog, "catalog-" + model);
                    }
                    catalog.Width = 720; catalog.Height = 690; Tick(catalog);
                    Capture(catalog, "catalog-narrow");
                    catalog.Close();
                    Assert.Equal(before, app.NonSequential.GetDesignSceneIdentity());
                }
                Tick(library);
                Assert.True(Field<TextBlock>(library, "ray-library-empty").IsEffectivelyVisible);
                var service = app.NonSequential;
                service.UpdateWavelengths([new(0, "R", 624, 1, true), new(1, "G", 518, 1, false), new(2, "B", 457, 1, false)]);
                for (int i = 0; i < 3; i++)
                {
                    var id = service.AddObject(NonSequentialObjectKind.SourceFile);
                    var r = service.GetDocument().Objects.Single(o => o.Id == id);
                    var p = Assert.IsType<SourceFileParameters>(r.Parameters);
                    var wave = new[] { 624, 518, 457 }[i];
                    service.UpdateObject(NonSequentialOrganizationTests.Update(r) with
                    {
                        Name = "LED " + wave + " nm",
                        Parameters = p with
                        {
                            Data = new RayFile($"source-{wave}.dat", p.Data.ContentBase64),
                            WavelengthNumber = i + 1,
                            PowerWatts = 1 + i * .3
                        }
                    });
                }
                Tick(library);
                var list = Field<ListBox>(library, "ray-library-sources");
                Assert.Equal(4, list.ItemCount);
                list.SelectedIndex = 0; Tick(library);
                Assert.Equal(3, library.Current!.Bands.Count);
                Assert.Contains("x =", Field<TextBlock>(library, "ray-library-xy").Text);
                Capture(library, "combined");
                list.SelectedIndex = 1; Tick(library);
                Assert.Equal(624, library.Current!.Bands.Single().Nanometers);
                var identity = service.GetDesignSceneIdentity();
                Capture(library, "single");
                var tabs = Field<TabControl>(library, "ray-library-tabs");
                var bytes = Encoding.UTF8.GetBytes("300 4\n" + string.Concat(Enumerable.Repeat("1 2 3 0 0 1 0.5\n", 300)));
                await library.OpenFileAsync("external.dat", bytes); Tick(library);
                Assert.Null(library.Current!.Chromaticity());
                Assert.Equal(1, tabs.SelectedIndex);
                var rays = Field<DataGrid>(library, "ray-library-rays");
                foreach (var (command, icon) in new[] { ("previous", "action-previous"), ("next", "action-next"), ("close-file", "x") })
                {
                    var button = Field<Button>(library, "ray-library-" + command);
                    Assert.True(button.IsEffectivelyVisible);
                    Assert.Equal(icon, Assert.Single(button.GetVisualDescendants().OfType<LocalIcon>()).IconName);
                }
                Assert.Equal(256, rays.ItemsSource.Cast<object>().Count());
                Field<Button>(library, "ray-library-next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(library);
                Assert.Equal(44, rays.ItemsSource.Cast<object>().Count());
                Assert.Equal(1, library.Current.File![299].Position.X);
                library.PreviewSpectrum("bands.csv", "440,1\n555,3\n660,1"); Tick(library);
                Assert.Equal(0, tabs.SelectedIndex);
                Assert.Equal(.6, library.Current!.Bands[1].RelativePower, 10);
                list.SelectedIndex = 1; Tick(library);
                list.SelectedIndex = 4; Tick(library);
                Assert.Equal(.6, library.Current!.Bands[1].RelativePower, 10);
                tabs.SelectedIndex = 2; Tick(library);
                Assert.Equal(3, Field<DataGrid>(library, "ray-library-bands").ItemsSource.Cast<object>().Count());
                Field<Button>(library, "ray-library-reset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(library);
                Assert.Empty(library.Current!.Bands);
                Field<Button>(library, "ray-library-close-file").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(library);
                Assert.Equal(4, list.ItemCount);
                Assert.Equal(identity, service.GetDesignSceneIdentity());
                list.SelectedIndex = 0; tabs.SelectedIndex = 0;
                library.Width = 720; library.Height = 690; Tick(library);
                Capture(library, "narrow");
                if (theme == "Light" && Environment.GetEnvironmentVariable("OPTICAL_RAY_LIBRARY_PROJECT") is { } project)
                {
                    await app.Documents.OpenAsync(project); Tick(library);
                    library.Width = 1200; library.Height = 700;
                    list.SelectedIndex = 0; Tick(library);
                    Assert.True(library.Current!.Bands.Count > 0);
                    Assert.True(library.Current.RayCount > 0);
                    Capture(library, "project");
                    list.SelectedIndex = 1; Tick(library); Capture(library, "project-source");
                    tabs.SelectedIndex = 1; Tick(library); Capture(library, "project-rays");
                }
            }
            finally
            {
                foreach (var child in main.OwnedWindows.ToArray()) child.Close();
                main.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, previousTheme.SettingsValue);
                UiLocalization.Apply(previousLanguage);
            }
        }, CancellationToken.None);
    }
}
