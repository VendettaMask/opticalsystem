using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class InterferogramBeamChoicesTests
{
    private const string Current = "-1 - 当前结构";
    private const string Reference = "0 - 参考光束";

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public void SingleConfigurationOffersOnlyCurrentAndReferenceWithoutEditingTheDocument()
    {
        using var application = WorkbenchApplication.Create();
        var before = application.Documents.GetSnapshot();
        var parameters = application.Analyses.GetParameters("Interferogram");
        Assert.Equal(new[] { Current, Reference }, parameters.Single(p => p.Key == "Beam1").Choices);
        Assert.Equal(new[] { Reference, Current }, parameters.Single(p => p.Key == "Beam2").Choices);
        Assert.Equal(Current, parameters.Single(p => p.Key == "Beam1").DefaultValue);
        Assert.Equal(Reference, parameters.Single(p => p.Key == "Beam2").DefaultValue);
        Assert.Equal(before, application.Documents.GetSnapshot());
    }

    [Fact]
    public void MultipleConfigurationsRetainExplicitBeamsInAnInactiveAnalysisContext()
    {
        using var application = WorkbenchApplication.Create();
        application.MultiConfiguration.Add();
        application.MultiConfiguration.Activate(1);
        var before = application.Documents.GetSnapshot();
        var parameters = application.Analyses.GetParameters("Interferogram", new Dictionary<string, string>
        { [AnalysisConfigurationSelection.Key] = "1" });
        foreach (var key in new[] { "Beam1", "Beam2" })
        {
            var choices = parameters.Single(p => p.Key == key).Choices!;
            Assert.Equal(4, choices.Count);
            Assert.Contains(Current, choices);
            Assert.Contains(Reference, choices);
            Assert.Contains("1", choices);
            Assert.Contains("2", choices);
        }
        Assert.Equal(1, application.MultiConfiguration.GetNavigationState().ActiveIndex);
        Assert.Equal(before, application.Documents.GetSnapshot());
    }

    [Theory]
    [InlineData("Beam1")]
    [InlineData("Beam2")]
    public async Task SavedConfigurationOneKeepsItsIdentityWhenAnotherConfigurationIsAdded(string key)
    {
        using var application = WorkbenchApplication.Create();
        var settings = application.Analyses.MergeSettings("Interferogram", new Dictionary<string, string> { [key] = "1" });
        var parameter = application.Analyses.GetParameters("Interferogram", settings).Single(p => p.Key == key);
        Assert.Equal(2, parameter.Choices!.Count);
        Assert.Contains("1", parameter.Choices);
        Assert.Equal(Current, parameter.ChoiceLabels!["1"]);
        Assert.Equal("1", settings[key]);
        settings["Sampling"] = "32 x 32";
        var single = await application.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Interferogram", settings));
        Assert.Equal(AnalysisOutcome.Success, single.View.Outcome);
        Assert.Contains($"{key}=1", single.View.ReportText);
        application.MultiConfiguration.Add();
        parameter = application.Analyses.GetParameters("Interferogram", settings).Single(p => p.Key == key);
        Assert.Equal(4, parameter.Choices!.Count);
        Assert.Contains("1", parameter.Choices);
        Assert.Contains(Current, parameter.Choices);
        Assert.Null(parameter.ChoiceLabels);
        Assert.Equal("1", application.Analyses.MergeSettings("Interferogram", settings)[key]);
        var multiple = await application.Analyses.RunAsync(new(Guid.NewGuid(), 2, "Interferogram", settings));
        Assert.Equal(AnalysisOutcome.Success, multiple.View.Outcome);
        Assert.Contains($"{key}=1", multiple.View.ReportText);
    }

    [Theory]
    [InlineData("Beam1")]
    [InlineData("Beam2")]
    public async Task MissingFixedConfigurationIsStillRejected(string key)
    {
        using var application = WorkbenchApplication.Create();
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => application.Analyses.RunAsync(
            new(Guid.NewGuid(), 1, "Interferogram", new Dictionary<string, string> { [key] = "2" })));
        Assert.Equal(key, exception.ParamName);
    }

    [Theory]
    [InlineData(UiLocalization.Chinese, "Light")]
    [InlineData(UiLocalization.English, "Dark")]
    [InlineData(UiLocalization.Japanese, "Light")]
    public async Task RealSettingsControlsShowTwoSourcesAndPreserveSavedBeamIdentity(string language, string theme)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(InterferogramBeamChoicesTests));
        await session.Dispatch(() =>
        {
            UiLocalization.Apply(language);
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            using var application = WorkbenchApplication.Create();
            foreach (var legacy in new[] { false, true })
            {
                using var panel = new AnalysisPanel(application.Analyses, application.Visualization,
                    application.Documents, application.Events, new AppSettings(), "Interferogram",
                    initialSettings: legacy ? new Dictionary<string, string> { ["Beam1"] = "1" } : null)
                { IsLocked = true };
                var settingsHost = (Border)typeof(AnalysisPanel).GetField("_settingsHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
                settingsHost.IsVisible = true;
                var window = new Window { Width = 1280, Height = 900, Content = panel };
                try
                {
                    window.Show(); Tick(window);
                    var controls = (IReadOnlyDictionary<string, Control>)typeof(AnalysisPanel)
                        .GetField("_parameterControls", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
                    foreach (var key in new[] { "Beam1", "Beam2" })
                        Assert.Equal(2, Assert.IsType<ComboBox>(controls[key]).Items.Count);
                    if (legacy)
                    {
                        var combo = Assert.IsType<ComboBox>(controls["Beam1"]);
                        var label = Assert.IsType<TextBlock>(Assert.IsType<ComboBoxItem>(combo.SelectedItem).Content);
                        Assert.Equal(combo.Foreground, label.Foreground);
                    }
                    var captured = (Dictionary<string, string>)typeof(AnalysisPanel)
                        .GetMethod("CaptureParameterSettings", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null)!;
                    Assert.Equal(legacy ? "1" : Current, captured["Beam1"]);
                    Assert.Equal(Reference, captured["Beam2"]);
                    var output = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_BEAM_CHOICES_CAPTURE_DIR");
                    if (!string.IsNullOrWhiteSpace(output))
                    {
                        Directory.CreateDirectory(output);
                        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 900), new Vector(96, 96));
                        bitmap.Render(window);
                        using var stream = File.Create(Path.Combine(output, $"beam-choices-{language}-{theme}-{(legacy ? "saved-1" : "default")}.png"));
                        bitmap.Save(stream, new PngBitmapEncoderOptions());
                    }
                }
                finally { window.Close(); }
            }
            UiLocalization.Apply(UiLocalization.Chinese);
        }, CancellationToken.None);
    }

    private static void Tick(Window window)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
