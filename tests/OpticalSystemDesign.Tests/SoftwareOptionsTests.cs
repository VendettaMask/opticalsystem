using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SoftwareOptionsTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Lumen", "en-US")]
    [InlineData("Dark", "ja-JP")]
    [InlineData("Pixel", "zh-CN")]
    [InlineData("Isekai", "zh-CN")]
    public async Task PageDraftsFollowNavigationAndResetWithoutChangingSavedSettings(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SoftwareOptionsTests));
        await session.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            var previousTheme = ThemeRegistry.FromActualVariant(Avalonia.Application.Current!.ActualThemeVariant);
            var settings = new AppSettings { Theme = theme, Language = language, FontSize = 16, DecimalPlaces = 4 };
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            var window = new DisplaySettingsWindow(settings);
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            void Click(string name) { Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
            void Capture(string page)
            {
                if (Environment.GetEnvironmentVariable("OSD_OPTIONS_CAPTURE") is not { } folder) return;
                using var frame = window.CaptureRenderedFrame();
                frame!.Save(Path.Combine(folder, theme + "-options-" + page + ".png"), PngBitmapEncoderOptions.Default);
            }
            try
            {
                window.Show(); Tick();
                var nav = Find<ListBox>("OptionsNavigation");
                var compact = Find<ComboBox>("OptionsCategory");
                var languageBox = Find<ComboBox>("OptionsLanguage");
                Assert.Equal(9, nav.ItemCount);
                Assert.Equal((int)OptionsPage.AutoSaveInterval, nav.ItemCount - 1);
                Assert.True(nav.IsEffectivelyVisible);
                Assert.Equal(OptionsPage.Language, window.CurrentPage);
                Assert.Equal(theme != "Isekai", languageBox.IsEnabled);
                Capture("language");
                if (languageBox.IsEnabled) languageBox.SelectedIndex = 2;
                nav.SelectedIndex = (int)OptionsPage.Theme; Tick();
                Capture("theme");
                var themeBox = Find<ComboBox>("OptionsTheme");
                var choices = Find<UniformGrid>("OptionsThemeChoices");
                var cards = choices.Children.OfType<RadioButton>().ToArray();
                Assert.Equal(ThemeRegistry.SelectableThemes.Count, cards.Length);
                Assert.Equal(3, choices.Columns);
                Assert.All(cards, c => Assert.InRange(c.Bounds.Width, choices.Bounds.Width / 3 - 12, choices.Bounds.Width / 3));
                Assert.Equal("OptionsTheme" + theme, Assert.Single(cards, c => c.IsChecked == true).Name);
                var active = Avalonia.Application.Current!.RequestedThemeVariant;
                var candidate = ThemeRegistry.FromSettings(theme == "Dark" ? "Lumen" : "Dark");
                var tile = Find<RadioButton>("OptionsTheme" + candidate.SettingsValue);
                var point = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
                window.MouseMove(point); window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); Tick();
                Assert.Same(candidate, themeBox.SelectedItem);
                Assert.Equal(candidate.Chrome[ThemeChromeRole.SettingsCard].CornerRadius, Find<Border>("OptionsThemeSample").CornerRadius);
                Assert.Equal(active, Avalonia.Application.Current!.RequestedThemeVariant);
                Assert.Equal(theme, settings.Theme);
                if (theme == "Light") Capture("preview-dark");
                var system = Find<RadioButton>("OptionsThemeSystem");
                system.Focus();
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, " ");
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, " "); Tick();
                Assert.True(Assert.IsType<ThemeDefinition>(themeBox.SelectedItem).FollowsSystem);
                Assert.Same(system, Assert.Single(cards, c => c.IsChecked == true));
                var systemVariant = Avalonia.Application.Current.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark
                    ? ThemeVariant.Dark : ThemeVariant.Light;
                Assert.Equal(UiLocalization.Text(ThemeRegistry.FromActualVariant(systemVariant).DisplayName),
                    Find<TextBlock>("OptionsPreviewThemeName").Text);
                Click("OptionsResetPage");
                Assert.Equal("OptionsTheme" + AppSettings.DefaultTheme, Assert.Single(cards, c => c.IsChecked == true).Name);
                themeBox.SelectedItem = ThemeRegistry.FromSettings("Isekai");
                Assert.True(Find<RadioButton>("OptionsThemeIsekai").IsChecked);
                Assert.False(languageBox.IsEnabled);
                Assert.Equal(1, languageBox.SelectedIndex);
                themeBox.SelectedItem = ThemeRegistry.FromSettings("Light");
                Assert.True(languageBox.IsEnabled);
                Assert.Equal(theme == "Isekai" ? 0 : 2, languageBox.SelectedIndex);
                if (theme == "Light")
                {
                    themeBox.Focus();
                    window.Width = 480; window.Height = 680; window.SetRenderScaling(1.5); Tick();
                    Assert.Equal(2, choices.Columns);
                    Assert.All(cards, c => Assert.InRange(c.TranslatePoint(default, window)!.Value.X + c.Bounds.Width, 1, window.Bounds.Width));
                    Capture("theme-compact");
                    window.SetRenderScaling(1); window.Width = 980; window.Height = 690; Tick();
                }
                nav.SelectedIndex = (int)OptionsPage.Font; Tick();
                var font = Find<NumericUpDown>("OptionsFontSize");
                font.Value = 18; Tick();
                Assert.True(font.IsEffectivelyVisible);
                Assert.Equal(font.TranslatePoint(default, window)!.Value.X,
                    Find<ComboBox>("OptionsFontFamily").TranslatePoint(default, window)!.Value.X, 1);
                Capture("font");
                nav.SelectedIndex = (int)OptionsPage.Number; Tick();
                Assert.False(font.IsEffectivelyVisible);
                Click("OptionsResetPage");
                Assert.Equal(18m, font.Value);
                window.Width = 480; window.Height = 355; Tick();
                Assert.False(nav.IsEffectivelyVisible);
                Assert.True(compact.IsEffectivelyVisible);
                Assert.Equal(OptionsPage.Number, (OptionsPage)compact.SelectedIndex);
                compact.SelectedIndex = (int)OptionsPage.Compute; Tick();
                var gpu = Find<CheckBox>("UseGpuAcceleration");
                Assert.True(gpu.IsEffectivelyVisible);
                gpu.IsChecked = false;
                Assert.Equal("CPU", Find<TextBlock>("DetectedAnalysisGpu").Text);
                Click("OptionsResetPage");
                Assert.True(gpu.IsChecked);
                gpu.IsChecked = false;
                compact.SelectedIndex = (int)OptionsPage.Export; Tick();
                Assert.True(Find<ComboBox>("ImageExportPreset").IsEffectivelyVisible);
                compact.SelectedIndex = compact.ItemCount - 1; Tick();
                Assert.Equal(OptionsPage.AutoSaveInterval, window.CurrentPage);
                Assert.True(Find<NumericUpDown>("AutoSaveHours").IsEffectivelyVisible);
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), field =>
                    field.IsEffectivelyVisible && field.Name == "AutoSaveDirectory");
                Find<NumericUpDown>("AutoSaveHours").Value = 3;
                compact.SelectedIndex = (int)OptionsPage.Export; Tick();
                var save = Find<Button>("OptionsSave");
                Assert.InRange(save.TranslatePoint(default, window)!.Value.Y + save.Bounds.Height, 1, window.Bounds.Height);
                Capture("narrow");
                Click("OptionsResetAll");
                Assert.Equal(2m, Find<NumericUpDown>("AutoSaveHours").Value);
                Assert.True(gpu.IsChecked);
                gpu.IsChecked = false;
                Assert.Equal((decimal)AppSettings.DefaultFontSize, font.Value);
                Click("OptionsCancel");
                Assert.False(window.IsVisible);
                Assert.True(settings.UseGpuAcceleration);
                Assert.Equal(16, settings.FontSize);
                Assert.Equal(theme, settings.Theme);
                Assert.Equal(language, settings.Language);
                Assert.Equal(4, settings.DecimalPlaces);
            }
            finally
            {
                if (window.IsVisible) window.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, previousTheme.SettingsValue);
                UiLocalization.Apply(previous);
            }
        }, CancellationToken.None);
    }
}
