using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using RayFile = OpticalSystemDesign.Core.NonSequential.RayFileData;
using Info = OpticalSystemDesign.Application.Services.NonSequentialRaySourceInfo;
using Library = OpticalSystemDesign.Application.Services.NonSequentialSourceLibrary;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialSourceLibraryTests
{
    [Fact]
    public void SourceLibraryLabelsComeFromTheEmbeddedCatalog()
    {
        Assert.Equal("Source library", OpticalSystemDesign.App.Services.UiLocalization.Text("光源库", "en-US"));
        Assert.Equal("ライブラリに追加", OpticalSystemDesign.App.Services.UiLocalization.Text("导入到库", "ja-JP"));
        Assert.Equal("Paired spectrum · {0}", OpticalSystemDesign.App.Services.UiLocalization.Text("配套光谱 · {0}", "en-US"));
    }

    private const string Dat = "1 4\n5 2 3 0 0 1 1\n";
    private const string Spectrum = "# Radiometric weights in micrometers\n0.410 0\n0.455 3\n0.525 1";
    private const string Ies = "IESNA:LM-63-2002\nTILT=NONE\n1 1000 1 3 1 1 2 0 0 0 1 1 1\n0 45 90\n0\n100 50 0";
    private static MemoryStream Data(string text) => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void SpcdHasAnExplicitMicrometerAxisAndPreservesTheCsvNanometerConvention()
    {
        var bands = Info.ReadSpectrum(Spectrum, "input.SPCD");
        Assert.Equal(455, bands[1].Nanometers, 8);
        Assert.Equal(.75, bands[1].RelativePower);
        Assert.Equal(.455, Info.ReadSpectrum(Spectrum, "input.csv")[1].Nanometers, 8);
        foreach (var bad in new[] { ".4 1\n.5 1", ".45 0\n.44 1\n.6 1", ".4 1\n.4 1\n.5 1", ".4 0\n.5 0\n.6 0",
                     ".4 0\n.5 1\n1e308 1", string.Join('\n', Enumerable.Range(400, 201).Select(i => $"0.{i} 1")) })
            Assert.Throws<InvalidDataException>(() => Info.ReadSpectrum(bad, "bad.spcd"));
    }

    [Fact]
    public void ImportsPersistWithoutOverwritingAndRevisionMismatchesNeverAssignAnotherSpectrum()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var store = new Library(files.Path("Objects/Sources"));
        const string name = "rayfile_Sample_CG_100k_20231010_Zemax.DAT";
        const string paired = "Sample_CG_20231010_spectrum.spcd";
        Assert.Empty(store.Scan());
        store.Import(name, Data(Dat));
        store.Import(name, Data(Dat));
        Assert.Throws<IOException>(() => store.Import(name, Data(Dat.Replace("5 2", "6 2"))));
        Assert.Throws<InvalidDataException>(() => store.Import("../wrong.dat", Data(Dat)));
        Assert.Throws<InvalidDataException>(() => store.Import("wrong.dat", Data("corrupt")));
        Assert.Throws<InvalidDataException>(() => store.Import("wrong.txt", Data("1,-3")));
        store.Import("Sample_CG_20231011_spectrum.spcd", Data(Spectrum));
        store.Import("Sample_G_20231010_spectrum.spcd", Data(Spectrum));
        Assert.Null(store.Scan().Single(x => x.Type == Library.Kind.Rays).Companion);
        store.Import(paired, Data(Spectrum));
        store.Import("wide.ies", Data(Ies));
        store = new Library(store.Root);
        Assert.Equal(Dat, File.ReadAllText(Path.Combine(store.Root, "Source Files", name)));
        Assert.Equal(Spectrum, File.ReadAllText(Path.Combine(store.Root, "Spectrum Files", paired)));
        Assert.Equal(Ies, File.ReadAllText(Path.Combine(store.Root, "IESNA", "wide.ies")));
        var list = store.Scan();
        var selected = list.Single(x => x.Type == Library.Kind.Rays);
        Assert.Equal(paired, selected.Companion);
        Assert.Equal(3, store.Load(selected).Source!.Bands.Count);
        Assert.Equal(Ies, store.Load(list.Single(x => x.Type == Library.Kind.Photometry)).Photometry);
        store.Import(Path.ChangeExtension(name, "csv"), Data("455,1"));
        Assert.Null(store.Scan().Single(x => x.Type == Library.Kind.Rays).Companion);
        File.WriteAllText(Path.Combine(store.Root, "Spectrum Files", paired), "broken");
        var preview = store.Load(selected);
        Assert.NotNull(preview.Warning);
        Assert.Equal(1, preview.Source!.RayCount);
        Assert.Empty(preview.Source.Bands);
    }

    [Fact]
    public async Task BrowserFiltersPreviewsRestoresAndReturnsOnlyTheChosenRays()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var store = new Library(files.Path("Objects/Sources"));
        store.Import("test.dat", Data(Dat));
        store.Import("test.spcd", Data(Spectrum));
        store.Import("test.ies", Data(Ies));
        store.Import("other.csv", Data("518,1"));
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            var browser = new NonSequentialRayLibraryWindow(store);
            T Field<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            void Tick(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task WaitFor(Func<bool> ready)
            {
                for (var i = 0; i < 250 && !ready(); i++) { await Task.Delay(10); Tick(browser); }
                Assert.True(ready());
            }
            try
            {
                browser.Show(); Tick(browser);
                await browser.RefreshLibraryAsync();
                var list = Field<ListBox>(browser, "source-library-files");
                Assert.Equal(4, list.ItemCount);
                Assert.Equal("test.spcd", browser.Current!.Origin);
                Assert.Equal(3, browser.Current.Bands.Count);
                browser.PreviewSpectrum("preview.txt", "565,1");
                Assert.Equal(565, Assert.Single(browser.Current.Bands).Nanometers);
                Field<Button>(browser, "ray-library-reset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(3, browser.Current.Bands.Count);
                var type = Field<ComboBox>(browser, "source-library-type");
                type.SelectedIndex = 3;
                await WaitFor(() => Field<TextBox>(browser, "source-library-ies").IsVisible);
                Assert.Null(browser.Current);
                type.SelectedIndex = 1;
                type.SelectedIndex = 2;
                await WaitFor(() => browser.Current?.Name == "other.csv");
                Assert.Null(browser.Current!.File);
                Assert.Equal(2, list.ItemCount);
                var search = Field<TextBox>(browser, "source-library-search");
                search.Text = "missing";
                await WaitFor(() => list.ItemCount == 0);
                Assert.Null(browser.Current);
                search.Text = "TEST";
                await WaitFor(() => browser.Current?.Name == "test.spcd");
                var picker = new NonSequentialRayLibraryWindow(store, true);
                var chosen = picker.ShowDialog<RayFile?>(browser); Tick(picker);
                await picker.RefreshLibraryAsync();
                Assert.Equal(1, Field<ListBox>(picker, "source-library-files").ItemCount);
                Field<Button>(picker, "source-library-choose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("test.dat", (await chosen)!.FileName);
            }
            finally { foreach (var child in browser.OwnedWindows.ToArray()) child.Close(); browser.Close(); }
        }, CancellationToken.None);
    }
}
