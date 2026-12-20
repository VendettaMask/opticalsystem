using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Theming;

internal sealed record ThemeDefinition(
    string SettingsValue,
    string DisplayName,
    ThemeVariant RequestedVariant,
    ThemePalette? Palette,
    IThemeIconPack IconPack,
    FontFamily UiFontFamily,
    TextRenderingMode TextRenderingMode,
    ThemeChromeProfile Chrome,
    IThemeDecorationRenderer DecorationRenderer,
    Action<IResourceDictionary> AccentApplicator,
    bool IsDarkLike,
    bool FollowsSystem = false)
{
    public ScientificIconPalette IconPalette { get; init; } = ScientificIconPalette.Light;
    public IThemeDrawingMaterial? DrawingMaterial { get; init; }
    public bool LocksFontFamily { get; init; }
    public ScientificIconPalette? TintedSurfaceIconPalette { get; init; }
    public ScientificIconPalette? OnAccentIconPalette { get; init; }
    public string? FixedLanguage { get; init; }

    public ResourceDictionary BuildResources()
    {
        if (Palette is null)
        {
            throw new InvalidOperationException($"主题 {SettingsValue} 跟随系统，不具有独立资源字典。");
        }

        var resources = Palette.ToResourceDictionary();
        Chrome.AddResources(resources);
        AccentApplicator(resources);
        OperandRowColors.AddResources(resources, Palette.Surface);
        SceneObjectColors.AddResources(resources, IsDarkLike);

        return resources;
    }

    public ThemeDefinition ResolveVisual(ThemeVariant? actualVariant) =>
        FollowsSystem ? ThemeRegistry.FromActualVariant(actualVariant) : this;

    public override string ToString() => DisplayName;
}

internal static class ThemeRegistry
{
    internal const string LockedSettingClass = "theme-locked-setting";
    private static readonly ThemeDefinition Light = new(
        "Light",
        "普通模式",
        ThemeVariant.Light,
        ThemePalette.Light,
        new ScientificThemeIconPack("Light"),
        ProductFonts.Interface,
        TextRenderingMode.Unspecified,
        ThemeChromeProfile.CreateStandard(ThemePalette.Light.Border, shadows: false, cardRadius: 6),
        NoThemeDecorationRenderer.Instance,
        LightTheme.ApplyResources,
        IsDarkLike: false)
    {
        TintedSurfaceIconPalette = ScientificIconPalette.LightOnTint,
        OnAccentIconPalette = new(BlueThemeTokens.PrimaryButtonText, Color.Parse("#92EDFF"), Color.Parse("#BBF9D6"))
    };

    private static readonly ThemeDefinition Dark = new(
        "Dark",
        "暗夜模式",
        ThemeVariant.Dark,
        BlackHoleDarkTheme.Palette,
        new ScientificThemeIconPack("Dark"),
        ProductFonts.Interface,
        TextRenderingMode.Unspecified,
        ThemeChromeProfile.CreateStandard(BlackHoleDarkTheme.Palette.Border),
        NoThemeDecorationRenderer.Instance,
        BlackHoleDarkTheme.ApplyResources,
        IsDarkLike: true)
    {
        OnAccentIconPalette = new(BlackHoleDarkTheme.Palette.TextOnAccent, Color.Parse("#5C2915"), Color.Parse("#333D2B")),
        IconPalette = new(BlackHoleDarkTheme.Palette.TextMuted, BlackHoleDarkTheme.Accent,
            BlackHoleDarkTheme.Palette.PlotZeroLine)
    };

    private static readonly ThemeDefinition Isekai = new(
        IsekaiTheme.SettingsValue,
        "异世界",
        IsekaiTheme.Variant,
        IsekaiTheme.Palette,
        new ScientificThemeIconPack("Isekai"),
        ProductFonts.Isekai,
        TextRenderingMode.Unspecified,
        ThemeChromeProfile.CreateIsekai(),
        IsekaiThemeDecorationRenderer.Instance,
        IsekaiTheme.ApplyAccentResources,
        IsDarkLike: true)
    {
        IconPalette = ScientificIconPalette.IsekaiArcane,
        OnAccentIconPalette = new(IsekaiTheme.Palette.TextOnAccent, Color.Parse("#4B1306"), Color.Parse("#15270D")),
        DrawingMaterial = IsekaiDrawingMaterial.Instance,
        LocksFontFamily = true,
        FixedLanguage = UiLocalization.English
    };

    private static readonly ThemeDefinition Pixel = new(
        PixelTheme.SettingsValue,
        "像素风格",
        PixelTheme.Variant,
        PixelTheme.Palette,
        new ScientificThemeIconPack("Pixel"),
        ProductFonts.Pixel,
        TextRenderingMode.Alias,
        ThemeChromeProfile.CreatePixel(),
        PixelThemeDecorationRenderer.Instance,
        PixelTheme.ApplyAccentResources,
        IsDarkLike: false)
    {
        OnAccentIconPalette = new(PixelTheme.Palette.TextOnAccent, Color.Parse("#47081A"), Color.Parse("#071F23")),
        IconPalette = new(PixelTheme.Palette.TextSecondary, PixelTheme.Palette.TextAccent,
            PixelTheme.Palette.TextSuccess)
    };

    private static readonly ThemeDefinition Lumen = new(
        LumenTheme.SettingsValue,
        "光域",
        LumenTheme.Variant,
        LumenTheme.Palette,
        new ScientificThemeIconPack("Lumen"),
        ProductFonts.Interface,
        TextRenderingMode.Unspecified,
        LumenTheme.Chrome,
        NoThemeDecorationRenderer.Instance,
        LumenTheme.ApplyAccentResources,
        IsDarkLike: true)
    {
        IconPalette = ScientificIconPalette.LumenHud,
        OnAccentIconPalette = new(LumenTheme.Palette.TextOnAccent, Color.Parse("#074555"), Color.Parse("#56370D"))
    };

    private static readonly ThemeDefinition System = new(
        "System",
        "跟随系统",
        ThemeVariant.Default,
        null,
        new ScientificThemeIconPack("System"),
        ProductFonts.Interface,
        TextRenderingMode.Unspecified,
        ThemeChromeProfile.CreateStandard(ThemePalette.Light.Border, shadows: false, cardRadius: 6),
        NoThemeDecorationRenderer.Instance,
        StandardTheme.ApplyAccentResources,
        IsDarkLike: false,
        FollowsSystem: true);

    public static IReadOnlyList<ThemeDefinition> SelectableThemes { get; } =
        new[] { Light, Dark, Isekai, Pixel, Lumen, System };

    public static IReadOnlyList<ThemeDefinition> ConcreteThemes { get; } =
        new[] { Light, Dark, Isekai, Pixel, Lumen };

    public static bool IsSupportedSettingsValue(string? value) =>
        SelectableThemes.Any(theme => string.Equals(
            theme.SettingsValue,
            value,
            StringComparison.Ordinal));

    public static string NormalizeSettingsValue(string? value) =>
        IsSupportedSettingsValue(value) ? value! : Light.SettingsValue;

    public static ThemeDefinition FromSettings(string? value) =>
        SelectableThemes.FirstOrDefault(theme => string.Equals(
            theme.SettingsValue,
            value,
            StringComparison.Ordinal)) ?? Light;

    public static ThemeDefinition FromActualVariant(ThemeVariant? variant)
    {
        var registered = ConcreteThemes.FirstOrDefault(theme => theme.RequestedVariant == variant);
        if (registered is not null)
        {
            return registered;
        }

        return variant == ThemeVariant.Dark ? Dark : Light;
    }

    public static bool IsDarkVisual(ThemeVariant? variant) =>
        FromActualVariant(variant).IsDarkLike;
}

internal static class StandardTheme
{
    public static Color AccentColor { get; } = Color.FromRgb(0, 122, 255);

    public static IReadOnlyList<string> UnifiedDockAccentResourceKeys { get; } =
        new[]
        {
            "DockSurfaceHeaderActiveBrush",
            "DockTabActiveBackgroundBrush",
            "DockTabActiveIndicatorBrush",
            "DockTargetIndicatorBrush",
            "DockSplitterDragBrush"
        };

    public static void ApplyAccentResources(IResourceDictionary resources)
    {
        // Dock binds this to the tab body in every state, not just on pointer-over.
        resources["DockDocumentTabItemCornerRadius"] = ThemeChromeResources.StandardDocumentTabCornerRadius;
        var accentBrush = new SolidColorBrush(AccentColor);
        resources["SystemAccentColor"] = AccentColor;
        resources["SystemAccentColorDark1"] = Color.FromRgb(0, 102, 204);
        resources["SystemAccentColorDark2"] = Color.FromRgb(0, 82, 164);
        resources["SystemAccentColorDark3"] = Color.FromRgb(0, 64, 128);
        resources["SystemAccentColorLight1"] = Color.FromRgb(64, 156, 255);
        resources["SystemAccentColorLight2"] = Color.FromRgb(128, 190, 255);
        resources["SystemAccentColorLight3"] = Color.FromRgb(204, 229, 255);
        resources["AccentFillColorDefaultBrush"] = accentBrush;
        resources["AccentFillColorSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0, 112, 235));
        resources["AccentFillColorTertiaryBrush"] = new SolidColorBrush(Color.FromRgb(0, 102, 214));
        resources[ThemeResourceBindings.SelectionBackground] = accentBrush;
        resources[ThemeResourceBindings.SelectionForeground] =
            new SolidColorBrush(Color.FromRgb(255, 255, 255));
        foreach (var resourceKey in UnifiedDockAccentResourceKeys)
        {
            resources[resourceKey] = accentBrush;
        }

        var selectedForeground = new SolidColorBrush(Color.FromRgb(255, 255, 255));
        resources["DockTabActiveForegroundBrush"] = selectedForeground;
        resources["DockDocumentTabSelectedForegroundBrush"] = selectedForeground;
        resources["DockDocumentTabCloseSelectedForegroundBrush"] = selectedForeground;
    }
}
