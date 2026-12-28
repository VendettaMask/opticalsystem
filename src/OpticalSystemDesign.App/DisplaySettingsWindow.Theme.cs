using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App;

public sealed partial class DisplaySettingsWindow
{
    private readonly Border _themeSample = new() { Name = "OptionsThemeSample", ClipToBounds = true };
    private readonly Border _sampleHeader = new() { Padding = new Thickness(16, 10), BorderThickness = new Thickness(0, 0, 0, 1) };
    private readonly TextBlock _sampleTitle = UiLocalization.Preserve(new TextBlock { FontWeight = FontWeight.SemiBold });
    private readonly TextBlock _sampleCaption = UiLocalization.Preserve(new TextBlock { Name = "OptionsPreviewThemeName", TextWrapping = TextWrapping.Wrap });
    private readonly TextBlock _themeHint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ThemeOpticalPreview _sampleLayout = new() { Height = 220 };
    private readonly UniformGrid _themeChoices = new() { Name = "OptionsThemeChoices", Columns = 3, Margin = new Thickness(-5) };

    private Control BuildThemePage()
    {
        AutomationProperties.SetName(_theme, UiLocalization.Text("界面主题"));
        _theme.ItemTemplate = new FuncDataTemplate<ThemeDefinition>((theme, _) =>
        {
            var label = new TextBlock { Text = theme.DisplayName };
            UiLocalization.LocalizeChoiceLabel(label);
            return label;
        });
        var header = new ResponsiveTwoPaneGrid(new TextBlock
        {
            Text = "界面主题", FontSize = DisplayTypography.LargeTitle, TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center
        }, _theme, "*,14,230", "Auto,8,Auto", 390);

        _sampleHeader.Child = new Grid
        {
            ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Children = { _sampleTitle, InColumn(_sampleCaption, 1) }
        };
        _sampleCaption.HorizontalAlignment = HorizontalAlignment.Right;
        _themeSample.Child = new Grid
        {
            RowDefinitions = new("Auto,Auto"), Children = { _sampleHeader, At(_sampleLayout, 1) }
        };
        foreach (var theme in ThemeRegistry.SelectableThemes)
            _themeChoices.Children.Add(ThemeChoice(theme));

        _themeHint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        var page = new StackPanel { Spacing = 18, Children = { header, _themeSample, _themeChoices, _themeHint } };
        page.SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width;
            page.Spacing = width < 540 ? 10 : 18;
            _themeChoices.Columns = Math.Clamp((int)(width / Math.Max(176, DisplayTypography.Body * 12)), 1, 3);
            _sampleLayout.Height = Math.Clamp(width * 0.31, 130, 240);
        };
        Opened += (_, _) =>
        {
            if (Avalonia.Application.Current?.PlatformSettings is { } platform) platform.ColorValuesChanged += SystemColorsChanged;
            UpdateThemeSample();
        };
        Closed += (_, _) =>
        {
            if (Avalonia.Application.Current?.PlatformSettings is { } platform) platform.ColorValuesChanged -= SystemColorsChanged;
        };
        return page;
    }

    private void SystemColorsChanged(object? sender, PlatformColorValues values)
    {
        if (_theme.SelectedItem is ThemeDefinition { FollowsSystem: true }) UpdateThemeSample();
    }

    private RadioButton ThemeChoice(ThemeDefinition choice)
    {
        var name = new TextBlock { Text = choice.DisplayName, TextWrapping = TextWrapping.Wrap };
        UiLocalization.LocalizeChoiceLabel(name);
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4) };
        dot.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TextAccent);
        var ring = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), Child = dot
        };
        ring.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.TextMuted);
        var title = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { name, InColumn(ring, 1) } };
        var frame = new Border
        {
            Padding = new Thickness(14, 12), Background = Brushes.Transparent,
            Child = new StackPanel { Spacing = 11, Children = { title, Swatches(choice) } }
        };
        ThemeChrome.Apply(frame, ThemeChromeRole.SettingsCard, shadow: false);
        var outline = new Border { IsHitTestVisible = false };
        outline.BindThemeResource(Border.CornerRadiusProperty, ThemeChromeResources.CornerRadius(ThemeChromeRole.SettingsCard));
        outline.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.TextAccent);
        var tile = new RadioButton
        {
            Name = "OptionsTheme" + choice.SettingsValue, Tag = choice, Margin = new Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            Template = new FuncControlTemplate<RadioButton>((_, _) => new Grid { Children = { frame, outline } })
        };
        AutomationProperties.SetName(tile, UiLocalization.Text(choice.DisplayName));
        void Refresh()
        {
            var selected = tile.IsChecked == true;
            dot.IsVisible = selected;
            name.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            outline.IsVisible = selected || tile.IsPointerOver || tile.IsKeyboardFocusWithin;
            outline.BorderThickness = new Thickness(selected ? 2 : 1);
            outline.Opacity = selected || tile.IsKeyboardFocusWithin ? 1 : 0.45;
        }
        tile.IsCheckedChanged += (_, _) =>
        {
            Refresh();
            if (tile.IsChecked == true) _theme.SelectedItem = choice;
        };
        tile.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Refresh();
        };
        Refresh();
        return tile;
    }

    private static Border Swatches(ThemeDefinition choice)
    {
        var strip = new UniformGrid { Rows = 1, Height = 28 };
        void AddColors(ThemeDefinition theme)
        {
            var palette = theme.Palette!;
            foreach (var color in new[] { palette.Workspace, palette.SceneLensEdge, palette.TextAccent, theme.IconPalette.Secondary, palette.TextPrimary })
                strip.Children.Add(new Border { Background = new SolidColorBrush(color) });
        }
        if (choice.FollowsSystem)
        {
            AddColors(ThemeRegistry.FromActualVariant(ThemeVariant.Light));
            AddColors(ThemeRegistry.FromActualVariant(ThemeVariant.Dark));
        }
        else AddColors(choice);
        return new Border
        {
            Child = strip, ClipToBounds = true, CornerRadius = choice.Chrome[ThemeChromeRole.ControlFrame].CornerRadius
        };
    }

    private void UpdateThemeSample()
    {
        var choice = ThemeRegistry.FromSettings(SelectedTheme());
        foreach (var tile in _themeChoices.Children.OfType<RadioButton>())
            tile.IsChecked = ReferenceEquals(tile.Tag, choice);

        // A manually selected app theme is independent of the OS light/dark preference.
        var variant = Avalonia.Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark
            ? ThemeVariant.Dark : ThemeVariant.Light;
        var visual = choice.ResolveVisual(variant);
        var palette = visual.Palette!;
        _themeHint.Text = choice.LocksFontFamily ? _fontLockHint.Text : "选择主题查看预览，点击“确定”后应用。";
        _themeSample.Background = new SolidColorBrush(palette.SceneBackground);
        var chrome = visual.Chrome[ThemeChromeRole.SettingsCard];
        _themeSample.BorderBrush = new SolidColorBrush(chrome.BorderColor);
        _themeSample.BorderThickness = chrome.BorderThickness;
        _themeSample.CornerRadius = chrome.CornerRadius;
        _themeSample.BoxShadow = chrome.BoxShadow;
        _sampleHeader.CornerRadius = new CornerRadius(chrome.CornerRadius.TopLeft, chrome.CornerRadius.TopRight, 0, 0);
        _sampleHeader.Background = new SolidColorBrush(palette.Workspace);
        _sampleHeader.BorderBrush = new SolidColorBrush(palette.Border);
        _sampleTitle.Foreground = new SolidColorBrush(palette.TextAccent);
        _sampleCaption.Foreground = new SolidColorBrush(palette.TextPrimary);
        var language = visual.FixedLanguage ?? UiLocalization.CurrentLanguage;
        _sampleTitle.Text = UiLocalization.Text("主题预览", language);
        _sampleCaption.Text = UiLocalization.Text(visual.DisplayName, language);
        _sampleTitle.FontFamily = _sampleCaption.FontFamily = visual.UiFontFamily;
        _sampleLayout.ShowPalette(palette);
    }
}
