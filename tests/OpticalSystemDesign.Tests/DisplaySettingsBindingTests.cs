using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using static OpticalSystemDesign.Tests.WindowBindingChecks;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class DisplaySettingsBindingTests
{
    [Fact]
    public Task ChangingAppearanceAndLanguageInTheRunningWorkspaceKeepsBindingsValid() => CheckBindings(async () =>
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        const string settingsRoot = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
        var previousRoot = Environment.GetEnvironmentVariable(settingsRoot);
        Environment.SetEnvironmentVariable(settingsRoot, files.Path("settings"));
        try
        {
            using var app = WorkbenchApplication.Create("cooke", files.Path("glass"));
            var settings = new AppSettings();
            var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("layouts")));
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            main.StartupCompleted += (_, _) => ready.TrySetResult();
            try
            {
                main.Show();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Render(main);
                Ribbon().SelectedIndex = 1;
                Render(main);
                await SelectLanguage(UiLocalization.English);
                await Apply("Dark", 13);
                await SelectLanguage(UiLocalization.Japanese);
                await Apply("Isekai", 18);
                await Apply("Pixel", 18);
                await SelectLanguage(UiLocalization.Chinese);
                await Apply("Lumen", 15);
                await Apply("System", 13);
                await Apply("Light", 9);
                await Apply("Light", 32);
                await Apply("Light", 13);
            }
            finally { main.Close(); }

            TabControl Ribbon() => main.GetVisualDescendants().OfType<TabControl>()
                .Single(t => t.Classes.Contains("ribbon-tabs"));
            Button Command(string id) => Ribbon().GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-" + id);

            async Task SelectLanguage(string code)
            {
                Command("display-settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render(main);
                var dialog = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                var language = Field<ComboBox>(dialog, "_language");
                Assert.True(language.IsEffectivelyEnabled);
                language.SelectedIndex = UiLocalization.SupportedLanguages.Select(l => l.Code).ToList().IndexOf(code);
                Field<Button>(dialog, "_save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Yield();
                Render(main);
                Assert.Equal(code, UiLocalization.CurrentLanguage);
                Assert.Equal(code, settings.Language);
            }

            async Task Apply(string theme, int size)
            {
                var preferred = settings.Language;
                Command("display-settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render(main);
                var dialog = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                var selection = ThemeRegistry.FromSettings(theme);
                Field<ComboBox>(dialog, "_theme").SelectedItem = selection;
                Field<NumericUpDown>(dialog, "_fontSize").Value = size;
                Render(dialog);
                var save = Field<Button>(dialog, "_save");
                Assert.True(save.IsEffectivelyEnabled);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Yield();
                Render(main);
                Assert.False(dialog.IsVisible);
                Assert.Equal(theme, settings.Theme);
                Assert.Equal(selection.RequestedVariant, Avalonia.Application.Current!.RequestedThemeVariant);
                Assert.Equal(size, DisplayTypography.FontSize);
                Assert.Equal(preferred, AppSettings.Load().Language);
                Assert.Equal(theme == "Isekai" ? UiLocalization.English : preferred, UiLocalization.CurrentLanguage);
                Assert.Equal(theme != "Isekai", Field<ComboBox>(dialog, "_language").IsEnabled);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(settingsRoot, previousRoot);
            ThemeApplicationService.Apply(Avalonia.Application.Current!, AppSettings.DefaultTheme);
            UiLocalization.Apply(AppSettings.DefaultLanguage);
            DisplayTypography.Configure(new AppSettings());
        }
    });

    private static T Field<T>(DisplaySettingsWindow dialog, string name) =>
        (T)typeof(DisplaySettingsWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dialog)!;
}
