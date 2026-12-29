using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Theming;

namespace OpticalSystemDesign.App.Services;

/// <summary>
/// Applies the selected UI language to controls as they are loaded.  Existing screens in the
/// application are built in code, so keeping the canonical Chinese text here lets a language
/// change update the current visual tree as well as windows and flyouts created afterwards.
/// </summary>
internal static partial class UiLocalization
{
    public const string Chinese = "zh-CN";
    public const string English = "en-US";
    public const string Japanese = "ja-JP";

    private sealed record Translation(string English, string Japanese);

    private sealed class PropertyTranslation
    {
        public required string Source { get; set; }
        public string? LastApplied { get; set; }
        public string? Language { get; set; }
    }

    private sealed class ControlTranslationState
    {
        public string? OutputLanguage { get; } = UiLocalization.OutputLanguage.Value;
        public bool Applying { get; set; }
        public bool IsAttached { get; set; } = true;
        public int OwnerThreadId { get; set; } = Environment.CurrentManagedThreadId;
        public Dictionary<AvaloniaProperty, PropertyTranslation> Properties { get; } = new();
    }

    private static readonly ConditionalWeakTable<Control, ControlTranslationState> States = new();
    private static readonly ConditionalWeakTable<Window, object> AttachedWindows = new();
    private static readonly List<WeakReference<Control>> TrackedControls = new();
    private static bool _installed;

    private static readonly LocalUiCatalog LocalCatalog = LocalUiCatalog.Load();
    private static readonly IReadOnlyDictionary<string, Translation> Texts = LocalCatalog.Entries
        .ToDictionary(entry => entry.Source, entry => new Translation(entry.English, entry.Japanese), StringComparer.Ordinal);

    public static string CurrentLanguage => OutputLanguage.Value ?? _currentLanguage;
    private static string _preferredLanguage = Chinese;

    internal static void ApplyThemeLanguage()
    {
        var language = ThemeRegistry.FromActualVariant(global::Avalonia.Application.Current?.ActualThemeVariant).FixedLanguage
            ?? _preferredLanguage;
        if (CurrentLanguage != language) Apply(_preferredLanguage);
    }

    public static IReadOnlyList<(string Code, string DisplayName)> SupportedLanguages { get; } =
    [
        (Chinese, "中文"),
        (English, "English"),
        (Japanese, "日本語")
    ];

    public static event EventHandler? LanguageChanged;

    public static string NormalizeLanguage(string? language) => language switch
    {
        English => English,
        Japanese => Japanese,
        _ => Chinese
    };

    public static void InstallGlobalHooks()
    {
        if (_installed)
        {
            return;
        }

        _installed = true;
        Control.LoadedEvent.AddClassHandler<Control>(OnControlLoaded, handledEventsToo: true);
        Window.WindowOpenedEvent.AddClassHandler<Window>(OnWindowOpened, handledEventsToo: true);
    }

    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!AttachedWindows.TryGetValue(window, out _))
        {
            AttachedWindows.Add(window, new object());
            window.LayoutUpdated += OnWindowLayoutUpdated;
            window.Closed += (_, _) => window.LayoutUpdated -= OnWindowLayoutUpdated;
        }

        LocalizeTree(window);
    }

    public static void Apply(string? language)
    {
        var fixedLanguage = ThemeRegistry.FromActualVariant(global::Avalonia.Application.Current?.ActualThemeVariant).FixedLanguage;
        var normalized = fixedLanguage ?? NormalizeLanguage(language);
        if (fixedLanguage is null) _preferredLanguage = normalized;
        _currentLanguage = normalized;
        var culture = CultureInfo.GetCultureInfo(normalized);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        RefreshLanguageBindings();
        for (var index = TrackedControls.Count - 1; index >= 0; index--)
        {
            if (!TrackedControls[index].TryGetTarget(out var control))
            {
                TrackedControls.RemoveAt(index);
                continue;
            }

            if (States.TryGetValue(control, out var state)
                && (!state.IsAttached || state.OwnerThreadId != Environment.CurrentManagedThreadId))
            {
                continue;
            }

            LocalizeControl(control);
        }

        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static string Text(string source) => Text(source, CurrentLanguage);

    // ComboBox selection content can be displayed through a template without
    // loading the original item. Track its label before it enters a popup.
    internal static void LocalizeChoiceLabel(TextBlock label)
    {
        label.SetValue(TranslateBoundTextProperty, true);
        Track(label);
        LocalizeControl(label);
    }

    public static string Text(string source, string language)
    {
        language = NormalizeLanguage(language);
        if (string.IsNullOrEmpty(source))
        {
            return source;
        }

        if (LocalCatalog.TryGet(source, language, out var local)) return local;
        var surfaceSeparator = source.IndexOf(": ", StringComparison.Ordinal);
        if (language != Chinese && source.StartsWith("表面 ", StringComparison.Ordinal)
            && surfaceSeparator > 3
            && int.TryParse(source[3..surfaceSeparator], NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && LocalCatalog.TryGet(source[(surfaceSeparator + 2)..], language, out var surfaceType))
            return (language == Japanese ? "面 " : "Surface ") + source[3..(surfaceSeparator + 2)] + surfaceType;
        // Camera validation messages contain two independently translated
        // strings. A generic template would keep the error in the source language.
        if (language != Chinese && TryTranslateCameraStatus(source, language, out var cameraStatus)) return cameraStatus;
        if (LocalCatalog.TryTemplate(source, language, out local)) return local;
        if (language == Chinese) return source;

        if (Texts.TryGetValue(source, out var translation))
        {
            return language == Japanese ? translation.Japanese : translation.English;
        }

        // Captions combine canonical metric labels and unchanged result values.
        if (source.Contains('\n'))
            return string.Join(Environment.NewLine, source.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n').Select(line => Text(line, language)));
        // Split a row of metrics before treating its first colon as a single
        // label. Otherwise the remaining fields keep their source language.
        if (source.Contains(" · ", StringComparison.Ordinal))
            return string.Join(" · ", source.Split(" · ", StringSplitOptions.None).Select(part => Text(part, language)));
        var metricSeparator = source.IndexOf(": ", StringComparison.Ordinal);
        if (metricSeparator > 0 && Texts.TryGetValue(source[..metricSeparator], out translation))
            return (language == Japanese ? translation.Japanese : translation.English) + source[metricSeparator..];
        var labelSeparator = source.IndexOf('：');
        if (labelSeparator > 0 && LocalCatalog.TryGet(source[..labelSeparator], language, out local))
            return local + (language == Japanese ? "：" : ": ") + source[(labelSeparator + 1)..];
        const string remainingSuffix = " 项见“数据”页";
        if (source.StartsWith("其余 ", StringComparison.Ordinal) && source.EndsWith(remainingSuffix, StringComparison.Ordinal)
            && int.TryParse(source[3..^remainingSuffix.Length], NumberStyles.None, CultureInfo.InvariantCulture, out var remaining))
            return language == Japanese ? $"残り {remaining} 項目は「データ」ページを参照" : $"See Data for {remaining} additional items";

        if (source.StartsWith("行：视场    列：结构（各格叠加波长）", StringComparison.Ordinal))
        {
            return string.Join(Environment.NewLine, source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select((line, index) =>
                index == 0 ? Text(line, language) : string.Join(" · ", line.Split(" · ", StringSplitOptions.None).Select(fragment =>
                {
                    var separator = fragment.IndexOf('：');
                    return separator < 0 ? Text(fragment, language)
                        : Text(fragment[..separator], language) + (language == Japanese ? "：" : ": ") + Text(fragment[(separator + 1)..], language);
                }))));
        }

        // Form labels commonly append a full-width colon to a translated caption.
        if (source.EndsWith('：') && Texts.TryGetValue(source[..^1], out translation))
        {
            var localized = language == Japanese ? translation.Japanese : translation.English;
            return localized + (language == Japanese ? "：" : ":");
        }

        // Accelerator labels use the same visible text as their ordinary ribbon tab.
        var acceleratorStart = source.LastIndexOf("(_", StringComparison.Ordinal);
        if (acceleratorStart > 0 && source.EndsWith(')'))
        {
            var prefix = source[..acceleratorStart];
            if (Texts.TryGetValue(prefix, out translation))
            {
                var localized = language == Japanese ? translation.Japanese : translation.English;
                return localized + source[acceleratorStart..];
            }
        }

        if (source.StartsWith("表面 ", StringComparison.Ordinal)
            && source.EndsWith(" 属性", StringComparison.Ordinal))
        {
            var number = source[3..^3];
            return language == Japanese
                ? $"面 {number} プロパティ"
                : $"Surface {number} Properties";
        }

        if (source.StartsWith("结构：", StringComparison.Ordinal))
            return Text("结构", language) + ": " + string.Join(" · ", source[3..].Split(" · ")
                .Select(part => Text(part, language)));

        if (source.StartsWith("结构 ", StringComparison.Ordinal)
            && source.IndexOf(" · ", StringComparison.Ordinal) is var separator && separator > 3
            && int.TryParse(source[3..separator], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return (language == Japanese ? "構成 " : "Configuration ") + source[3..(separator + 3)]
                + Text(source[(separator + 3)..], language);

        if (source.StartsWith("结构 ", StringComparison.Ordinal)
            && source[3..].Split('/') is [var current, var total]
            && int.TryParse(current, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && int.TryParse(total, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return (language == Japanese ? "構成 " : "Configuration ") + source[3..];
        }

        if (source.StartsWith("结构 ", StringComparison.Ordinal)
            && int.TryParse(source[3..].TrimEnd('*'), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return (language == Japanese ? "構成 " : "Configuration ") + source[3..];

        if (source.StartsWith("活动: ", StringComparison.Ordinal)
            && source[4..].Split('/') is [var active, var count]
            && int.TryParse(active, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return (language == Japanese ? "アクティブ: " : "Active: ") + source[4..];

        if (source.StartsWith("操作数 ", StringComparison.Ordinal) && source.EndsWith(" 属性", StringComparison.Ordinal)
            && int.TryParse(source[4..^3], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return language == Japanese ? $"オペランド {source[4..^3]} プロパティ" : $"Operand {source[4..^3]} Properties";

        if (TryTranslatePrefixedValue(source, language, "版本 ", "Version ", "バージョン ", out var prefixed)
            || TryTranslatePrefixedValue(source, language, "构建编号 ", "Build ", "ビルド ", out prefixed)
            || TryTranslatePrefixedValue(source, language, "未切换结构：", "Configuration not switched: ", "構成を切り替えられません：", out prefixed)
            || TryTranslatePrefixedValue(source, language, "波长 ", "Wavelength ", "波長 ", out prefixed)
            || TryTranslatePrefixedValue(source, language, "视场 ", "Field ", "視野 ", out prefixed)
            || TryTranslatePrefixedValue(source, language, "权重 ", "Weight ", "重み ", out prefixed))
        {
            return prefixed;
        }

        return source;
    }

    private static bool TryTranslatePrefixedValue(
        string source,
        string language,
        string chinesePrefix,
        string englishPrefix,
        string japanesePrefix,
        out string translated)
    {
        if (!source.StartsWith(chinesePrefix, StringComparison.Ordinal))
        {
            translated = source;
            return false;
        }

        var localizedPrefix = language == Japanese ? japanesePrefix : englishPrefix;
        translated = localizedPrefix + source[chinesePrefix.Length..];
        return true;
    }

    public static string Count(int count, string chineseNoun)
    {
        if (CurrentLanguage == Chinese)
        {
            return $"{count} 个{chineseNoun}";
        }

        var noun = Text(chineseNoun);
        if (CurrentLanguage == Japanese)
        {
            return $"{count} {noun}";
        }

        var plural = count == 1 ? noun : noun + "s";
        return $"{count} {plural}";
    }

    private static void OnControlLoaded(Control control, Avalonia.Interactivity.RoutedEventArgs args)
    {
        Track(control);
        LocalizeControl(control);
    }

    private static void OnWindowOpened(Window window, Avalonia.Interactivity.RoutedEventArgs args) => Attach(window);

    private static void OnWindowLayoutUpdated(object? sender, EventArgs args)
    {
        if (sender is Window window)
        {
            LocalizeTree(window);
        }
    }

    private static void LocalizeTree(Window window)
    {
        Track(window);
        LocalizeControl(window);
        // Dock presenters may host controls outside the window's logical descendants.
        // Snapshot before changing text, since a localized header may recreate its presenter.
        foreach (var control in window.GetLogicalDescendants().OfType<Control>()
            .Concat(window.GetVisualDescendants().OfType<Control>()).Distinct().ToArray())
        {
            Track(control);
            LocalizeControl(control);
        }
    }

    private static void Track(Control control)
    {
        if (States.TryGetValue(control, out _))
        {
            return;
        }

        States.Add(control, new ControlTranslationState());
        TrackedControls.Add(new WeakReference<Control>(control));
        control.PropertyChanged += OnControlPropertyChanged;
        control.AttachedToVisualTree += (_, _) =>
        {
            var state = States.GetOrCreateValue(control);
            state.IsAttached = true;
            state.OwnerThreadId = Environment.CurrentManagedThreadId;
        };
        control.DetachedFromVisualTree += (_, _) => States.GetOrCreateValue(control).IsAttached = false;
    }

    private static void OnControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (sender is not Control control || !IsLocalizableProperty(control, args.Property))
        {
            return;
        }

        LocalizeProperty(control, args.Property);
    }

    private static void LocalizeControl(Control control)
    {
        if (control is DataGrid grid) GridBindings.GetValue(grid, value => new(value)).Refresh();
        if (control is ComboBox) LocalizeProperty(control, ComboBox.PlaceholderTextProperty);
        if (control is TextBlock)
        {
            LocalizeProperty(control, TextBlock.TextProperty);
        }

        if (control is Window)
        {
            LocalizeProperty(control, Window.TitleProperty);
        }

        if (control is ContentControl)
        {
            LocalizeProperty(control, ContentControl.ContentProperty);
        }

        if (control is HeaderedContentControl)
        {
            LocalizeProperty(control, HeaderedContentControl.HeaderProperty);
        }

        if (control is HeaderedSelectingItemsControl)
        {
            LocalizeProperty(control, HeaderedSelectingItemsControl.HeaderProperty);
        }

        if (control is TextBox)
        {
            LocalizeProperty(control, TextBox.PlaceholderTextProperty);
        }

        LocalizeProperty(control, ToolTip.TipProperty);
        LocalizeProperty(control, AutomationProperties.NameProperty);
        LocalizeProperty(control, AutomationProperties.HelpTextProperty);
    }

    private static bool IsLocalizableProperty(Control control, AvaloniaProperty property) =>
        (control is TextBlock && property == TextBlock.TextProperty)
        || (control is ComboBox && property == ComboBox.PlaceholderTextProperty)
        || (control is Window && property == Window.TitleProperty)
        || (control is ContentControl && property == ContentControl.ContentProperty)
        || (control is HeaderedContentControl && property == HeaderedContentControl.HeaderProperty)
        || (control is HeaderedSelectingItemsControl && property == HeaderedSelectingItemsControl.HeaderProperty)
        || (control is TextBox && property == TextBox.PlaceholderTextProperty)
        || property == ToolTip.TipProperty
        || property == AutomationProperties.NameProperty
        || property == AutomationProperties.HelpTextProperty;

    private static void LocalizeProperty(Control control, AvaloniaProperty property)
    {
        var state = States.GetOrCreateValue(control);
        if (state.Applying || IsDataText(control, property) || control.GetValue(property) is not string current)
        {
            return;
        }

        if (!state.Properties.TryGetValue(property, out var propertyState))
        {
            propertyState = new PropertyTranslation { Source = current };
            state.Properties[property] = propertyState;
        }
        else if (!string.Equals(current, propertyState.LastApplied, StringComparison.Ordinal)
                 && !string.Equals(current, propertyState.Source, StringComparison.Ordinal))
        {
            // A status label or bound header has supplied a new canonical value.
            propertyState.Source = current;
        }

        var language = state.OutputLanguage ?? _currentLanguage;
        if (propertyState.Language == language && current == propertyState.LastApplied) return;
        var translated = Text(propertyState.Source, language);
        propertyState.Language = language;
        propertyState.LastApplied = translated;
        if (string.Equals(current, translated, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            state.Applying = true;
            control.SetCurrentValue(property, translated);
        }
        finally
        {
            state.Applying = false;
        }
    }

    private static IReadOnlyDictionary<string, Translation> BuildTexts()
    {
        var values = new Dictionary<string, Translation>(StringComparer.Ordinal);
        void Add(string source, string english, string japanese) =>
            values[source] = new Translation(english, japanese);

        Add("分析图配色", "Analysis colormap", "解析カラーマップ");
        Add("数值色图", "Scalar colormap", "数値カラーマップ");
        Add("用于二维伪彩色与三维曲面；保留灰度显示。", "For 2D false-color maps and 3D surfaces; grayscale modes are retained.", "2D 疑似カラーと 3D 曲面に適用。グレースケール表示は維持します。");
        Add("Viridis（紫—绿—黄）", "Viridis (purple–green–yellow)", "Viridis（紫・緑・黄）");
        Add("红蓝（蓝—白—红）", "Red/blue (blue–white–red)", "赤青（青・白・赤）");
        Add("Rainbow（Jet 彩虹）", "Rainbow (Jet)", "Rainbow（Jet）");
        Add("Inferno（黑—红—黄）", "Inferno (black–red–yellow)", "Inferno（黒・赤・黄）");
        Add("Gray（灰度）", "Gray (grayscale)", "Gray（グレースケール）");
        Add("全局配色", "Global colormap", "共通カラーマップ");
        Add("图像导出", "Image export", "画像の書き出し");
        Add("绘图版式", "Drawing aspect", "図面の縦横比");
        Add("自动（按绘图区）", "Automatic (drawing area)", "自動（描画領域に合わせる）");
        Add("自动按绘图区可用空间选择；仅调整版式，不重新计算数据。", "Automatically fits the available drawing area; changes layout without recalculating data.", "描画領域に合わせて自動選択。データを再計算せず配置だけを変更します。");
        Add("用于绘图、PNG 和报告；仅调整布局，不重新计算数据。", "Applies to drawings, PNG and reports; changes layout without recalculating data.", "図面・PNG・レポートに適用。データを再計算せず配置だけを変更します。");
        Add("分辨率预设", "Resolution preset", "解像度プリセット");
        Add("导出 DPI", "Export DPI", "書き出し DPI");
        Add("自定义 DPI", "Custom DPI", "カスタム DPI");
        Add("自定义尺寸", "Custom size", "カスタムサイズ");
        Add("2K（1440 高）", "2K (1440 high)", "2K（高さ 1440）");
        Add("4K（2160 高）", "4K (2160 high)", "4K（高さ 2160）");
        Add("像素高度", "Pixel height", "ピクセル高さ");
        Add("像素宽度", "Pixel width", "ピクセル幅");
        Add("原图比例", "Source aspect", "原図の比率");
        Add("锁定原图长宽比", "Lock source aspect ratio", "原図の縦横比を固定");
        Add("锁定时完整图框等比居中，不足处留白。", "When locked, center the complete frame at its original aspect ratio and pad the canvas.", "固定時は図枠全体の比率を維持して中央に配置し、余白を追加します。");
        Add("DPI 预设", "DPI preset", "DPI プリセット");
        Add("完整图框保留原比例，宽度自动计算。", "The complete frame keeps its aspect ratio; width is calculated automatically.", "図枠全体の縦横比を維持し、幅を自動計算します。");
        Add("DPI 用于打印尺寸，不改变所选像素数。", "DPI controls print size; the selected pixel count is unchanged.", "DPI は印刷サイズを指定し、選択したピクセル数は変わりません。");
        Add("选择输出 PNG 或 BMP 无损图片", "Choose a lossless PNG or BMP output image", "出力する可逆 PNG または BMP 画像を選択");
        Add("预设按像素高度分档，完整图框保留原比例。", "Presets specify pixel height; the complete frame keeps its aspect ratio.", "プリセットはピクセル高さです。図枠全体の縦横比を維持します。");

        Add("取消更新", "Cancel update", "更新をキャンセル");
        Add("发现新版本，点击“下载更新”开始 OTA。", "An update is available. Select Download update to continue.", "更新があります。「更新をダウンロード」を選択してください。");
        Add("正在校验并准备更新…", "Verifying and preparing the update…", "更新を検証して準備中…");
        Add("更新校验通过。安装前可选择保存或不保存当前修改；取消则不安装。", "Update verified. Choose whether to save your changes before installing, or cancel to keep working.", "更新を検証しました。インストール前に変更を保存するか破棄するかを選択できます。キャンセルすると作業を続けます。");
        Add("正在安装更新并重启…", "Installing the update and restarting…", "更新をインストールして再起動中…");
        Add("无法完成更新，请稍后重试或从发布页手动安装。", "The update could not be completed. Retry later or install from the releases page.", "更新できませんでした。後で再試行するか、リリースページからインストールしてください。");
        Add("点击“检查更新”获取 Mac 更新；下载完成后可安装并重启。", "Select Check for updates to get Mac updates, then download, install and restart.", "「更新を確認」から Mac の更新を取得し、ダウンロード後にインストールして再起動できます。");
        Add("正在校验并准备更新，请稍后再关闭软件。", "The update is being verified. Please wait before closing the application.", "更新を検証中です。完了後にアプリケーションを閉じてください。");

        Add("线框", "Wireframe", "ワイヤーフレーム");
        Add("显示镜片内部剖面", "Show lens cross sections", "レンズ内部の断面を表示");

        Add("选择二维图显示的结构", "Choose the configuration shown in the 2D view", "2D ビューに表示する構成を選択");
        Add("所有结构", "All configurations", "すべての構成");
        Add("结构 #", "Configuration #", "構成 #");
        Add("仅切换此二维图显示的结构，不改变活动结构。", "Changes this 2D view only; the active configuration stays unchanged.", "この 2D ビューのみ切り替え、アクティブ構成は変更しません。");
        Add("选择三维图显示的结构", "Choose the configuration shown in the 3D view", "3D ビューに表示する構成を選択");
        Add("仅切换此三维图显示的结构，不改变活动结构。", "Changes this 3D view only; the active configuration stays unchanged.", "この 3D ビューのみ切り替え、アクティブ構成は変更しません。");

        // Initial-structure presentation; numeric values and search identities are not localized.
        Add("自动初始结构", "Automatic Initial Structure", "初期構造の自動生成");
        Add("自动初始结构工作区", "Initial Structure Workspace", "初期構造ワークスペース");
        Add("实验记录", "Run records", "実行記録");
        Add("设计工具", "Design tools", "設計ツール");
        Add("从预设开始", "Start from a Preset", "プリセットから開始");
        Add("仅载入目标参数，不自动开始搜索。", "Loads target parameters only; search starts separately.", "目標パラメータのみ読み込み、探索は別途開始します。");
        Add("来源与适配说明", "Source and Adaptations", "出典と調整内容");
        Add("光学系统", "Optical System", "光学系");
        Add("结构规模", "Structure Limits", "構造の制約");
        Add("像质与验收", "Quality and Acceptance", "画質と合格基準");
        Add("几何与后焦", "Geometry and Back Focus", "形状とバックフォーカス");
        Add("玻璃与目录", "Glasses and Catalogs", "ガラスとカタログ");
        Add("口径与光阑", "Apertures and Stop", "口径と絞り");
        Add("搜索策略", "Search Strategy", "探索戦略");
        Add("运行预算", "Run Budget", "実行予算");
        Add("计算后端：共享 Core · C# CPU", "Backend: shared Core · C# CPU", "計算基盤：共有 Core · C# CPU");
        Add("AutoLens 参数", "AutoLens Settings", "AutoLens 設定");
        Add("GPU 瞄准光线", "GPU aimed rays", "GPU 照準光線");
        Add("GPU 追迹光线", "GPU traced rays", "GPU 追跡光線");
        Add("CPU 恢复光线", "CPU recovery rays", "CPU 復旧光線");
        Add("计算设备", "Compute Device", "計算デバイス");
        Add("硬件加速", "Hardware Acceleration", "ハードウェア アクセラレーション");
        Add("计算与绘图", "Compute and rendering", "計算と描画");
        Add("自动使用 GPU", "Use GPU automatically", "GPU を自動使用");
        Add("分析计算从下次运行起生效，窗口绘图在重启后生效。", "Applies to the next analysis run. Restart to apply the rendering change.", "次回の解析から適用します。描画への反映には再起動が必要です。");
        Add("设备检测", "Detected Device", "検出デバイス");
        Add("计算设备状态", "Compute Device Status", "計算デバイスの状態");
        Add("自动（优先 GPU）", "Automatic (Prefer GPU)", "自動（GPU 優先）");
        Add("正在检测 GPU…", "Detecting GPU…", "GPU を確認中…");
        Add("GPU 不可用，自动模式使用 CPU。", "GPU unavailable; automatic mode uses CPU.", "GPU が利用できないため、自動モードでは CPU を使用します。");
        Add("GPU 不可用，请选择自动或 CPU。", "GPU unavailable. Select Automatic or CPU.", "GPU が利用できません。自動または CPU を選択してください。");
        Add("起始形式与光阑位置", "Starting Form and Stop", "初期形態と絞り位置");
        Add("候选细化预算", "Refinement Budget", "候補の改良予算");
        Add("候选方案", "Candidates", "候補設計");
        Add("等待生成候选", "Waiting for Candidates", "候補の生成待ち");
        Add("完成左侧设置后，先预检查，再开始形式搜索。", "Set up the design, run a precheck, then start the form search.", "設計を設定し、事前確認してから形態探索を開始してください。");
        Add("在这里查看实际光线", "Actual Ray Layout", "実際の光線レイアウト");
        Add("选择候选方案查看结构；设置 A / B 可在同一比例下比较。", "Select a candidate to inspect its layout; set A / B to compare at one scale.", "候補を選択して構造を確認し、A / B を設定すると同じ縮尺で比較できます。");
        Add("请先启用固定后焦距。", "Enable fixed back focus first.", "先にバックフォーカスの固定を有効にしてください。");
        Add("智能初始结构实验室", "Initial Structure Laboratory", "初期構造ラボ");
        Add("定义系统与目标 → 正负形式搜索 → 比较候选 → 继续优化", "Define targets → Search forms → Compare candidates → Refine", "目標を設定 → 形態探索 → 候補を比較 → 改良");
        Add("预检查", "Precheck", "事前確認");
        Add("开始形式搜索", "Start Search", "探索を開始");
        Add("停止并保存", "Stop and Save", "停止して保存");
        Add("恢复上次", "Restore Last Run", "前回の実行を復元");
        Add("上次实验", "Last Run", "前回の実行");
        Add("继续运行", "Resume", "実行を再開");
        Add("打开记录", "Open Run", "記録を開く");
        Add("细化选中方案", "Refine Selected", "選択候補を改良");
        Add("导出结构", "Export Structure", "構造をエクスポート");
        Add("设为 A", "Set A", "A に設定");
        Add("设为 B", "Set B", "B に設定");
        Add("清除比较", "Clear Comparison", "比較をクリア");
        Add("目标", "Targets", "目標");
        Add("结构与光线", "Layout and Rays", "構造と光線");
        Add("目标对照", "Target Comparison", "目標との比較");
        Add("处方", "Prescription", "処方");
        Add("视场明细", "Field Details", "画角の詳細");
        Add("来源与差距", "Provenance and Gaps", "出典と未達項目");
        Add("搜索计划与过程", "Search Plan and History", "探索計画と履歴");
        Add("尚未生成方案。输入设计目标后开始。", "No candidates yet. Enter your design targets to begin.", "候補はまだありません。設計目標を入力して開始してください。");
        Add("尚未生成方案。", "No candidates yet.", "候補はまだありません。");
        Add("选择方案查看实际布局与光线。", "Select a candidate to view the actual layout and rays.", "候補を選択すると実際の構造と光線を表示します。");
        Add("A 为蓝色，B 为橙色；共用毫米比例。", "A is blue, B is orange; both share the same millimeter scale.", "A は青、B はオレンジで、同じミリメートル縮尺を使用します。");
        Add("预检查通过；搜索计划与过程页可查看形式覆盖范围。", "Precheck passed. See Search Plan and History for form coverage.", "事前確認に合格しました。形態の網羅範囲は探索計画と履歴で確認できます。");
        Add("波长与权重", "Wavelengths and Weights", "波長と重み");
        Add("实验名称", "Run Name", "実行名");
        Add("焦距 mm", "Focal Length / mm", "焦点距離 / mm");
        Add("最大半视场 °", "Half-Field / °", "最大半画角 / °");
        Add("入瞳直径 mm", "Pupil Diameter / mm", "入射瞳径 / mm");
        Add("孔径定义", "Aperture Input", "口径の入力");
        Add("移除", "Remove", "削除");
        Add("方案", "Candidate", "候補");
        Add("起始形式", "Start Form", "初期形態");
        Add("片数", "Elements", "枚数");
        Add("最差 RMS mm", "Worst RMS / mm", "最悪 RMS / mm");
        Add("最低通光", "Min. Transmission", "最低光線通過率");
        Add("搜索方式", "Search Mode", "探索モード");
        Add("局部优化算法", "Local Optimizer", "局所最適化手法");
        Add("QUICK · 筛选后择优优化", "QUICK · Screen then refine", "QUICK · 選別後に改良");
        Add("FULL · 逐形式完整优化", "FULL · Optimize every form", "FULL · 各形態を完全最適化");
        Add("原生信赖域（默认）", "Native Trust Region (Default)", "ネイティブ信頼領域（既定）");
        Add("AutoLens 启发式 · C# CPU 试验", "AutoLens Heuristic · C# CPU Experiment", "AutoLens ヒューリスティック · C# CPU 実験");
        Add("初始结构优化 · C# 自动求导", "Initial Structure Optimization · C# Automatic Differentiation", "初期構造最適化 · C# 自動微分");
        Add("原版脚本默认 · 5 mm F/1.8 全视场 90°", "Original script default · 5 mm F/1.8, 90° full field", "原版スクリプト既定 · 5 mm F/1.8、全画角 90°");
        Add("原版训练物距 20000 mm · 中心旋转对称定焦系统；半视场为光轴到边缘的角度。", "Original training object distance: 20000 mm. Centered rotational fixed-focus system; half-field is measured from axis to edge.", "原版の学習物体距離は 20000 mm。中心回転対称の単焦点系で、半画角は光軸から端までの角度です。");
        Add("使用前置独立实体光阑；镜片口径按原版周期修形更新。预算不足时保留训练状态。", "Uses a separate front stop and periodic aperture pruning. Training state is retained when the budget runs out.", "独立した前置絞りと周期的な口径修整を使用します。予算不足時は学習状態を保持します。");
        Add("按原版执行 0 到设定值（含末次）的更新；两阶段计划不随预算缩短，预算不足则保存进度。", "Updates run from zero through the configured final index. Budgets pause progress without shortening either phase.", "更新は 0 から設定した最終番号まで実行します。予算により各段階を短縮せず、進捗を保存します。");
        Add("随机弱曲率起点，固定输入光线求导，材料匹配后精修；全部光学计算使用共享 C# Core。", "Starts with random weak curvatures, differentiates fixed input rays and refines after material matching. Optical calculations use shared C# Core.", "ランダムな弱曲率から開始し、固定入力光線を微分して材料照合後に改良します。光学計算は共有 C# Core を使用します。");
        Add("原版默认流程和 README 目标分别保留来源；运行预算见当前参数，不代表设计已经达标。", "The script default and README targets retain separate sources. Current settings show the budget; loaded targets do not certify a design.", "原版の既定フローと README の目標は出典を区別します。予算は現在の設定を参照し、設計の達成を意味しません。");
        Add("正在准备原版随机起点…", "Preparing the original-protocol random start…", "原版フローのランダム初期形状を準備中…");
        Add("偶次非球面至 r¹²", "Even asphere through r¹²", "r¹² までの偶数次非球面");
        Add("偶次非球面至 r¹⁴", "Even asphere through r¹⁴", "r¹⁴ までの偶数次非球面");
        Add("偶次非球面至 r¹⁶", "Even asphere through r¹⁶", "r¹⁶ までの偶数次非球面");
        Add("偶次非球面至 r¹⁸", "Even asphere through r¹⁸", "r¹⁸ までの偶数次非球面");
        Add("最少片数", "Min. Elements", "最少枚数");
        Add("最多片数", "Max. Elements", "最多枚数");
        Add("最大总长 mm", "Max. Track / mm", "最大全長 / mm");
        Add("最差 RMS 上限 mm", "Worst RMS Limit / mm", "最悪 RMS 上限 / mm");
        Add("最大光斑半径 mm", "Max. Spot Radius / mm", "最大スポット半径 / mm");
        Add("焦距容差 %", "Focal Tolerance / %", "焦点距離許容差 / %");
        Add("F/# 容差 %", "F/# Tolerance / %", "F/# 許容差 / %");
        Add("最低通光 %", "Min. Transmission / %", "最低光線通過率 / %");
        Add("起始试验上限", "Max. Start Trials", "初期試行の上限");
        Add("保留方案数", "Retained Candidates", "候補の保持数");
        Add("评价次数上限", "Max. Evaluations", "評価回数の上限");
        Add("时间上限 min", "Time Limit / min", "時間制限 / min");
        Add("并行任务数", "Parallel Workers", "並列タスク数");
        Add("随机种子", "Random Seed", "乱数シード");
        Add("最小中心厚度 mm", "Min. Center / mm", "最小中心厚 / mm");
        Add("最小空气隙 mm", "Min. Air Gap / mm", "最小空気間隔 / mm");
        Add("最小后焦 mm", "Min. Back Focus / mm", "最小バックフォーカス / mm");
        Add("最小边厚 mm", "Min. Edge / mm", "最小縁厚 / mm");
        Add("固定后焦距", "Fixed Back Focus", "バックフォーカスを固定");
        Add("固定后焦 mm", "Fixed Back Focus / mm", "固定バックフォーカス / mm");
        Add("允许的目录玻璃（逗号分隔）", "Allowed Glasses (Comma-Separated)", "許可ガラス（コンマ区切り）");
        Add("起始玻璃", "Initial Glass", "初期ガラス");
        Add("优先玻璃目录（逗号分隔）", "Preferred Catalogs (Comma-Separated)", "優先カタログ（コンマ区切り）");
        Add("使用默认目录", "Use default catalogs", "既定のカタログを使用");
        Add("镜片直径随光线自动调整", "Size lens diameters from actual rays", "実際の光線に合わせてレンズ径を調整");
        Add("实体光阑（自动标定并瞄准）", "Physical stop (calibration and aiming)", "実体絞り（自動校正と光線照準）");
        Add("半口径裕量", "Semi-Diameter Margin", "半口径の余裕係数");
        Add("AutoLens 面型", "AutoLens Surface Profile", "AutoLens 面形状");
        Add("仅球面", "Spherical Only", "球面のみ");
        Add("偶次非球面至 r⁴", "Even Asphere through r⁴", "r⁴ までの偶数次非球面");
        Add("偶次非球面至 r⁶", "Even Asphere through r⁶", "r⁶ までの偶数次非球面");
        Add("偶次非球面至 r⁸", "Even Asphere through r⁸", "r⁸ までの偶数次非球面");
        Add("偶次非球面至 r¹⁰", "Even Asphere through r¹⁰", "r¹⁰ までの偶数次非球面");
        Add("AutoLens 连续材料优化后匹配允许玻璃", "Optimize continuous materials, then match allowed glasses", "連続材料を最適化し、許可ガラスに照合");
        Add("AutoLens 胶合间隔（从 1 编号）", "AutoLens Cemented Gaps (Starting at 1)", "AutoLens 接合間隔（1 から番号付け）");
        Add("如 1,2；为空时全部空气间隔", "e.g. 1,2; leave blank for all air gaps", "例：1,2。空欄ではすべて空気間隔");
        Add("AutoLens 初始优化步数上限", "AutoLens Initial Iteration Limit", "AutoLens 初期最適化ステップ上限");
        Add("AutoLens 目录玻璃精修步数上限", "AutoLens Catalog Refinement Limit", "AutoLens カタログガラス改良ステップ上限");
        Add("完整目标原生精修评价上限", "Native Full-Target Polish Limit", "全目標ネイティブ精修の評価上限");
        Add("起始半径 mm（0 = 10 倍目标焦距）", "Initial Radius / mm (0 = 10 × Target Focal Length)", "初期半径 / mm（0 = 目標焦点距離の10倍）");
        Add("起始厚度 mm（0 自动）", "Initial Thickness / mm (0 = Auto)", "初期厚さ / mm（0 = 自動）");
        Add("起始空气隙 mm（0 自动）", "Initial Air Gap / mm (0 = Auto)", "初期空気間隔 / mm（0 = 自動）");
        Add("起始形式 + / - / *（固定片数时）", "Start Form + / - / * (Fixed Element Count)", "初期形態 + / - / *（固定枚数の場合）");
        Add("如 +*-；空白搜索全部组合", "e.g. +*-; leave blank for all forms", "例：+*-。空欄では全組み合わせを探索");
        Add("起始光阑面（0 = 中间面）", "Initial Stop Surface (0 = Middle)", "初期絞り面（0 = 中央の面）");
        Add("继续探索其他光阑位置", "Explore other stop positions", "他の絞り位置も探索");
        Add("追加细化次数", "Additional Refinement Evaluations", "追加改良の評価回数");
        Add("新实验按均匀照明圆瞳的面积 RMS 评价像质，独立加密验收；边缘光线必须全部通过。", "New runs evaluate area RMS over a uniformly illuminated circular pupil, with independent dense acceptance sampling; all boundary rays must pass.", "新しい実行では均一照明の円形瞳の面積 RMS で画質を評価し、独立した高密度サンプルで判定します。境界光線はすべて通過する必要があります。");
        Add("镜片外径按真实光束包络增减；实体光阑的通光口径由系统入瞳标定，不随镜片裕量放大。", "Lens diameters follow the actual ray envelope. The physical stop is calibrated to the entrance pupil, not enlarged by the lens margin.", "レンズ外径は実際の光束包絡に合わせます。実体絞りは入射瞳で校正し、レンズ余裕係数では拡大しません。");
        Add("AutoLens 使用实体光阑和光线瞄准。", "AutoLens requires a physical stop and ray aiming.", "AutoLens は実体絞りと光線照準を使用します。");
        Add("评价和时间预算始终优先；自动分配两阶段步数，不代表每次都会完成上述步数。", "Evaluation and time budgets take priority. Phase limits are allocated automatically and are not guaranteed iteration counts.", "評価回数と時間予算を優先します。2段階のステップは自動配分され、指定回数の完了を保証しません。");
        Add("C# 自动求导：共享 Core 导数、渐进口径、真实玻璃匹配后精修。GPU 加速瞄准、正式追迹、批量梯度与密集物理验收；使用原采样和验收标准，未宣称与原版数值等效。", "C# automatic differentiation uses shared Core derivatives, progressive apertures and real-glass refinement. GPU accelerates aiming, formal tracing, batched gradients and dense physical validation with the original sampling and acceptance criteria. No upstream numerical-equivalence claim.", "C# 自動微分は共有 Core の導関数、段階的な口径、実在ガラス照合後の改良を使用します。GPU は照準、正式な追跡、勾配、密な物理判定を元のサンプリングと基準で並列計算します。原版との数値同等性は主張しません。");
        Add("旧算法记录仅供查看和导出；新实验统一使用 AutoLens。", "Legacy algorithm records are available for viewing and export; new runs use AutoLens.", "旧アルゴリズムの記録は表示と出力のみ可能です。新しい実行には AutoLens を使用します。");
        Add("枚举正负初始形式，再比较与优化候选。+ / - 指起始方向，优化中可改变。自动厚度与空气隙使用目标页中的最小值。", "Enumerate signed starting forms, then compare and refine candidates. + / - are starting directions and may change during optimization. Automatic thickness and air gaps use the Targets tab minima.", "正負の初期形態を列挙し、候補を比較・最適化します。+ / - は初期方向であり最適化中に変わる場合があります。自動厚さ・空気間隔には目標タブの最小値を使用します。");
        Add("追加细化使用选中方案的原目标和新预算；不改变原实验。", "Refinement uses the selected candidate's original targets and a new budget; the source run stays unchanged.", "追加改良では選択候補の元の目標と新予算を使用し、元の実行は変更しません。");

        // Official AutoLens targets remain explicitly distinguished from upstream solutions.
        Add("AutoLens 官方目标预设", "AutoLens Official Target Presets", "AutoLens 公式目標プリセット");
        Add("原生 C# 适配 · 非官方成功处方 · 每次上限 4000 次评价 / 1 分钟", "Native C# adaptation · Not an upstream solved prescription · Up to 4000 evaluations / 1 minute", "C# 実装 · 公式の完成処方ではありません · 4000 回評価 / 1 分が上限");
        Add("载入预设", "Load Preset", "プリセットを読み込む");
        Add("预设来源与适配说明", "Preset Source and Adaptations", "プリセットの出典と調整内容");
        Add("选择官方目标预设；载入不会自动开始搜索。", "Choose an official target; loading does not start a search.", "公式目標を選択してください。読み込みだけでは探索を開始しません。");
        Add("请先选择官方目标预设。", "Select an official target preset first.", "先に公式目標プリセットを選択してください。");
        Add("已载入目标预设；尚未运行，不代表设计达标。", "Target preset loaded; not run yet. Design acceptance is not implied.", "目標を読み込みました。まだ実行しておらず、設計合格を意味しません。");
        Add("原生 C# CPU 适配 · 非官方成功处方 · 每次上限 4000 次评价 / 1 分钟", "Native C# CPU adaptation · Not an official solution · Limit: 4000 evaluations / 1 minute per run", "C# CPU ネイティブ調整版 · 公式の成功処方ではありません · 各実行の上限：4000 評価 / 1 分");
        Add("无限远物方 · 中心旋转对称定焦系统；半视场为光轴到边缘的角度。", "Infinite conjugate · Centered rotationally symmetric fixed-focus system; half-field is the axis-to-edge angle.", "無限遠物体 · 中心回転対称の単焦点系。半画角は光軸から端までの角度です。");
        Add("官方目标 1 · 广角 4.55 mm F/2", "Official Target 1 · Wide-Angle 4.55 mm F/2", "公式目標 1 · 広角 4.55 mm F/2");
        Add("官方目标 2 · 全画幅 50 mm F/2", "Official Target 2 · Full-Frame 50 mm F/2", "公式目標 2 · フルサイズ 50 mm F/2");
        Add("官方目标 3 · 广角 20 随机种子", "Official Target 3 · Wide-Angle, 20 Seeds", "公式目標 3 · 広角、20 シード");
        Add("官方目标 4A · F/1.2 相机（适配）", "Official Target 4A · F/1.2 Camera (Adapted)", "公式目標 4A · F/1.2 カメラ（調整版）");
        Add("官方目标 4B · 120° 手机（适配）", "Official Target 4B · 120° Mobile (Adapted)", "公式目標 4B · 120° モバイル（調整版）");
        Add("官方目标：4.55 mm、F/2、全视场 80°。片数、几何、玻璃、波长、像质门槛与 CPU 预算为本地适配；不是官方处方或成功保证。", "Published target: 4.55 mm, F/2, 80° full field. Element count, geometry, glasses, wavelengths, quality gates and CPU budget are local choices, not an upstream prescription or success guarantee.", "公式目標：4.55 mm、F/2、全画角 80°。枚数、形状、ガラス、波長、画質基準、CPU 予算はローカル調整であり、公式処方や成功保証ではありません。");
        Add("采用官方正文的 F/2，不采用动画替代文字中的 F/3。43.3 mm 对角线按理想无畸变关系换算半视场；实际像面覆盖尚非独立验收项。其余约束为本地适配。", "Uses F/2 from the README body, not F/3 from the animation alt text. The 43.3 mm diagonal is converted to a half-field assuming ideal rectilinear imaging; actual image coverage is not independently certified. Other constraints are local adaptations.", "本文の F/2 を採用し、動画の代替テキストの F/3 は採用しません。対角 43.3 mm は理想的な無歪曲投影で半画角に換算し、実際の像面範囲は独立認証していません。他の制約はローカル調整です。");
        Add("使用与目标 1 相同的光学指标。官方未公布图中 20 个种子的编号；本地协议使用 1–20。载入只设置首个种子，完整批量验证由专用验收工具执行。", "Uses Target 1 optics. The 20 upstream seed ids are unpublished; this protocol uses 1–20. Loading selects the first seed only; the dedicated validation tool runs the complete batch.", "目標 1 と同じ光学仕様です。公式図の 20 シード番号は未公開のため、ローカルでは 1–20 を使用します。読み込みは最初のシードのみを設定し、全件検証は専用ツールで行います。");
        Add("官方仅明确相机 F/1.2；本地补充 50 mm 和 43.3 mm 对角线，其余约束为适配。官方极端规格图未公布八组完整处方，不能宣称逐幅复现。", "Only camera F/1.2 is explicitly published. This adaptation adds 50 mm and a 43.3 mm diagonal with local constraints. The eight ultra-example prescriptions are unpublished, so image-by-image reproduction is not claimed.", "公式に明記されたカメラ仕様は F/1.2 のみです。50 mm、対角 43.3 mm と制約はローカル補完です。極端仕様図の 8 処方は未公開のため、各図の再現とは称しません。");
        Add("官方仅明确手机全视场 120°；本地补充 4.55 mm、F/2 及几何材料约束。使用当前真实目录玻璃，而非假定已支持官方塑料材料或原始处方。", "Only the 120° full field is explicitly published for the mobile example. This adaptation adds 4.55 mm, F/2 and geometry/material constraints. It uses supported real catalog glasses, not assumed upstream plastics or prescriptions.", "公式に明記されたモバイル仕様は全画角 120° のみです。4.55 mm、F/2、形状・材料制約はローカル補完です。公式の樹脂や処方を仮定せず、対応する実在カタログガラスを使用します。");

        // Application shell and global commands.
        Add("文件", "File", "ファイル");
        Add("设置", "Settings", "設定");
        Add("视图", "View", "表示");
        Add("分析", "Analysis", "解析");
        Add("优化", "Optimize", "最適化");
        Add("公差", "Tolerance", "公差");
        Add("加工与图纸", "Manufacturing & Drawings", "製造と図面");
        Add("数据库", "Database", "データベース");
        Add("关闭光线文件", "Close ray file", "光線ファイルを閉じる");
        Add("{0} 个等高峰值", "{0} equal peaks", "同じピーク値が {0} 個");
        Add("零件设计", "Part Design", "部品設計");
        Add("零件设计(_P)", "Part Design(_P)", "部品設計(_P)");
        Add("打开光线文件", "Open ray file", "光線ファイルを開く");
        Add("载入光谱", "Load spectrum", "スペクトル読込");
        Add("文件夹位置", "Folder locations", "フォルダーの場所");
        Add("搜索文件夹名称或路径…", "Find a folder by name or path…", "フォルダー名またはパスで検索…");
        Add("没有匹配的文件夹。", "No matching folders.", "一致するフォルダーはありません。");
        Add("共 {0} 个文件夹", "Folders: {0}", "フォルダー数 {0}");
        Add("复制路径", "Copy path", "パスをコピー");
        Add("打开文件夹", "Open folder", "フォルダーを開く");
        Add("无法复制路径。", "Could not copy the path.", "パスをコピーできません。");
        Add("已复制“{0}”的路径。", "Copied the path for “{0}”.", "「{0}」のパスをコピーしました。");
        Add("无法打开“{0}”所在的文件夹。", "Could not open the folder for “{0}”.", "「{0}」のフォルダーを開けません。");
        Add("工程与光学资源", "Projects and optical resources", "プロジェクトと光学データ");
        Add("示例工程", "Examples", "サンプルプロジェクト");
        Add("程序与用户数据", "Application and user data", "アプリとユーザーデータ");
        Add("当前工程", "Current project", "現在のプロジェクト");
        Add("库存镜头目录", "Stock lens catalogs", "市販レンズカタログ");
        Add("本地镜头模型", "Local lens models", "ローカルレンズモデル");
        Add("用户玻璃库", "User glass catalogs", "ユーザーガラスカタログ");
        Add("光源库根目录", "Source library root", "光源ライブラリのルート");
        Add("顺序示例", "Sequential examples", "順次系のサンプル");
        Add("非序列示例", "Non-sequential examples", "非順次系のサンプル");
        Add("相机成像示例", "Camera examples", "カメラ結像のサンプル");
        Add("初始结构设计", "Initial design", "初期構成設計");
        Add("平面起始设计记录", "Flat-start runs", "平面初期設計の記録");
        Add("自主设计记录", "Autonomous design runs", "自動設計の記録");
        Add("程序目录", "Application folder", "プログラムフォルダー");
        Add("设置与工作区布局", "Settings and layouts", "設定とレイアウト");
        Add("用户设置", "User settings", "ユーザー設定");
        Add("工作区布局", "Workspace layouts", "作業領域のレイアウト");
        Add("工程自动恢复", "Project recovery", "プロジェクトの自動復元");
        Add("运行日志", "Runtime logs", "実行ログ");
        Add("更新缓存", "Update cache", "更新キャッシュ");
        Add("光源库", "Source library", "光源ライブラリ");
        Add("从光源库选择", "Choose from source library", "光源ライブラリから選択");
        Add("使用光线文件", "Use ray file", "光線ファイルを使用");
        Add("仅使用光线文件。光谱供预览，追迹仍按工程波长设置。", "Use rays only. The spectrum is a preview. Tracing keeps the project wavelength settings.", "光線のみ使用します。スペクトルはプレビュー用で、追跡にはプロジェクトの波長設定を使います。");
        Add("导入到库", "Import to library", "ライブラリに追加");
        Add("打开库目录", "Open library folder", "保存フォルダーを開く");
        Add("全部文件", "All files", "すべてのファイル");
        Add("光线文件", "Ray file", "光線ファイル");
        Add("光谱文件", "Spectrum file", "スペクトルファイル");
        Add("IES 配光", "IES photometry", "IES 配光");
        Add("IES 配光 · 文件预览（前 8192 个字符）", "IES photometry · First 8192 characters", "IES 配光 · 先頭 8192 文字");
        Add("搜索型号或文件名…", "Find model or file…", "型番・ファイル名で検索…");
        Add("光源库为空。请导入光线、光谱或 IES 文件。", "Import ray, spectrum or IES files to start your library.", "光線、スペクトル、IES ファイルを追加してください。");
        Add("没有匹配的文件。", "No matching files.", "一致するファイルがありません。");
        Add("正在读取光源文件…", "Reading source file…", "光源ファイルを読み込んでいます…");
        Add("含配套光谱", "Paired spectrum", "スペクトル付き");
        Add("配套光谱 · {0}", "Paired spectrum · {0}", "対応スペクトル · {0}");
        Add("{0} 个光谱采样点", "{0} spectral samples", "スペクトル {0} 点");
        Add("无法打开光源库目录。", "Could not open the source library folder.", "光源フォルダーを開けません。");
        Add("光源文件名或格式无效。", "Invalid source file name or format.", "光源ファイル名または形式が無効です。");
        Add("库中已有同名文件，请重命名后再导入。", "This name is in use. Rename the file before importing.", "同名のファイルがあります。名前を変更してください。");
        Add("SPCD 应包含 3 到 200 行递增波长 (μm) 和非负相对功率。", "SPCD requires 3–200 increasing wavelengths (μm) with non-negative relative powers.", "SPCD には昇順の波長 (μm) と非負の相対パワーを 3～200 行入力してください。");
        Add("还原光谱", "Restore spectrum", "スペクトルを復元");
        Add("光谱图", "Spectrum", "スペクトル");
        Add("色坐标 · CIE 1931 2°", "Chromaticity · CIE 1931 2°", "色度座標 · CIE 1931 2°");
        Add("光谱与色坐标", "Spectrum and chromaticity", "スペクトルと色度");
        Add("光线记录", "Ray records", "光線レコード");
        Add("光谱数据", "Spectral data", "スペクトルデータ");
        Add("相对功率 (%)", "Relative power (%)", "相対パワー (%)");
        Add("文件通量", "File flux", "ファイル光束");
        Add("外部文件", "External file", "外部ファイル");
        Add("无波长信息", "No wavelength information", "波長情報なし");
        Add("文件头标称波长", "Nominal wavelength from the file header", "ファイルヘッダーの公称波長");
        Add("工程指定波长", "Wavelength assigned in the project", "プロジェクトの指定波長");
        Add("光源光谱", "Source spectrum", "光源スペクトル");
        Add("场景波长与权重", "Scene wavelengths and weights", "シーンの波長と重み");
        Add("文件光源合计", "Combined file sources", "ファイル光源の合計");
        Add("按启用光源的阵列总功率加权", "Weighted by total array power of enabled sources", "有効な光源の配列全体のパワーで重み付け");
        Add("未提供光谱", "No spectrum provided", "スペクトルなし");
        Add("无可见光响应", "No visible response", "可視域に応答なし");
        Add("工程中没有文件光源。打开 DAT 文件即可查看光线记录。", "No file sources in this project. Open a DAT file to inspect its rays.", "このプロジェクトにはファイル光源がありません。DAT ファイルを開くと光線を確認できます。");
        Add("光谱文件应包含波长 (nm) 和非负相对功率两列，最多 4096 行。", "Use two columns of wavelength (nm) and nonnegative relative power, up to 4096 rows.", "波長 (nm) と非負の相対パワーを 2 列で最大 4096 行まで指定してください。");
        Add("光谱中至少需要一个正功率。", "At least one spectral weight must be positive.", "少なくとも 1 つの正の重みが必要です。");
        Add("{0} 条光线", "{0} rays", "光線数 {0}");
        Add("光谱预览 · {0}（未修改工程）", "Spectrum preview · {0} (project unchanged)", "スペクトルプレビュー · {0}（プロジェクトは未変更）");
        Add("可载入两列光谱文件（nm、相对功率）。", "Load a two-column spectrum (nm, relative power).", "2 列のスペクトル (nm、相対パワー) を読み込めます。");
        Add("峰值波长 {0} nm", "Peak wavelength {0} nm", "ピーク波長 {0} nm");
        Add("文件为空或超出读取限额。", "The file is empty or exceeds the size limit.", "ファイルが空か、読み取り上限を超えています。");
        Add("实验室", "Laboratory", "ラボ");
        Add("窗口", "Window", "ウィンドウ");
        Add("帮助", "Help", "ヘルプ");
        Add("语言", "Language", "言語");
        Add("选择界面语言", "Choose interface language", "表示言語を選択");
        Add("工作模式", "Workspace Mode", "作業モード");
        Add("系统", "System", "システム");
        Add("显示", "Display", "表示");
        Add("系统布局", "System Layout", "システムレイアウト");
        Add("非序列布局", "Non-Sequential Layout", "ノンシーケンシャルレイアウト");
        Add("手动调整", "Manual Adjustment", "手動調整");
        Add("自动优化", "Automatic Optimization", "自動最適化");
        Add("搜索算法", "Search Algorithms", "探索アルゴリズム");
        Add("公差分析", "Tolerance Analysis", "公差解析");
        Add("公差数据验证失败", "Tolerance validation failed", "公差データの検証に失敗しました");
        Add("公差分析失败", "Tolerance analysis failed", "公差解析に失敗しました");
        Add("载入公差数据失败", "Could not load tolerances", "公差データを読み込めませんでした");
        Add("灵敏度多项式拟合", "Sensitivity polynomial", "感度の多項式近似");
        Add("多项式拟合", "Polynomial fit", "多項式近似");
        Add("三项（二次，4 点）", "3 terms (quadratic, 4 points)", "3 項（2 次、4 点）");
        Add("五项（四次，6 点）", "5 terms (quartic, 6 points)", "5 項（4 次、6 点）");
        Add("仅运行 Monte Carlo 时不拟合灵敏度。", "Fitting is disabled for Monte Carlo only.", "モンテカルロのみの場合は近似できません。");
        Add("扰动 Δ", "Perturbation Δ", "摂動 Δ");
        Add("实算评价值", "Computed", "計算値");
        Add("拟合评价值", "Fitted", "近似値");
        Add("实算 − 拟合", "Residual", "残差");
        Add("公差上下限相同，无法拟合。", "Equal limits prevent fitting.", "上下限が同じため近似できません。");
        Add("采样值或拟合系数无效，无法拟合。", "Invalid samples or coefficients prevent fitting.", "サンプル値または係数が無効なため近似できません。");
        Add("公差数据可视化", "Tolerance Visualization", "公差データ可視化");
        Add("制造准备", "Manufacturing Preparation", "製造準備");
        Add("光学制图", "Optical Drawings", "光学製図");
        Add("制图标准", "Drawing Standard", "図面規格");
        Add("老国标材料等级", "Legacy GB Material Grades", "旧中国規格の材料等級");
        Add("老国标零件要求", "Legacy GB Part Requirements", "旧中国規格の部品要件");
        Add("老国标表面粗糙度", "Legacy GB Surface Roughness", "旧中国規格の表面粗さ");
        Add("材料等级依据", "Material Grade Standard", "材料等級の規格");
        Add("χ 定心基准", "χ Centering Datum", "χ センタリング基準");
        Add("光学面 Ra", "Optical Surface Ra", "光学面 Ra");
        Add("其余表面 Ra", "Other Surface Ra", "その他の面 Ra");
        Add("光学面取样长度", "Optical Sampling Length", "光学面の基準長さ");
        Add("其余面取样长度", "Other Sampling Length", "その他の面の基準長さ");
        Add("补充 Rq", "Additional Rq", "補足 Rq");
        Add("检验波长 λ", "Test Wavelength λ", "検査波長 λ");
        Add("面型定义引用", "Surface Definition Reference", "面形状定義の参照");
        Add("补充技术要求", "Additional Requirements", "追加技術要件");
        Add("使用共用公差", "Use Shared Tolerance", "共通公差を使用");
        Add("Δn[d] 等级", "Δn[d] Grade", "Δn[d] 等級");
        Add("Δν[d] 等级", "Δν[d] Grade", "Δν[d] 等級");
        Add("光学均匀性", "Optical Homogeneity", "光学的均質性");
        Add("光吸收系数", "Absorption Coefficient", "吸収係数");
        Add("应力双折射等级", "Stress Birefringence Grade", "応力複屈折等級");
        Add("条纹度", "Striae Grade", "脈理等級");
        Add("气泡度", "Bubble Grade", "泡等級");
        Add("N 光圈数", "N Fringe Count", "N 干渉縞数");
        Add("ΔN 光圈数", "ΔN Fringe Count", "ΔN 干渉縞数");
        Add("ΔR 光学样板", "ΔR Test Plate", "ΔR 検査原器");
        Add("B 表面疵病", "B Surface Imperfections", "B 表面欠陥");
        Add("GB/T 13323—1991（老国标）", "GB/T 13323—1991 (Legacy)", "GB/T 13323—1991（旧中国規格）");
        Add("光学材料", "Optical Materials", "光学材料");
        Add("镜头设计", "Lens Design", "レンズ設計");
        Add("结构生成", "Structure Generation", "構成生成");
        Add("镀膜设计", "Coating Design", "コーティング設計");
        Add("装调计算", "Alignment Calculation", "組立調整計算");
        Add("页面窗口布局", "Page Window Layout", "ページウィンドウ配置");
        Add("窗口布局", "Window Layout", "ウィンドウ配置");
        Add("成像系统", "Imaging Systems", "撮像システム");
        // Shared presentation for the coating, alignment and camera laboratories.
        Add("计算表面共轭 → 选择找像位置 → 检查返回叉丝像", "Calculate conjugates → Select a position → Inspect the returned reticle", "共役を計算 → 位置を選択 → 戻りレチクル像を確認");
        Add("设置输入与曝光 → 检查成像阶段 → 比较 A/B 结果", "Set input and exposure → Inspect imaging stages → Compare A/B results", "入力と露光を設定 → 撮像段階を確認 → A/B 結果を比較");
        Add("定义指标与材料 → 编辑膜层 → 检查光谱与验收结果", "Define targets and materials → Edit layers → Review spectra and acceptance", "目標と材料を設定 → 膜層を編集 → スペクトルと合否を確認");
        Add("测量设置", "Measurement Setup", "測定設定");
        Add("测量头参数", "Measurement Head", "測定ヘッド");
        Add("叉丝与探测面", "Reticle and Detector", "レチクルと検出面");
        Add("坐标与模拟说明", "Coordinates and Simulation Notes", "座標とシミュレーションの説明");
        Add("观察方向", "Viewing Direction", "観察方向");
        Add("表面共轭位置", "Surface Conjugate Positions", "面の共役位置");
        Add("位置排序", "Sort by position", "位置順");
        Add("计算共轭", "Calculate conjugates", "共役を計算");
        Add("更新图像", "Update image", "画像を更新");
        Add("暂无共轭结果", "No conjugate results", "共役結果はありません");
        Add("尚无叉丝图像", "No reticle image", "レチクル像はありません");
        Add("计算共轭位置后，选择顶点像或球心像。", "Calculate conjugates, then select a vertex or center image.", "共役位置を計算し、頂点像または曲率中心像を選択してください。");
        Add("图像信息", "Image details", "画像情報");
        Add("阶段总览", "Stage overview", "全段階");
        Add("结果指标", "Result metrics", "結果指標");
        Add("对照信息", "Comparison details", "比較情報");
        Add("响应与噪声", "Response and noise", "応答とノイズ");
        Add("固定 A", "Pin A", "Aに固定");
        Add("输入说明", "Input details", "入力説明");
        Add("适合窗口", "Fit to window", "ウィンドウに合わせる");
        Add("并排对照", "Side by side", "並べて比較");
        Add("返回叉丝像", "Returned Reticle Image", "戻りレチクル像");
        Add("探测面物理尺寸 · 固定毫米刻度", "Physical detector dimensions · Fixed millimeter scale", "検出面の実寸 · 固定ミリメートル目盛");
        Add("设计目标", "Design Targets", "設計目標");
        Add("介质与膜料", "Media and Coating Materials", "媒質と膜材料");
        Add("膜层处方", "Layer Prescription", "膜層処方");
        Add("镀膜示例", "Coating Examples", "コーティング例");
        Add("选择镀膜示例", "Choose a coating example", "コーティング例を選択");
        Add("膜系编辑器", "Coating Editor", "膜系エディター");
        Add("光学评价", "Optical Evaluation", "光学評価");
        Add("浮动当前面板", "Float Current Panel", "現在のパネルをフロート");
        Add("停靠全部面板", "Dock All Panels", "すべてのパネルをドッキング");
        Add("左右布局", "Side by Side", "左右に配置");
        Add("上下布局", "Stack Vertically", "上下に配置");
        Add("标签布局", "Tabbed Layout", "タブ表示");
        Add("保存布局", "Save Layout", "レイアウトを保存");
        Add("恢复布局", "Restore Layout", "レイアウトを復元");
        Add("重置布局", "Reset Layout", "レイアウトをリセット");
        Add("平均", "Average", "平均");
        Add("平均 = (s + p) / 2；不是波段平均", "Average = (s + p) / 2; not a wavelength-band average", "平均 = (s + p) / 2。波長帯域の平均ではありません");
        Add("s 偏振 · 虚线", "s polarization · dashed", "s 偏光 · 破線");
        Add("p 偏振 · 点线", "p polarization · dotted", "p 偏光 · 点線");
        Add("实算采样", "Computed sample", "実計算サンプル");
        Add("验收偏振", "Acceptance polarization", "合否判定の偏光");
        Add("正在计算平均 / s / p 显示光谱…", "Computing Average / s / p display spectra…", "平均 / s / p の表示スペクトルを計算中…");
        Add("OD 只显示透射曲线，R/A 选择会保留。", "OD shows transmission only; R/A selections are retained.", "OD は透過曲線のみ表示し、R/A の選択は保持します。");
        Add("显示原设计目标，不改变验收偏振", "Show original design targets without changing acceptance polarization", "元の目標を表示し、合否判定の偏光は変更しません");
        Add("编辑设计目标", "Edit Design Targets", "設計目標を編集");
        Add("光谱图设置", "Spectrum Plot Settings", "スペクトル図の設定");
        Add("光谱显示范围、网格与纵轴设置", "Spectrum display range, grid and vertical-axis settings", "表示範囲、グリッド、縦軸の設定");
        Add("保存光谱 PNG", "Save Spectrum PNG", "スペクトルを PNG 保存");
        Add("刷新光谱", "Refresh Spectrum", "スペクトルを更新");
        Add("重置光谱视图", "Reset Spectrum View", "スペクトル表示をリセット");
        Add("图表设置", "Plot Settings", "グラフ設定");
        Add("另存为默认", "Save as Default", "既定値として保存");
        Add("适应窗口", "Fit to Window", "ウィンドウに合わせる");
        Add("原始大小（100%）", "Actual Size (100%)", "実際のサイズ（100%）");
        Add("图纸显示比例", "Drawing Display Scale", "図面の表示倍率");
        Add("仅调整屏幕显示比例，原图、数据和导出尺寸保持不变", "Display scale only; original drawings, data and export dimensions stay unchanged", "画面上の倍率のみ変更し、元の図面・データ・出力サイズは保持します");
        Add("当前已是出厂评估设置", "Factory evaluation settings are already active", "工場出荷時の評価設定です");
        Add("恢复出厂评估设置", "Restore factory evaluation settings", "工場出荷時の評価設定に戻す");
        Add("恢复默认", "Restore Defaults", "既定値に戻す");
        Add("入射角", "Incidence Angle", "入射角");
        Add("步长", "Step", "ステップ");
        Add("GRADIUM 坯料", "GRADIUM stock", "GRADIUM 素材");
        Add("GRADIUM 轴向偏移 (mm)", "GRADIUM axial offset (mm)", "GRADIUM 軸方向オフセット (mm)");
        Add("梯度积分步长 (mm)", "GRIN integration step (mm)", "GRIN 積分刻み (mm)");
        Add("轴上折射率 N0", "On-axis refractive index N0", "軸上屈折率 N0");
        Add("径向二次项 A (mm⁻²)", "Quadratic radial term A (mm⁻²)", "半径方向の二次係数 A (mm⁻²)");
        Add("径向一次项 B (mm⁻¹)", "Linear radial term B (mm⁻¹)", "半径方向の一次係数 B (mm⁻¹)");
        Add("折射率 X 周期 (mm)", "X index period (mm)", "屈折率の X 周期 (mm)");
        Add("折射率 Y 周期 (mm)", "Y index period (mm)", "屈折率の Y 周期 (mm)");
        Add("自动", "Automatic", "自動");
        Add("网格", "Grid", "グリッド");
        Add("复制全部", "Copy All", "すべてコピー");
        Add("行", "rows", "行");
        Add("请先计算评估光谱", "Calculate the evaluation spectrum first", "先に評価スペクトルを計算してください");
        Add("导出当前选择列的全部实算采样，保留完整精度", "Export all computed samples of the selected columns at full precision", "選択した列の全計算サンプルを完全な精度で出力します");
        Add("波长下限 (nm)", "Minimum Wavelength (nm)", "波長下限 (nm)");
        Add("波长上限 (nm)", "Maximum Wavelength (nm)", "波長上限 (nm)");
        Add("纵轴下限", "Y Minimum", "縦軸下限");
        Add("纵轴上限", "Y Maximum", "縦軸上限");
        Add("仅调整显示范围；扩展波段请编辑设计目标并复验。", "Display range only; edit design targets and recalculate to extend the spectral band.", "表示範囲のみ変更します。波長帯域の拡張は設計目標を編集して再計算してください。");
        Add("入射侧 → 基板", "Incident side → Substrate", "入射側 → 基板");
        Add("镀膜设置", "Coating Settings", "コーティング設定");
        Add("镀膜设计结果", "Coating Design Results", "コーティング設計結果");
        Add("堆栈几何", "Stack Geometry", "積層構成");
        Add("堆栈几何分析", "Stack Geometry Analysis", "積層構成解析");
        Add("堆栈几何 · 分析", "Stack Geometry · Analysis", "積層構成 · 解析");
        Add("堆栈几何 · 竖直剖面", "Stack Geometry · Vertical Section", "積層構成 · 縦断面");
        Add("竖直剖面 · 从入射侧到出射侧", "Vertical Section · Incident to Exit Medium", "縦断面 · 入射側から出射側へ");
        Add("介质与基板设置", "Media and Substrate Settings", "媒質と基板の設定");
        Add("膜层数据", "Layer Data", "膜層データ");
        Add("膜层 · 入射侧起编号", "Layers · Numbered from Incident Side", "膜層 · 入射側からの番号");
        Add("入射方向", "Incident Direction", "入射方向");
        Add("膜层总厚度", "Total Film Thickness", "膜の総厚");
        Add("未镀膜基板", "Uncoated Substrate", "未コーティング基板");
        Add("裸背面", "Bare Rear Surface", "裸の裏面");
        Add("完整膜层见“膜层数据”", "See Layer Data for All Layers", "全膜層は「膜層データ」を参照");
        Add("膜层放大、基板压缩示意；颜色仅用于区分材料。完整膜层见“膜层数据”。", "Films Enlarged and Substrate Compressed; Colors Identify Materials. See Layer Data for All Layers.", "膜層を拡大・基板を圧縮した模式図。色は材料の識別用です。全層は「膜層データ」を参照。");
        Add("出射介质", "Exit Medium", "出射媒質");
        Add("基板厚度 (mm)", "Substrate Thickness (mm)", "基板厚さ (mm)");
        Add("参考波长 (nm)", "Reference Wavelength (nm)", "基準波長 (nm)");
        Add("物理厚度 (nm)", "Physical Thickness (nm)", "物理膜厚 (nm)");
        Add("光学厚度 (nm)", "Optical Thickness (nm)", "光学膜厚 (nm)");
        Add("启用双面设计", "Enable Two-Sided Design", "両面設計を有効化");
        Add("对称双面（背面 = 正面）", "Symmetric Faces (Back = Front)", "対称両面（裏面 = 表面）");
        Add("正面膜系", "Front Coating", "表面膜系");
        Add("背面膜系", "Back Coating", "裏面膜系");
        Add("正面", "Front", "表面");
        Add("背面", "Back", "裏面");
        Add("两面", "Both Faces", "両面");
        Add("整片", "Whole Plate", "全体");
        Add("优化表面", "Optimize Surface", "最適化面");
        Add("评价对象", "Evaluation Object", "評価対象");
        Add("旧单面验收：正面；整片显示设置不改变原验收对象。", "Legacy Acceptance: Front; Whole-Plate Display Does Not Change Acceptance.", "従来の合否判定：表面。全体表示は合否判定対象を変更しません。");
        Add("反转层序", "Reverse Selected Layers", "選択層を反転");
        Add("固定所选", "Fix Selected", "選択層を固定");
        Add("释放所选", "Vary Selected", "選択層を可変にする");
        Add("设定所选厚度", "Set Selected Thickness", "選択層の膜厚を設定");
        Add("所选厚度乘倍数", "Scale Selected Thickness", "選択層の膜厚を倍率変更");
        Add("深色底纹：材料域外延用（非实测）", "Darker Shading: Material Data Extended Beyond Its Range (Not Measured)", "濃い背景：材料データ範囲外の延長（実測値ではありません）");
        Add("计入基板与背面（非相干）", "Include Substrate and Rear Surface (Incoherent)", "基板と裏面を含む（非干渉）");
        Add("前面单独评价", "Front Surface Only", "前面のみ評価");
        Add("整块基板评价：含吸收、裸背面及多次反射；设计验收仍为前表面", "Whole Plate: Absorption, Bare Rear Surface and Multiple Reflections; Design Acceptance Uses the Front Surface", "基板全体：吸収・裸裏面・多重反射を含む。設計合否は前面で判定");
        Add("参考示例 · 指标为本地比较目标", "Reference Example · Targets Are Local Comparison Settings", "参考例 · 目標はローカルの比較設定");
        Add("完成", "Done", "完了");
        Add("设计选项", "Design Options", "設計オプション");
        Add("优化选项", "Optimization Options", "最適化オプション");
        Add("设计目标设置", "Design Targets…", "設計目標…");
        Add("介质与膜料设置", "Media and Materials…", "媒質と膜材料…");
        Add("优化设置", "Optimization Settings…", "最適化設定…");
        Add("公差设置", "Tolerance Settings…", "公差設定…");
        Add("优化与采样", "Optimization and Sampling", "最適化とサンプリング");
        Add("减反膜", "Antireflection", "反射防止膜");
        Add("高反膜", "High Reflector", "高反射膜");
        Add("窄带滤光片", "Narrowband Filter", "狭帯域フィルター");
        Add("宽带减反膜（4 层 Ta₂O₅/SiO₂/MgF₂）", "Broadband AR (4-layer Ta₂O₅/SiO₂/MgF₂)", "広帯域反射防止膜（4層 Ta₂O₅/SiO₂/MgF₂）");
        Add("边缘滤光片（四分之一波堆栈）", "Edge Filter QW Stack", "エッジフィルター（1/4波長積層）");
        Add("高反膜（TiO₂/SiO₂，15 层）", "High Reflector QW Stack (TiO₂/SiO₂, 15 layers)", "高反射膜（TiO₂/SiO₂、15層）");
        Add("金属反射镜（Ag）", "Metal Mirror (Ag)", "金属ミラー（Ag）");
        Add("单层减反膜（MgF₂）", "Single-layer AR (MgF₂)", "単層反射防止膜（MgF₂）");
        Add("参考示例 · 前面单独评价；指标为本地比较目标", "Reference example · Front surface only; targets are local comparison settings", "参考例 · 前面のみ評価、目標はローカルの比較設定です");
        Add("入射侧 → 基板 · 双击膜厚编辑", "Incident side → Substrate · Double-click thickness to edit", "入射側 → 基板 · 膜厚をダブルクリックして編集");
        Add("参与膜厚优化", "Optimize layer thickness", "膜厚最適化に含める");
        Add("勾选：优化膜厚；取消：固定膜厚", "Checked: optimize thickness; unchecked: keep thickness fixed", "オン：膜厚を最適化、オフ：膜厚を固定");
        Add("光谱与候选", "Spectra and Candidates", "スペクトルと候補");
        Add("指标与公差", "Metrics and Tolerances", "指標と公差");
        Add("实验材料管理", "Experiment Materials", "実験材料の管理");
        Add("运行仿真后显示图像", "Run the simulation to display an image", "シミュレーション実行後に画像を表示");
        Add("光学装调 · 实验室", "Optical Alignment · Laboratory", "光学組立調整 · ラボ");
        Add("相机成像仿真", "Camera Imaging Simulation", "カメラ撮像シミュレーション");
        Add("相机成像仿真（实验室）", "Camera Imaging Simulation (Laboratory)", "カメラ撮像シミュレーション（実験室）");
        Add("相机成像仿真 · 实验室", "Camera Imaging Simulation · Laboratory", "カメラ撮像シミュレーション · 実験室");
        Add("运行仿真", "Run Simulation", "シミュレーションを実行");
        Add("固定为 A 对照", "Pin as Reference A", "比較 A として固定");
        Add("导出对照包", "Export Comparison", "比較データを出力");
        Add("成像阶段", "Imaging Stages", "撮像段階");
        Add("A/B 对照", "A/B Comparison", "A/B 比較");
        Add("光谱响应", "Spectral Response", "分光応答");
        Add("光谱模型", "Spectral Model", "スペクトルモデル");
        Add("三波段模型", "Three-Band Model", "3 波長モデル");
        Add("连续光谱积分", "Continuous Spectrum Integration", "連続スペクトル積分");
        Add("光源与场景光谱", "Illuminant and Scene Spectra", "光源とシーンのスペクトル");
        Add("光源与反射率", "Illuminant and Reflectance", "光源と反射率");
        Add("材质反射率分区", "Material Reflectance Regions", "材質反射率の領域");
        Add("场景反射率", "Scene Reflectance", "シーンの反射率");
        Add("单材质曲线", "Uniform Material Curve", "単一材質曲線");
        Add("材质标签分区", "Material Label Map", "材質ラベルマップ");
        Add("导入材质分区", "Import Material Map", "材質領域を読み込む");
        Add("三材质样例", "Three-Material Example", "3 材質のサンプル");
        Add("保存材质场景", "Save Material Scene", "材質シーンを保存");
        Add("移除材质分区", "Remove Material Map", "材質領域を解除");
        Add("指定材质", "Select Material", "材質を選択");
        Add("指定反射率 CSV", "Assign Reflectance CSV", "反射率 CSV を指定");
        Add("导入光源光谱", "Import Illuminant Spectrum", "光源スペクトルを読み込む");
        Add("导入场景反射率", "Import Scene Reflectance", "シーンの反射率を読み込む");
        Add("传感器文件与响应", "Sensor Files and Response", "センサーファイルと応答");
        Add("导入传感器", "Import Sensor", "センサーを読み込む");
        Add("保存参数/模板", "Save Parameters / Template", "パラメータ／テンプレートを保存");
        Add("导入 QE 曲线", "Import QE Curve", "QE 曲線を読み込む");
        Add("移除响应曲线", "Remove Response Curve", "応答曲線を解除");
        Add("参考与实现范围", "References and Scope", "参照と実装範囲");
        Add("页面", "Pages", "ページ");
        Add("布局", "Layout", "レイアウト");
        Add("支持", "Support", "サポート");
        Add("编辑", "Edit", "編集");
        Add("交换与示例", "Exchange & Samples", "交換とサンプル");

        Add("新建", "New", "新規");
        Add("打开", "Open", "開く");
        Add("保存", "Save", "保存");
        Add("导入", "Import", "インポート");
        Add("导出", "Export", "エクスポート");
        Add("示例", "Samples", "サンプル");
        Add("无焦系统", "Afocal", "アフォーカル系");
        Add("双折射棱镜", "Birefringent prisms", "複屈折プリズム");
        Add("衍射元件", "Diffractive components", "回折素子");
        Add("梯度折射率系统", "GRINs", "屈折率分布系");
        Add("光学互连", "Interconnects", "光インターコネクト");
        Add("制造", "Manufacturing", "製造");
        Add("其他系统", "Miscellaneous", "その他の光学系");
        Add("物镜", "Objectives", "対物レンズ");
        Add("光学检测", "Optical testing", "光学検査");
        Add("望远镜", "Telescopes", "望遠鏡");
        Add("倾斜系统与棱镜", "Tilted systems & prisms", "傾斜光学系とプリズム");
        Add("变焦与扫描", "Zoom systems", "ズーム・走査系");
        Add("撤销", "Undo", "元に戻す");
        Add("重做", "Redo", "やり直す");
        Add("当前没有可撤销的操作", "There is nothing to undo", "元に戻せる操作はありません");
        Add("当前没有可重做的操作", "There is nothing to redo", "やり直せる操作はありません");
        Add("非序列模式", "Non-Sequential Mode", "ノンシーケンシャルモード");
        Add("顺序模式", "Sequential Mode", "シーケンシャルモード");
        Add("当前工作模式", "Current workbench mode", "現在の作業モード");
        Add("仅在顺序模式下可用", "Available in sequential mode only", "シーケンシャルモードでのみ使用できます");
        Add("非序列", "Non-Sequential", "ノンシーケンシャル");
        Add("对象", "Objects", "オブジェクト");
        Add("对象数据", "Object Data", "オブジェクトデータ");
        Add("文档", "Documents", "ドキュメント");
        Add("工作区", "Workspace", "ワークスペース");
        Add("停靠到左侧", "Dock Left", "左側にドッキング");
        Add("停靠到右侧", "Dock Right", "右側にドッキング");
        Add("停靠到上方", "Dock Above", "上側にドッキング");
        Add("停靠到下方", "Dock Below", "下側にドッキング");
        Add("合并为标签页", "Merge as Tabs", "タブとしてまとめる");
        Add("系统选项", "System Options", "システムオプション");
        Add("镜头数据", "Lens Data", "レンズデータ");
        Add("多配置", "Multi-Configuration", "マルチコンフィグ");
        Add("格式与字体", "Format & Font", "書式とフォント");
        Add("2D视图", "2D View", "2Dビュー");
        Add("3D视图", "3D View", "3Dビュー");
        Add("实体模型", "Solid Model", "ソリッドモデル");
        Add("快速聚焦", "Quick Focus", "クイックフォーカス");
        Add("快速调整", "Quick Adjust", "クイック調整");
        Add("滑块", "Slider", "スライダー");
        Add("可视化优化器", "Visual Optimizer", "ビジュアル最適化");
        Add("评价函数编辑器", "Merit Function Editor", "メリット関数エディター");
        Add("优化向导", "Optimization Wizard", "最適化ウィザード");
        Add("执行优化", "Run Optimization", "最適化を実行");
        Add("移除所有变量", "Remove All Variables", "すべての変数を削除");
        Add("设全部半径变量", "Set All Radius Variables", "全半径を変数に設定");
        Add("设全部厚度变量", "Set All Thickness Variables", "全厚さを変数に設定");
        Add("随机扰动搜索", "Random Perturbation Search", "ランダム摂動探索");
        Add("玻璃替换模板", "Glass Replacement Template", "ガラス置換テンプレート");
        Add("公差数据编辑器", "Tolerance Data Editor", "公差データエディター");
        Add("检测波长 (µm)", "Test wavelength (µm)", "検査波長 (µm)");
        Add("未映射（见备注）", "Unmapped (see comment)", "未対応（コメント参照）");
        Add("已导入 {0} 行公差数据，未映射并停用 {1} 行。", "Imported {0} tolerance rows. {1} unmapped rows disabled.", "公差データ {0} 行を読み込み、未対応の {1} 行を無効にしました。");
        Add("导入的公差控制行、厚度调整面或单面元件公差需要版本 11 公差文件。", "Imported controls, adjustment surfaces and single-surface element tolerances require tolerance file version 11.", "公差制御行、厚さ調整面、単一面の要素公差にはバージョン 11 の公差ファイルが必要です。");
        Add("公差数据查看器", "Tolerance Data Viewer", "公差データビューアー");
        Add("直方图", "Histogram", "ヒストグラム");
        Add("良率", "Yield", "歩留まり");
        Add("公差报告", "Tolerance Report", "公差レポート");
        Add("可加工性评估", "Manufacturability Assessment", "製造性評価");
        Add("材料库", "Material Library", "材料ライブラリ");
        Add("材料分析", "Material Analysis", "材料解析");
        Add("色散图", "Dispersion Diagram", "分散図");
        Add("玻璃图", "Glass Map", "ガラスマップ");
        Add("无热化玻璃图", "Athermal Glass Map", "アサーマルガラスマップ");
        Add("透过率", "Transmittance", "透過率");
        Add("方向（0..3）", "Orientation (0..3)", "方向（0..3）");
        Add("方向（0..4）", "Orientation (0..4)", "方向（0..4）");
        Add("绕 Z 倾角 (deg)", "Tilt About Z (deg)", "Z 軸周りの傾き (deg)");
        Add("内部透过率 vs. 波长", "Internal Transmittance vs. Wavelength", "内部透過率 vs. 波長");
        Add("色散 vs. 波长", "Dispersion vs. Wavelength", "分散 vs. 波長");
        Add("镜头库", "Lens Library", "レンズライブラリ");
        Add("库存镜头查看", "Stock Lens Browser", "在庫レンズ表示");
        Add("库存镜头匹配", "Stock Lens Matching", "在庫レンズ照合");
        Add("AI 初始结构", "AI Initial Structure", "AI 初期構成");
        Add("光学镀膜设计", "Optical Coating Design", "光学コーティング設計");
        Add("微纳光学设计", "Micro/Nano Optics", "マイクロ・ナノ光学設計");
        AddMicroOpticsTexts(Add);
        AddPstTexts(Add);
        Add("光学装调", "Optical Alignment", "光学組立調整");
        Add("保留分栏停靠", "Keep Split Docking", "分割ドッキングを維持");
        Add("合并单窗格", "Merge into One Pane", "単一ペインに統合");
        Add("全部独立浮动", "Float All", "すべてフロート");
        Add("平铺全部", "Tile All", "すべて並べて表示");
        Add("层叠全部", "Cascade All", "すべて重ねて表示");
        Add("克隆分析", "Clone Analysis", "解析を複製");
        Add("切换锁定", "Toggle Lock", "ロック切替");
        Add("关闭其他页", "Close Other Pages", "他のページを閉じる");
        Add("保存默认", "Save Default", "既定として保存");
        Add("载入默认", "Load Default", "既定を読み込む");
        Add("操作数帮助", "Operand Help", "オペランドヘルプ");
        Add("用户指南", "User Guide", "ユーザーガイド");
        Add("恢复未保存工程", "Recover Unsaved Project", "未保存プロジェクトを復元");
        Add("检查更新", "Check for Updates", "更新を確認");
        Add("包含测试版", "Include test releases", "テスト版を含める");
        Add("最新可用版本", "Latest available version", "利用可能な最新バージョン");
        Add("更新范围已更改，请重新检查更新。", "The update scope changed. Check for updates again.", "更新の対象範囲が変更されました。再度更新を確認してください。");
        Add("请先检查更新；仅接受具有可信签名的更新包。", "Check for updates first. Only update packages with trusted signatures are accepted.", "まず更新を確認してください。信頼できる署名のある更新パッケージのみ受け付けます。");
        Add("当前已是所选范围内的最新版本和构建，无需更新。", "This is the latest version and build in the selected scope. No update is needed.", "選択した範囲では最新のバージョンとビルドです。更新は不要です。");
        Add("未找到所选范围内的可用更新，或暂时无法访问发布信息。请稍后重试或打开发布页。", "No update was found in the selected scope, or release information is temporarily inaccessible. Retry later or open the release page.", "選択した範囲に更新がないか、リリース情報に一時的にアクセスできません。後で再試行するかリリースページを開いてください。");
        Add("正在检查…", "Checking…", "確認中…");
        Add("发现新版本，但缺少有效的可信签名。请打开发布页手动下载。", "A new version is available, but it has no valid trusted signature. Open the release page to download it manually.", "新しいバージョンがありますが、有効な信頼できる署名がありません。リリースページから手動でダウンロードしてください。");
        Add("发现新版本，但当前安装不支持 OTA。请打开发布页手动下载。", "A new version is available, but this installation does not support OTA. Open the release page to download it manually.", "新しいバージョンがありますが、このインストールは OTA に対応していません。リリースページから手動でダウンロードしてください。");
        Add("发现可信的新版本，点击“下载更新”开始 OTA。", "A trusted new version is available. Click Download update to start OTA.", "信頼できる新しいバージョンがあります。「更新をダウンロード」で OTA を開始してください。");
        Add("当前版本", "Installed version", "現在のバージョン");
        Add("最新正式版本", "Latest stable version", "最新の安定版");
        Add("打开发布页", "Open release page", "リリースページを開く");
        Add("下载更新", "Download update", "更新をダウンロード");
        Add("安装更新并重启", "Install update and restart", "更新して再起動");
        Add("未保存的修改", "Unsaved changes", "未保存の変更");
        Add("当前项目或公差数据有未保存的修改", "Unsaved project or tolerance changes", "プロジェクトまたは公差に未保存の変更");
        Add("是否先保存，再安装更新并重启程序？", "Save changes before installing the update and restarting?", "更新して再起動する前に変更を保存しますか？");
        Add("保存并继续", "Save and continue", "保存して続行");
        Add("不保存", "Don't save", "保存しない");
        Add("取消下载", "Cancel download", "ダウンロードを中止");
        Add("诊断日志：", "Diagnostic log: ", "診断ログ：");
        Add("正在下载更新，请稍候。", "Downloading the update. Please wait.", "更新をダウンロード中です。お待ちください。");
        Add("正在准备更新，请稍候。", "Preparing the update. Please wait.", "更新を準備中です。お待ちください。");
        Add("正在下载并校验更新…", "Downloading and verifying the update…", "更新をダウンロードして検証中…");
        Add("校验通过。点击安装更新并重启；可选择保存或不保存当前修改，取消则不安装。", "Verified. Install update and restart; choose whether to save current changes, or cancel the update.", "検証済みです。更新して再起動します。変更を保存するか、保存せずに進むか、更新を中止できます。");
        Add("更新校验通过；Windows 安装包未签名，系统可能提示未知发布者。安装前可选择保存或不保存当前修改；取消则不安装。", "Update verified; the Windows installer is unsigned and may show an unknown publisher. Choose whether to save current changes before installing, or cancel the update.", "更新を検証済みです。Windows インストーラーは未署名のため、発行元不明と表示される場合があります。変更を保存するか、保存せずに進むか、更新を中止できます。");
        Add("下载已取消，未执行安装。", "Download canceled. Nothing was installed.", "ダウンロードを中止しました。インストールは行っていません。");
        Add("下载更新超时，请检查网络后重试。", "The update download timed out. Check your connection and retry.", "更新のダウンロードがタイムアウトしました。ネットワークを確認して再試行してください。");
        Add("下载或校验失败，未执行安装。请重试或使用发布页。", "Download or verification failed. Nothing was installed. Retry or use the release page.", "ダウンロードまたは検証に失敗しました。インストールは行っていません。再試行するかリリースページをご利用ください。");
        Add("更新已取消，未执行安装。", "Update canceled. Nothing was installed.", "更新を中止しました。インストールは行っていません。");
        Add("请先关闭本软件的其他窗口（含开发版），再点“安装更新并重启”。无需重新下载。", "Close other Optical System Design windows, including development builds, then click “Install update and restart” again. No new download is needed.", "開発版を含む他の Optical System Design ウィンドウを閉じてから、もう一度「更新して再起動」を押してください。再ダウンロードは不要です。");
        Add("安装尚未开始。请按需保存修改，关闭所有 Optical System Design 窗口（含开发版），再打开安装版检查更新。", "Installation has not started. Save any changes you want to keep and close all Optical System Design windows, including development builds. Reopen the installed app and check for updates.", "インストールは開始されていません。必要な変更を保存し、開発版を含むすべての Optical System Design ウィンドウを閉じてください。インストール版を開き直して更新を確認してください。");
        Add("无法准备更新，未执行安装。", "Unable to prepare the update. Nothing was installed.", "更新を準備できませんでした。インストールは行っていません。");
        Add("在线更新仅支持已安装的 Windows 版本。", "Online updates require an installed Windows version.", "オンライン更新はインストール済みの Windows 版のみ対応しています。");
        Add("开发版、便携版或安装身份不完整，请使用完整安装包。", "Development, portable or unverified installation: use the full installer.", "開発版・ポータブル版またはインストール情報が不完全です。完全なインストーラーをご利用ください。");
        Add("请先检查更新；仅接受具有可信签名的新正式版本。", "Check for updates first. Only newer stable releases with trusted signatures are accepted.", "まず更新を確認してください。信頼できる署名のある新しい安定版のみ受け付けます。");
        Add("在线更新未完成，请重新打开软件或手动安装；工程和设置不会被删除。", "The update did not complete. Reopen the application or install manually; projects and settings are not deleted.", "オンライン更新が完了しませんでした。ソフトを再起動するか手動でインストールしてください。プロジェクトと設定は削除されません。");
        Add("正在检查更新，请稍候。", "Checking for updates. Please wait.", "更新を確認中です。お待ちください。");
        Add("发现新版本，可在 GitHub 发布页下载对应安装包。", "A new version is available. Download the matching installer from GitHub Releases.", "新しいバージョンがあります。GitHub リリースから対応するインストーラーを取得してください。");
        Add("当前版本无需升级（没有更高的正式版本）。", "No upgrade needed (no newer stable release).", "更新は不要です（より新しい安定版はありません）。");
        Add("暂未找到公开的正式版本（也可能仓库不可访问）。", "No public stable release found (the repository may also be inaccessible).", "公開安定版が見つかりません（リポジトリにアクセスできない場合もあります）。");
        Add("发现新版本，但尚无匹配的完整安装包。", "A new version was found, but no matching full installer is available yet.", "新しいバージョンはありますが、対応する完全なインストーラーはまだありません。");
        Add("发现新版本，此平台暂不提供受支持的安装包检测。", "A new version was found; installer detection is not supported on this platform yet.", "新しいバージョンはありますが、このプラットフォームのインストーラー確認は未対応です。");
        Add("GitHub 访问受限或请求过于频繁，请稍后重试。", "GitHub access is restricted or rate-limited. Try again later.", "GitHub へのアクセスが制限されています。しばらくしてから再試行してください。");
        Add("检查更新超时，请检查网络后重试。", "The update check timed out. Check your connection and try again.", "更新確認がタイムアウトしました。ネットワークを確認して再試行してください。");
        Add("无法连接 GitHub，请检查网络后重试。", "Cannot connect to GitHub. Check your connection and try again.", "GitHub に接続できません。ネットワークを確認して再試行してください。");
        Add("当前软件版本无效，无法比较版本。", "The installed version is invalid and cannot be compared.", "現在のバージョンが無効なため比較できません。");
        Add("发布信息不完整或不可信，已拒绝此更新信息。", "Release information is incomplete or untrusted and has been rejected.", "リリース情報が不完全または信頼できないため拒否しました。");
        Add("无法打开浏览器，请稍后重试。", "Cannot open the browser. Try again later.", "ブラウザーを開けません。後で再試行してください。");
        Add("关于", "About", "バージョン情報");

        // Analysis ribbon categories and analysis names.
        Add("光线迹点", "Ray Tracing", "光線追跡");
        Add("报告", "Reports", "レポート");
        Add("像差分析", "Aberration Analysis", "収差解析");
        Add("波前", "Wavefront", "波面");
        Add("点扩散函数", "Point Spread Function", "点像分布関数");
        Add("MTF 曲线", "MTF Curves", "MTF 曲線");
        Add("圈入能量", "Encircled Energy", "包囲エネルギー");
        Add("扩展图像分析", "Extended Image Analysis", "拡張画像解析");
        Add("光线追迹", "Ray Trace", "光線追跡");
        Add("探测器", "Detectors", "検出器");
        Add("光线数据库", "Ray Database", "光線データベース");
        Add("棱镜设计", "Prism design", "プリズム設計");
        Add("左右翻转", "Flip horizontally", "左右反転");
        Add("网格对象需要几何资产，请使用棱镜设计或导入 STL。", "Create a prism or import an STL file to supply mesh geometry.", "プリズム設計または STL のインポートでメッシュ形状を作成してください。");
        Add("添加棱镜", "Add prism", "プリズムを追加");
        Add("已添加棱镜。", "Prism added.", "プリズムを追加しました。");
        Add("棱镜类型", "Prism type", "プリズムの種類");
        Add("直角棱镜 · 45°", "Right angle · 45°", "直角プリズム · 45°");
        Add("直角棱镜 · 30°", "Right angle · 30°", "直角プリズム · 30°");
        Add("等边棱镜 · 60°", "Equilateral · 60°", "正三角プリズム · 60°");
        Add("道威棱镜", "Dove prism", "ダブプリズム");
        Add("自定义截面", "Custom profile", "カスタム断面");
        Add("底边 X (mm)", "Base X (mm)", "底辺 X (mm)");
        Add("棱长 Y (mm)", "Depth Y (mm)", "奥行 Y (mm)");
        Add("左底角 (°)", "Left angle (°)", "左底角 (°)");
        Add("右底角 (°)", "Right angle (°)", "右底角 (°)");
        Add("顶边 (mm)", "Top edge (mm)", "上辺 (mm)");
        Add("底面 Z (mm)", "Base Z (mm)", "底面 Z (mm)");
        Add("截面预览 · XZ", "Section preview · XZ", "断面プレビュー · XZ");
        Add("原点在底面中心，沿 Y 轴对称拉伸。", "The origin is at the base centre. Extrusion is symmetric along Y.", "底面中心を原点として Y 軸方向に対称に押し出します。");
        Add("顶边为 0 时生成三角形截面。", "Set the top edge to 0 for a triangular section.", "上辺を 0 にすると三角形の断面になります。");
        Add("高度 {0} mm", "Height {0} mm", "高さ {0} mm");
        Add("顶角 {0}°", "Apex {0}°", "頂角 {0}°");
        Add("请输入有效的底面位置。", "Enter a valid base position.", "有効な底面位置を入力してください。");
        Add("请选择材料。", "Select a material.", "材料を選択してください。");
        Add("请输入有效的棱镜尺寸和角度。", "Enter valid prism dimensions and angles.", "有効な寸法と角度を入力してください。");
        Add("底边和棱长必须大于零。", "Base and depth must be positive.", "底辺と奥行には正の値を入力してください。");
        Add("顶边须为零或小于底边的正数。", "The top edge must be zero or positive and shorter than the base.", "上辺は 0 以上、底辺未満にしてください。");
        Add("两底角须大于零，且角度之和小于 180°。", "Both angles must be positive and sum to less than 180°.", "両底角を正の値にし、合計を 180° 未満にしてください。");
        Add("棱镜尺寸超出可建模范围。", "Prism dimensions exceed the supported geometry range.", "プリズムの寸法がモデリング範囲外です。");
        Add("棱镜几何已更改，请重新打开对象属性。", "The prism has changed. Reopen object properties.", "プリズムが変更されました。オブジェクトのプロパティを開き直してください。");
        Add("在几何参数中修改棱镜截面。", "Edit the prism profile in the geometry section.", "形状パラメータでプリズムの断面を変更できます。");
        Add("单光线追迹", "Single Ray Trace", "単一光線追跡");
        Add("表面数据报告", "Prescription Report", "面データレポート");
        Add("系统数据报告", "System Data Report", "システムデータレポート");
        Add("分类数据报告", "Classified Data Report", "分類データレポート");
        Add("系统数据摘要", "First Order", "一次特性");
        Add("光线像差图", "Ray Fan", "光線収差図");
        Add("标准点列图", "Standard Spot Diagram", "標準スポットダイアグラム");
        Add("光迹图", "Footprint Diagram", "フットプリント図");
        Add("离焦点列图", "Through-Focus Spot Diagram", "焦点通過スポット図");
        Add("全视场点列图", "Full-Field Spot Diagram", "全視野スポット図");
        Add("矩阵点列图", "Matrix Spot Diagram", "マトリクススポット図");
        Add("结构矩阵点列图", "Configuration Matrix Spot Diagram", "構成マトリクススポット図");
        Add("行：视场    列：结构（各格叠加波长）", "Rows: fields    Columns: configurations (wavelengths overlaid in each cell)", "行：視野    列：構成（各セルに波長を重ね合わせ）");
        Add("结构数", "Configurations", "構成数");
        Add("结构", "Configuration", "構成");
        Add("当前的", "Current", "現在の構成");
        Add("所有", "All", "すべて");
        Add("设置已更改，请同步", "Settings changed; refresh required", "設定が変更されました。同期してください");
        Add("各结构独立计算，按图例叠加显示。\n各结构指标见“数据”页；完整结果见“文本”页。",
            "Each configuration is calculated independently and overlaid by legend.\nSee Data for per-configuration metrics and Text for complete results.",
            "各構成を個別に計算し、凡例に従って重ね合わせます。\n構成ごとの指標はデータ、完全な結果はテキストで確認できます。");
        Add("点列图数", "Spot diagrams", "スポット図数");
        Add("每格波长数（最多）", "Wavelengths per cell (maximum)", "各セルの波長数（最大）");
        Add("单位", "Unit", "単位");
        Add("参考", "Reference", "基準");
        Add("主光线", "Chief ray", "主光線");
        Add("质心", "Centroid", "重心");
        Add("此结构未定义该视场", "This field is not defined in this configuration", "この構成にはこの視野が定義されていません");
        Add("基面数据", "Cardinal Points Data", "基準面データ");
        Add("渐晕图", "Vignetting Diagram", "ビネッティング図");
        Add("网格畸变", "Grid Distortion", "グリッド歪曲");
        Add("场曲/畸变", "Field Curvature / Distortion", "像面湾曲／歪曲");
        Add("轴向像差", "Axial Aberration", "軸上収差");
        Add("垂轴色差", "Lateral Color", "倍率色収差");
        Add("色焦移", "Chromatic Focal Shift", "色焦点移動");
        Add("离焦步长（无焦像面 mD／其余 µm）", "Defocus step (afocal image mD / other surfaces µm)", "デフォーカス刻み（アフォーカル像面 mD／他の面 µm）");
        Add("惠更斯像素间距 (mrad)", "Huygens pixel pitch (mrad)", "ホイヘンス画素間隔 (mrad)");
        Add("像面采样间距 (mrad，0 为自动)", "Image sampling interval (mrad, 0 = auto)", "像側サンプリング間隔 (mrad、0 = 自動)");
        Add("空间频率 ({0})", "Spatial frequency ({0})", "空間周波数 ({0})");
        Add("最大频率 ({0}，0 为默认)", "Maximum frequency ({0}, 0 = default)", "最大周波数 ({0}、0 = 既定)");
        Add("最大频率 ({0}，0=自动)", "Maximum frequency ({0}, 0 = auto)", "最大周波数 ({0}、0 = 自動)");
        Add("角域宽度", "Angular extent", "角領域幅");
        Add("单位是 {0}。    图例对应于波长", "Units: {0}.    Legend identifies wavelength", "単位: {0}。    凡例は波長を示します");
        Add("像宽", "Image width", "像幅");
        Add("归一化视场 Hy", "Normalized field Hy", "正規化視野 Hy");
        Add("质心偏移（相对主光线）", "Centroid offset (relative to chief ray)", "重心オフセット（主光線基準）");
        Add("焦移 (D)", "Focal shift (D)", "焦点移動 (D)");
        Add("焦移 (µm)", "Focal shift (µm)", "焦点移動 (µm)");
        Add("最大漂移 (D)", "Maximum shift (D)", "最大焦点移動 (D)");
        Add("最大漂移 (µm)", "Maximum shift (µm)", "最大焦点移動 (µm)");
        Add("最大焦移变化", "Maximum focal shift variation", "最大焦点移動量");
        Add("最大焦移变化（D）", "Maximum focal shift variation (D)", "最大焦点移動量 (D)");
        Add("主波长近轴屈光度（D）", "Primary paraxial vergence (D)", "主波長の近軸バージェンス (D)");
        Add("最大漂移（D）", "Maximum shift (D)", "最大焦点移動 (D)");
        Add("焦移单位", "Focal shift unit", "焦点移動の単位");
        Add("衍射极限变化", "Diffraction-limit variation", "回折限界の変化");
        Add("光瞳区域", "Pupil zone", "瞳ゾーン");
        Add("赛德尔系数", "Seidel Coefficients", "ザイデル係数");
        Add("赛德尔图", "Seidel Diagram", "ザイデル図");
        Add("衍射", "Diffraction", "回折");
        Add("几何", "Geometric", "幾何");
        Add("几何线/边缘扩散", "Geometric Line/Edge Spread", "幾何線／エッジ広がり");
        Add("扩展光源", "Extended Source", "拡張光源");
        Add("光瞳像差", "Pupil Aberration", "瞳収差");
        Add("全视场像差", "Full-Field Aberration", "全視野収差");
        Add("RMS vs. 视场", "RMS vs. Field", "RMS vs. 視野");
        Add("RMS vs. 波长", "RMS vs. Wavelength", "RMS vs. 波長");
        Add("RMS vs. 离焦", "RMS vs. Defocus", "RMS vs. デフォーカス");
        Add("二维视场RMS图", "2D Field RMS Map", "2D 視野 RMS マップ");
        Add("入射角 vs. 像高", "Incidence Angle vs. Image Height", "入射角 vs. 像高");
        Add("远心度", "Telecentricity", "テレセントリシティ");
        Add("远心角 (°)", "Telecentric Angle (°)", "テレセントリック角 (°)");
        Add("物方", "Object Space", "物体側");
        Add("像方", "Image Space", "像側");
        Add("视场编号", "Field Number", "視野番号");
        Add("视场 X", "Field X", "視野 X");
        Add("视场 Y", "Field Y", "視野 Y");
        Add("视场 X (°)", "Field X (°)", "視野 X (°)");
        Add("视场 Y (°)", "Field Y (°)", "視野 Y (°)");
        Add("视场 X (mm)", "Field X (mm)", "視野 X (mm)");
        Add("视场 Y (mm)", "Field Y (mm)", "視野 Y (mm)");
        Add("波长编号", "Wavelength Number", "波長番号");
        Add("波长 (µm)", "Wavelength (µm)", "波長 (µm)");
        Add("物方 X 角 (°)", "Object X Angle (°)", "物体側 X 角 (°)");
        Add("物方 Y 角 (°)", "Object Y Angle (°)", "物体側 Y 角 (°)");
        Add("物方远心角 (°)", "Object Telecentric Angle (°)", "物体側テレセントリック角 (°)");
        Add("像方 X 角 (°)", "Image X Angle (°)", "像側 X 角 (°)");
        Add("像方 Y 角 (°)", "Image Y Angle (°)", "像側 Y 角 (°)");
        Add("像方远心角 (°)", "Image Telecentric Angle (°)", "像側テレセントリック角 (°)");
        Add("物方最大远心角 (°)", "Maximum Object Telecentric Angle (°)", "物体側最大テレセントリック角 (°)");
        Add("像方最大远心角 (°)", "Maximum Image Telecentric Angle (°)", "像側最大テレセントリック角 (°)");
        Add("有效主光线", "Valid Chief Rays", "有効な主光線");
        Add("无效主光线", "Invalid Chief Rays", "無効な主光線");
        Add("有效", "Valid", "有効");
        Add("主光线未到达像面", "Chief ray did not reach the image surface", "主光線が像面に到達していません");
        Add("主光线瞄准失败", "Chief ray aiming failed", "主光線のエイミングに失敗しました");
        Add("按当前定义的视场编号和所选波长逐点测量，不作波长加权平均。最大值仅覆盖这些采样点。",
            "Measured at the defined fields and selected wavelengths without wavelength averaging. Maxima cover only these samples.",
            "定義済みの視野と選択波長を個別に測定し、波長平均は行いません。最大値はこれらの点のみを対象とします。");
        Add("远心角为主光线与对应空间局部 Z 轴的锐夹角，0° 为理想远心；X/Y 为带符号的投影角。",
            "Telecentricity is the acute chief-ray angle to the local Z axis; 0° is ideal. X/Y are signed projected angles.",
            "対応する空間の局所 Z 軸と主光線の鋭角が遠心角です。0° が理想で、X/Y は符号付き投影角です。");
        Add("FFT PSF截面图", "FFT PSF Cross Section", "FFT PSF 断面図");
        Add("FFT 线/边缘扩散", "FFT Line/Edge Spread", "FFT 線／エッジ広がり");
        Add("惠更斯PSF", "Huygens PSF", "ホイヘンス PSF");
        Add("惠更斯PSF截面图", "Huygens PSF Cross Section", "ホイヘンス PSF 断面図");
        Add("傅里叶 MTF", "Fourier MTF", "フーリエ MTF");
        Add("傅里叶离焦 MTF", "Fourier Through-Focus MTF", "フーリエ焦点通過 MTF");
        Add("傅里叶 MTF VS 视场", "Fourier MTF vs. Field", "フーリエ MTF vs. 視野");
        Add("惠更斯 MTF", "Huygens MTF", "ホイヘンス MTF");
        Add("惠更斯离焦 MTF", "Huygens Through-Focus MTF", "ホイヘンス焦点通過 MTF");
        Add("惠更斯 MTF VS 视场", "Huygens MTF vs. Field", "ホイヘンス MTF vs. 視野");
        Add("几何 MTF", "Geometric MTF", "幾何 MTF");
        Add("几何离焦 MTF", "Geometric Through-Focus MTF", "幾何焦点通過 MTF");
        Add("几何 MTF VS 视场", "Geometric MTF vs. Field", "幾何 MTF vs. 視野");
        Add("三维 FFT MTF", "3D FFT MTF", "3D FFT MTF");
        Add("二维视场 FFT MTF", "FFT MTF Field Map", "FFT MTF 視野マップ");
        Add("二维惠更斯 MTF", "2D Huygens MTF", "2D ホイヘンス MTF");
        Add("二维视场几何 MTF", "Geometric MTF Field Map", "幾何 MTF 視野マップ");
        Add("光程差图", "Optical Path Difference", "光路差図");
        Add("波前图", "Wavefront Map", "波面図");
        Add("干涉图", "Interferogram", "干渉図");
        Add("傅科分析", "Foucault Analysis", "フーコー解析");
        Add("对比度损失图", "Contrast Loss", "コントラスト損失図");
        Add("质心球波前", "Centroid-Reference Wavefront", "重心基準波面");
        Add("最佳拟合波前", "Best-Fit Wavefront", "最適合波面");
        Add("图像模拟", "Image Simulation", "画像シミュレーション");
        Add("几何图像分析", "Geometric Image Analysis", "幾何画像解析");
        Add("几何位图图像分析", "Geometric Bitmap Image Analysis", "幾何ビットマップ画像解析");
        Add("光源分析", "Light Source Analysis", "光源解析");
        Add("部分相干图像分析", "Partially Coherent Image Analysis", "部分コヒーレント画像解析");
        Add("相对照度", "Relative Illumination", "相対照度");
        Add("非相干照度", "Incoherent Irradiance", "インコヒーレント照度");
        Add("辐射强度", "Radiant Intensity", "放射強度");
        Add("IMA和BIM图片浏览器", "IMA/BIM Image Viewer", "IMA/BIM 画像ビューアー");
        Add("位图文件查看器", "Bitmap File Viewer", "ビットマップファイルビューアー");
        Add("追迹控制", "Trace Control", "追跡制御");
        Add("探测器查看器", "Detector Viewer", "検出器ビューアー");
        Add("像素功率", "Pixel power", "ピクセルパワー");
        Add("非相干辐照度", "Incoherent irradiance", "非干渉放射照度");
        Add("命中次数", "Hit count", "ヒット数");
        Add("位置", "Position", "位置");
        Add("原始值", "Raw value", "元の値");
        Add("显示值", "Displayed value", "表示値");
        Add("峰值归一化", "Normalize to peak", "ピークで正規化");
        Add("总和归一化", "Normalize to sum", "合計で正規化");
        Add("反向灰度", "Inverse grayscale", "反転グレースケール");
        Add("暂无追迹结果", "No trace results", "追跡結果なし");
        Add("当前追迹结果", "Current trace results", "現在の追跡結果");
        Add("没有可用的探测器。", "No enabled detector is available.", "有効な検出器がありません。");
        Add("请先运行光线追迹，再查看探测器结果。", "Run a ray trace to view detector results.", "光線追跡を実行すると検出器の結果が表示されます。");
        Add("清空探测器", "Clear Detectors", "検出器をクリア");
        Add("光线数据库查看器", "Ray Database Viewer", "光線データベースビューアー");
        Add("路径分析", "Path Analysis", "経路解析");
        Add("非序列 3D 布局", "Non-Sequential 3D Layout", "ノンシーケンシャル 3D レイアウト");
        Add("STAROPT 光学设计项目", "STAROPT Optical Design Project", "STAROPT 光学設計プロジェクト");
        Add("光学数据快照", "Optical Data Snapshot", "光学データスナップショット");
        Add("序列光学格式", "Sequential Optical Formats", "シーケンシャル光学形式");
        Add("Zemax 光学系统", "Zemax Optical System", "Zemax 光学システム");
        Add("序列光学文本", "Sequential Optical Text", "シーケンシャル光学テキスト");
        Add("STEP CAD 模型", "STEP CAD Model", "STEP CAD モデル");

        // Common panels, editors and dialogs.
        Add("名称", "Name", "名前");
        Add("类型", "Type", "種類");
        Add("值", "Value", "値");
        Add("状态", "Status", "状態");
        Add("参数", "Parameters", "パラメーター");
        Add("材料", "Material", "材料");
        Add("玻璃材质图例", "Glass material legend", "ガラス材質の凡例");
        Add("颜色用于区分玻璃型号", "Colors identify glass types", "色でガラスの種類を区別します");
        Add("适配", "Fit", "合わせる");
        Add("适配窗口", "Fit View", "画面に合わせる");
        Add("前视图", "Front", "正面");
        Add("后视图", "Back", "背面");
        Add("左视图", "Left", "左面");
        Add("右视图", "Right", "右面");
        Add("俯视图", "Top", "上面");
        Add("仰视图", "Bottom", "下面");
        Add("等轴测视图", "Isometric", "等角投影");
        Add("表面", "Surface", "面");
        Add("二维热力图", "2D Heatmap", "2D ヒートマップ");
        Add("表面数", "Surface Count", "面数");
        Add("视场数", "Field Count", "視野数");
        Add("波长数", "Wavelength Count", "波長数");
        Add("半径", "Radius", "半径");
        Add("厚度", "Thickness", "厚さ");
        Add("半口径", "Semi-Diameter", "半口径");
        Add("波长", "Wavelength", "波長");
        Add("视场", "Field", "視野");
        Add("权重", "Weight", "重み");
        Add("备注", "Notes", "備考");
        Add("常规", "General", "一般");
        Add("高级", "Advanced", "詳細");
        Add("系统孔径", "System Aperture", "システム開口");
        Add("孔径", "Aperture", "開口");
        Add("孔径类型", "Aperture Type", "開口タイプ");
        Add("孔径值", "Aperture Value", "開口値");
        Add("入瞳直径", "Entrance Pupil Diameter", "入射瞳径");
        Add("像方 F 数", "Image-Space F/#", "像側 F ナンバー");
        Add("近轴工作 F 数", "Paraxial Working F/#", "近軸実効 F ナンバー");
        Add("物方数值孔径", "Object-Space Numerical Aperture", "物体側開口数");
        Add("物方锥半角 (°)", "Object Cone Half-Angle (°)", "物体側光束の半角 (°)");
        Add("按光阑面尺寸浮动", "Float by Stop Surface Size", "絞り面サイズに連動");
        Add("光瞳切趾", "Pupil Apodization", "瞳アポダイゼーション");
        Add("切趾参数", "Apodization Parameter", "アポダイゼーション係数");
        Add("视场类型", "Field Type", "視野タイプ");
        Add("视场数据", "Field Data", "視野データ");
        Add("视场编辑器", "Field Editor", "視野エディター");
        Add("视场数据编辑器", "Field Data Editor", "視野データエディター");
        Add("视场图", "Field Map", "視野図");
        Add("删除视场", "Delete Field", "視野を削除");
        Add("上一个视场", "Previous Field", "前の視野");
        Add("下一个视场", "Next Field", "次の視野");
        Add("已是第一个视场", "Already at the first field", "最初の視野です");
        Add("已是最后一个视场", "Already at the last field", "最後の視野です");
        Add("系统必须至少保留一个视场。", "At least one field is required.", "視野を少なくとも一つ残してください。");
        Add("请输入 {0} 到 {1} 之间的数值，或按 Esc 还原。", "Enter a number from {0} to {1}, or press Esc to revert.", "{0} から {1} の数値を入力するか、Esc で元に戻してください。");
        Add("工程已变化，请重新选择视场。", "The project has changed. Select the field again.", "プロジェクトが変更されました。視野を選び直してください。");
        Add("波长数据", "Wavelength Data", "波長データ");
        Add("删除此视场", "Delete Field", "この視野を削除");
        Add("删除此波长", "Delete Wavelength", "この波長を削除");
        Add("X 相位 / °", "X Phase / °", "X 位相 / °");
        Add("Y 相位 / °", "Y Phase / °", "Y 位相 / °");
        Add("因子", "Factor", "係数");
        Add("余弦立方", "Cosine Cubed", "余弦の三乗");
        Add("旧版设置（保留）", "Legacy Setting (Preserved)", "旧設定（保持）");
        Add("应用系统偏振设置", "Apply System Polarization Settings", "システム偏光設定を適用");
        Add("系统非偏振", "System Unpolarized", "システムの非偏光設定");
        Add("偏振参考轴", "Polarization Reference Axis", "偏光基準軸");
        Add("Jones X 相位（度）", "Jones X Phase (degrees)", "Jones X 位相（度）");
        Add("Jones Y 相位（度）", "Jones Y Phase (degrees)", "Jones Y 位相（度）");
        Add("偏振设置已更新。", "Polarization settings updated.", "偏光設定を更新しました。");
        Add("偏振参数必须为有限数值；小数使用英文句点。", "Polarization parameters must be finite numbers; use a decimal point.", "偏光パラメーターには有限の数値を入力し、小数点にはピリオドを使用してください。");
        Add("CODA 始终使用所填 Jones 输入；RRET 使用参考轴。照度偏振计算遵循非偏振开关。", "CODA always uses the entered Jones input; RRET uses the reference axis. Polarized irradiance calculations follow the unpolarized setting.", "CODA は入力された Jones 値を、RRET は基準軸を使用します。照度の偏光計算は非偏光設定に従います。");
        Add("当前列表按从上到下的顺序解析未指定厂商的玻璃名称；至少保留一个目录。", "Glass names without a manufacturer are resolved from top to bottom; keep at least one catalog.", "メーカー未指定のガラス名は上から順に検索します。カタログを少なくとも一つ残してください。");
        Add("将选中的可用玻璃库加入当前系统。", "Add the selected available glass catalog to the current system.", "選択した利用可能なガラスカタログを現在のシステムに追加します。");
        Add("将选中的当前玻璃库移回可用列表。", "Move the selected current glass catalog back to the available list.", "選択した現在のガラスカタログを利用可能な一覧に戻します。");
        Add("提高当前玻璃库的同名玻璃解析优先级。", "Increase this catalog's priority when resolving glass names.", "同名ガラスの検索でこのカタログの優先度を上げます。");
        Add("降低当前玻璃库的同名玻璃解析优先级。", "Decrease this catalog's priority when resolving glass names.", "同名ガラスの検索でこのカタログの優先度を下げます。");
        Add("启用后按温度和气压修正相对折射率。0 atm 表示真空。无热拾取时尺寸保持不变。", "Adjust relative indices for temperature and pressure. Use 0 atm for vacuum. Dimensions stay fixed without thermal pickups.", "温度と気圧に応じて相対屈折率を補正します。0 atm は真空です。熱ピックアップがない場合、寸法は変わりません。");
        Add("未启用环境匹配。温度和气压会保存，折射率不作环境修正。", "Environment matching is off. Temperature and pressure are saved without adjusting refractive indices.", "環境補正は無効です。温度と気圧は保存され、屈折率は補正されません。");
        Add("创建热结构", "Make Thermal", "熱解析の設定");
        Add("生成热结构", "Generate configurations", "熱構成を生成");
        Add("热拾取", "Thermal pickup", "熱ピックアップ");
        Add("保留所有配置作为基准", "Keep all configurations as references", "全構成を基準として保持");
        Add("按表面排序", "Sort by surface", "面順で並べ替え");
        Add("新增温度点", "New temperatures", "追加温度点数");
        Add("最低温度（°C）", "Min. temperature (°C)", "最低温度（°C）");
        Add("最高温度（°C）", "Max. temperature (°C)", "最高温度（°C）");
        Add("T = 热拾取。只需指定前面的源配置，按同一行和温差计算。", "T = thermal pickup. Choose an earlier configuration. The same row is scaled by the temperature difference.", "T = 熱ピックアップ。先行する基準構成を指定すると、同じ行と温度差から計算します。");
        Add("取消保留会用当前配置重建整张表。空气间隔按镜筒或隔圈 TCE 计算。热光修正由系统选项中的折射率环境匹配控制。", "Clearing Keep rebuilds the table from the active configuration. Set the barrel or spacer TCE for each air gap. Index matching in System Options controls thermo-optic corrections.", "保持を外すと現在の構成から表全体を再作成します。空気間隔には鏡筒またはスペーサーの TCE を設定します。熱光学補正はシステム設定の屈折率環境補正に従います。");
        Add("TEMP · 温度（°C）", "TEMP · Temperature (°C)", "TEMP · 温度（°C）");
        Add("PRES · 气压（atm）", "PRES · Pressure (atm)", "PRES · 気圧（atm）");
        Add("CHZN · 崩边余量", "CHZN · Chip zone", "CHZN · チップゾーン");
        Add("MCSD · 机械半口径", "MCSD · Mechanical semi-diameter", "MCSD · 機械半径");
        Add("请填写有效温度。", "Enter a valid temperature.", "有効な温度を入力してください。");
        Add("请检查热结构数量和最低、最高温度。", "Check the temperature count and range.", "温度点数と温度範囲を確認してください。");
        Add("热结构已创建。", "Thermal configurations created.", "熱構成を作成しました。");
        Add("表面/隔圈热膨胀系数，单位 10⁻⁶/°C，可为负。热拾取时空气间隔使用镜筒或隔圈的系数，未指定时按 0 计算。玻璃使用目录 Alpha1。", "Surface or spacer TCE in 10⁻⁶/°C. Negative values are allowed. Thermal pickups use barrel or spacer TCE for air gaps (default 0) and catalog Alpha1 for glass.", "面またはスペーサーの膨張係数（10⁻⁶/°C）。負の値も指定できます。空気間隔は鏡筒またはスペーサーの係数（既定値 0）、ガラスはカタログの Alpha1 を使います。");
        Add("以下材料未应用热光系数修正（{0}）。", "No intrinsic thermo-optic correction for {0}.", "次の材料には熱光学係数による補正が適用されません（{0}）。");
        Add("Ctrl+Q 聚焦；输入命令名称、类别或标识；上下选择，Enter 执行，Esc 关闭。", "Ctrl+Q focuses search. Enter a command name, category, or ID; use arrow keys to select, Enter to run, and Esc to close.", "Ctrl+Q で検索に移動します。コマンド名、分類、ID を入力し、上下キーで選択、Enter で実行、Esc で閉じます。");
        Add("搜索命令、面板或动作", "Search commands, panels, or actions", "コマンド、パネル、操作を検索");
        Add("偏振", "Polarization", "偏光");
        Add("环境", "Environment", "環境");
        Add("计算后端", "Compute Backend", "計算バックエンド");
        Add("当前玻璃库", "Current Glass Catalogs", "現在のガラスカタログ");
        Add("可用玻璃库", "Available Glass Catalogs", "利用可能なガラスカタログ");
        Add("加入当前", "Add to Current", "現在の一覧に追加");
        Add("移出当前", "Remove from Current", "現在の一覧から削除");
        Add("优先级上移", "Move Priority Up", "優先度を上げる");
        Add("优先级下移", "Move Priority Down", "優先度を下げる");
        Add("添加视场", "Add Field", "視野を追加");
        Add("添加波长", "Add Wavelength", "波長を追加");
        Add("标签", "Label", "ラベル");
        Add("X 渐晕", "X Vignetting", "X ビネッティング");
        Add("Y 渐晕", "Y Vignetting", "Y ビネッティング");
        Add("X 瞳孔偏移", "X Pupil Shift", "X 瞳シフト");
        Add("Y 瞳孔偏移", "Y Pupil Shift", "Y 瞳シフト");
        Add("瞳孔旋转 (°)", "Pupil Rotation (°)", "瞳回転 (°)");
        Add("主波长", "Primary Wavelength", "主波長");
        Add("温度 (°C)", "Temperature (°C)", "温度 (°C)");
        Add("压力 (ATM)", "Pressure (ATM)", "圧力 (ATM)");
        Add("非偏振", "Unpolarized", "非偏光");
        Add("参考轴", "Reference Axis", "基準軸");
        Add("物方远心", "Object-Space Telecentric", "物体側テレセントリック");
        Add("像方无焦", "Image-Space Afocal", "像側アフォーカル");
        Add("折射率数据与环境匹配", "Match Index Data to Environment", "屈折率データを環境に合わせる");
        Add("标注", "Comment", "注記");
        Add("表面类型", "Surface Type", "面タイプ");
        Add("曲率半径", "Radius of Curvature", "曲率半径");
        Add("净口径", "Clear Semi-Diameter", "有効半径");
        Add("物面", "Object", "物体面");
        Add("像面", "Image", "像面");
        Add("标准面", "Standard", "標準面");
        Add("无限", "Infinity", "無限");
        Add("膜层", "Coating", "コーティング");
        Add("延伸区", "Extension Zone", "拡張領域");
        Add("机械半直径", "Mechanical Semi-Diameter", "機械半径");
        Add("圆锥系数", "Conic", "円錐係数");
        Add("表面属性", "Surface Properties", "面プロパティ");
        Add("上一面", "Previous Surface", "前の面");
        Add("下一面", "Next Surface", "次の面");
        Add("多重结构", "Multi-Configuration", "マルチコンフィグレーション");
        Add("配置概览", "Configuration Overview", "構成一覧");
        Add("操作数行表", "Operand Matrix", "オペランド行列");
        Add("新增配置", "Add Configuration", "構成を追加");
        Add("激活配置", "Activate Configuration", "構成をアクティブ化");
        Add("应用厚度", "Apply Thickness", "厚さを適用");
        Add("系统孔径属性", "System Aperture Properties", "システム開口プロパティ");
        Add("厚度差异属性", "Thickness Difference Properties", "厚さ差分プロパティ");
        Add("未登记的有限厚度差异也会显示为 THIC 行，可编辑厚度但不占用 Op#；设置变量或拾取前需新增对应操作数行。", "Unregistered finite thickness differences also appear as THIC rows. Their thickness is editable without an Op#; add the corresponding operand row before setting variables or pickups.", "未登録の有限な厚さ差分も THIC 行として表示します。厚さは編集できますが Op# はありません。変数やピックアップを設定する前に、対応するオペランド行を追加してください。");
        Add("厚度差异尚未登记为操作数行；可新增相同类型和表面号后设置变量或拾取。", "This thickness difference is not an operand row; add its type and surface before setting variables or pickups.", "この厚さ差分はオペランド行に未登録です。同じタイプと面を追加してから変数やピックアップを設定してください。");
        Add("系统孔径（只读）", "System Aperture (read-only)", "システム開口（読み取り専用）");
        Add("展开操作数属性", "Expand Operand Properties", "オペランドプロパティを展開");
        Add("收起操作数属性", "Collapse Operand Properties", "オペランドプロパティを折りたたむ");
        Add("上一个操作数", "Previous Operand", "前のオペランド");
        Add("下一个操作数", "Next Operand", "次のオペランド");
        Add("已是第一行", "Already at the first row", "最初の行です");
        Add("已是最后一行", "Already at the last row", "最後の行です");
        Add("双击列标题激活结构", "Double-click the column header to activate this configuration", "列見出しをダブルクリックして構成をアクティブ化");
        Add("单击选择单元格，双击展开属性编辑。", "Click to select a cell; double-click to open its properties.", "クリックでセル選択、ダブルクリックでプロパティを表示します。");
        Add("APER 为只读系统孔径，请在系统选项中修改。", "APER is a read-only system aperture; edit it in System Options.", "APER は読み取り専用のシステム開口です。システムオプションで編集してください。");
        Add("请选择可编辑操作数；APER 请在系统选项中修改。", "Select an editable operand; edit APER in System Options.", "編集可能なオペランドを選択してください。APER はシステムオプションで編集します。");
        Add("Op# 为可编辑操作数行号。APER 为只读系统孔径，请在系统选项中修改；它不占用 Op#，不改变拾取或评价函数行引用。", "Op# identifies editable operand rows. APER shows the read-only system aperture; edit it in System Options. It has no Op# and does not shift pickup or merit-function row references.", "Op# は編集可能なオペランド行番号です。APER は読み取り専用のシステム開口で、システムオプションで編集します。Op# を消費せず、ピックアップや評価関数の行参照は変わりません。");
        Add("新增行", "Add Row", "行を追加");
        Add("上移", "Move Up", "上へ移動");
        Add("下移", "Move Down", "下へ移動");
        Add("删除行", "Remove Row", "行を削除");
        Add("配置号", "Configuration", "構成番号");
        Add("应用数值", "Apply Value", "値を適用");
        Add("还原输入", "Restore Input", "入力を元に戻す");
        Add("设为变量", "Set Variable", "変数に設定");
        Add("取消变量", "Clear Variable", "変数を解除");
        Add("V = 联合变量；P = 拾取；其他配置无需先激活", "V = joint variable; P = pickup; other configurations need not be activated first", "V = 連成変数、P = ピックアップ。別構成をアクティブ化せず編集できます");
        Add("拾取设置（P）", "Pickup Settings (P)", "ピックアップ設定（P）");
        Add("应用拾取", "Apply Pickup", "ピックアップを適用");
        Add("移除拾取", "Remove Pickup", "ピックアップを削除");
        Add("源行", "Source Row", "参照元行");
        Add("源配置", "Source Configuration", "参照元構成");
        Add("比例", "Scale", "倍率");
        Add("偏移", "Offset", "オフセット");
        Add("当前单元格 = 源值 × 比例 + 偏移。源行号、源配置号均不能晚于目标；移除拾取保留当前数值。", "Cell = source value × scale + offset. Source row and configuration cannot follow the target; removing a pickup keeps the current value.", "セル = 参照元の値 × 倍率 + オフセット。参照元の行・構成は参照先より後にはできません。解除時は現在値を保持します。");
        Add("请先应用或还原当前单元格输入。", "Apply or restore the current cell input first.", "先に現在のセル入力を適用するか元に戻してください。");
        Add("请先应用拾取设置或还原输入。", "Apply the pickup settings or restore the input first.", "先にピックアップ設定を適用するか入力を元に戻してください。");
        Add("工程已变化；当前输入已保留，请还原输入后重新编辑。", "The project changed; your input is preserved. Restore it before editing again.", "プロジェクトが変更されました。入力は保持されています。元に戻してから再編集してください。");
        Add("已重新读取当前单元格。", "Current cell reloaded.", "現在のセルを再読み込みしました。");
        Add("多配置行表已更新。", "Configuration matrix updated.", "構成行列を更新しました。");
        Add("厚度（mm）", "Thickness (mm)", "厚さ（mm）");
        Add("曲率（mm⁻¹）", "Curvature (mm⁻¹)", "曲率（mm⁻¹）");
        Add("半口径（mm）", "Semi-diameter (mm)", "半径（mm）");
        Add("多配置行类型", "Configuration Operand Type", "構成オペランドタイプ");
        Add("多配置行表面号", "Configuration Operand Surface", "構成オペランド面番号");
        Add("编辑配置号（从 1 开始）", "Editing Configuration (1-based)", "編集する構成番号（1から）");
        Add("多配置单元格值", "Configuration Cell Value", "構成セルの値");
        Add("拾取源行号", "Pickup Source Row", "ピックアップ参照元行番号");
        Add("拾取源配置号", "Pickup Source Configuration", "ピックアップ参照元構成番号");
        Add("拾取比例", "Pickup Scale", "ピックアップ倍率");
        Add("拾取偏移", "Pickup Offset", "ピックアップオフセット");
        Add("请输入有限数值；曲率单位为 mm⁻¹，厚度和半口径为 mm。", "Enter a finite number; curvature is in mm⁻¹, thickness and semi-diameter in mm.", "有限値を入力してください。曲率は mm⁻¹、厚さと半径は mm です。");
        Add("输入仍属于之前选择的单元格；请先还原输入，再编辑当前单元格。", "This input still belongs to the previous cell; restore it before editing the current cell.", "入力は前のセルに属しています。元に戻してから現在のセルを編集してください。");
        Add("打开多重结构编辑器", "Open Multi-Configuration Editor", "マルチコンフィグレーションエディタを開く");
        Add("上一个结构", "Previous Configuration", "前の構成");
        Add("下一个结构", "Next Configuration", "次の構成");
        Add("正在切换结构", "Switching configurations", "構成を切り替えています");
        Add("只有一个结构，无需切换", "Only one configuration; no switching is needed", "構成は1つだけのため、切り替えは不要です");
        Add("已是第一个结构", "Already at the first configuration", "最初の構成です");
        Add("已是最后一个结构", "Already at the last configuration", "最後の構成です");
        Add("请先修正当前单元格的输入，或按 Esc 还原后再切换结构。", "Correct the current cell or press Esc to restore it before switching configurations.", "構成を切り替える前に、現在のセルを修正するか Esc で元に戻してください。");
        Add("展开表面属性", "Expand Surface Properties", "面プロパティを展開");
        Add("收起表面属性", "Collapse Surface Properties", "面プロパティを折りたたむ");
        Add("应用偏振", "Apply Polarization", "偏光を適用");
        Add("添加膜层", "Add Coating Layer", "膜層を追加");
        Add("应用膜层", "Apply Coating", "膜層を適用");
        Add("删除此层", "Delete This Layer", "この層を削除");
        Add("基础厚度", "Base Thickness", "基準厚さ");
        Add("厚度倍率", "Thickness Multiplier", "厚さ倍率");
        Add("折射率偏移", "Index Offset", "屈折率オフセット");
        Add("消光系数偏移", "Extinction Offset", "消衰係数オフセット");
        Add("搜索功能 (Ctrl+Q)", "Search commands (Ctrl+Q)", "コマンドを検索 (Ctrl+Q)");
        Add("搜索功能", "Search Commands", "コマンド検索");
        Add("功能搜索结果", "Command Search Results", "コマンド検索結果");
        Add("没有匹配的功能", "No matching commands", "一致するコマンドはありません");
        Add("搜索", "Search", "検索");
        Add("刷新", "Refresh", "更新");
        Add("添加", "Add", "追加");
        Add("删除", "Delete", "削除");
        Add("复制", "Copy", "コピー");
        Add("关闭", "Close", "閉じる");
        Add("取消", "Cancel", "キャンセル");
        Add("确定", "OK", "OK");
        Add("应用", "Apply", "適用");
        Add("重置", "Reset", "リセット");
        Add("继续", "Continue", "続行");
        Add("是", "Yes", "はい");
        Add("否", "No", "いいえ");
        Add("启用", "Enabled", "有効");
        Add("禁用", "Disabled", "無効");
        Add("固定", "Fixed", "固定");
        Add("最大", "Maximum", "最大");
        Add("变量", "Variable", "変数");
        Add("自动", "Automatic", "自動");
        Add("手动", "Manual", "手動");
        Add("无", "None", "なし");
        Add("全部", "All", "すべて");
        Add("默认", "Default", "既定");
        Add("主题", "Theme", "テーマ");
        Add("从主题列表选择外观，下方可预览配色", "Choose a theme; preview its colours below", "テーマを選択し、下で配色をプレビューできます");
        Add("字体", "Font", "フォント");
        Add("复制文本", "Copy Text", "テキストをコピー");
        Add("导出文本", "Export Text", "テキストを書き出す");
        Add("已同步", "Synced", "同期済み");
        Add("绘图", "Plot", "プロット");
        Add("文本", "Text", "テキスト");
        Add("方法", "Method", "方法");
        Add("像面平面", "Image Plane", "像面平面");
        Add("光线数", "Ray Count", "光線数");
        Add("滚轮缩放 · 拖动平移 · 双击复位 · 悬停读数", "Scroll to zoom · Drag to pan · Double-click to reset · Hover for values", "ホイールで拡大縮小 · ドラッグで移動 · ダブルクリックでリセット · ホバーで値表示");
        Add("界面主题", "Interface Theme", "インターフェーステーマ");
        Add("界面字体", "Interface Font", "インターフェースフォント");
        Add("分析图坐标轴字号", "Plot axis font size", "解析グラフの軸文字サイズ");
        Add("单位为 DIP，适用于轴标题、刻度和色标。", "Size in DIP for axis titles, ticks and color scales.", "軸タイトル、目盛り、カラーバーに適用します（DIP）。");
        Add("字形", "Font Style", "書体");
        Add("粗体", "Bold", "太字");
        Add("斜体", "Italic", "斜体");
        Add("粗斜体", "Bold Italic", "太字斜体");
        Add("数字格式", "Number Format", "数値書式");
        Add("显示格式设置", "Display Format Settings", "表示書式設定");
        Add("大小", "Size", "サイズ");
        Add("以上指数", "Upper Exponent", "上限指数");
        Add("以下指数", "Lower Exponent", "下限指数");
        Add("普通与科学计数法尾数最多保留的位数", "Maximum decimal places for ordinary and scientific notation", "通常表記と科学表記で保持する最大小数桁数");
        Add("数量级达到此指数时使用科学计数法", "Use scientific notation at or above this exponent", "この指数以上で科学表記を使用");
        Add("非零数量级低于或等于此指数时使用科学计数法", "Use scientific notation at or below this exponent for nonzero values", "ゼロ以外の値がこの指数以下で科学表記を使用");
        Add("主题预览", "Theme Preview", "テーマプレビュー");
        Add("强调状态", "Accent State", "強調状態");
        Add("异世界", "Isekai", "異世界");
        Add("普通模式", "Light", "ライト");
        Add("暗夜模式", "Dark", "ダーク");
        Add("像素风格", "Pixel", "ピクセル");
        Add("光域", "Lumen", "ルーメン");
        Add("跟随系统", "System", "システムに従う");
        Add("二维视图", "2D Layout", "2D レイアウト");
        Add("三维视图", "3D Layout", "3D レイアウト");
        Add("光阑", "Stop", "絞り");
        Add("产品默认（推荐）", "Product default (recommended)", "製品の既定（推奨）");
        Add("单位：DIP", "Unit: DIP", "単位：DIP");
        Add("字号", "Font Size", "フォントサイズ");
        Add("小数位数", "Decimal Places", "小数点以下の桁数");
        Add("操作失败", "Operation Failed", "操作に失敗しました");
        Add("正在计算…", "Calculating…", "計算中…");
        Add("导出图片（PNG）", "Export image (PNG)", "画像を書き出す（PNG）");
        Add("线宽", "Line width", "線幅");
        Add("细", "Thin", "細い");
        Add("标准", "Standard", "標準");
        Add("粗", "Thick", "太い");
        Add("曲线线宽：细、标准、粗", "Curve width: thin, standard, thick", "曲線の線幅：細い、標準、太い");
        Add("正在计算，完成后可调整线宽", "Calculating; line width can be changed when complete", "計算中です。完了後に線幅を変更できます");
        Add("导出分析图片", "Export analysis image", "解析画像を書き出す");
        Add("PNG 图片", "PNG image", "PNG 画像");
        Add("分析图片已导出", "Analysis image exported", "解析画像を書き出しました");
        Add("导出视图图片", "Export view image", "ビュー画像を書き出す");
        Add("二维图", "2D View", "2D ビュー");
        Add("三维布局", "3D Layout", "3D レイアウト");
        Add("非序列对象", "Non-sequential objects", "ノンシーケンシャル物体");
        Add("显示光线", "Displayed rays", "表示光線");
        Add("Z 范围", "Z range", "Z 範囲");
        Add("尚未准备布局光线", "Layout rays are not prepared", "レイアウト光線は未準備です");
        Add("警告：正在查看过期结果", "Warning: viewing outdated results", "警告：古い結果を表示しています");
        Add("布局结果已过期并隐藏", "Outdated layout results are hidden", "古いレイアウト結果は非表示です");
        Add("布局结果与当前场景一致", "Layout results match the current scene", "レイアウト結果は現在のシーンに一致しています");
        Add("有效焦距", "Effective focal length", "有効焦点距離");
        Add("相对照度曲线归一化", "Relative illumination plot normalization", "相対照度曲線の正規化");
        Add("单侧探测角范围内的峰值", "Peak over the one-sided angular probe", "片側の測定角度範囲内のピーク値");
        Add("曲线探测角范围 (°)", "Angular probe span (°)", "曲線の測定角度幅 (°)");
        Add("物理轴上相对照度（以轴上值归一化）", "Physical on-axis illumination (axis-normalized)", "実際の軸上相対照度（軸上値で正規化）");
        Add("居中近轴有效焦距 (mm)", "Centered paraxial EFL (mm)", "中心近軸有効焦点距離 (mm)");
        Add("居中近轴像方有效焦距 (mm)", "Centered paraxial image-space EFL (mm)", "中心近軸像側有効焦点距離 (mm)");
        Add("居中近轴 F 数", "Centered paraxial F-number", "中心近軸 F ナンバー");
        Add("居中近轴光焦度 (mm⁻¹)", "Centered paraxial power (mm⁻¹)", "中心近軸屈折力 (mm⁻¹)");
        Add("有效焦距状态", "EFL status", "有効焦点距離の状態");
        Add("有限", "Finite", "有限");
        Add("基点参数适用", "Cardinal parameters applicable", "基点パラメータが適用可能");
        Add("居中近轴计算依据", "Centered paraxial convention", "中心近軸計算の基準");
        Add("顶点光焦度与普通光折射率", "Vertex power and ordinary refractive index", "頂点屈折力と常光線の屈折率");
        Add("居中近轴量包含主光线走离", "Centered paraxial results include chief ray walk-off", "中心近軸値に主光線のウォークオフを含む");
        Add("居中近轴量对非常光采用普通光折射率", "Centered model uses ordinary index for extraordinary rays", "中心近軸モデルは異常光線に常光線の屈折率を適用");
        Add("主波长 +Y 光线入瞳高度 h (mm)", "Primary wavelength +Y ray entrance height h (mm)", "主波長 +Y 光線の入射瞳高さ h (mm)");
        Add("轴上主光线出射斜率 (Y/Z)", "On-axis chief ray output slope (Y/Z)", "軸上主光線の出射傾斜 (Y/Z)");
        Add("+Y 光线出射斜率 u (Y/Z)", "+Y ray output slope u (Y/Z)", "+Y 光線の出射傾斜 u (Y/Z)");
        Add("平板单边焦距 −h/u（含走离，mm）", "One-sided plate focal length −h/u (with walk-off, mm)", "平板の片側焦点距離 −h/u（ウォークオフ込み、mm）");
        Add("平板单边 F 数（焦距绝对值/入瞳直径）", "One-sided plate F-number (|f|/entrance pupil diameter)", "平板の片側 F ナンバー（焦点距離の絶対値/入射瞳径）");
        Add("系统总长", "Total track", "光学全長");
        Add("视图已关闭", "The view is closed", "ビューは閉じられています");
        Add("正在导出图片", "Exporting image", "画像を書き出しています");
        Add("视图正在更新，完成后可导出图片", "Updating the view; image export is available when complete", "ビュー更新完了後に画像を書き出せます");
        Add("请先生成视图后再导出图片", "Generate a view before exporting an image", "ビューを生成してから画像を書き出してください");
        Add("视图已过期，请刷新后再导出图片", "Refresh the outdated view before exporting an image", "古いビューを更新してから画像を書き出してください");
        Add("视图已过期，请解锁并刷新后再导出图片", "Unlock and refresh the outdated view before exporting an image", "ロックを解除し、古いビューを更新してから画像を書き出してください");
        Add("视图尚未显示", "The view is not displayed yet", "ビューはまだ表示されていません");
        Add("请选择本地文件位置", "Choose a local file location", "ローカルファイルの保存先を選択してください");
        Add("图片已导出", "Image exported", "画像を書き出しました");
        Add("图片导出失败：{0}", "Image export failed: {0}", "画像の書き出しに失敗しました：{0}");
        Add("正在计算，完成后可导出图片", "Calculating; image export is available when complete", "計算完了後に画像を書き出せます");
        Add("请先显示分析绘图页", "Display the analysis plot page first", "先に解析プロットページを表示してください");
        Add("分析图像尚未显示", "The analysis image is not displayed yet", "解析画像はまだ表示されていません");
        Add("计算", "Calculate", "計算");
        Add("结果", "Results", "結果");
        Add("数据", "Data", "データ");
        Add("图表", "Chart", "グラフ");
        Add("设置已保存", "Settings saved", "設定を保存しました");
        Add("保存设置失败：", "Could not save settings: ", "設定を保存できませんでした: ");
        Add("光学设计报告导出", "Optical Design Report Export", "光学設計レポートの書き出し");
        Add("设计报告", "Design Report", "設計レポート");
        Add("导出报告", "Export Report", "レポート出力");
        Add("保存导出设置", "Save Export Settings", "書き出し設定を保存");
        Add("自动写入报告附件", "Saved automatically with report assets", "レポートの添付先に自動保存");
        Add("导出设置已保存", "Export Settings Saved", "書き出し設定を保存しました");
        Add("开始导出", "Start Export", "書き出し開始");
        Add("导出格式", "Export Format", "書き出し形式");
        Add("当前内容超出统一图框，请减少同时显示的视场或子图，或减小文字后刷新。", "The content exceeds the drawing sheet. Reduce the visible fields or plots, or use smaller text and refresh.", "内容が共通図枠を超えています。表示する視野や図を減らすか、文字を小さくして更新してください。");
        Add("附加详细计算记录（增加页数）", "Include Detailed Calculation Records (More Pages)", "詳細計算記録を追加（ページ数増加）");
        Add("导出系统概览、布局和所选分析。Word 和 PDF 默认采用精简图文排版，可选附加详细计算记录。文件名自动包含时间。", "Export the system overview, layouts and selected analyses. Word and PDF use a compact layout with optional detailed calculation records. File names include a timestamp.", "システム概要、レイアウト、選択した解析を書き出します。Word と PDF は簡潔な図表形式で、詳細計算記録を追加できます。ファイル名に日時が付きます。");
        Add("写入 Word 报告", "Writing Word report", "Word レポートを書き込み中");
        Add("写入 PDF 报告", "Writing PDF report", "PDF レポートを書き込み中");
        Add("写入 HTML 报告", "Writing HTML report", "HTML レポートを書き込み中");
        Add("写入 Markdown 报告", "Writing Markdown report", "Markdown レポートを書き込み中");
        Add("导出镜头结构、系统设置、布局和所选分析的结果及截图。文件名自动包含时间。", "Export the lens prescription, system settings, layouts and selected analysis results and images. File names include a timestamp.", "レンズ構成、システム設定、レイアウト、選択した解析の結果と画像を書き出します。ファイル名に日時が付きます。");
        Add("逐一导出所有配置", "Export Each Configuration", "すべての構成を個別に書き出す");
        Add("常用分析", "Common Analyses", "一般的な解析");
        Add("清空", "Clear", "クリア");
        Add("分析设置", "Analysis Settings", "解析設定");
        Add("选择目录", "Choose Folder", "フォルダーを選択");
        Add("选择报告目录", "Choose Report Folder", "レポートの保存先を選択");
        Add("文件路径", "File Path", "ファイルパス");
        Add("选择文件", "Choose File", "ファイルを選択");
        Add("正在捕获当前工程", "Capturing Current Project", "現在のプロジェクトを取得中");
        Add("正在取消导出", "Cancelling Export", "書き出しを中止中");
        Add("导出已取消", "Export Cancelled", "書き出しを中止しました");
        Add("报告已导出", "Report Exported", "レポートを書き出しました");
        Add("失败或不适用", "Failed or Not Applicable", "失敗または適用外");
        Add("正在导出，完成后可修改设置", "Export in progress; settings can be changed when it finishes", "書き出し完了後に設定を変更できます");
        Add("就绪", "Ready", "準備完了");
        Add("已修改", "Modified", "変更済み");
        Add("角度", "Angle", "角度");
        Add("均匀", "Uniform", "均一");
        Add("高斯", "Gaussian", "ガウス");
        Add("面向光学系统设计、光线追迹与像质分析的桌面软件。",
            "Desktop software for optical system design, ray tracing, and image-quality analysis.",
            "光学システム設計、光線追跡、像質解析のためのデスクトップソフトウェアです。");
        Add("S.T.A.R. Labs 出品", "Created by S.T.A.R. Labs", "S.T.A.R. Labs 制作");
        Add(ClipboardExceptionBoundary.FailureMessage,
            "The clipboard is temporarily unavailable. Nothing was pasted. Retry or type the text.",
            "クリップボードを利用できないため貼り付けませんでした。再試行するか、直接入力してください。");

        Add("生成膜系", "Generate Stack", "膜構成を生成");
        AddAutonomousTopologyTexts(Add);
        AddCameraPixelSamplingTexts(Add);
        AddCameraExperimentTexts(Add);
        AddCameraNonSequentialTexts(Add);
        AddManufacturabilityTexts(Add);
        AddDesignReviewTexts(Add);
        AddMaterialLibraryTexts(Add);
        AddCoatingLibraryTexts(Add);
        AddSurfaceDrawingTexts(Add);
        Add("当前版本尚不支持此示例窗口。", "This sample window is not supported in this version.", "このサンプルウィンドウは現在のバージョンでは未対応です。");
        Add("PSF 网格", "PSF Grid", "PSF グリッド");
        Add("预览降采样倍数", "Preview downsampling factor", "プレビューのダウンサンプリング倍率");
        Add("选择 BMP、PNG、JPEG 或 IMA 图像", "Select a BMP, PNG, JPEG or IMA image", "BMP、PNG、JPEG または IMA 画像を選択");
        AddLensScalingTexts(Add);
        Add("采样收敛", "Sampling convergence", "サンプリング収束");
        Add("分析波长 (nm，0=系统)", "Analysis wavelength (nm, 0 = system)", "解析波長 (nm、0 = システム)");
        Add("表面镀膜", "Surface Coatings", "面コーティング");
        Add("透射光谱", "Transmission Spectrum", "透過スペクトル");
        Add("透射率随入射角", "Transmittance vs. Angle", "入射角と透過率");
        Add("反射率随入射角", "Reflectance vs. Angle", "入射角と反射率");
        Add("相位随入射角", "Phase vs. Angle", "入射角と位相");
        Add("镀膜实验室设计文件", "Coating Lab Design", "薄膜ラボの設計ファイル");
        Add("起始入射角 (°)", "Start incidence angle (°)", "開始入射角 (°)");
        Add("终止入射角 (°)", "End incidence angle (°)", "終了入射角 (°)");
        Add("最大距离", "Maximum distance", "最大距離");
        AddOptimizationWizardTexts(Add);
        return values;
    }
}
