using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Services;

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public const string DefaultTheme = "Light";
    public const string DefaultLanguage = UiLocalization.Chinese;
    public const int DefaultDecimalPlaces = NumericDisplayOptions.DefaultDecimalPlaces;
    public const int DefaultUpperScientificExponent = 6;
    public const int DefaultLowerScientificExponent = -4;
    public const double DefaultFontSize = 13;
    public const double DefaultAnalysisAxisFontSize = 22;
    public const int MinimumAnalysisAxisFontSize = 9;
    public const int MaximumAnalysisAxisFontSize = 32;
    public const int DefaultAutoSaveIntervalMinutes = 120;
    internal const int MaxAutoSaveHours = int.MaxValue / 3_600_000 - 1;

    public int AutoSaveIntervalMinutes { get; set; } = DefaultAutoSaveIntervalMinutes;
    public string AutoSaveDirectory { get; set; } = ProjectAutoSave.DefaultDirectory;

    public string Theme { get; set; } = DefaultTheme;

    public string Language { get; set; } = DefaultLanguage;

    public int DecimalPlaces { get; set; } = DefaultDecimalPlaces;

    public int UpperScientificExponent { get; set; } = DefaultUpperScientificExponent;

    public int LowerScientificExponent { get; set; } = DefaultLowerScientificExponent;

    public string FontFamily { get; set; } = string.Empty;

    public string FontShape { get; set; } = "Regular";

    public double FontSize { get; set; } = DefaultFontSize;
    public double AnalysisAxisFontSize { get; set; } = DefaultAnalysisAxisFontSize;

    internal const bool DefaultGpuAcceleration = true;
    public bool UseGpuAcceleration { get; set; } = DefaultGpuAcceleration;

    public string AnalysisColorMap { get; set; } = nameof(ScientificColorMap.Viridis);

    public bool FitDiagramsToWindow { get; set; } = true;

    public string DiagramAspectRatio { get; set; } = DiagramSheetLayout.Automatic;

    public double ImageExportDpi { get; set; } = ImageExportResolution.DefaultDpi;
    public int ImageExportPixelHeight { get; set; } = ImageExportResolution.DefaultPixelHeight;
    private int? _imageExportPixelWidth;
    public int ImageExportPixelWidth
    {
        get => _imageExportPixelWidth ?? ImageExportResolution.WidthForHeight(ImageExportPixelHeight);
        set => _imageExportPixelWidth = value;
    }
    public bool ImageExportPreserveAspectRatio { get; set; } = true;

    public double WindowWidth { get; set; } = 1280;

    public double WindowHeight { get; set; } = 820;

    public double LeftPaneWidth { get; set; } = UiDensity.SystemOptionsPreferredWidth;

    public string WorkbenchMode { get; set; } = nameof(OpticalWorkbenchMode.Sequential);

    public int LeftTabIndex { get; set; }

    public int RightTabIndex { get; set; }

    public Dictionary<int, WorkspaceLayoutState> LayoutSlots { get; set; } = new();

    public Dictionary<string, Dictionary<string, string>> AnalysisSettings { get; set; } = new();

    public List<UserOperandProgramDto> UserOperandPrograms { get; set; } = new();

    public MarkdownReportSettings ReportExport { get; set; } = new();

    [JsonIgnore]
    public string? LoadWarning { get; private set; }

    public WorkspaceLayoutState CurrentLayout => new(LeftPaneWidth, LeftTabIndex, RightTabIndex);

    public void NormalizeDisplaySettings()
    {
        LayoutSlots ??= new();
        AnalysisSettings ??= new();
        UserOperandPrograms ??= new();
        if (AutoSaveIntervalMinutes is < 1 or > MaxAutoSaveHours * 60 + 59)
            AutoSaveIntervalMinutes = DefaultAutoSaveIntervalMinutes;
        if (string.IsNullOrWhiteSpace(AutoSaveDirectory) || !Path.IsPathFullyQualified(AutoSaveDirectory))
            AutoSaveDirectory = ProjectAutoSave.DefaultDirectory;
        foreach (var key in AnalysisSettings.Keys.ToArray()) AnalysisSettings[key] ??= new();
        ReportExport ??= new();
        LeftPaneWidth = Math.Clamp(double.IsFinite(LeftPaneWidth) ? LeftPaneWidth : UiDensity.SystemOptionsPreferredWidth,
            UiDensity.SystemOptionsMinimumWidth, UiDensity.SystemOptionsMaximumWidth);
        Theme = ThemeRegistry.NormalizeSettingsValue(Theme);
        AnalysisColorMap = ScientificColorMaps.Parse(AnalysisColorMap).ToString();
        DiagramAspectRatio = DiagramSheetLayout.Normalize(DiagramAspectRatio);
        ImageExportDpi = ImageExportResolution.Normalize(ImageExportDpi);
        ImageExportPixelHeight = ImageExportResolution.NormalizeHeight(ImageExportPixelHeight);
        ImageExportPixelWidth = ImageExportResolution.NormalizeWidth(ImageExportPixelWidth);
        Language = UiLocalization.NormalizeLanguage(Language);
        DecimalPlaces = Math.Clamp(DecimalPlaces, 0, 15);
        UpperScientificExponent = Math.Clamp(UpperScientificExponent, 1, 15);
        LowerScientificExponent = Math.Clamp(LowerScientificExponent, -15, -1);
        if (LowerScientificExponent >= UpperScientificExponent)
        {
            LowerScientificExponent = Math.Min(-1, UpperScientificExponent - 1);
        }

        FontFamily = FontFamily?.Trim() ?? string.Empty;
        FontShape = FontShape is "Bold" or "Italic" or "BoldItalic"
            ? FontShape
            : "Regular";
        FontSize = Math.Clamp(double.IsFinite(FontSize) ? FontSize : DefaultFontSize, 9, 32);
        AnalysisAxisFontSize = Math.Clamp(double.IsFinite(AnalysisAxisFontSize) ? AnalysisAxisFontSize : DefaultAnalysisAxisFontSize,
            MinimumAnalysisAxisFontSize, MaximumAnalysisAxisFontSize);
        WorkbenchMode = Enum.TryParse<OpticalWorkbenchMode>(WorkbenchMode, out var mode) && Enum.IsDefined(mode)
            ? mode.ToString()
            : nameof(OpticalWorkbenchMode.Sequential);
    }

    public void ResetDisplaySettings()
    {
        Theme = DefaultTheme;
        Language = DefaultLanguage;
        DecimalPlaces = DefaultDecimalPlaces;
        UpperScientificExponent = DefaultUpperScientificExponent;
        LowerScientificExponent = DefaultLowerScientificExponent;
        FontFamily = string.Empty;
        FontShape = "Regular";
        FontSize = DefaultFontSize;
        AnalysisAxisFontSize = DefaultAnalysisAxisFontSize;
        AnalysisColorMap = nameof(ScientificColorMap.Viridis);
        DiagramAspectRatio = DiagramSheetLayout.Automatic;
        FitDiagramsToWindow = true;
        ImageExportDpi = ImageExportResolution.DefaultDpi;
        ImageExportPixelHeight = ImageExportResolution.DefaultPixelHeight;
        ImageExportPixelWidth = ImageExportResolution.DefaultPixelWidth;
        ImageExportPreserveAspectRatio = true;
    }

    public void ApplyLayout(WorkspaceLayoutState layout)
    {
        LeftPaneWidth = layout.LeftPaneWidth;
        LeftTabIndex = layout.LeftTabIndex;
        RightTabIndex = layout.RightTabIndex;
    }

    public void SaveLayoutSlot(int slot, WorkspaceLayoutState layout)
    {
        if (slot is < 1 or > 9) throw new ArgumentOutOfRangeException(nameof(slot));
        LayoutSlots[slot] = layout;
        Save();
    }

    public WorkspaceLayoutState? LoadLayoutSlot(int slot)
    {
        if (slot is < 1 or > 9) throw new ArgumentOutOfRangeException(nameof(slot));
        return LayoutSlots.TryGetValue(slot, out var layout) ? layout : null;
    }

    public static AppSettings Load() => Load(SettingsPath);

    internal static AppSettings Load(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath))
            {
                return new AppSettings();
            }

            var json = BoundedApplicationFile.ReadAllText(
                settingsPath,
                BoundedApplicationFile.MaximumSettingsBytes,
                "Application settings");
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.NormalizeDisplaySettings();
            return settings;
        }
        catch (Exception exception) when (exception is JsonException
            or InvalidDataException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            var backupPath = QuarantineInvalidSettings(settingsPath);
            return new AppSettings
            {
                LoadWarning = backupPath is null
                    ? $"设置文件无法读取，已使用默认设置：{exception.Message}"
                    : $"设置文件无法读取，已备份为 {Path.GetFileName(backupPath)} 并使用默认设置：{exception.Message}"
            };
        }
    }

    public void Save() => Save(SettingsPath);

    public bool TrySave(out string? errorMessage) => TrySave(SettingsPath, out errorMessage);

    internal bool TrySave(string settingsPath, out string? errorMessage)
    {
        try
        {
            Save(settingsPath);
            errorMessage = null;
            return true;
        }
        catch (Exception exception) when (exception is JsonException
            or InvalidDataException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            errorMessage = exception.Message;
            return false;
        }
    }

    internal void Save(string settingsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        var fullPath = Path.GetFullPath(settingsPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(this, JsonOptions);
        BoundedApplicationFile.WriteAllTextAtomic(
            fullPath,
            json,
            BoundedApplicationFile.MaximumSettingsBytes,
            "Application settings");
    }

    internal static string SettingsPath
    {
        get
        {
            var settingsDirectory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY");
            if (!string.IsNullOrWhiteSpace(settingsDirectory))
            {
                return Path.Combine(settingsDirectory, "settings.json");
            }

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var root = string.IsNullOrWhiteSpace(appData)
                ? AppContext.BaseDirectory
                : appData;
            return Path.Combine(root, "OpticalSystemDesign", "settings.json");
        }
    }

    private static string? QuarantineInvalidSettings(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath))
            {
                return null;
            }

            var backupPath = $"{settingsPath}.invalid-{DateTimeOffset.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.bak";
            File.Move(settingsPath, backupPath);
            return backupPath;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}

public sealed record WorkspaceLayoutState(
    double LeftPaneWidth = UiDensity.SystemOptionsPreferredWidth,
    int LeftTabIndex = 0,
    int RightTabIndex = 0);
