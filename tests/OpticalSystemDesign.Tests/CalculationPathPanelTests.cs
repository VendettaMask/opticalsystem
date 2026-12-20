using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class CalculationPathPanelTests
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var app = AppBuilder.Configure<global::OpticalSystemDesign.App.App>();
        var capture = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPTICAL_MTF_PANEL_CAPTURE"));
        if (capture) app.UseSkia();
        return app.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = !capture });
    }

    [Fact]
    public async Task MtfPanelRestoresTheSelectedSamplingWithoutLegacyValidationOptions()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CalculationPathPanelTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            var saved = new AppSettings();
            saved.AnalysisSettings["MTF"] = new()
            {
                ["Sampling"] = "128",
                ["MaximumFrequency"] = "45",
                ["FourierSamplingMode"] = "验证原采样",
                ["FourierMaximumSampling"] = "256",
                ["FourierRelativeAccuracy"] = "0.001"
            };
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, saved, "MTF");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var restored = (IReadOnlyDictionary<string, string>)typeof(AnalysisPanel)
                .GetMethod("CaptureParameterSettings", flags)!.Invoke(panel, null)!;
            Assert.Equal("128", restored["Sampling"]);
            Assert.Equal("45", restored["MaximumFrequency"]);
            Assert.DoesNotContain(restored.Keys, key => key.StartsWith("Fourier", StringComparison.Ordinal));
            Assert.Equal(restored.OrderBy(item => item.Key),
                app.Analyses.MergeSettings("MTF", restored).OrderBy(item => item.Key));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(520, true)]
    [InlineData(360, false)]
    public async Task FftMtfSettingsFitThePanelAndKeepNumericSelectorValues(int width, bool twoColumns)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CalculationPathPanelTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            var preset = new Dictionary<string, string>
            {
                ["MaximumFrequency"] = "0.5",
                ["ShowDiffractionLimit"] = "true",
                ["UseDashes"] = "true"
            };
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                new AppSettings(), "MTF", initialSettings: preset, rememberSettings: false)
            { IsLocked = true };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AnalysisPanel).GetField("_initialRunRequested", flags)!.SetValue(panel, true);
            var host = (Border)typeof(AnalysisPanel).GetField("_settingsHost", flags)!.GetValue(panel)!;
            host.IsVisible = true;
            var window = new Window { Content = panel, Width = width, Height = 580 };
            try
            {
                window.Show();
                window.UpdateLayout();
                var controls = host.GetVisualDescendants().OfType<Control>()
                    .Where(c => AutomationProperties.GetAutomationId(c)?.StartsWith("analysis-parameter-") == true)
                    .ToDictionary(c => AutomationProperties.GetAutomationId(c)!["analysis-parameter-".Length..]);
                string[] left = ["Sampling", "MaximumFrequency", "Type", "UsePolarization"];
                string[] right = ["WavelengthNumber", "FieldNumber", "SurfaceNumber", "ShowDiffractionLimit"];
                Assert.Equal(left.Concat(right).Order(), controls.Keys.Order());
                Point Position(Control c) => c.TranslatePoint(default, host)!.Value;
                for (var i = 0; i < left.Length; i++)
                {
                    var a = Position(controls[left[i]]);
                    var b = Position(controls[right[i]]);
                    if (twoColumns)
                    {
                        Assert.True(a.X < b.X);
                        Assert.InRange(Math.Abs(a.Y - b.Y), 0, 5);
                    }
                    else Assert.True(b.Y > a.Y);
                }
                foreach (var c in controls.Values)
                    Assert.InRange(Position(c).X + c.Bounds.Width, 1, host.Bounds.Width);
                if (twoColumns)
                {
                    var footer = host.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Name == "AnalysisSettingsFooter");
                    var buttons = footer.GetVisualDescendants().OfType<Button>().Where(button => button is not CheckBox).ToArray();
                    Assert.Equal(6, buttons.Length);
                    Assert.Single(buttons.Select(b => Position(b).Y).Distinct());
                }
                string Selected(string key) => ((TextBlock)((ComboBoxItem)((ComboBox)controls[key]).SelectedItem!).Content!).Text!;
                Assert.Equal("64 x 64", Selected("Sampling"));
                Assert.Equal("所有", Selected("WavelengthNumber"));
                Assert.Equal("所有", Selected("FieldNumber"));
                Assert.Equal("像面", Selected("SurfaceNumber"));
                Assert.Equal(0.5m, ((NumericUpDown)controls["MaximumFrequency"]).Value);
                Assert.True(((CheckBox)controls["ShowDiffractionLimit"]).IsChecked);
                Assert.Contains("cycles/mm", AutomationProperties.GetHelpText(controls["MaximumFrequency"]));
                var directory = Environment.GetEnvironmentVariable("OPTICAL_MTF_PANEL_CAPTURE");
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(
                        new PixelSize((int)Math.Ceiling(host.Bounds.Width * 2), (int)Math.Ceiling(host.Bounds.Height * 2)),
                        new Vector(192, 192));
                    bitmap.Render(host);
                    bitmap.Save(Path.Combine(directory, $"fft-mtf-{width}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                }
                foreach (var key in new[] { "FieldNumber", "SurfaceNumber", "WavelengthNumber" })
                    ((ComboBox)controls[key]).SelectedIndex = 1;
                var settings = panel.CaptureParameterSettings();
                Assert.Equal("64", settings["Sampling"]);
                Assert.All(new[] { "FieldNumber", "SurfaceNumber", "WavelengthNumber" }, key => Assert.Equal("1", settings[key]));
                Assert.Equal("true", settings["UseDashes"]);
                using var reopened = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                    new AppSettings(), "MTF", initialSettings: settings, rememberSettings: false);
                Assert.Equal(settings.OrderBy(p => p.Key), reopened.CaptureParameterSettings().OrderBy(p => p.Key));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("PSF", "2048", "8192")]
    [InlineData("FFT PSF Cross Section", "4096", "4096")]
    public async Task FourierPanelExposesAutomaticRecoveryAndTheAdaptivePupilLimit(
        string name, string automaticLimit, string adaptiveLimit)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CalculationPathPanelTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                new AppSettings(), name)
            { IsLocked = true };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AnalysisPanel).GetField("_initialRunRequested", flags)!.SetValue(panel, true);
            ((CheckBox)typeof(AnalysisPanel).GetField("_parameterAutoApply", flags)!.GetValue(panel)!).IsChecked = false;
            ((Border)typeof(AnalysisPanel).GetField("_settingsHost", flags)!.GetValue(panel)!).IsVisible = true;
            var window = new Window { Content = panel, Width = 1000, Height = 750 };
            try
            {
                window.Show();
                window.UpdateLayout();
                ComboBox FindChoice(string key) => Assert.Single(panel.GetVisualDescendants().OfType<ComboBox>(),
                    control => AutomationProperties.GetAutomationId(control) == "analysis-parameter-" + key);
                var mode = FindChoice("FourierSamplingMode");
                var maximum = FindChoice("FourierMaximumSampling");
                Assert.Equal("按需加密", mode.SelectedItem);
                Assert.Equal(automaticLimit, maximum.SelectedItem);
                Assert.Contains("固定采样", mode.Items);
                mode.SelectedItem = "自适应精度";
                maximum.SelectedItem = adaptiveLimit;
                var settings = (IReadOnlyDictionary<string, string>)typeof(AnalysisPanel)
                    .GetMethod("CaptureParameterSettings", flags)!.Invoke(panel, null)!;
                Assert.Equal(adaptiveLimit, settings["FourierMaximumSampling"]);
                Assert.Equal("自适应精度", settings["FourierSamplingMode"]);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Huygens PSF")]
    [InlineData("Huygens PSF Cross Section")]
    [InlineData("Huygens Through Focus MTF")]
    public async Task CheckedFocalPupilIsAnOptInAnalysisSetting(string name)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CalculationPathPanelTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                new AppSettings(), name)
            { IsLocked = true };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AnalysisPanel).GetField("_initialRunRequested", flags)!.SetValue(panel, true);
            ((CheckBox)typeof(AnalysisPanel).GetField("_parameterAutoApply", flags)!.GetValue(panel)!).IsChecked = false;
            ((Border)typeof(AnalysisPanel).GetField("_settingsHost", flags)!.GetValue(panel)!).IsVisible = true;
            var window = new Window { Content = panel, Width = 1000, Height = 750 };
            try
            {
                window.Show();
                window.UpdateLayout();
                var input = Assert.Single(panel.GetVisualDescendants().OfType<CheckBox>(),
                    control => AutomationProperties.GetAutomationId(control) == "analysis-parameter-UseCheckedFocusedPupil");
                Assert.False(input.IsChecked);
                input.IsChecked = true;
                var settings = (IReadOnlyDictionary<string, string>)typeof(AnalysisPanel)
                    .GetMethod("CaptureParameterSettings", flags)!.Invoke(panel, null)!;
                Assert.True(bool.Parse(settings["UseCheckedFocusedPupil"]));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task UnsupportedFoucaultPolarizationExplainsWhyOnlyThatControlIsDisabled()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CalculationPathPanelTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                new AppSettings(), "Foucault Analysis")
            { IsLocked = true };
            typeof(AnalysisPanel).GetField("_initialRunRequested", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, true);
            ((CheckBox)typeof(AnalysisPanel).GetField("_parameterAutoApply", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!).IsChecked = false;
            ((Border)typeof(AnalysisPanel).GetField("_settingsHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!).IsVisible = true;
            var window = new Window { Content = panel, Width = 1000, Height = 750 };
            try
            {
                window.Show(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var controls = panel.GetVisualDescendants().OfType<Control>().ToArray();
                var polarization = Assert.Single(controls, c => AutomationProperties.GetAutomationId(c) == "analysis-parameter-UsePolarization");
                Assert.True(polarization.IsEnabled);
                Assert.Contains("Jones", ToolTip.GetTip(polarization)!.ToString());
                Assert.Contains("GRIN", AutomationProperties.GetHelpText(polarization));
                var sampling = Assert.Single(controls, c => AutomationProperties.GetAutomationId(c) == "analysis-parameter-Sampling");
                Assert.True(sampling.IsEnabled);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
