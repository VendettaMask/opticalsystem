using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class LaboratoryRibbonTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public async Task MicroOpticsOnlyRunsOnRequestAndLocksAllMutationPathsUntilExit()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Click(string key) => Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var ribbon = lab.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                void Page(int tab)
                {
                    ribbon.SelectedIndex = tab;
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                }
                void Capture(string state)
                {
                    if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } dir) return;
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = lab.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(dir, $"fdtd-{state}.png"), PngBitmapEncoderOptions.Default);
                }
                Page(1);
                var neverRun = lab.SpectrumCalculation;
                var radius = Find<TextBox>("radius");
                radius.Text = "90";
                radius.RaiseEvent(new Avalonia.Input.KeyEventArgs
                    { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
                Assert.Equal(90, lab.Scene.Structures[0].Radius);
                Click("tool-new");
                Assert.Empty(lab.Scene.Structures);
                Page(0);
                Click("tool-undo");
                Assert.Equal(90, lab.Scene.Structures[0].Radius);
                Page(4);
                Click("tool-solver");
                Click("node-source");
                Page(4);
                var z = Find<TextBox>("source-z");
                var original = z.Text;
                z.Text = "1";
                Click("tool-run");
                Assert.Same(neverRun, lab.SpectrumCalculation);
                Assert.True(Find<Button>("apply").IsEffectivelyEnabled);
                Find<TextBox>("source-z").Text = original;
                Click("apply");
                Assert.Same(neverRun, lab.SpectrumCalculation);
                Page(4);
                Capture("ready");
                var snapshot = lab.Scene;
                var examples = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                Click("tool-run");
                var active = lab.SpectrumCalculation;
                Assert.NotSame(neverRun, active);
                Page(4);
                Capture("running");
                examples.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Page(0);
                foreach (var name in new[] { "new", "open", "undo", "redo", "examples" })
                    Assert.False(Find<Button>("tool-" + name).IsEnabled);
                Click("tool-undo");
                Page(1);
                foreach (var name in new[] { "box", "cylinder", "array", "scan", "run" })
                    Assert.False(Find<Button>("tool-" + name).IsEnabled);
                Click("tool-box");
                Click("node-obj-0");
                Page(1);
                Assert.False(Find<TextBox>("radius").IsEffectivelyEnabled);
                Click("apply");
                Assert.Same(snapshot, lab.Scene);
                Click("tool-stop");
                Assert.False(Find<Button>("tool-box").IsEnabled);
                await active;
                Dispatcher.UIThread.RunJobs();
                Assert.True(Find<TextBox>("radius").IsEffectivelyEnabled);
                Assert.True(Find<Button>("tool-box").IsEnabled);
                Assert.Empty(Find<NanoSpectrum>("spectrum").Data);
                Click("tool-run");
                var closing = lab.SpectrumCalculation;
                lab.Close();
                await closing;
                Assert.True(closing.IsCompletedSuccessfully);
            }
            finally { if (lab.IsVisible) lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsCutoffKeepsRawPowerOutOfThePlotAndAngularResults()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Click(string key) => Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Update() { Dispatcher.UIThread.RunJobs(); lab.UpdateLayout(); }
                lab.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs")).SelectedIndex = 4;
                Update();
                var menu = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                menu.Items.OfType<MenuItem>().Single(m => m.Name == "nano-example-step-grating")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Click("node-source");
                Update();
                Find<TextBox>("incidence").Text = "30";
                Find<TextBox>("azimuth").Text = "90";
                Click("tool-solver");
                Click("tool-region");
                Update();
                Find<CheckBox>("bloch").IsChecked = true;
                Find<CheckBox>("bloch-extend").IsChecked = false;
                Find<TextBox>("bloch-first").Text = Find<TextBox>("bloch-last").Text = "600";
                Find<TextBox>("time-fs").Text = "100";
                Click("tool-run");
                await lab.SpectrumCalculation;
                Update();
                var point = Assert.Single(Find<NanoSpectrum>("spectrum").Data);
                Assert.NotNull(point.Cutoff);
                Assert.False(point.Resolved);
                Click("output-tab-1");
                Update();
                var table = Find<DataGrid>("preview-table");
                var row = Assert.Single(table.ItemsSource.Cast<object>());
                object? Read(string name) => row.GetType().GetProperty(name)!.GetValue(row);
                Assert.Equal(UiLocalization.Text("截止未核验"), Read("Method"));
                Assert.Equal(point.OriginalSample().Transmission, Read("PulseT"));
                Assert.Equal(point.OriginalSample().Reflection, Read("PulseR"));
                foreach (var key in new[] { "Transmission", "Reflection", "PowerBalance", "DetectedTransmission", "DetectedReflection" })
                    Assert.Null(Read(key));
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("时域 T")));
                Click("output-tab-3");
                Update();
                Assert.Empty(Find<DataGrid>("angle-orders").ItemsSource.Cast<object>());
                Assert.True(Find<Button>("tool-run").IsEnabled);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsFiniteArrayRunsOnlyOnRequestAndPublishesFieldsWithoutSpectra()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key)
                {
                    Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render();
                }
                var ribbon = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedIndex = 4;
                Render();
                ribbon.SelectedIndex = 0;
                Render();
                var export = Find<Button>("tool-export-fdtd");
                var exportMenu = Assert.IsType<MenuFlyout>(export.Flyout);
                Assert.False(export.IsEnabled);
                ribbon.SelectedIndex = 4;
                Render();
                var examples = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                void Capture(string suffix)
                {
                    Render();
                    if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } dir) return;
                    using var image = lab.CaptureRenderedFrame();
                    Assert.NotNull(image);
                    image.Save(Path.Combine(dir, $"meep-field-{suffix}.png"), PngBitmapEncoderOptions.Default);
                }
                var idle = lab.SpectrumCalculation;
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-dipole")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Assert.Same(idle, lab.SpectrumCalculation);
                Assert.Equal(9, NanoFiniteSolver.Plan(lab.Scene).ObjectCount);
                Assert.False(Find<Button>("tool-rcwa").IsEnabled);
                Assert.Contains("20 × 18 × 22", Find<TextBlock>("finite-preview").Text);
                Assert.NotNull(Find<Button>("finite-output-0"));
                Assert.DoesNotContain(lab.GetVisualDescendants(), c => c is Button { Name: "nano-output-tab-0" });
                Capture("finite");
                Click("node-source");
                Assert.Equal(1, Find<ComboBox>("dipole-axis").SelectedIndex);
                Assert.Equal("73", Find<TextBox>("dipole-z").Text);
                Assert.Same(idle, lab.SpectrumCalculation);
                Click("tool-run");
                Assert.False(Find<TextBox>("dipole-z").IsEffectivelyEnabled);
                Assert.False(Find<Button>("tool-periodic").IsEnabled);
                Assert.False(export.IsEnabled);
                await lab.SpectrumCalculation;
                Render();
                var plot = Find<NanoFieldPlot>("field-plot");
                var frame = Assert.IsType<NanoFieldSlice>(plot.Frame);
                Assert.Equal(NanoFieldComponent.Ey, frame.DipoleAxis);
                Assert.Equal(3973, frame.Step);
                Assert.Equal(0.04389046789860518, frame.Values[7 * 13 + 8].Real, 11);
                Assert.True(export.IsEnabled);
                Assert.Equal(2, exportMenu.Items.OfType<MenuItem>().Count(i => i.IsEnabled));
                var trace = Find<NanoTimePlot>("time-plot").Trace;
                Assert.NotNull(trace);
                Assert.Same(trace, frame.Trace);
                Assert.Equal(frame.Step + 1, trace.Samples.Count);
                Capture("finite-map");
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } directory)
                {
                    await NanoSceneFile.SaveAsync(Path.Combine(directory, "finite-3x3.micro.json"), lab.Scene);
                    foreach (var table in new[] { NanoFdtdTable.Field, NanoFdtdTable.Trace })
                        await NanoFdtdCsv.ExportAsync(Path.Combine(directory, $"finite-{table}.csv"), table, frame);
                }
                var electricRun = lab.SpectrumCalculation;
                var axis = Find<ComboBox>("dipole-axis");
                Assert.Equal(6, axis.ItemCount);
                axis.SelectedIndex = (int)NanoFieldComponent.Hy;
                Click("apply");
                Render();
                Assert.True(lab.Scene.Finite!.Dipole.IsMagnetic);
                Assert.Same(electricRun, lab.SpectrumCalculation);
                Assert.Null(plot.Frame);
                Assert.False(export.IsEnabled);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                var magnetic = Assert.IsType<NanoFieldSlice>(plot.Frame);
                Assert.Equal(NanoFieldComponent.Hy, magnetic.DipoleAxis);
                Assert.Equal(0.43971205748046105, magnetic.Values[7 * 13 + 8].Real, 11);
                Assert.Equal(-0.8258293151979021, magnetic.Values[7 * 13 + 8].Imaginary, 11);
                Assert.True(export.IsEnabled);
                Capture("finite-magnetic");
                var completed = lab.SpectrumCalculation;
                Find<TextBox>("dipole-z").Text = "81";
                Click("apply");
                Assert.Equal(81, lab.Scene.Finite!.Dipole.ZNm);
                Assert.Same(completed, lab.SpectrumCalculation);
                Assert.Null(plot.Frame);
                Assert.False(export.IsEnabled);
                Assert.DoesNotContain(lab.GetVisualDescendants(), c => c is Button { Name: "nano-finite-output-1" });
                Click("tool-run");
                Click("tool-stop");
                await lab.SpectrumCalculation;
                Render();
                Assert.Null(plot.Frame);
                Assert.False(export.IsEnabled);
                Click("tool-periodic");
                Assert.Null(lab.Scene.Finite);
                Assert.True(Find<Button>("tool-rcwa").IsEnabled);
                Assert.Empty(Find<NanoSpectrum>("spectrum").Data);
                Click("tool-finite");
                Assert.NotNull(lab.Scene.Finite);
                Assert.False(Find<Button>("tool-stop").IsEnabled);
                ribbon.SelectedIndex = 0;
                Render();
                Click("tool-new");
                Assert.Empty(lab.Scene.Structures);
                Assert.False(lab.Scene.AutoMesh);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsAdvancedSurfaceAndProbeCanBeAppliedAndRun()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key)
                {
                    Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render();
                }
                var ribbon = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedIndex = 4;
                Render();
                var examples = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                var idle = lab.SpectrumCalculation;
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-radiation")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Click("node-field");
                Assert.True(Find<CheckBox>("radiation").IsChecked);
                Assert.True(Find<CheckBox>("ldos").IsChecked);
                Find<CheckBox>("harminv").IsChecked = true;
                Find<TextBox>("res-start").Text = "10";
                Click("apply");
                Assert.Same(idle, lab.SpectrumCalculation);
                Assert.Equal(10, lab.Scene.FieldMonitor!.Probe!.Resonance!.FromFs);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                var data = lab.CaptureProject().FiniteField!;
                Assert.NotNull(data.Trace!.Resonances);
                Assert.NotNull(data.Radiation!.Ldos);
                Assert.Equal(6, data.Radiation.FarField.Length);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } dir)
                {
                    using var capture = lab.CaptureRenderedFrame();
                    Assert.NotNull(capture);
                    capture.Save(Path.Combine(dir, "finite-radiation.png"), PngBitmapEncoderOptions.Default);
                    await NanoFdtdCsv.ExportAsync(Path.Combine(dir, "modes.csv"), NanoFdtdTable.Resonances, data);
                }
                Click("node-field");
                Find<CheckBox>("radiation").IsChecked = false;
                Click("apply");
                Assert.Null(lab.Scene.Finite!.Radiation);
                Assert.Null(lab.CaptureProject().FiniteField);
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-cw")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Click("node-mesh");
                Assert.True(Find<CheckBox>("cw").IsChecked);
                var eigen = Find<CheckBox>("eigen");
                Assert.False(eigen.IsChecked);
                eigen.IsChecked = true;
                Find<TextBox>("eigen-max").Text = "3";
                Click("apply");
                Assert.Equal(3, lab.Scene.Finite!.SolveCw!.EigenSearch!.MaximumSteps);
                Find<CheckBox>("eigen").IsChecked = false;
                Assert.Equal("2.25", Find<TextBox>("cw-epsilon").Text);
                Assert.Contains("BiCGSTAB(4)", Find<TextBlock>("mesh-preview").Text);
                Find<TextBox>("threads").Text = "2";
                Click("apply");
                Assert.Equal(2, lab.Scene.Finite!.Threads);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Assert.True(lab.CaptureProject().FiniteField!.ContinuousWave!.RelativeResidual <= 1e-10);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } results)
                {
                    using var capture = lab.CaptureRenderedFrame();
                    Assert.NotNull(capture);
                    capture.Save(Path.Combine(results, "steady-state.png"), PngBitmapEncoderOptions.Default);
                }
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-modes")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Click("node-source");
                Assert.True(Find<CheckBox>("mode-source").IsChecked);
                Click("node-field");
                Assert.True(Find<CheckBox>("decompose").IsChecked);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Assert.Equal(2, lab.CaptureProject().FiniteField!.Radiation!.Modes!.Length);
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-media")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Click("node-source");
                Assert.True(Find<CheckBox>("beam").IsChecked);
                var beam = Find<TextBox>("beam-json");
                Assert.Contains("WaistNm", beam.Text);
                beam.Text = NanoSceneFile.FormatParameters(lab.Scene.Finite!.Source!.Beam! with { WaistNm = 90 });
                Click("apply");
                Assert.Equal(90, lab.Scene.Finite!.Source!.Beam!.WaistNm);
                Click("node-materials");
                Click("node-mat-1");
                Assert.True(Find<CheckBox>("media").IsChecked);
                Assert.Contains("GyroLorentz", Find<TextBox>("media-json").Text);
                Find<TextBox>("random-seed").Text = "123";
                Click("apply");
                Assert.Equal(123u, lab.Scene.Finite!.RandomSeed);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } mediaDir)
                {
                    using var capture = lab.CaptureRenderedFrame();
                    Assert.NotNull(capture);
                    capture.Save(Path.Combine(mediaDir, "materials.png"), PngBitmapEncoderOptions.Default);
                }
                Click("node-field");
                Assert.True(Find<CheckBox>("centered-flux").IsChecked);
                Assert.True(Find<CheckBox>("energy").IsChecked);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Assert.True(lab.CaptureProject().FiniteField!.Radiation!.Flux > 0);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsMixedFieldsAreEditableAndRestoreWithoutRunning()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key)
                {
                    Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render();
                }
                var ribbon = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedIndex = 4;
                Render();
                var examples = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                var idle = lab.SpectrumCalculation;
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-mixed")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Click("node-obj-0");
                Assert.Contains("110", Find<TextBox>("voxel-mask").Text);
                Click("node-source");
                Find<ComboBox>("source-list").SelectedIndex = 1;
                Render();
                Assert.Equal((int)NanoFieldComponent.Hy, Find<ComboBox>("dipole-axis").SelectedIndex);
                Click("source-add");
                Assert.Equal(3, lab.Scene.Finite!.Sources(lab.Scene).Count());
                Click("source-remove");
                Assert.Equal(2, lab.Scene.Finite!.Sources(lab.Scene).Count());
                Click("node-field");
                Find<ComboBox>("monitor-list").SelectedIndex = 1;
                Render();
                Assert.Equal("550", Find<TextBox>("field-wavelength").Text);
                Click("monitor-add");
                Assert.Equal(3, lab.Scene.Monitors.Count());
                Click("monitor-remove");
                Assert.Equal(2, lab.Scene.Monitors.Count());
                Assert.Same(idle, lab.SpectrumCalculation);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                var first = Find<NanoFieldPlot>("field-plot").Frame!;
                Assert.Equal(NanoFieldComponent.Hy, first.Monitor.Component);
                var file = Path.GetTempFileName();
                try
                {
                    var task = lab.SpectrumCalculation;
                    await NanoSceneFile.SaveProjectAsync(file, lab.CaptureProject());
                    Click("node-source");
                    Find<TextBox>("amplitude").Text = "2";
                    Click("apply");
                    Assert.Null(lab.CaptureProject().FiniteField);
                    lab.RestoreProject(await NanoSceneFile.LoadProjectAsync(file));
                    Render();
                    Assert.Same(task, lab.SpectrumCalculation);
                    Find<ComboBox>("map-picker").SelectedIndex = 1;
                    Render();
                    var second = Find<NanoFieldPlot>("field-plot").Frame!;
                    Assert.Equal(NanoFieldComponent.Ex, second.Monitor.Component);
                    Assert.Equal(550, second.Monitor.WavelengthNm);
                    Assert.Equal(first.AdditionalFields.Single().Values.ToArray(), second.Values.ToArray());
                    Assert.Equal(first.AdditionalFields.Single().Trace!.Samples.ToArray(), second.Trace!.Samples.ToArray());
                    Click("node-field");
                    Find<ComboBox>("monitor-list").SelectedIndex = 1;
                    Render();
                    if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } dir)
                    {
                        using var capture = lab.CaptureRenderedFrame();
                        Assert.NotNull(capture);
                        capture.Save(Path.Combine(dir, "finite-mixed.png"), PngBitmapEncoderOptions.Default);
                        Click("view-tab-1");
                        using var mapCapture = lab.CaptureRenderedFrame();
                        Assert.NotNull(mapCapture);
                        mapCapture.Save(Path.Combine(dir, "mixed-map.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                finally { File.Delete(file); }
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsFiniteBooleanCanEditSourcesAndVerifyTheObliqueMap()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key)
                {
                    Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render();
                }
                var ribbon = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedIndex = 4;
                Render();
                var examples = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                var idle = lab.SpectrumCalculation;
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-finite-boolean")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                Click("node-obj-0");
                Assert.Contains("-53,-37", Find<TextBox>("vertices").Text);
                Click("apply");
                Click("node-obj-1");
                Assert.Equal(1, Find<ComboBox>("operation").SelectedIndex);
                Click("move-down");
                Assert.Equal(NanoOperation.Difference, lab.Scene.Structures[2].Operation);
                Click("move-up");
                Assert.Equal(NanoOperation.Difference, lab.Scene.Structures[1].Operation);
                Click("node-obj-2");
                Assert.Equal(2, Find<ComboBox>("operation").SelectedIndex);
                Click("node-source");
                Assert.Equal("67", Find<TextBox>("extent-x").Text);
                Find<ComboBox>("waveform").SelectedIndex = 1;
                Find<TextBox>("cw-end").Text = "12";
                Click("apply");
                Assert.Equal(12d, lab.Scene.Finite!.Source!.EndFs);
                Find<ComboBox>("waveform").SelectedIndex = 0;
                Click("apply");
                Assert.Null(lab.Scene.Finite!.Source!.EndFs);
                Click("node-mesh");
                var check = Find<CheckBox>("check-mesh");
                Assert.True(check.IsVisible);
                Assert.True(check.IsChecked);
                Click("node-field");
                Assert.Equal((int)NanoFieldPlane.Oblique, Find<ComboBox>("field-plane").SelectedIndex);
                Assert.Equal("30", Find<TextBox>("cut-tilt").Text);
                Click("apply");
                Assert.Same(idle, lab.SpectrumCalculation);
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                var monitorPlot = Find<NanoFieldPlot>("field-plot");
                var field = Assert.IsType<NanoFieldSlice>(monitorPlot.Frame);
                Assert.False(field.FieldMesh!.Passed);
                Assert.Equal(0.16730645408053116, field.FieldMesh.RelativeDifference!.Value, 11);
                Assert.Equal(7945, field.Step);
                Assert.Equal(new Point(.5,.5), NanoFieldPlot.ProbePosition(field));
                ribbon.SelectedIndex = 0;
                Render();
                Assert.True(Find<Button>("tool-export-fdtd").IsEnabled);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } dir)
                {
                    Click("finite-output-0");
                    using var capture = lab.CaptureRenderedFrame();
                    Assert.NotNull(capture);
                    capture.Save(Path.Combine(dir, "finite-pair.png"), PngBitmapEncoderOptions.Default);
                }
                ribbon.SelectedIndex = 4;
                Render();
                Click("tool-periodic");
                Assert.NotNull(lab.Scene.Finite);
                Click("node-mesh");
                Find<CheckBox>("check-mesh").IsChecked = false;
                Click("apply");
                Assert.False(lab.Scene.Finite!.VerifyMesh);
                Assert.Null(monitorPlot.Frame);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsFieldMonitorOnlyPublishesTheSelectedRunAndClearsStaleMaps()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key)
                {
                    Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Render();
                }
                var ribbon = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedIndex = 4;
                Render();
                ribbon.SelectedIndex = 0;
                Render();
                var export = Find<Button>("tool-export-fdtd");
                var exportMenu = Assert.IsType<MenuFlyout>(export.Flyout);
                Assert.False(export.IsEnabled);
                ribbon.SelectedIndex = 4;
                Render();
                var examples = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                examples.Items.OfType<MenuItem>().Single(i => i.Name == "nano-example-silica-grating")
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Render();
                var idle = lab.SpectrumCalculation;
                Click("tool-region");
                Find<TextBox>("time-fs").Text = "150";
                Find<CheckBox>("bloch").IsChecked = true;
                Find<CheckBox>("bloch-extend").IsChecked = false;
                Find<TextBox>("bloch-first").Text = Find<TextBox>("bloch-last").Text = "600";
                Click("tool-solver");
                Assert.False(Find<Button>("view-tab-1").IsEnabled);
                Click("node-field");
                Find<CheckBox>("record-field").IsChecked = true;
                Find<ComboBox>("field-plane").SelectedIndex = (int)NanoFieldPlane.YZ;
                Find<ComboBox>("field-component").SelectedIndex = (int)NanoFieldComponent.Hy;
                Find<CheckBox>("record-probe").IsChecked = true;
                Find<TextBox>("probe-z").Text = "120";
                Click("apply");
                Assert.True(Find<Button>("view-tab-1").IsEnabled);
                Assert.Same(idle, lab.SpectrumCalculation);
                Assert.Null(Find<NanoFieldPlot>("field-plot").Frame);
                Click("tool-run");
                Assert.False(Find<CheckBox>("record-field").IsEffectivelyEnabled);
                Assert.False(Find<TextBox>("probe-z").IsEffectivelyEnabled);
                Assert.False(export.IsEnabled);
                var running = lab.SpectrumCalculation;
                var pause = Find<CheckBox>("pause-fields");
                Assert.True(pause.IsEffectivelyEnabled);
                pause.IsChecked = true;
                Assert.Same(running, lab.SpectrumCalculation);
                await running;
                Assert.False(pause.IsChecked);
                Assert.False(pause.IsEnabled);
                Render();
                var plot = Find<NanoFieldPlot>("field-plot");
                var sample = Assert.Single(Find<NanoSpectrum>("spectrum").Data);
                var frame = Assert.IsType<NanoFieldSlice>(plot.Frame);
                Assert.Same(sample.Field, frame);
                Assert.True(frame.IsFrequencyDomain);
                Assert.Equal(NanoFieldComponent.Hy, frame.Monitor.Component);
                Assert.Contains(frame.Values, z => z.Magnitude > 0);
                Assert.True(double.IsNaN(NanoFieldPlot.DisplayPhase(System.Numerics.Complex.Zero, 0)));
                Assert.True(double.IsNaN(NanoFieldPlot.DisplayPhase(new(0, 1e-7), 1)));
                Assert.Equal(90, NanoFieldPlot.DisplayPhase(System.Numerics.Complex.ImaginaryOne, 1), 9);
                var completed = lab.SpectrumCalculation;
                Assert.True(export.IsEnabled);
                var options = exportMenu.Items.OfType<MenuItem>().ToArray();
                Assert.Equal(6, options.Length);
                Assert.False(Assert.Single(options, item => item.Name == "nano-export-resonances").IsEnabled);
                Assert.All(options.Where(item => item.Name != "nano-export-resonances"), item => Assert.True(item.IsEnabled));
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } csv)
                    foreach (var table in Enum.GetValues<NanoFdtdTable>().Where(t => t != NanoFdtdTable.Resonances))
                        await NanoFdtdCsv.ExportAsync(Path.Combine(csv, $"fdtd-{table.ToString().ToLowerInvariant()}.csv"), table, [sample]);
                Assert.Same(completed, lab.SpectrumCalculation);
                Assert.False(frame.Dielectric!.UsesLorentzPoles);
                Assert.Equal(frame.Values.Count, frame.Dielectric.Permittivity.Count);
                foreach (var i in new[] { 0, 1, 2, 3, 4 })
                {
                    Find<ComboBox>("field-mode").SelectedIndex = i;
                    Render();
                    Assert.Same(completed, lab.SpectrumCalculation);
                    if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } dir) continue;
                    using var capture = lab.CaptureRenderedFrame();
                    Assert.NotNull(capture);
                    capture.Save(Path.Combine(dir, $"meep-field-{i}.png"), PngBitmapEncoderOptions.Default);
                }
                Click("output-tab-4");
                var timePlot = Find<NanoTimePlot>("time-plot");
                var trace = Assert.IsType<NanoTimeTrace>(timePlot.Trace);
                Assert.Same(frame.Trace, trace);
                Assert.Equal(frame.Step + 1, trace.Samples.Count);
                Assert.Equal(120, trace.Probe.ZNm);
                var marker = Assert.IsType<Avalonia.Point>(NanoFieldPlot.ProbePosition(frame));
                Assert.Equal(.5125, marker.X, 10);
                Assert.Equal(1 - (120 - frame.BottomNm + frame.DvNm / 2) / (frame.Height * frame.DvNm), marker.Y, 10);
                Assert.Null(NanoFieldPlot.ProbePosition(frame with { Monitor = frame.Monitor with { OffsetNm = 1 } }));
                Assert.NotEmpty(trace.Windows);
                Find<ComboBox>("field-mode").SelectedIndex = 0;
                foreach (var i in new[] { 0, 1, 2, 3 })
                {
                    Find<ComboBox>("probe-mode").SelectedIndex = i;
                    Render();
                    Assert.Same(completed, lab.SpectrumCalculation);
                    if (i == 3) Assert.Same(trace.Windows, Find<DataGrid>("decay-table").ItemsSource);
                    if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } folder) continue;
                    using var image = lab.CaptureRenderedFrame();
                    Assert.NotNull(image);
                    image.Save(Path.Combine(folder, $"meep-field-probe{i}.png"), PngBitmapEncoderOptions.Default);
                }
                Find<ComboBox>("probe-mode").SelectedIndex = 0;
                lab.WindowState = WindowState.Normal;
                lab.Width = 1150;
                lab.Height = 760;
                Render();
                Assert.Same(completed, lab.SpectrumCalculation);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } compact)
                {
                    using var image = lab.CaptureRenderedFrame();
                    Assert.NotNull(image);
                    image.Save(Path.Combine(compact, "meep-field-compact.png"), PngBitmapEncoderOptions.Default);
                }
                Find<TextBox>("field-offset").Text = "25";
                Click("apply");
                Assert.Null(plot.Frame);
                Assert.Null(timePlot.Trace);
                Assert.False(export.IsEnabled);
                Assert.DoesNotContain(lab.GetVisualDescendants().OfType<Button>(), b => b.Name == "nano-output-tab-4");
                Click("tool-run");
                Find<Button>("tool-stop").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await lab.SpectrumCalculation;
                Render();
                Assert.Null(plot.Frame);
                Assert.False(export.IsEnabled);
                Find<CheckBox>("record-field").IsChecked = false;
                Click("apply");
                Assert.False(Find<Button>("view-tab-1").IsEnabled);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsPmlCanBePreviewedClearedAndUndoneWithoutStartingTheSolver()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(() =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Click(string key)
                {
                    Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                }
                var idle = lab.SpectrumCalculation;
                var ribbon = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();
                Click("tool-region");
                Assert.False(Find<CheckBox>("custom-pml").IsChecked);
                Find<CheckBox>("custom-pml").IsChecked = true;
                var thickness = Find<TextBox>("pml-thickness");
                Assert.Equal("160", thickness.Text);
                thickness.Text = "320";
                Find<TextBox>("pml-reflection").Text = "1E-12";
                Find<TextBox>("pml-stretch").Text = "2";
                Click("tool-solver");
                var options = new NanoPmlOptions(320, 1e-12, 2);
                Assert.Equal(options, lab.Scene.Pml);
                Click("tool-mesh");
                Assert.Contains("320 nm", Find<TextBlock>("mesh-preview").Text);
                Click("tool-region");
                Find<TextBox>("pml-stretch").Text = "0";
                Click("apply");
                Assert.Equal(options, lab.Scene.Pml);
                Find<CheckBox>("custom-pml").IsChecked = false;
                Click("apply");
                Assert.Null(lab.Scene.Pml);
                ribbon.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                Click("tool-undo");
                Assert.Equal(options, lab.Scene.Pml);
                Click("node-source");
                Assert.False(Find<CheckBox>("custom-pulse").IsChecked);
                Find<CheckBox>("custom-pulse").IsChecked = true;
                Find<TextBox>("pulse-width").Text = "2.5";
                Click("apply");
                Assert.Equal(2.5, lab.Scene.GaussianWidthFs);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } dir)
                {
                    using var capture = lab.CaptureRenderedFrame();
                    Assert.NotNull(capture);
                    capture.Save(Path.Combine(dir, "meep-field-source.png"), PngBitmapEncoderOptions.Default);
                }
                Find<TextBox>("pulse-width").Text = "-1";
                Click("apply");
                Assert.Equal(2.5, lab.Scene.GaussianWidthFs);
                Find<CheckBox>("custom-pulse").IsChecked = false;
                Click("apply");
                Assert.Null(lab.Scene.GaussianWidthFs);
                Click("tool-undo");
                Assert.Equal(2.5, lab.Scene.GaussianWidthFs);
                Assert.Same(idle, lab.SpectrumCalculation);
                Assert.Empty(Find<NanoSpectrum>("spectrum").Data);
                return Task.CompletedTask;
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsS4ControlsApplySelectedFormAndDisableIgnoredOptions()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                Assert.True(lab.SpectrumCalculation.IsCompletedSuccessfully);
                Dispatcher.UIThread.RunJobs();
                T Find<T>(string key) where T : Control =>
                    lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Click(string key) => Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs")).SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();
                Click("tool-region");
                Dispatcher.UIThread.RunJobs();
                Find<CheckBox>("precision").IsChecked = true;
                Find<TextBox>("precision-order").Text = "3";
                var form = Find<ComboBox>("s4-form");
                Assert.Equal(10, form.ItemCount);
                Assert.False(Find<TextBox>("s4-resolution").IsEnabled);
                var lanczos = Find<CheckBox>("s4-lanczos");
                lanczos.IsChecked = true;
                foreach (var value in new[] { NanoS4Form.Subpixel, NanoS4Form.Experimental })
                {
                    form.SelectedIndex = (int)value;
                    Assert.False(lanczos.IsEnabled);
                    Assert.False(lanczos.IsChecked);
                    Assert.False(Find<TextBox>("s4-width").IsEnabled);
                }
                form.SelectedIndex = (int)NanoS4Form.FftJones;
                Assert.True(Find<TextBox>("s4-resolution").IsEnabled);
                Find<CheckBox>("s4-circular").IsChecked = true;
                lanczos.IsChecked = true;
                Find<TextBox>("s4-width").Text = "1.25";
                Find<TextBox>("s4-power").Text = "2";
                lab.WindowState = WindowState.Normal;
                foreach (var (width, height) in new[] { (1586, 992), (1280, 800) })
                {
                    lab.Width = width;
                    lab.Height = height;
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    Find<TextBox>("s4-power").BringIntoView();
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    var power = Find<TextBox>("s4-power");
                    Assert.True(power.Bounds.Width > 0 && power.Bounds.Height > 0);
                    Assert.True(form.Bounds.Width > 1.5 * power.Bounds.Width);
                    var bottom = power.TranslatePoint(new Point(0, power.Bounds.Height), lab)!.Value.Y;
                    Assert.True(bottom <= Find<Button>("apply").TranslatePoint(default, lab)!.Value.Y + 1);
                    if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } dir) continue;
                    using var frame = lab.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(dir, $"s4-options-{width}.png"), PngBitmapEncoderOptions.Default);
                }
                Click("tool-rcwa");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(new NanoS4Options(NanoS4Form.FftJones, 8, true, 1.25, 2, true), lab.Scene.S4);
                Assert.NotNull(Assert.Single(Find<NanoSpectrum>("spectrum").Data).OrderReview!.Direct);
                Click("tool-region");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal((int)NanoS4Form.FftJones, Find<ComboBox>("s4-form").SelectedIndex);
                Assert.True(Find<CheckBox>("s4-circular").IsChecked);
                Assert.True(Find<CheckBox>("s4-lanczos").IsChecked);
                Assert.Equal("1.25", Find<TextBox>("s4-width").Text);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsPrecisionRoundTripsFractionalWavelengthThroughPlotAndTable()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                Assert.True(lab.SpectrumCalculation.IsCompletedSuccessfully);
                Dispatcher.UIThread.RunJobs();
                T Find<T>(string key) where T : Control => lab.GetVisualDescendants().OfType<T>().Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key) => Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs")).SelectedIndex = 4;
                Render();
                Click("tool-region");
                Render();
                Find<CheckBox>("precision").IsChecked = true;
                Assert.True(Find<CheckBox>("circular-normals").IsEnabled);
                Find<CheckBox>("circular-normals").IsChecked = true;
                Find<TextBox>("precision-order").Text = "4";
                Click("tool-rcwa");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Assert.NotNull(Assert.Single(Find<NanoSpectrum>("spectrum").Data).OrderReview!.Direct);
                Click("output-tab-1");
                Render();
                Assert.Contains(Find<DataGrid>("preview-table").Columns,
                    c => c.IsVisible && Equals(c.Header, UiLocalization.Text("分解方法差上限")));
                var menu = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                menu.Items.OfType<MenuItem>().Single(m => m.Name == "nano-example-plate").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await lab.SpectrumCalculation;
                Render();
                Click("tool-region");
                Render();
                Find<CheckBox>("precision").IsChecked = true;
                Assert.False(Find<CheckBox>("bloch").IsEnabled);
                Assert.False(Find<CheckBox>("circular-normals").IsEnabled);
                Find<TextBox>("precision-first").Text = "573";
                Find<TextBox>("precision-last").Text = "573.5";
                Find<TextBox>("precision-step").Text = "0.25";
                Find<TextBox>("time-fs").Text = "100";
                Click("tool-rcwa");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                var data = Find<NanoSpectrum>("spectrum").Data;
                Assert.Equal(3, data.Count);
                Assert.True(data[1].OrderReview!.Consistent);
                Click("output-tab-1");
                Render();
                var table = Find<DataGrid>("preview-table");
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("高阶 T")));
                Assert.DoesNotContain(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("分解方法差上限")));
                Click("output-tab-3");
                Render();
                var selector = Find<ComboBox>("angle-wavelength");
                selector.SelectedIndex = 1;
                Assert.Equal(573.25, selector.SelectedItem);
                Click("tool-solver");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Click("output-tab-0");
                Render();
                Assert.Equal(3, Find<NanoSpectrum>("spectrum").Data.Count);
                Assert.All(Find<NanoSpectrum>("spectrum").Data, s =>
                {
                    Assert.NotNull(s.OriginalSample().BlochReview);
                    Assert.NotNull(s.MeshReview);
                    Assert.Null(s.OrderReview);
                });
                Click("output-tab-1");
                Render();
                Assert.DoesNotContain(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("高阶 T")));
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("粗网格 T")));
                Click("tool-region");
                Render();
                Find<CheckBox>("precision").IsChecked = false;
                Click("tool-rcwa");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Assert.Null(lab.Scene.Precision);
                Assert.Equal(301, Find<NanoSpectrum>("spectrum").Data.Count);
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MicroOpticsMeshReviewRunsFromTheInspectorAndClearsOnSolverChange()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            var lab = new MicroOpticsWindow();
            try
            {
                lab.Show();
                Assert.True(lab.SpectrumCalculation.IsCompletedSuccessfully);
                Dispatcher.UIThread.RunJobs();
                T Find<T>(string key) where T : Control => lab.GetVisualDescendants().OfType<T>()
                    .Single(c => c.Name == "nano-" + key);
                void Render()
                {
                    Dispatcher.UIThread.RunJobs();
                    lab.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Click(string key) => Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var tools = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                tools.SelectedIndex = 4;
                Render();
                var references = Assert.IsType<MenuFlyout>(Find<Button>("tool-examples").Flyout);
                var plate = references.Items.OfType<MenuItem>().Single(m => m.Name == "nano-example-plate");
                plate.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await lab.SpectrumCalculation;
                Render();
                Click("tool-mesh");
                Render();
                Find<CheckBox>("subpixel").IsChecked = true;
                Find<CheckBox>("check-mesh").IsChecked = true;
                Click("tool-solver");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Assert.True(lab.Scene.CheckMesh && lab.Scene.SubpixelInterfaces);
                var data = Find<NanoSpectrum>("spectrum").Data;
                Assert.Equal(301, data.Count);
                Assert.True(data[150].MeshReview!.Consistent);
                Assert.NotNull(data[150].OriginalSample().BlochReview);
                Click("output-tab-1");
                Render();
                var table = Find<DataGrid>("preview-table");
                Assert.Equal(301, table.ItemsSource.Cast<object>().Count());
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("功率差上限")));
                Click("tool-region");
                Render();
                Assert.False(Find<CheckBox>("bloch-extend").IsEnabled);
                Find<CheckBox>("bloch").IsChecked = true;
                Assert.True(Find<CheckBox>("bloch-extend").IsEnabled);
                Assert.True(Find<CheckBox>("bloch-extend").IsChecked);
                Find<CheckBox>("bloch-extend").IsChecked = false;
                Find<TextBox>("bloch-first").Text = "574";
                Find<TextBox>("bloch-last").Text = "574";
                Find<TextBox>("time-fs").Text = "100";
                Click("tool-solver");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                var point = Assert.Single(Find<NanoSpectrum>("spectrum").Data);
                Assert.Equal(574, point.Wavelength);
                Assert.False(lab.Scene.BlochBand!.AutoExtend);
                Assert.NotNull(point.OriginalSample().BlochReview);
                Assert.NotNull(point.Polarized);
                Assert.NotNull(point.MeshReview);
                Click("output-tab-1");
                Render();
                Assert.Single(table.ItemsSource.Cast<object>());
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, "p · T"));
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("s 总时长 (fs)")));
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("p 网格差上限")));
                Assert.Contains(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("s 网格差上限")));
                Click("tool-rcwa");
                Click("tool-run");
                await lab.SpectrumCalculation;
                Render();
                Click("output-tab-1");
                Render();
                Assert.DoesNotContain(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("功率差上限")));
                Assert.DoesNotContain(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("s 总时长 (fs)")));
                Assert.DoesNotContain(table.Columns, c => c.IsVisible && Equals(c.Header, UiLocalization.Text("s 网格差上限")));
            }
            finally { lab.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(OpticalWorkbenchMode.Sequential, "zh-CN")]
    [InlineData(OpticalWorkbenchMode.NonSequential, "en-US")]
    [InlineData(OpticalWorkbenchMode.Sequential, "ja-JP")]
    public async Task MicroOpticsOpensOneIsolatedGratingDesigner(OpticalWorkbenchMode mode, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank", files.Path("glass"));
            var settings = new AppSettings { WorkbenchMode = mode.ToString(), Language = language, Theme = "Light" };
            var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("layouts")));
            try
            {
                main.Show();
                var ribbon = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedItem = ribbon.Items.OfType<TabItem>().Single(t =>
                    AutomationProperties.GetName(t) is "实验室" || AutomationProperties.GetName(t) == UiLocalization.Text("实验室"));
                Dispatcher.UIThread.RunJobs();
                main.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var buttons = ribbon.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-command")).ToArray();
                var entry = Assert.Single(buttons, b => AutomationProperties.GetAutomationId(b) == "ribbon-micro-optics-lab");
                Assert.True(entry.IsEffectivelyVisible && entry.Bounds.Width > 0);
                Assert.True(entry.IsEnabled);
                Assert.Equal(UiLocalization.Text("微纳光学设计"), AutomationProperties.GetName(entry));
                Assert.True(buttons.Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-open-stray-light-lab").IsEnabled);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } folder)
                {
                    using var frame = main.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    var area = new Rect(ribbon.TranslatePoint(default, main)!.Value, ribbon.Bounds.Size);
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(area.Size, 1), new Vector(96, 96));
                    using (var drawing = image.CreateDrawingContext()) drawing.DrawImage(frame, area, new Rect(area.Size));
                    image.Save(Path.Combine(folder, $"{mode}-{language}.png"), PngBitmapEncoderOptions.Default);
                }
                var before = app.Documents.GetSnapshot();
                entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var lab = Assert.Single(main.OwnedWindows.OfType<MicroOpticsWindow>());
                try
                {
                    Assert.Same(main, lab.Owner);
                    void Render(string? view = null)
                    {
                        Dispatcher.UIThread.RunJobs();
                        lab.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        if (view == null || Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is not { } dir) return;
                        using var frame = lab.CaptureRenderedFrame();
                        Assert.NotNull(frame);
                        frame.Save(Path.Combine(dir, $"{view}-{language}.png"), PngBitmapEncoderOptions.Default);
                    }
                    T Find<T>(string name) where T : Control => lab.GetVisualDescendants().OfType<T>()
                        .Single(c => c.Name == "grating-" + name);
                    lab.WindowState = WindowState.Normal;
                    lab.Width = 1586; lab.Height = 992;
                    Render();
                    Assert.Empty(Studio<NanoSpectrum>("spectrum").Data);
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Render("studio");
                    if (language == "zh-CN")
                    {
                        try
                        {
                            foreach (var theme in new[] { "Dark", "Lumen", "Pixel", "Isekai" })
                            {
                                ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                                Render("studio-" + theme);
                                Assert.Equal(main.ActualThemeVariant, lab.ActualThemeVariant);
                                Assert.Equal(4, lab.GetVisualDescendants().OfType<NanoViewport>().Count());
                                if (theme is "Dark" or "Lumen")
                                {
                                    using var frame = lab.CaptureRenderedFrame();
                                    Assert.NotNull(frame);
                                    using var bytes = new MemoryStream();
                                    frame.Save(bytes, PngBitmapEncoderOptions.Default);
                                    using var pixels = SkiaSharp.SKBitmap.Decode(bytes.ToArray());
                                    foreach (var plot in lab.GetVisualDescendants().OfType<NanoDrawing>())
                                    {
                                        var probe = plot.TranslatePoint(new Point(5, 5), lab)!.Value;
                                        var color = pixels.GetPixel((int)probe.X, (int)probe.Y);
                                        Assert.True(color.Red < 128 && color.Green < 128 && color.Blue < 128,
                                            $"{theme} {plot.Name} retained a light background after switching themes.");
                                    }
                                }
                            }
                        }
                        finally
                        {
                            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                            Render();
                        }
                    }
                    var first = Assert.Single(lab.Scene.Structures);
                    Assert.Equal(7, first.CountX);
                    Assert.Equal(95, first.Radius);
                    Assert.Equal(4, lab.GetVisualDescendants().OfType<NanoViewport>().Count());
                    T Studio<T>(string name) where T : Control => lab.GetVisualDescendants().OfType<T>()
                        .Single(c => c.Name == "nano-" + name);
                    void Click(string name) => Studio<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var spectrum = Studio<NanoSpectrum>("spectrum");
                    var initial = spectrum.Data;
                    Assert.Equal(301, initial.Count);
                    var tools = Assert.Single(lab.GetVisualDescendants().OfType<TabControl>(), t => t.Classes.Contains("ribbon-tabs"));
                    if (language == "zh-CN")
                    {
                        tools.SelectedIndex = 4;
                        Render("default-rcwa");
                        Click("tool-solver");
                        Click("tool-run");
                        await lab.SpectrumCalculation;
                        Render("default-fdtd");
                        Assert.Equal(301, spectrum.Data.Count);
                        Assert.All(spectrum.Data, p => Assert.True(p.Resolved));
                        // Meep, 10 nm grid, 600 fs. Check the resonance as well as the center.
                        Assert.Equal(10, NanoSpectrumSolver.PlanMesh(lab.Scene).Step);
                        Assert.InRange(Math.Abs(spectrum.Data[50].Transmission - .2431683183), 0, .0005);
                        Assert.InRange(Math.Abs(spectrum.Data[150].Transmission - .8659226899), 0, .0005);
                        Assert.InRange(Math.Abs(spectrum.Data[150].Reflection - .1343091983), 0, .0005);
                        Click("tool-rcwa");
                        Click("tool-run");
                        await lab.SpectrumCalculation;
                        Assert.Equal(initial, spectrum.Data);
                        tools.SelectedIndex = 1;
                        Render();
                    }
                    Assert.Null(Studio<Button>("tool-run").Flyout);
                    Studio<TextBox>("radius").Text = "85";
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Assert.Equal(85, lab.Scene.Structures.Single().Radius);
                    Assert.NotEqual(initial[150].Transmission, spectrum.Data[150].Transmission);
                    Assert.Equal(new NanoRcwa(new NanoUnitCell(lab.Scene), 3).Sample(600), spectrum.Data[150]);
                    Click("view-tab-2");
                    Render();
                    var expanded = Studio<NanoSpectrum>("expanded-spectrum");
                    Assert.Same(spectrum.Data, expanded.Data);
                    Click("output-tab-1");
                    Render();
                    Assert.Same(expanded.Data, Studio<DataGrid>("preview-table").ItemsSource);
                    Studio<TextBox>("radius").Text = "300";
                    Click("tool-run");
                    Assert.Empty(expanded.Data);
                    Assert.Empty(spectrum.Data);
                    Assert.Equal(85, lab.Scene.Structures.Single().Radius);
                    Studio<TextBox>("radius").Text = "95";
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Render();
                    Assert.Equal(initial, expanded.Data);
                    Click("view-tab-0");
                    Render();
                    first = Assert.Single(lab.Scene.Structures);
                    Assert.False(Studio<Button>("view-tab-1").IsEnabled);
                    Click("nx-up");
                    Assert.Equal("8", Studio<TextBox>("nx").Text);
                    Click("nx-down");
                    Studio<TextBox>("radius").Text = "200";
                    Click("apply");
                    Assert.Same(first, lab.Scene.Structures[0]);
                    Studio<TextBox>("radius").Text = "80";
                    Studio<TextBox>("nx").Text = "5";
                    Click("apply");
                    Assert.Equal(80, lab.Scene.Structures[0].Radius);
                    Assert.Equal(5, lab.Scene.Structures[0].CountX);
                    Assert.Single(lab.GetVisualDescendants().OfType<Border>(), b => b.Name == "MainWindowTitleBar");
                    Assert.Contains("ribbon-command", Studio<Button>("tool-scan").Classes);
                    tools.SelectedIndex = 4; Render();
                    Assert.True(Studio<Button>("tool-solver").IsEnabled);
                    Assert.True(Studio<Button>("tool-rcwa").IsEnabled);
                    tools.SelectedIndex = 0; Render();
                    Click("tool-undo");
                    Assert.Equal(7, lab.Scene.Structures[0].CountX);
                    Click("tool-redo");
                    Assert.Empty(spectrum.Data);
                    tools.SelectedIndex = 1; Render();
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Assert.Equal(5, lab.Scene.Structures[0].CountX);
                    Assert.Equal(new NanoRcwa(new NanoUnitCell(lab.Scene), 3).Sample(600), spectrum.Data[150]);
                    tools.SelectedIndex = 1; Render();
                    lab.Width = 1280; lab.Height = 800;
                    Render("edited");
                    var apply = Studio<Button>("apply");
                    Assert.True(apply.TranslatePoint(new Point(0, apply.Bounds.Height), lab)!.Value.Y <= lab.Bounds.Height - 30);
                    var z = Studio<TextBox>("z");
                    Assert.True(z.TranslatePoint(new Point(0, z.Bounds.Height), lab)!.Value.Y <= apply.TranslatePoint(default, lab)!.Value.Y);
                    if (language == "zh-CN")
                    {
                        var scan = Studio<Button>("tool-scan");
                        Assert.True(scan.TranslatePoint(new Point(scan.Bounds.Width, 0), lab)!.Value.X <= lab.Bounds.Width);
                    }
                    Click("output-tab-1");
                    Render();
                    Assert.Equal(301, Studio<DataGrid>("preview-table").ItemsSource.Cast<object>().Count());
                    tools.SelectedIndex = 4;
                    Render();
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Render();
                    Assert.Same(spectrum, Studio<NanoSpectrum>("spectrum"));
                    Assert.Equal(301, spectrum.Data.Count);
                    Click("tool-mesh");
                    Render();
                    Assert.True(Studio<CheckBox>("auto-mesh").IsChecked);
                    Assert.Contains("Z 10", Studio<TextBlock>("mesh-preview").Text);
                    var meshCheck = Studio<CheckBox>("check-mesh");
                    var subpixel = Studio<CheckBox>("subpixel");
                    Assert.False(meshCheck.IsChecked);
                    Assert.False(subpixel.IsChecked);
                    meshCheck.IsChecked = true;
                    subpixel.IsChecked = true;
                    Assert.Contains("20 → 10", Studio<TextBlock>("mesh-preview").Text);
                    Studio<CheckBox>("auto-mesh").IsChecked = false;
                    Assert.Contains("20 → 10", Studio<TextBlock>("mesh-preview").Text);
                    meshCheck.IsChecked = false;
                    subpixel.IsChecked = false;
                    Assert.Contains("Z 20", Studio<TextBlock>("mesh-preview").Text);
                    Click("apply");
                    await lab.SpectrumCalculation;
                    Assert.False(lab.Scene.AutoMesh);
                    Studio<CheckBox>("auto-mesh").IsChecked = true;
                    Click("apply");
                    await lab.SpectrumCalculation;
                    Assert.True(lab.Scene.AutoMesh);
                    Click("tool-region");
                    Render();
                    Assert.Equal("3", Studio<TextBox>("order").Text);
                    Assert.Equal("600", Studio<TextBox>("time-fs").Text);
                    Studio<TextBox>("time-fs").Text = "350";
                    Studio<TextBox>("order").Text = "1";
                    var beforeRun = lab.SpectrumCalculation;
                    Click("tool-solver");
                    Assert.Same(beforeRun, lab.SpectrumCalculation);
                    Assert.Empty(spectrum.Data);
                    Assert.False(Studio<Button>("tool-stop").IsEnabled);
                    Click("tool-run");
                    Assert.Equal(NanoSolver.Fdtd, lab.Scene.Solver);
                    Assert.Equal(350, lab.Scene.TimeWindowFs);
                    Assert.True(Studio<Button>("tool-stop").IsEnabled);
                    Assert.True(Studio<Button>("footer-stop").IsVisible);
                    Assert.False(Studio<Button>("apply").IsEffectivelyEnabled);
                    Click("tool-stop");
                    Assert.False(Studio<Button>("tool-stop").IsEnabled);
                    Assert.False(Studio<Button>("tool-run").IsEnabled);
                    Assert.False(Studio<Button>("apply").IsEffectivelyEnabled);
                    await lab.SpectrumCalculation;
                    Assert.True(Studio<Button>("apply").IsEffectivelyEnabled);
                    Assert.False(Studio<Button>("footer-stop").IsVisible);
                    Assert.Empty(spectrum.Data);
                    Assert.False(Studio<Button>("tool-stop").IsEnabled);
                    Click("tool-run");
                    Assert.Equal(NanoSolver.Fdtd, lab.Scene.Solver);
                    var pending = lab.SpectrumCalculation;
                    Assert.False(Studio<Button>("tool-rcwa").IsEnabled);
                    Assert.False(Studio<Button>("tool-examples").IsEnabled);
                    Click("tool-rcwa");
                    Click("tool-run");
                    Assert.Same(pending, lab.SpectrumCalculation);
                    Assert.Equal(NanoSolver.Fdtd, lab.Scene.Solver);
                    Click("footer-stop");
                    await pending;
                    Assert.True(Studio<Button>("tool-rcwa").IsEnabled);
                    Click("tool-rcwa");
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Assert.Equal(NanoSolver.Rcwa, lab.Scene.Solver);
                    Assert.Equal(1, lab.Scene.FourierOrder);
                    Assert.Equal(new NanoRcwa(new NanoUnitCell(lab.Scene), 1).Sample(600), spectrum.Data[150]);
                    Render("rcwa");
                    var references = Assert.IsType<MenuFlyout>(Studio<Button>("tool-examples").Flyout);
                    var models = references.Items.OfType<MenuItem>().ToArray();
                    Assert.Equal(16, models.Length);
                    Assert.Single(models, m => m.Name == "nano-example-finite-media");
                    Assert.Single(models, m => m.Name == "nano-example-finite-modes");
                    Assert.Single(models, m => m.Name == "nano-example-finite-cw");
                    Assert.Single(models, m => m.Name == "nano-example-finite-radiation");
                    Assert.Single(models, m => m.Name == "nano-example-finite-mixed");
                    Assert.Contains(models, m => m.Name == "nano-example-finite-boolean");
                    Assert.Contains(models, m => m.Name == "nano-example-finite-dipole");
                    foreach (var id in new[] { "silica-grating", "step-grating", "multilayer", "plate" })
                    {
                        var item = Assert.Single(models, m => m.Name == "nano-example-" + id);
                        var lastRun = lab.SpectrumCalculation;
                        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        Assert.Same(lastRun, lab.SpectrumCalculation);
                        Assert.Empty(spectrum.Data);
                        Click("tool-run");
                        await lab.SpectrumCalculation;
                        Render("reference-" + id);
                        Assert.Equal(301, spectrum.Data.Count);
                        Assert.Contains(UiLocalization.Text(lab.Scene.Name), lab.Title);
                        Assert.Equal(UiLocalization.Text(lab.Scene.Name), item.Header);
                    }
                    Assert.Empty(lab.Scene.Structures);
                    Click("node-source");
                    tools.SelectedIndex = 4;
                    Render();
                    Studio<TextBox>("incidence").Text = "45";
                    Studio<TextBox>("azimuth").Text = "37";
                    Click("tool-solver");
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Assert.Equal(NanoSolver.Fdtd, lab.Scene.Solver);
                    Assert.Equal(301, spectrum.Data.Count);
                    Assert.True(spectrum.Data[150].Resolved);
                    Assert.InRange(spectrum.Data[150].Transmission, .89, .91);
                    var specular = Assert.Single(spectrum.Data[150].Orders);
                    Assert.Equal(45, specular.Direction.PolarDegrees, 10);
                    Assert.Equal(37, specular.Direction.AzimuthDegrees!.Value, 10);
                    Render("oblique-fdtd");
                    tools.SelectedIndex = 0;
                    Render();
                    Click("tool-undo");
                    await lab.SpectrumCalculation;
                    Assert.Equal(NanoSolver.Rcwa, lab.Scene.Solver);
                    Assert.Equal(0, lab.Scene.IncidenceDegrees);
                    Click("tool-undo");
                    await lab.SpectrumCalculation;
                    Assert.Equal(3, lab.Scene.Structures.Length);
                    models[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await lab.SpectrumCalculation;
                    Render();
                    Click("node-source");
                    Render();
                    Studio<TextBox>("incidence").Text = "30";
                    Studio<TextBox>("azimuth").Text = "90";
                    Click("apply");
                    Assert.Empty(spectrum.Data);
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Click("show-angles");
                    Render("angle-source");
                    Assert.Equal(30, lab.Scene.IncidenceDegrees);
                    var angular = Studio<DataGrid>("angle-orders");
                    Assert.Equal(2, angular.ItemsSource.Cast<object>().Count());
                    var selector = Studio<ComboBox>("angle-wavelength");
                    Assert.Equal(600, selector.SelectedItem);
                    selector.SelectedIndex = 0;
                    Render();
                    Assert.Equal(3, angular.ItemsSource.Cast<object>().Count());
                    Click("node-transmission");
                    Render();
                    Studio<TextBox>("t-tilt").Text = "30";
                    Studio<TextBox>("t-azimuth").Text = "90";
                    Studio<TextBox>("t-half").Text = "2";
                    Click("apply");
                    await lab.SpectrumCalculation;
                    Assert.Equal(450, selector.SelectedItem);
                    selector.SelectedIndex = 150;
                    Render("angle-detector");
                    var point = spectrum.Data[150];
                    Assert.Equal(point.Orders.Single(o => o.N == 0).Transmission, point.DetectedTransmission);
                    Assert.Equal(point.Reflection, point.DetectedReflection);
                    Assert.True(Studio<NanoAnglePlot>("angle-map").IsVisible);
                    if (language == "zh-CN")
                    {
                        lab.Width = 870; lab.Height = 670;
                        lab.SetRenderScaling(1.5);
                        Render("angle-narrow");
                        Assert.False(Studio<NanoAnglePlot>("angle-map").IsVisible);
                        Assert.True(angular.Bounds.Height > angular.ColumnHeaderHeight + angular.RowHeight);
                        Assert.Equal(2, angular.ItemsSource.Cast<object>().Count());
                        lab.SetRenderScaling(1);
                        lab.Width = 1280; lab.Height = 800;
                        Render();
                    }
                    Studio<TextBox>("t-half").Text = "92";
                    Click("apply");
                    Assert.Empty(spectrum.Data);
                    Assert.Null(angular.ItemsSource);
                    Assert.Equal(2, lab.Scene.TransmittedDetector.HalfAngleDegrees);
                    Assert.Equal("92", Studio<TextBox>("t-half").Text);
                    Studio<TextBox>("t-half").Text = "90";
                    Click("tool-run");
                    await lab.SpectrumCalculation;
                    Render();
                    Click("output-tab-0"); Click("node-base");
                    Render();
                    Assert.Equal("300", Studio<TextBox>("thickness").Text);
                    Click("node-obj-0");
                    tools.SelectedIndex = 6;
                    Render();
                    Click("tool-source");
                    lab.Width = 1220; lab.Height = 846;
                    Render("grating");
                    Assert.Equal(40.528473, lab.Result!.Target.EfficiencyPercent!.Value, 6);
                    Assert.Equal(7, Find<DataGrid>("orders").ItemsSource.Cast<object>().Count());
                    Find<TextBox>("target").Text = "30";
                    Find<Button>("solve").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, lab.Result!.Design.PeriodUm, 12);
                    Assert.Null(lab.Result.Target.EfficiencyPercent);
                    Find<TextBox>("density").Text = "100";
                    Assert.Equal(10, lab.Result!.Design.PeriodUm);
                    Find<TextBox>("period").Text = "0";
                    Assert.Null(lab.Result);
                    Assert.False(Find<Button>("export").IsEnabled);
                    Assert.False(Find<Button>("save").IsEnabled);
                    Assert.Null(Find<DataGrid>("orders").ItemsSource);
                    Find<TextBox>("period").Text = "10";
                    Assert.True(Find<Button>("export").IsEnabled);
                    Find<ComboBox>("mode").SelectedIndex = 1;
                    Assert.False(Find<TextBox>("n2").IsEnabled);
                    Assert.True(lab.Result!.Target.Z < 0);
                    Find<ComboBox>("mode").SelectedIndex = 0;
                    Find<TabControl>("tabs").SelectedIndex = 1;
                    Render();
                    Find<ComboBox>("axis").SelectedIndex = 1;
                    Render("depth");
                    Assert.Equal(101, lab.Result!.Sweep.Count);
                    Assert.Equal(40.528473, lab.Result.Sweep[50].EfficiencyPercent!.Value, 6);
                    Find<TextBox>("count").Text = "1";
                    Assert.Null(lab.Result);
                    Find<TextBox>("count").Text = "51";
                    Assert.Equal(51, lab.Result!.Sweep.Count);
                    var presets = Assert.IsType<MenuFlyout>(Find<Button>("examples").Flyout).Items.OfType<MenuItem>().ToArray();
                    Assert.Equal(7, presets.Length);
                    foreach (var (item, preset) in presets.Zip(MicroOpticsExamples.Gratings()))
                    {
                        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        Assert.Equal(preset.Design, lab.Result!.Design);
                    }
                    Assert.Equal(1, Find<TabControl>("tabs").SelectedIndex);
                    lab.Width = 840; lab.Height = 610;
                    Render("compact");
                }
                finally { lab.Close(); }
                Assert.Equal(before, app.Documents.GetSnapshot());
            }
            finally { main.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }
}
