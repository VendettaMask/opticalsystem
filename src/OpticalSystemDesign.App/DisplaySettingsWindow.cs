using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App;

public sealed partial class DisplaySettingsWindow : Window
{
    private const string ProductDefaultFont = "产品默认（推荐）";
    private readonly AutoSaveDirectoryRow _autoSaveDirectory;
    private readonly NumericUpDown _autoSaveHours = Number(0, AppSettings.MaxAutoSaveHours, 1);
    private readonly NumericUpDown _autoSaveMinutes = Number(0, 59, 1);

    private readonly NumericUpDown _decimalPlaces = Number(0, 15, 1);
    private readonly NumericUpDown _upperExponent = Number(1, 15, 1);
    private readonly NumericUpDown _lowerExponent = Number(-15, -1, 1);
    private readonly ComboBox _theme = new() { MinWidth = 230 };
    private readonly ComboBox _fontFamily = new() { MinWidth = 230 };
    private string? _unlockedFontSelection;
    private bool _fontFamilyLocked;
    private readonly TextBlock _fontLockHint = new()
    {
        Text = "Isekai uses Almendra and English. Change the theme to choose another font or language.",
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false
    };
    private readonly ComboBox _fontShape = new() { MinWidth = 150 };
    private readonly NumericUpDown _fontSize = Number(9, 32, 1);
    private readonly NumericUpDown _axisFontSize = Number(AppSettings.MinimumAnalysisAxisFontSize, AppSettings.MaximumAnalysisAxisFontSize, 1);
    private readonly TextBlock _axisPreview = new()
    {
        Name = "AnalysisAxisPreview", Text = "X (µm)     −200     0     200", TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(130, 0, 0, 0)
    };
    private readonly ComboBox _analysisColorMap = new() { Name = "AnalysisColorMap", MinWidth = 230 };
    private readonly ComboBox _diagramScale = new() { Name = "DiagramDisplayScale", MinWidth = 230 };
    private readonly ComboBox _diagramAspect = new() { Name = "DiagramAspectRatio", MinWidth = 230 };
    private readonly Border _colorMapPreview = new() { Height = 18, Margin = new Thickness(130, 0, 0, 0) };
    private readonly ComboBox _imageExportPreset = new() { Name = "ImageExportPreset", MinWidth = 230 };
    private readonly NumericUpDown _imageExportDpi = Number((decimal)ImageExportResolution.MinimumDpi,
        (decimal)ImageExportResolution.MaximumDpi, 1m);
    private readonly NumericUpDown _imageExportHeight = Number(128, 8192, 1);
    private readonly NumericUpDown _imageExportWidth = Number(128, 8192, 1);
    private readonly CheckBox _imageExportAspect = new() { Name = "ImageExportPreserveAspectRatio", Content = "锁定原图长宽比", IsChecked = true };
    private readonly ComboBox _imageExportDpiPreset = new() { Name = "ImageExportDpiPreset", MinWidth = 230 };
    private readonly TextBlock _imageExportPixels = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(130, 0, 0, 0) };
    private bool _changingExportPreset;
    private static readonly ExportPreset[] ExportPresets = [new(1920, 1080, "1080P（1920×1080）"), new(2560, 1440, "2560×1440"), new(3840, 2160, "4K（3840×2160）"), new(1440, 1080, "4:3（1440×1080）"), new(0, 0, "自定义尺寸")];
    private static readonly DpiPreset[] DpiPresets = [new(96, "96 DPI"), new(150, "150 DPI"), new(300, "300 DPI"), new(600, "600 DPI"), new(0, "自定义 DPI")];
    private readonly TextBlock _preview = new()
    {
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 82,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _numericPreview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _validation = new()
    {
        MinHeight = 20
    };
    private readonly Button _save = new() { Name = "OptionsSave", Content = "确定", IsDefault = true, MinWidth = 88 };

    public DisplaySettingsWindow(AppSettings settings) : this(settings, () => [], OptionsPage.Language) { }

    internal DisplaySettingsWindow(AppSettings settings, Func<IReadOnlyList<FolderLocation>> folders, OptionsPage page,
        IPrescriptionService? prescription = null)
    {
        SettingsPanelChrome.ApplyInputStyles(this);
        Title = "软件选项";
        Width = 980;
        Height = 690;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        _validation.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);

        _preferredLanguage = UiLocalization.NormalizeLanguage(settings.Language);
        _language.ItemsSource = UiLocalization.SupportedLanguages.Select(item => item.DisplayName).ToArray();
        _language.SelectionChanged += (_, _) =>
        {
            if (_language.IsEnabled && _language.SelectedIndex >= 0)
                _preferredLanguage = UiLocalization.SupportedLanguages[_language.SelectedIndex].Code;
            UpdateLanguagePreview();
        };
        _decimalPlaces.Value = settings.DecimalPlaces;
        _upperExponent.Value = settings.UpperScientificExponent;
        _lowerExponent.Value = settings.LowerScientificExponent;
        _fontSize.Value = (decimal)settings.FontSize;
        _axisFontSize.Name = "AnalysisAxisFontSize";
        _axisFontSize.Value = (decimal)settings.AnalysisAxisFontSize;
        _analysisColorMap.ItemsSource = Enum.GetValues<ScientificColorMap>();
        _analysisColorMap.ItemTemplate = new FuncDataTemplate<ScientificColorMap>((map, _) =>
        {
            var text = new TextBlock { Text = ColorMapLabel(map) };
            UiLocalization.LocalizeChoiceLabel(text);
            return text;
        });
        _analysisColorMap.SelectedItem = ScientificColorMaps.Parse(settings.AnalysisColorMap);
        _analysisColorMap.SelectionChanged += (_, _) => UpdateColorMapPreview();
        _diagramScale.ItemsSource = new[] { "适应窗口", "原始大小（100%）" };
        UiLocalization.BindChoices(_diagramScale);
        _diagramScale.SelectedIndex = settings.FitDiagramsToWindow ? 0 : 1;
        _diagramAspect.ItemsSource = new[] { DiagramSheetLayout.Automatic, DiagramSheetLayout.Wide, DiagramSheetLayout.Standard };
        _diagramAspect.ItemTemplate = new FuncDataTemplate<string>((aspect, _) =>
        {
            var text = new TextBlock { Text = aspect == DiagramSheetLayout.Automatic ? "自动（按绘图区）" : aspect };
            UiLocalization.LocalizeChoiceLabel(text); return text;
        });
        _diagramAspect.SelectedItem = DiagramSheetLayout.Normalize(settings.DiagramAspectRatio);
        _diagramAspect.SelectionChanged += (_, _) =>
        {
            if (_diagramAspect.SelectedItem as string != DiagramSheetLayout.Automatic)
            {
                var aspect = _diagramAspect.SelectedItem as string == DiagramSheetLayout.Wide ? 16d / 9 : 4d / 3;
                var height = (int)(_imageExportHeight.Value ?? ImageExportResolution.DefaultPixelHeight);
                _imageExportWidth.Value = Math.Clamp((int)Math.Round(height * aspect), 128, 8192);
            }
            UpdateExportPreview();
        };
        _imageExportDpi.Name = "ImageExportDpi";
        _imageExportDpi.FormatString = "0.##";
        _imageExportDpi.Value = (decimal)ImageExportResolution.Normalize(settings.ImageExportDpi);
        _imageExportHeight.Name = "ImageExportHeight";
        _imageExportHeight.Value = ImageExportResolution.NormalizeHeight(settings.ImageExportPixelHeight);
        _imageExportWidth.Name = "ImageExportWidth";
        _imageExportWidth.Value = ImageExportResolution.NormalizeWidth(settings.ImageExportPixelWidth);
        _imageExportAspect.IsChecked = settings.ImageExportPreserveAspectRatio;
        _imageExportPreset.ItemsSource = ExportPresets;
        _imageExportPreset.ItemTemplate = new FuncDataTemplate<ExportPreset>((preset, _) =>
        {
            var label = new TextBlock { Text = preset?.Label };
            UiLocalization.LocalizeChoiceLabel(label);
            return label;
        });
        _imageExportPreset.SelectionChanged += (_, _) =>
        {
            if (_changingExportPreset || _imageExportPreset.SelectedItem is not ExportPreset { Height: > 0 } preset) return;
            _changingExportPreset = true;
            _imageExportWidth.Value = preset.Width;
            _imageExportHeight.Value = preset.Height;
            _changingExportPreset = false;
            UpdateExportPreview();
        };
        _imageExportDpiPreset.ItemsSource = DpiPresets;
        _imageExportDpiPreset.ItemTemplate = new FuncDataTemplate<DpiPreset>((preset, _) =>
        {
            var text = new TextBlock { Text = preset?.Label };
            UiLocalization.LocalizeChoiceLabel(text); return text;
        });
        _imageExportDpiPreset.SelectionChanged += (_, _) =>
        {
            if (!_changingExportPreset && _imageExportDpiPreset.SelectedItem is DpiPreset { Value: > 0 } preset)
                _imageExportDpi.Value = preset.Value;
        };
        _imageExportDpi.ValueChanged += (_, _) => UpdateExportPreview();
        _imageExportHeight.ValueChanged += (_, _) => UpdateExportPreview();
        _imageExportWidth.ValueChanged += (_, _) => UpdateExportPreview();
        _imageExportAspect.IsCheckedChanged += (_, _) => UpdateExportPreview();
        UpdateExportPreview();

        var themes = ThemeRegistry.SelectableThemes;
        _theme.ItemsSource = themes;
        _theme.SelectedItem = ThemeRegistry.FromSettings(settings.Theme);
        _theme.SelectionChanged += (_, _) => { UpdateFontPolicy(); UpdateThemeSample(); UpdatePreview(); };
        ActualThemeVariantChanged += (_, _) => UpdateThemeSample();

        var fontFamilies = FontManager.Current.SystemFonts
            .Select(font => font.Name)
            .Concat(ProductFonts.SelectableFamilies)
            .Append(settings.FontFamily)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .Prepend(ProductDefaultFont)
            .ToArray();
        _fontFamily.ItemsSource = fontFamilies;
        _fontFamily.ItemTemplate = new FuncDataTemplate<string>((name, _) => new TextBlock
        {
            Text = name is not null && name.Contains('#') ? name[(name.LastIndexOf('#') + 1)..] : name
        });
        _fontFamily.SelectedItem = string.IsNullOrWhiteSpace(settings.FontFamily)
            ? ProductDefaultFont
            : fontFamilies.FirstOrDefault(name => string.Equals(
                name,
                settings.FontFamily,
                StringComparison.CurrentCultureIgnoreCase)) ?? ProductDefaultFont;

        var shapes = new[]
        {
            new FontShapeOption("Regular", "常规"),
            new FontShapeOption("Bold", "粗体"),
            new FontShapeOption("Italic", "斜体"),
            new FontShapeOption("BoldItalic", "粗斜体")
        };
        _fontShape.ItemsSource = shapes;
        _fontShape.SelectedItem = shapes.First(shape => shape.Value == settings.FontShape);

        _save.Classes.Add("accent");
        _save.Click += (_, _) => Save(settings);

        Watch(_decimalPlaces);
        Watch(_upperExponent);
        Watch(_lowerExponent);
        Watch(_fontSize);
        Watch(_axisFontSize);
        _fontFamily.SelectionChanged += (_, _) => UpdatePreview();
        _fontShape.SelectionChanged += (_, _) => UpdatePreview();

        _prescription = prescription;
        _useGpu.IsChecked = settings.UseGpuAcceleration;
        _autoSaveHours.Value = settings.AutoSaveIntervalMinutes / 60;
        _autoSaveMinutes.Value = settings.AutoSaveIntervalMinutes % 60;
        _autoSaveDirectory = new(this, settings.AutoSaveDirectory);
        _folders = new(this, folders, autoSave: _autoSaveDirectory);
        Content = BuildOptions();
        SelectPage(page);
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.F && e.KeyModifiers == Avalonia.Input.KeyModifiers.Control
                && CurrentPage == OptionsPage.Folders)
            {
                _folders.FocusSearch();
                e.Handled = true;
            }
        };
        Activated += async (_, _) =>
        {
            if (CurrentPage == OptionsPage.Folders) await _folders.RefreshAsync();
        };

        ThemeChrome.ApplyDialogDecoration(this);
        UpdateFontPolicy();
        UpdateThemeSample();
        UpdateColorMapPreview();
        UpdatePreview();
    }

    private void Save(AppSettings settings)
    {
        if (!TryOptions(out var options))
        {
            return;
        }

        if (_autoSaveHours.Value is not { } hours || _autoSaveMinutes.Value is not { } minutes ||
            hours % 1 != 0 || minutes % 1 != 0 || hours + minutes <= 0)
        {
            SelectPage(OptionsPage.AutoSaveInterval);
            _validation.Text = UiLocalization.Text("自动保存间隔至少为 1 分钟，请输入整数。");
            return;
        }
        string directory;
        try
        {
            directory = _autoSaveDirectory.ReadDirectory();
            if (directory != settings.AutoSaveDirectory)
                ProjectAutoSave.CheckWritable(directory);
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            SelectPage(OptionsPage.Folders);
            _folders.ShowAutoSave();
            _validation.Text = UiLocalization.Text("保存设置失败：") + error.Message;
            return;
        }
        var previous = new DisplaySettingsSnapshot(
            settings.AutoSaveDirectory,
            settings.AutoSaveIntervalMinutes,
            settings.UseGpuAcceleration,
            settings.Language,
            settings.DecimalPlaces,
            settings.Theme,
            settings.UpperScientificExponent,
            settings.LowerScientificExponent,
            settings.FontFamily,
            settings.FontShape,
            settings.FontSize,
            settings.AnalysisAxisFontSize,
            settings.AnalysisColorMap,
            settings.DiagramAspectRatio,
            settings.FitDiagramsToWindow,
            settings.ImageExportDpi,
            settings.ImageExportPixelHeight,
            settings.ImageExportPixelWidth,
            settings.ImageExportPreserveAspectRatio);
        settings.AutoSaveDirectory = directory;
        settings.AutoSaveIntervalMinutes = (int)(hours * 60 + minutes);
        settings.UseGpuAcceleration = _useGpu.IsChecked == true;
        settings.Language = _preferredLanguage;
        settings.DecimalPlaces = options.DecimalPlaces;
        settings.Theme = SelectedTheme();
        settings.UpperScientificExponent = options.UpperScientificExponent;
        settings.LowerScientificExponent = options.LowerScientificExponent;
        settings.FontFamily = SelectedFontFamily();
        settings.FontShape = SelectedFontShape();
        settings.FontSize = (double)(_fontSize.Value ?? (decimal)AppSettings.DefaultFontSize);
        settings.AnalysisAxisFontSize = SelectedAxisFontSize;
        settings.AnalysisColorMap = SelectedColorMap().ToString();
        settings.FitDiagramsToWindow = _diagramScale.SelectedIndex == 0;
        settings.DiagramAspectRatio = DiagramSheetLayout.Normalize(_diagramAspect.SelectedItem as string);
        settings.ImageExportDpi = (double)(_imageExportDpi.Value ?? (decimal)ImageExportResolution.DefaultDpi);
        settings.ImageExportPixelHeight = (int)(_imageExportHeight.Value ?? ImageExportResolution.DefaultPixelHeight);
        settings.ImageExportPixelWidth = (int)(_imageExportWidth.Value ?? ImageExportResolution.DefaultPixelWidth);
        settings.ImageExportPreserveAspectRatio = _imageExportAspect.IsChecked != false;
        settings.NormalizeDisplaySettings();
        if (!settings.TrySave(out var errorMessage))
        {
            previous.Restore(settings);
            _validation.Text = $"保存失败：{errorMessage}";
            return;
        }

        try
        {
            ApplyBackend();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            previous.Restore(settings);
            _validation.Text = UiLocalization.Text("保存设置失败：") + ex.Message;
            if (!settings.TrySave(out var rollbackError))
                _validation.Text += Environment.NewLine + rollbackError;
            return;
        }
        Close(true);
    }

    private sealed record DisplaySettingsSnapshot(
        string AutoSaveDirectory,
        int AutoSaveIntervalMinutes,
        bool UseGpuAcceleration,
        string Language,
        int DecimalPlaces,
        string Theme,
        int UpperScientificExponent,
        int LowerScientificExponent,
        string FontFamily,
        string FontShape,
        double FontSize,
        double AnalysisAxisFontSize,
        string AnalysisColorMap,
        string DiagramAspectRatio,
        bool FitDiagramsToWindow,
        double ImageExportDpi,
        int ImageExportPixelHeight,
        int ImageExportPixelWidth,
        bool ImageExportPreserveAspectRatio)
    {
        public void Restore(AppSettings settings)
        {
            settings.AutoSaveDirectory = AutoSaveDirectory;
            settings.AutoSaveIntervalMinutes = AutoSaveIntervalMinutes;
            settings.UseGpuAcceleration = UseGpuAcceleration;
            settings.Language = Language;
            settings.DecimalPlaces = DecimalPlaces;
            settings.Theme = Theme;
            settings.UpperScientificExponent = UpperScientificExponent;
            settings.LowerScientificExponent = LowerScientificExponent;
            settings.FontFamily = FontFamily;
            settings.FontShape = FontShape;
            settings.FontSize = FontSize;
            settings.AnalysisAxisFontSize = AnalysisAxisFontSize;
            settings.AnalysisColorMap = AnalysisColorMap;
            settings.DiagramAspectRatio = DiagramAspectRatio;
            settings.FitDiagramsToWindow = FitDiagramsToWindow;
            settings.ImageExportDpi = ImageExportDpi;
            settings.ImageExportPixelHeight = ImageExportPixelHeight;
            settings.ImageExportPixelWidth = ImageExportPixelWidth;
            settings.ImageExportPreserveAspectRatio = ImageExportPreserveAspectRatio;
        }
    }

    private void ResetControls()
    {
        foreach (var page in Enum.GetValues<OptionsPage>()) ResetPage(page);
    }

    private void ResetPage(OptionsPage page)
    {
        switch (page)
        {
            case OptionsPage.Language:
                _preferredLanguage = AppSettings.DefaultLanguage;
                UpdateLanguagePolicy();
                break;
            case OptionsPage.Theme:
                _theme.SelectedItem = ThemeRegistry.FromSettings(AppSettings.DefaultTheme);
                break;
            case OptionsPage.Font:
                if (_fontFamilyLocked) _unlockedFontSelection = ProductDefaultFont;
                else _fontFamily.SelectedItem = ProductDefaultFont;
                _fontShape.SelectedIndex = 0;
                _fontSize.Value = (decimal)AppSettings.DefaultFontSize;
                _axisFontSize.Value = (decimal)AppSettings.DefaultAnalysisAxisFontSize;
                break;
            case OptionsPage.Compute:
                _useGpu.IsChecked = AppSettings.DefaultGpuAcceleration;
                if (_backend is not null) _backend.SelectedItem = _initialBackend;
                break;
            case OptionsPage.Folders:
                _autoSaveDirectory.Reset();
                _folders.ShowAutoSave();
                _validation.Text = string.Empty;
                break;
            case OptionsPage.AutoSaveInterval:
                _autoSaveHours.Value = AppSettings.DefaultAutoSaveIntervalMinutes / 60;
                _autoSaveMinutes.Value = AppSettings.DefaultAutoSaveIntervalMinutes % 60;
                _validation.Text = string.Empty;
                break;
            case OptionsPage.Number:
                _decimalPlaces.Value = AppSettings.DefaultDecimalPlaces;
                _upperExponent.Value = AppSettings.DefaultUpperScientificExponent;
                _lowerExponent.Value = AppSettings.DefaultLowerScientificExponent;
                break;
            case OptionsPage.Diagram:
                _analysisColorMap.SelectedItem = ScientificColorMap.Viridis;
                _diagramScale.SelectedIndex = 0;
                _diagramAspect.SelectedItem = DiagramSheetLayout.Automatic;
                break;
            case OptionsPage.Export:
                _imageExportDpi.Value = (decimal)ImageExportResolution.DefaultDpi;
                _imageExportHeight.Value = ImageExportResolution.DefaultPixelHeight;
                _imageExportWidth.Value = ImageExportResolution.DefaultPixelWidth;
                _imageExportAspect.IsChecked = true;
                break;
            default:
                return;
        }
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var valid = TryOptions(out var options);
        _save.IsEnabled = valid;
        if (!valid)
        {
            return;
        }

        _validation.Text = string.Empty;
        _preview.Text = _fontFamilyLocked ? "Optical System · FFT PSF / MTF" : "光学系统 Optical System · FFT PSF / MTF";
        _numericPreview.Text = string.Join("   ", new[]
        {
            NumericDisplayFormatter.Format(1234.567891, options),
            NumericDisplayFormatter.Format(0.0123456789, options),
            NumericDisplayFormatter.Format(12_345_678.9, options),
            NumericDisplayFormatter.Format(0.000000123456, options)
        });
        _preview.FontFamily = DisplayTypography.ResolveFontFamily(SelectedFontFamily(),
            (_theme.SelectedItem as ThemeDefinition)?.SettingsValue);
        _numericPreview.FontFamily = DisplayTypography.ResolveFontFamily(SelectedFontFamily(),
            (_theme.SelectedItem as ThemeDefinition)?.SettingsValue, numeric: true);
        _preview.FontSize = (double)(_fontSize.Value ?? (decimal)AppSettings.DefaultFontSize);
        _preview.FontStyle = SelectedFontShape() is "Italic" or "BoldItalic"
            ? Avalonia.Media.FontStyle.Italic
            : Avalonia.Media.FontStyle.Normal;
        _preview.FontWeight = SelectedFontShape() is "Bold" or "BoldItalic"
            ? Avalonia.Media.FontWeight.Bold
            : Avalonia.Media.FontWeight.Normal;
        _numericPreview.FontSize = _preview.FontSize;
        _numericPreview.FontStyle = _preview.FontStyle;
        _numericPreview.FontWeight = _preview.FontWeight;
        _axisPreview.FontFamily = _preview.FontFamily;
        _axisPreview.FontSize = SelectedAxisFontSize;
        _axisPreview.FontStyle = _preview.FontStyle;
        _axisPreview.FontWeight = _preview.FontWeight;
    }

    private double SelectedAxisFontSize => (double)(_axisFontSize.Value ?? (decimal)AppSettings.DefaultAnalysisAxisFontSize);

    private ScientificColorMap SelectedColorMap() =>
        _analysisColorMap.SelectedItem is ScientificColorMap map ? map : ScientificColorMap.Viridis;

    private static string ColorMapLabel(ScientificColorMap map) => map switch
    {
        ScientificColorMap.RedBlue => "红蓝（蓝—白—红）",
        ScientificColorMap.Rainbow => "Rainbow（Jet 彩虹）",
        ScientificColorMap.Inferno => "Inferno（黑—红—黄）",
        ScientificColorMap.Gray => "Gray（灰度）",
        _ => "Viridis（紫—绿—黄）"
    };

    private void UpdateColorMapPreview()
    {
        var stops = new GradientStops();
        for (var i = 0; i <= 32; i++)
            stops.Add(new GradientStop(ScientificColorMaps.ColorFor(SelectedColorMap(), i / 32.0), i / 32.0));
        _colorMapPreview.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
            GradientStops = stops
        };
    }

    private void UpdateExportPreview()
    {
        if (_changingExportPreset) return;
        var dpi = (double)(_imageExportDpi.Value ?? (decimal)ImageExportResolution.DefaultDpi);
        var height = (int)(_imageExportHeight.Value ?? ImageExportResolution.DefaultPixelHeight);
        var width = (int)(_imageExportWidth.Value ?? ImageExportResolution.DefaultPixelWidth);
        _changingExportPreset = true;
        try
        {
            _imageExportPreset.SelectedItem = ExportPresets.FirstOrDefault(p => p.Height > 0
                && p.Height == height && p.Width == width) ?? ExportPresets[^1];
            _imageExportDpiPreset.SelectedItem = DpiPresets.FirstOrDefault(p => p.Value > 0
                && Math.Abs((double)p.Value - dpi) < 1e-6) ?? DpiPresets[^1];
        }
        finally { _changingExportPreset = false; }
        _imageExportPixels.Text = $"{width} × {height} px · {dpi:0.##} DPI";
    }

    private sealed record ExportPreset(int Width, int Height, string Label);
    private sealed record DpiPreset(decimal Value, string Label);

    private bool TryOptions(out NumericDisplayOptions options)
    {
        var decimals = (int)(_decimalPlaces.Value ?? AppSettings.DefaultDecimalPlaces);
        var upper = (int)(_upperExponent.Value ?? AppSettings.DefaultUpperScientificExponent);
        var lower = (int)(_lowerExponent.Value ?? AppSettings.DefaultLowerScientificExponent);
        options = new NumericDisplayOptions(decimals, upper, lower);
        if (lower >= upper)
        {
            _validation.Text = "“以下指数”必须小于“以上指数”。";
            return false;
        }

        return true;
    }

    private string SelectedFontFamily()
    {
        var selected = _fontFamilyLocked ? _unlockedFontSelection : _fontFamily.SelectedItem as string;
        return selected is not null && selected != ProductDefaultFont
            ? selected
            : string.Empty;
    }

    private void UpdateFontPolicy()
    {
        UpdateLanguagePolicy();
        var locked = (_theme.SelectedItem as ThemeDefinition)?.LocksFontFamily == true;
        if (locked && !_fontFamilyLocked)
        {
            _unlockedFontSelection = _fontFamily.SelectedItem as string ?? ProductDefaultFont;
            _fontFamilyLocked = true;
            _fontFamily.SelectedItem = ProductFonts.AlmendraFamily;
        }
        else if (!locked && _fontFamilyLocked)
        {
            _fontFamilyLocked = false;
            _fontFamily.SelectedItem = _unlockedFontSelection ?? ProductDefaultFont;
        }
        _fontFamily.IsEnabled = !locked;
        _fontFamily.Classes.Set(ThemeRegistry.LockedSettingClass, locked);
        _fontLockHint.IsVisible = locked;
        ToolTip.SetTip(_fontFamily, locked ? _fontLockHint.Text : null);
    }

    private string SelectedTheme() =>
        (_theme.SelectedItem as ThemeDefinition)?.SettingsValue ?? AppSettings.DefaultTheme;

    private string SelectedFontShape()
    {
        return (_fontShape.SelectedItem as FontShapeOption)?.Value ?? "Regular";
    }

    private void Watch(NumericUpDown control)
    {
        control.ValueChanged += (_, _) => UpdatePreview();
    }

    private static NumericUpDown Number(decimal minimum, decimal maximum, decimal increment) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Increment = increment,
        Width = 130,
        HorizontalAlignment = HorizontalAlignment.Left
    };

    private static Control Section(string title, params Control[] controls)
    {
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = DisplayTypography.SectionTitle,
            FontWeight = FontWeight.SemiBold
        });
        foreach (var control in controls)
        {
            panel.Children.Add(control);
        }

        return panel;
    }

    private static Control SettingRow(string label, Control editor, string? hint = null)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("120,*"),
            RowDefinitions = new RowDefinitions(hint is null ? "Auto" : "Auto,Auto"),
            ColumnSpacing = 10
        };
        grid.ColumnDefinitions[1].MaxWidth = 440;
        grid.Children.Add(InColumn(new TextBlock
        {
            Text = label,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        }, 0));
        grid.Children.Add(InColumn(editor, 1));
        if (hint is not null)
        {
            var text = new TextBlock
            {
                Text = hint,
                TextWrapping = TextWrapping.Wrap,
                FontSize = DisplayTypography.RibbonText
            };
            text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
            Grid.SetColumn(text, 1);
            Grid.SetRow(text, 1);
            grid.Children.Add(text);
        }

        return grid;
    }

    private static T At<T>(T control, int row) where T : Control
    {
        Grid.SetRow(control, row);
        return control;
    }

    private static T InColumn<T>(T control, int column) where T : Control
    {
        Grid.SetColumn(control, column);
        return control;
    }

    private static Border PreviewBox(Border border)
    {
        SettingsPanelChrome.ApplySurfaceCardStyle(border, shadow: false);
        return border;
    }

    private sealed record FontShapeOption(string Value, string Label)
    {
        public override string ToString() => Label;
    }

}
