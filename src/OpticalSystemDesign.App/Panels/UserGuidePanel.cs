using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Panels;

/// <summary>
/// Searchable in-product manual. Conceptual chapters explain complete workflows, while the
/// generated command and analysis reference guarantees that every registered feature remains
/// discoverable as the application grows.
/// </summary>
public sealed partial class UserGuidePanel : UserControl
{
    private readonly IReadOnlyList<GuideChapter> _chapters;
    private readonly HashSet<string> _coveredCommandIds;
    private readonly TextBox _search = new() { Name = "UserGuideSearch" };
    private readonly TreeView _contents = new() { Name = "UserGuideTree", AutoScrollToSelectedItem = true };
    private readonly TextBlock _resultCount = new() { Name = "UserGuideResultCount" };
    private readonly TextBlock _path = new() { Name = "UserGuidePath", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _title = new()
    {
        Name = "UserGuideTitle",
        FontSize = DisplayTypography.LargeTitle,
        FontWeight = FontWeight.SemiBold,
        TextWrapping = TextWrapping.Wrap
    };
    private readonly TextBlock _summary = new() { Name = "UserGuideSummary", TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _sections = new() { Name = "UserGuideSections", Spacing = 18 };
    private readonly ScrollViewer _detailScroller = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly Dictionary<string, TreeViewItem> _chapterItems = new(StringComparer.Ordinal);
    private string? _selectedChapterId;
    private bool _updatingTree;
    private bool _listeningForLanguage;

    public UserGuidePanel(IReadOnlyList<AppAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _coveredCommandIds = actions.Select(action => action.Id).ToHashSet(StringComparer.Ordinal);
        _chapters = BuildChapters(actions);

        _search.TextChanged += (_, _) => RebuildContents();
        _contents.SelectionChanged += (_, _) =>
        {
            if (!_updatingTree)
            {
                ShowSelectedChapter();
            }
        };
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
        ScrollViewer.SetHorizontalScrollBarVisibility(_contents, ScrollBarVisibility.Disabled);
        Content = BuildContent();
        RefreshLanguage();
    }

    internal IReadOnlySet<string> CoveredCommandIds => _coveredCommandIds;
    internal int ChapterCount => _chapters.Count;
    internal int IllustratedChapterCount => _chapters.Count(chapter => Enum.IsDefined(chapter.Figure));
    internal int CalculationChapterCount => _chapters.Count(chapter => chapter.Id.StartsWith("calculation-", StringComparison.Ordinal));
    internal int TutorialChapterCount => _chapters.Count(chapter => chapter.Id.StartsWith("tutorial-", StringComparison.Ordinal));

    private Control BuildContent() => BuildReaderLayout();

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs args)
    {
        if (_listeningForLanguage)
        {
            return;
        }

        UiLocalization.LanguageChanged += OnLanguageChanged;
        _listeningForLanguage = true;
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs args)
    {
        if (!_listeningForLanguage)
        {
            return;
        }

        UiLocalization.LanguageChanged -= OnLanguageChanged;
        _listeningForLanguage = false;
    }

    private void OnLanguageChanged(object? sender, EventArgs args) => RefreshLanguage();

    private void RefreshLanguage()
    {
        _search.PlaceholderText = Current(
            T("搜索指南…", "Search the guide…", "ガイドを検索…"));
        ToolTip.SetTip(_search, Current(T("搜索章节、命令、分析或关键词", "Search chapters, commands, analyses, or keywords", "章、コマンド、解析、キーワードを検索")));
        AutomationProperties.SetName(_search, Current(T("搜索用户指南", "Search the user guide", "ユーザーガイドを検索")));
        AutomationProperties.SetName(this, Current(T("用户指南", "User Guide", "ユーザーガイド")));
        RefreshReaderLanguage();
        RebuildContents();
    }

    private void RebuildContents()
    {
        var query = _search.Text?.Trim();
        var visible = _chapters.Where(chapter => MatchesKind(chapter)
            && (string.IsNullOrEmpty(query) || Matches(chapter, query))).ToArray();
        var previous = _selectedChapterId;
        _updatingTree = true;
        try
        {
            _contents.SelectedItem = null;
            _chapterItems.Clear();
            var roots = new List<TreeViewItem>();
            foreach (var group in visible.GroupBy(chapter => Current(chapter.Group)))
            {
                var root = new TreeViewItem
                {
                    Header = NavigationLabel(group.Key, true),
                    IsExpanded = true,
                    ItemsSource = group.Select(CreateChapterItem).ToArray()
                };
                AutomationProperties.SetName(root, group.Key);
                roots.Add(root);
            }

            _contents.ItemsSource = roots;
            var selectedId = previous is not null && _chapterItems.ContainsKey(previous)
                ? previous
                : visible.FirstOrDefault()?.Id;
            if (selectedId is not null)
            {
                _contents.SelectedItem = _chapterItems[selectedId];
            }
        }
        finally
        {
            _updatingTree = false;
        }

        _resultCount.Text = CurrentLanguage() switch
        {
            UiLocalization.English => $"{visible.Length} of {_chapters.Count} chapters",
            UiLocalization.Japanese => $"{visible.Length} / {_chapters.Count} 章",
            _ => $"显示 {visible.Length} / {_chapters.Count} 章"
        };
        ShowSelectedChapter();
    }

    private TreeViewItem CreateChapterItem(GuideChapter chapter)
    {
        var item = new TreeViewItem { Header = NavigationLabel(Current(chapter.Title), false), Tag = chapter };
        AutomationProperties.SetName(item, Current(chapter.Title));
        ToolTip.SetTip(item, Current(chapter.Summary));
        _chapterItems[chapter.Id] = item;
        return item;
    }

    private void ShowSelectedChapter()
    {
        if ((_contents.SelectedItem as TreeViewItem)?.Tag is not GuideChapter chapter)
        {
            _selectedChapterId = null;
            _path.Text = string.Empty;
            _title.Text = Current(T("没有匹配的章节", "No matching chapters", "一致する章はありません"));
            _summary.Text = Current(T("请更改搜索条件或内容分类。", "Change the search query or content category.", "検索条件またはコンテンツ分類を変更してください。"));
            _sections.Children.Clear();
            _sectionJump.Children.Clear();
            _chapterKind.Text = string.Empty;
            _previousChapter.IsEnabled = false;
            _nextChapter.IsEnabled = false;
            UpdateReaderColumns();
            return;
        }

        _selectedChapterId = chapter.Id;
        _detailScroller.Offset = default;
        _path.Text = $"{Current(chapter.Group)}  ›  {Current(chapter.Title)}";
        _title.Text = Current(chapter.Title);
        _summary.Text = Current(chapter.Summary);
        _sections.Children.Clear();
        _sectionJump.Children.Clear();
        _chapterKind.Text = Current(ChapterKind(chapter));
        foreach (var section in chapter.Sections)
        {
            var block = new StackPanel { Spacing = 12 };
            block.Children.Add(new SelectableTextBlock
            {
                Text = Current(section.Title),
                FontSize = DisplayTypography.WindowTitle,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            block.Children.Add(new SelectableTextBlock
            {
                Text = Current(section.Body),
                FontSize = DisplayTypography.GuideLead,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 27
            });
            if (section.Formula is { } formula) block.Children.Add(FormulaBlock(formula));
            if (section.Screenshot is { } screenshot)
                block.Children.Add(new UserGuideScreenshot(screenshot, CurrentLanguage()));
            if (section.RelatedChapter is { } related && _chapters.FirstOrDefault(c => c.Id == related) is { } target)
            {
                var link = new Button
                {
                    Name = "UserGuideCalculationLink",
                    Content = new TextBlock
                    {
                        Text = Current(T("计算方法：", "How it is calculated: ", "計算方法：")) + Current(target.Title),
                        TextWrapping = TextWrapping.Wrap
                    },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left
                };
                link.Classes.Add("guideQuiet");
                link.Click += (_, _) => NavigateToChapter(related);
                block.Children.Add(link);
            }
            _sections.Children.Add(block);
            AddSectionLink(Current(section.Title), block);
        }
        if (UserGuideScreenshots.ForChapter(chapter.Id) is { Count: > 0 } screens)
        {
            var gallery = new StackPanel { Spacing = 24 };
            var galleryTitle = Current(T("界面示例", "Interface examples", "画面例"));
            gallery.Children.Add(new TextBlock { Text = galleryTitle, FontSize = DisplayTypography.WindowTitle, FontWeight = FontWeight.SemiBold });
            foreach (var screen in screens) gallery.Children.Add(new UserGuideScreenshot(screen, CurrentLanguage()));
            _sections.Children.Add(gallery);
            AddSectionLink(galleryTitle, gallery);
        }
        _sections.Children.Add(new Expander
        {
            Name = "UserGuideWorkflowDiagram",
            Header = Current(T("查看流程示意", "View the workflow diagram", "フロー図を表示")),
            IsExpanded = false,
            Content = UserGuideIllustration.Build(chapter.Figure, CurrentLanguage())
        });
        UpdateReadingNavigation(chapter);
    }

    private static TextBlock NavigationLabel(string text, bool group)
    {
        var label = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = group ? 144 : 128,
            FontSize = group ? 11.5 : 12.5,
            LineHeight = 19,
            FontWeight = group ? FontWeight.SemiBold : FontWeight.Normal,
            Margin = group ? new Thickness(0, 6, 0, 2) : new Thickness(0, 1)
        };
        label.BindThemeResource(TextBlock.ForegroundProperty, group ? ThemeResourceBindings.TextMuted : ThemeResourceBindings.TextPrimary);
        return label;
    }

    private static bool Matches(GuideChapter chapter, string query)
    {
        static bool Contains(GuideText text, string value) => text.AllText.Contains(value, StringComparison.OrdinalIgnoreCase);
        return chapter.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
               || Contains(chapter.Group, query)
               || Contains(chapter.Title, query)
               || Contains(chapter.Summary, query)
               || chapter.Sections.Any(section => Contains(section.Title, query) || Contains(section.Body, query));
    }

    private static IReadOnlyList<GuideChapter> BuildChapters(IReadOnlyList<AppAction> actions)
    {
        var chapters = CoreChapters().Concat(TutorialChapters()).Concat(ComputationChapters()).Concat(DetailedComputationChapters()).ToList();
        var analysisById = WorkbenchAnalysisCatalog.AllRibbonCommands.ToDictionary(item => item.Id, StringComparer.Ordinal);
        foreach (var group in actions.Where(action => !analysisById.ContainsKey(action.Id)).GroupBy(action => action.Category))
        {
            var sections = group.OrderBy(action => action.Text, StringComparer.Ordinal)
                .Select(action => new GuideSection(
                    CommandName(action),
                    CommandDescription(action)))
                .ToArray();
            chapters.Add(new GuideChapter(
                $"commands-{Slug(group.Key)}",
                T("完整命令参考", "Complete Command Reference", "完全コマンドリファレンス"),
                CategoryName(group.Key),
                T(
                    "列出当前版本实际注册的功能命令。每个命令均可在对应功能区找到，或通过 Ctrl+Q 命令面板搜索。",
                    "Lists the feature commands actually registered by this version. Find each command on its ribbon tab or with the Ctrl+Q command palette.",
                    "このバージョンで実際に登録されている機能コマンドを一覧します。リボンまたは Ctrl+Q コマンドパレットから検索できます。"),
                UserGuideFigureKind.CommandReference,
                sections));
        }

        foreach (var group in WorkbenchAnalysisCatalog.AllRibbonCommands.GroupBy(command => command.Group))
        {
            var sections = group.Select(command => new GuideSection(
                new GuideText(command.Label),
                AnalysisDescription(command), RelatedChapter: CalculationChapterForCommand(command)))
            .ToArray();
            chapters.Add(new GuideChapter(
                $"analyses-{Slug(group.Key)}",
                T("完整分析参考", "Complete Analysis Reference", "完全解析リファレンス"),
                AnalysisGroupName(group.Key),
                T(
                    "本章逐项列出该分析组中的全部命令。分析使用当前工程快照，参数、单位、导出内容与适用范围以分析页中的控件和结果元数据为准。",
                    "This chapter lists every command in the analysis group. Analyses use the current project snapshot; parameters, units, exports, and scope are defined by the controls and result metadata on each analysis page.",
                    "この章では解析グループの全コマンドを列挙します。解析は現在のプロジェクトスナップショットを使用し、パラメーター、単位、エクスポート、適用範囲は各解析ページのコントロールと結果メタデータに従います。"),
                UserGuideFigureKind.AnalysisReference,
                sections));
        }

        return chapters;
    }

    private static IEnumerable<GuideChapter> CoreChapters()
    {
        yield return Chapter("start", "入门", "Getting Started", "はじめに", "推荐工作流", "Recommended Workflow", "推奨ワークフロー",
            "从建立系统到保存结果的完整起点。", "The complete starting point from creating a system to saving results.", "システム作成から結果保存までの基本手順です。",
            S("基本步骤", "Basic steps", "基本手順",
                "1. 新建、打开或导入光学系统。\n2. 在系统属性中设置孔径、视场、波长、环境与偏振。\n3. 在镜头数据或非序列对象数据中建立模型。\n4. 用二维/三维视图检查结构，再运行分析。\n5. 需要时设置变量、评价函数和公差。\n6. 保存为 STAROPT 工程并导出所需结果。",
                "1. Create, open, or import an optical system.\n2. Set aperture, fields, wavelengths, environment, and polarization in System Properties.\n3. Build the model in Lens Data or Non-Sequential Object Data.\n4. Inspect it in 2D/3D views, then run analyses.\n5. Add variables, merit operands, and tolerances when needed.\n6. Save a STAROPT project and export the required results.",
                "1. 光学系を新規作成、開く、またはインポートします。\n2. システムプロパティで開口、視野、波長、環境、偏光を設定します。\n3. レンズデータまたはノンシーケンシャルオブジェクトデータでモデルを構築します。\n4. 2D/3D ビューで構造を確認してから解析を実行します。\n5. 必要に応じて変数、メリットオペランド、公差を設定します。\n6. STAROPT プロジェクトを保存し、必要な結果をエクスポートします。"),
            S("结果可信度", "Result integrity", "結果の信頼性",
                "先确认材料、波长、孔径、视场和单位，再解释分析结果。页面显示的警告、不可用状态和导入兼容提示属于结果边界，不能忽略。",
                "Confirm materials, wavelengths, aperture, fields, and units before interpreting results. Warnings, unavailable states, and import-compatibility notices define result boundaries and must not be ignored.",
                "結果を解釈する前に、材料、波長、開口、視野、単位を確認してください。警告、利用不可状態、インポート互換性の注意は結果の適用範囲を示すため、無視しないでください。"));

        yield return Chapter("interface", "入门", "Getting Started", "はじめに", "界面与工作模式", "Interface and Workbench Modes", "画面とワークベンチモード",
            "理解功能区、系统侧栏、文档页、状态栏以及顺序/非序列模式。", "Understand the ribbon, system sidebar, document pages, status bar, and sequential/non-sequential modes.", "リボン、システムサイドバー、ドキュメントページ、ステータスバー、シーケンシャル／ノンシーケンシャルモードを理解します。",
            S("主界面", "Main window", "メイン画面",
                "顶部功能区按文件、设置、分析、优化、公差、数据库、窗口和帮助组织命令。左侧系统属性管理全局光学条件，中部文档区承载编辑器、视图和分析页，底部状态栏显示当前工程与一阶摘要。",
                "The ribbon organizes commands for files, settings, analyses, optimization, tolerancing, databases, windows, and help. The system sidebar controls global optical conditions, the document area hosts editors/views/analyses, and the status bar shows the current project and first-order summary.",
                "上部リボンはファイル、設定、解析、最適化、公差、データベース、ウィンドウ、ヘルプを整理します。システムサイドバーは全体条件、中央は編集・ビュー・解析、下部はプロジェクトと一次特性を表示します。"),
            S("主题、语言与字号", "Theme, language and text size", "テーマ、言語、文字サイズ",
                "在“设置 → 软件选项 → 主题”中点击色卡或使用下拉框，预览不同主题下的光路。选择“跟随系统”时，预览按系统的浅色或深色设置显示。“字体”页中可分别预览界面字号和分析图坐标轴字号，范围均为 9 至 32 DIP。坐标轴默认 22 DIP，适用于轴标题、刻度和色标。点“确定”后，已打开的图也会更新。在“文件位置”中可搜索目录、复制路径和打开文件夹。在“语言”页切换简体中文、英语和日语。异世界主题固定英文和 Almendra，仍可改字号。换回其他主题时恢复先前选择。",
                "In Settings, open Software Options. Use File locations to search, copy or open folder paths. Under Theme, select a swatch or use the list to preview a lens layout. System follows your operating system’s light or dark preference. Under Font, preview the interface and plot axis sizes separately from 9 to 32 DIP. Axis titles, ticks and color scales default to 22 DIP. Select OK to update open plots. Use Language for Simplified Chinese, English or Japanese. Isekai uses English and Almendra and lets you adjust text size. Switching away restores your preferences.",
                "設定の「ソフトウェアオプション」で「テーマ」を開き、色見本または一覧で選択すると光路図をプレビューできます。「システムに従う」では OS のライトまたはダークの設定に従います。「ファイルの場所」ではフォルダーの検索、パスのコピー、表示ができます。「フォント」で画面と解析グラフの軸の文字サイズを個別に 9～32 DIP で指定できます。軸タイトル、目盛り、カラーバーの初期値は 22 DIP です。OK で保存すると表示中のグラフも更新されます。言語は簡体字中国語、英語、日本語から選べます。異世界では英語と Almendra に固定されますが、文字サイズは変更可能です。他のテーマに戻すと元の設定が復元されます。"),
            S("自动保存与恢复", "Autosave and recovery", "自動保存と復元",
                "在“设置 → 软件选项”的最后一项“自动保存间隔”修改小时和分钟，在“文件位置”选择自动保存目录。默认每 2 小时为有新改动的工程保留一份独立副本。恢复弹窗关闭后不再提醒列表中的副本，仍可从“帮助 → 恢复未保存工程”打开。",
                "In Settings → Software Options, use the last page, Autosave interval, to set hours and minutes. Choose the folder under File locations. By default the app saves a separate copy every two hours if there are new edits. Closing the recovery dialog stops reminders for those copies. They remain available under Help → Recover Unsaved Project.",
                "「設定 → ソフトウェアオプション」の最後の項目「自動保存の間隔」で時間と分を設定します。保存先は「ファイルの場所」で選択します。初期設定では変更がある場合に 2 時間ごとにコピーを保存します。復元画面を閉じると一覧のコピーは再通知されません。「ヘルプ → 未保存プロジェクトを復元」から開けます。"),
            S("两种模式", "Two modes", "2 つのモード",
                "顺序模式按表面次序追迹，适合成像镜头；非序列模式按对象与相交路径追迹，适合杂散光、照明、探测器和多路径系统。切换模式不会把一种模型自动转换成另一种模型。",
                "Sequential mode traces ordered surfaces and is suited to imaging lenses. Non-sequential mode traces objects and intersection paths for stray light, illumination, detectors, and multipath systems. Switching modes does not automatically convert one model into the other.",
                "シーケンシャルモードは面順に追跡し結像レンズ向けです。ノンシーケンシャルモードはオブジェクトと交差経路を追跡し、迷光、照明、検出器、多経路系向けです。モード切替でモデルは自動変換されません。"),
            S("转换为非序列", "Convert to Non-Sequential", "ノンシーケンシャルに変換",
                "在顺序模式选择“设置 → 转换为非序列”。当前结构会生成一个保留逐面数据的光学组件和一个像面探测器，成功后自动打开非序列场景。已有场景需确认替换，可撤销。追迹前请添加光源。顺序镜头仍保留，修改后需重新转换。",
                "In sequential mode, choose Settings → Convert to Non-Sequential. The active configuration opens as an optical assembly with individual interface data and an image detector. Replacing an existing scene requires confirmation and can be undone. Add a source before tracing. The original lens is preserved. Convert again after editing it.",
                "シーケンシャルモードで「設定 → ノンシーケンシャルに変換」を選びます。現在の構成から各面の情報を保持した光学アセンブリと像面検出器を作成し、シーンを開きます。既存シーンの置換には確認が必要で、元に戻せます。追跡前に光源を追加してください。元のレンズは保持され、編集後は再変換が必要です。"));

        yield return Chapter("projects", "工程与数据", "Projects and Data", "プロジェクトとデータ", "新建、打开、保存与恢复", "Create, Open, Save, and Recover", "新規作成、開く、保存、復元",
            "管理原生工程、光学快照、商业格式导入和未保存恢复。", "Manage native projects, optical snapshots, commercial imports, and unsaved recovery.", "ネイティブプロジェクト、光学スナップショット、商用形式のインポート、未保存データの復元を管理します。",
            S("镜头示例", "Lens examples", "レンズサンプル",
                "从“文件 → 示例”按分类选择镜头，也可搜索镜头名称。软件随附 14 类、95 个顺序光学示例。示例通过 ZMX 导入器打开，编辑后可保存为 STAROPT 工程。各示例的分析支持范围见验证记录。",
                "Choose a lens category under File → Samples or search by name. The application includes 95 sequential optical examples in 14 categories. They open through the ZMX importer. Save edits as a STAROPT project. See the validation records for the analyses covered by each example.",
                "ファイル → サンプルから分類別にレンズを選ぶか、名前で検索します。14 分類・95 件の順次光学系サンプルを同梱しています。ZMX インポーターで開き、編集後は STAROPT プロジェクトとして保存できます。各サンプルで検証済みの解析は検証記録を参照してください。"),
            S("非序列示例", "Non-sequential examples", "ノンシーケンシャルのサンプル",
                "在非序列模式下，从“文件 → 示例”的 16 类、106 个 ZMX 文件中选择设计。完整支持的设计直接打开。若打开的是源对象表，先查看对象的追迹限制，再决定能否做目标分析。两种打开方式都能撤销。导入失败时保留当前场景。",
                "In non-sequential mode, choose from 106 ZMX files in 16 categories under File → Samples. Fully supported designs open directly. If a source object table opens, review the tracing limits for each object before running an analysis. You can undo either type of import. A failed import leaves the current scene intact.",
                "ノンシーケンシャルモードで「ファイル → サンプル」から16分類、106件の ZMX ファイルを選べます。対応済みの設計は直接開きます。元のオブジェクト表が開いた場合は、各オブジェクトの追跡制限を確認してください。どちらも元に戻せます。読み込み失敗時は現在のシーンが維持されます。"),
            S("原生工程", "Native projects", "ネイティブプロジェクト",
                "STAROPT 工程保存处方、系统设置、配置及工程所包含的分析设置；内置实验室的独立实验记录需要分别保存。保存前检查当前路径和修改状态；源码更新不会自动替换已安装程序或用户工程。",
                "STAROPT projects store prescriptions, system settings, configurations, and included analysis settings; save independent laboratory experiment records separately. Check the path and modified state before saving; source updates do not replace installed applications or user projects automatically.",
                "STAROPT は処方、システム設定、構成、含まれる解析設定を保存します。内蔵ラボの独立実験記録は別に保存します。保存前にパスと変更状態を確認してください。ソース更新はインストール済みアプリやユーザープロジェクトを自動置換しません。"),
            S("导入与导出", "Import and export", "インポートとエクスポート",
                "可导入受支持范围内的 ZMX、SEQ、LEN 和文本处方；不受支持的数据会保留兼容信息或给出明确提示。STEP 导出面向机械交换，不等同于保存完整光学工程。异常退出后可在帮助页使用恢复未保存工程。",
                "Supported subsets of ZMX, SEQ, LEN, and text prescriptions can be imported. Unsupported data is retained with compatibility information or reported explicitly. STEP export is for mechanical exchange and is not a complete optical-project save. Use Recover Unsaved Project from Help after an abnormal exit.",
                "対応範囲の ZMX、SEQ、LEN、テキスト処方をインポートできます。未対応データは互換情報を保持するか明示的に通知します。STEP は機械交換用で、完全な光学プロジェクト保存ではありません。異常終了後はヘルプの未保存プロジェクト復元を使用します。"));

        yield return Chapter("sequential-model", "系统建模", "System Modeling", "システムモデリング", "顺序系统与镜头数据", "Sequential Systems and Lens Data", "シーケンシャル系とレンズデータ",
            "设置系统级条件并编辑物面、光学面、光阑面和像面。", "Set system-level conditions and edit object, optical, stop, and image surfaces.", "システム条件を設定し、物体面、光学面、絞り面、像面を編集します。",
            S("镜头缩放与长度单位", "Scale Lens and length units", "レンズのスケーリングと長さ単位",
                "设置 → 镜头工具 → 镜头缩放：因子缩放要求正的有限倍率，包含所选起始面与终止面，并同时处理全部配置及拾取关系，可一次撤销。选择全部表面时还缩放系统孔径和高度视场。波长、材料、膜层厚度、角度与评价目标不变；GRIN、相位或未声明量纲的几何会在修改前拒绝。单位换算只切换镜头表在 mm、cm、m、in 下的长度显示和输入，实际尺寸与内部 mm 不变；其他参数和分析仍使用明确标注的单位。单位随原生工程保存。",
                "Settings → Lens Tools → Scale Lens: Factor mode requires a positive finite factor, includes the first and last surfaces, and updates all configurations and pickups in one undoable operation. A full-surface range also scales the system aperture and height fields. Wavelengths, materials, coating thicknesses, angles and merit targets stay unchanged; GRIN, phase models and geometry without declared dimensions are rejected before editing. Unit mode changes lens-table length display and input between mm, cm, m and in while preserving physical size and internal mm. Other editors and analyses retain their labeled units. Native projects retain the unit choice.",
                "設定 → レンズツール → レンズのスケーリングでは正の有限倍率を指定します。開始面と終了面を含め、全構成とピックアップを一括更新し、1 回で元に戻せます。全面を選ぶとシステム開口と高さ視野も拡大縮小します。波長、材料、膜厚、角度、評価目標は保持し、GRIN、位相モデル、寸法定義のない形状は変更前に拒否します。単位換算はレンズ表の表示・入力を mm、cm、m、in 間で変更し、実寸と内部 mm は保持します。他の編集・解析は明示された単位を使い、単位選択はネイティブ形式に保存します。"),
            S("表面绘图与行颜色", "Surface drawing and row colors", "面の描画と行の色",
                "表面属性的类型页可设置表面颜色、绘制不透明度和行颜色，支持预设、自定义 #RRGGBB 及恢复默认。绘图页可隐藏光线段、跳过绘图节点、隐藏表面或边缘、显示局部坐标轴及原点，并设置边缘连接与绘图精度。跳过只改变绘图连接，物理追迹仍经过该面；不透明度不改变材料透过率。应用后二维、三维与实体视图使用同一设置，支持撤销和工程保存。",
                "Surface Properties → Type sets surface color, drawing opacity and table row color using presets, custom #RRGGBB or defaults. Drawing controls hide ray segments, skip drawing nodes, hide surfaces or edges, show local axes/origins, and select edge connections and drawing precision. Skipping changes drawing connections only; physical tracing still visits the surface, and opacity does not change material transmission. Applied settings are shared by 2D, 3D and solid views, support undo and are retained in native projects.",
                "面プロパティの種類ページで面色、描画不透明度、表の行色をプリセット・#RRGGBB・既定値から選びます。描画ページでは光線区間、描画節点、面、外縁の表示、局所座標軸・原点、縁の接続、描画精度を設定します。節点の省略は描画接続だけに作用し、物理追跡は面を通ります。不透明度は材料透過率を変えません。2D・3D・ソリッド表示は同じ適用値を使い、元に戻す操作とネイティブ保存に対応します。"),
            S("三维布局与实体模型", "3D Layout and Solid Model", "3D レイアウトとソリッドモデル",
                "三维布局以线框显示镜片边缘、面截线和真实三维光线。实体模型单独提供实体、透明、线框及剖切。两者共用实际三维几何：按各面的局部坐标计算完整矢高，再变换到全局，保留偏心、倾斜和非旋转对称形状；机械延伸区保持局部平肩。剖切封口来自实体网格与切面的真实交线。二维、三维布局与实体模型均支持在共同全局坐标系中叠加所有结构。当前尚未提供完整光线模式、结构平移排布、光瞳显示或三轴数值旋转设置。",
                "3D Layout shows lens rims, surface meridians and real 3D rays as an engineering wireframe. Solid Model separately provides solid, transparent, wireframe and section views. Both use the same geometry: evaluate full local surface sag, then transform points to global coordinates, preserving decenter, tilt and non-rotational shapes. Mechanical extensions retain flat local shoulders. Section caps follow actual mesh/plane intersections. 2D Layout, 3D Layout and Solid Model support all-configuration overlays in a common global coordinate system. Full ray-pattern choices, translated configuration arrangements, pupil display and numeric three-axis rotation settings remain unavailable.",
                "3D レイアウトはレンズ外縁、面の断面線、実際の 3D 光線をワイヤーフレームで表示します。ソリッドモデルではソリッド、透明、ワイヤーフレーム、断面を選択できます。両者は各面のローカル座標で完全なサグを計算してグローバル座標へ変換し、偏心、傾斜、非回転対称形状を保持します。機械的拡張部はローカル平肩を保持し、断面の封口はメッシュと切断平面の交線から生成します。2D・3D レイアウトとソリッドモデルは共通グローバル座標で全構成を重ね合わせます。光線パターンの全選択肢、構成の平行移動配置、瞳表示、3 軸の数値回転設定は未提供です。"),
            S("系统属性", "System properties", "システムプロパティ",
                "系统孔径支持入瞳直径、像方 F 数、物方数值孔径和按光阑面尺寸浮动。视场与波长卡片定义采样点、权重和主波长；环境与偏振设置会影响相应计算路径。",
                "System aperture supports entrance-pupil diameter, image-space F/#, object-space numerical aperture, and floating by stop-surface size. Field and wavelength cards define samples, weights, and the primary wavelength; environment and polarization affect applicable calculations.",
                "システム開口は入射瞳径、像側 F ナンバー、物体側開口数、絞り面サイズ連動に対応します。視野と波長カードはサンプル、重み、主波長を定義し、環境と偏光は対応する計算に影響します。"),
            S("视场数据编辑器", "Field Data Editor", "視野データエディター",
                "顺序模式下，打开“设置 → 视场编辑器”。双击单元格编辑标注、X、Y、权重、瞳孔偏移 VDX/VDY、渐晕 VCX/VCY 和瞳孔旋转角（度）。点击图边缘的“视场图”条可收起或展开图形。按 Enter 提交，Esc 还原。点选视场图上的点可定位对应行。坐标按视场类型显示度或毫米。可用结构箭头切换当前配置。",
                "In sequential mode, open Settings → Field Editor. Double-click to edit the label, X, Y, weight, pupil decenter (VDX/VDY), compression (VCX/VCY) or pupil rotation in degrees. Click the Field Map strip to collapse or expand the plot. Enter commits and Esc cancels. Click a point to select its row. Coordinates use degrees or millimeters according to the field type. Use the configuration arrows to switch configurations.",
                "順次モードで「設定 → 視野エディター」を開きます。セルをダブルクリックしてラベル、X、Y、重み、瞳の偏心 VDX/VDY、圧縮 VCX/VCY、瞳回転（度）を編集します。「視野図」バーでグラフを開閉できます。Enter で確定し、Esc で元に戻します。視野図の点を選ぶと対応する行が選択されます。単位は視野タイプに応じて度または mm です。矢印で構成を切り替えます。"),
            S("镜头数据编辑器", "Lens Data Editor", "レンズデータエディター",
                "每行表示一个表面。编辑面型、曲率半径、厚度、材料、膜层、净口径、延伸区、机械半径和圆锥系数；右键单元格设置变量或求解。表面属性区提供几何、材料、膜层、偏振和导入状态的详细编辑。",
                "Each row represents a surface. Edit type, radius, thickness, material, coating, clear semi-diameter, extension zone, mechanical radius, and conic; use cell context menus for variables and solves. Surface Properties provides detailed geometry, material, coating, polarization, and import-state editing.",
                "各行は 1 面を表します。面タイプ、曲率半径、厚さ、材料、コーティング、有効半径、拡張領域、機械半径、円錐係数を編集し、セルのコンテキストメニューで変数やソルブを設定します。面プロパティでは詳細設定を行います。"),
            S("整行选择与颜色", "Row selection and colors", "行の選択と色",
                "左上角表头右下方的小实心直角三角形表示全选。点击整个表头，或聚焦后按 Enter，可选择全部表面，包括屏幕外的行；点击不会排序。默认行色按实际光学属性识别：反射镜为浅青绿色，坐标间断参考面为紫灰色，其他材料面为浅蓝色，普通面沿用主题底色。坐标参考面优先保留紫灰提示。表面属性中手动指定的行颜色覆盖自动配色；恢复默认颜色后重新按类型显示。悬停、选中与当前单元格焦点保留各自反馈。",
                "The small filled right triangle at the bottom-right of the top-left header means Select All. Click anywhere in that header, or focus it and press Enter, to select every surface, including off-screen rows; this does not sort the table. Default row colors follow optical properties: mirrors use pale teal, coordinate-reference surfaces use muted violet, other material surfaces use pale blue, and ordinary surfaces use the theme background. Coordinate references retain the violet cue. A custom row color in Surface Properties overrides automatic coloring; Default Color restores it. Hover, selection and current-cell focus retain their own feedback.",
                "左上見出しの右下にある小さな塗りつぶし直角三角形は全選択を表します。見出し全体をクリックするか、フォーカス後に Enter を押すと、画面外を含む全ての面を選択します。並べ替えは行いません。既定の行色は光学属性に従い、反射鏡は淡い青緑、座標参照面は落ち着いた紫、その他の材料面は淡い青、通常面はテーマの背景色です。座標参照面は紫を優先します。面プロパティで指定した行色は自動配色を上書きし、既定色に戻すと属性による配色に戻ります。ホバー、選択、現在セルのフォーカス表示を保持します。"),
            S("导入后的厚度差异", "Imported thickness differences", "インポート後の厚さ差分",
                "没有登记操作数行的导入模型也会显示有限的厚度差异。例如 Zoom 镜头的表面 8 和 15 会显示为 THIC 行，厚度可编辑，但不自动分配 Op# 或更改拾取、评价函数引用。设置变量或拾取前，需新增对应类型和表面号的操作数行；登记后不会重复显示该差异。",
                "Imported models also show finite thickness differences even without registered operand rows. For example, Zoom surfaces 8 and 15 appear as editable THIC rows without automatically assigning an Op# or changing pickup or merit-function references. Add the matching operand type and surface before using variables or pickups; a registered parameter is not duplicated as a difference row.",
                "オペランド行が未登録でも、インポートしたモデルの有限な厚さ差分を表示します。例えば Zoom の面 8・15 は編集可能な THIC 行として表示され、Op# の自動割当てやピックアップ・評価関数参照の変更は行いません。変数・ピックアップの利用前に対応するタイプと面のオペランド行を追加してください。登録済みのパラメーターは差分行に重複表示しません。"),
            S("多配置", "Multi-configuration", "マルチコンフィグレーション",
                "镜头数据表上方的工具栏在浅色主题中使用蓝灰底色，结构切换位于工具栏正中央，表面属性保留在左侧；空间不足时结构切换移到下一行并保持居中，不缩小字体。结构序号以粗体显示在左右箭头中间，按钮切换活动结构，孔径、处方和视图同步刷新。顶部“设置 → 系统 → 多重结构”默认打开操作数行、结构列的矩阵；活动结构列带 *，可用箭头或双击列标题激活结构。单击数值选中单元格，双击或展开属性后编辑数值、变量和拾取；无效或未应用输入会阻止切换，先应用或还原。APER 显示各结构的真实系统孔径，只读且不占用 Op#，通过系统选项修改；可编辑操作数行号和拾取/评价函数引用不变。镜头页切换前提交有效输入，错误可修正或按 Esc 还原。二维图、三维布局和实体模型顶部设置和刷新旁的结构下拉框提供 1 / N、2 / N…及“所有结构”，单结构隐藏。选择所有结构时，全部真实镜片和光线在共同全局坐标系中叠加，不额外平移；默认按结构给光线着色并显示图例，底部摘要给出各结构的参数范围。打开时跟随活动结构；手动选择后仅固定各自视图，镜片、光线和摘要一起更新，不激活主工程其他结构。重置设置或换文件后恢复跟随。先确认所选结构再分析、优化或导出。",
                "The Light theme uses a blue-gray Lens Data header. Configuration navigation is centered across it, with Surface Properties on the left. When space is limited, navigation moves to a centered second row without reducing font size. The configuration position is bold and sits between the arrows, which switch the active configuration and refresh aperture, prescription and views. Settings → System → Multi-Configuration opens an operand-row, configuration-column matrix; * marks the active column. Use arrows or double-click a column header to activate it. Click a value to select a cell, then double-click or expand Properties to edit values, variables and pickups. Apply or restore pending input before switching. APER shows each configuration's real system aperture read-only; edit it in System Options. It has no Op# and does not shift editable operand, pickup or merit-function references. Lens Data commits valid input before switching; correct errors or restore with Esc. The 2D, 3D Layout and Solid Model toolbars each have a configuration picker beside Settings and Refresh, offering 1 / N, 2 / N, and so on, plus All Configurations; it is hidden for one configuration. All Configurations overlays the real lenses and rays in a shared global coordinate system without added translation. By default, rays use configuration colors with a legend, and the summary shows per-configuration parameter ranges. It initially follows the active configuration. A manual selection pins this view only and updates lenses, rays and summary together without activating another workspace configuration. Reset settings or open another file to follow the active configuration again. Confirm the selected configuration before analysis, optimization or export.",
                "ライトテーマのレンズデータヘッダーは青灰色です。構成切替はヘッダー全体の中央に配置し、面プロパティは左側に残します。狭い場合は構成切替を次の行の中央に移し、文字サイズを維持します。構成番号は左右の矢印の間に太字で表示します。左右ボタンでアクティブ構成を切り替え、開口・処方・ビューを更新します。「設定 → システム → マルチコンフィグレーション」はオペランドが行、構成が列の行列を初期表示し、アクティブ列に * を付けます。矢印または列見出しのダブルクリックで構成を切り替えます。値をクリックしてセルを選択し、ダブルクリックまたはプロパティ展開で値・変数・ピックアップを編集します。切替前に入力を適用または復元してください。APER は各構成の実際のシステム開口を読み取り専用で表示し、システムオプションで編集します。Op# を消費せず、編集行やピックアップ・評価関数参照は変わりません。レンズデータでは有効な入力を切替前に確定し、エラーは修正または Esc で復元します。2D ビュー・3D レイアウト・ソリッドモデルの設定と更新の横に、1 / N、2 / N…および「すべての構成」を選べる構成リストがあります。単一構成では非表示です。全構成では実際のレンズと光線を共通グローバル座標で追加の平行移動なしに重ね合わせます。既定では光線を構成別に色分けし、凡例と構成ごとのパラメーター範囲を表示します。初期状態はアクティブ構成に追従し、手動選択後はこのビューのみ固定してレンズ・光線・概要を更新します。主工程の構成は変更しません。設定のリセットまたはファイルの切替で追従に戻ります。解析・最適化・出力前に選択構成を確認してください。"));

        yield return Chapter("non-sequential-model", "系统建模", "System Modeling", "システムモデリング", "非序列对象、光源与探测器", "Non-Sequential Objects, Sources, and Detectors", "ノンシーケンシャルオブジェクト、光源、検出器",
            "建立基于对象、相交路径、光源和探测器的系统。", "Build systems based on objects, intersection paths, sources, and detectors.", "オブジェクト、交差経路、光源、検出器に基づく系を構築します。",
            S("对象模型", "Object model", "オブジェクトモデル",
                "对象数据编辑器定义对象类型、位置、姿态、材料、尺寸和对象专用参数。对象顺序不是顺序模式的面顺序；光线按实际相交、散射、反射、折射和终止条件传播。",
                "Object Data defines object type, position, orientation, material, dimensions, and object-specific parameters. Object order is not a sequential surface order; rays propagate through actual intersections, scattering, reflection, refraction, and termination rules.",
                "オブジェクトデータは種類、位置、姿勢、材料、寸法、固有パラメーターを定義します。並び順は面順ではなく、光線は実際の交差、散乱、反射、屈折、終了条件で伝搬します。"),
            S("追迹与结果", "Tracing and results", "追跡と結果",
                "在光源属性中设置分析射线数，在场景设置中调整追迹限制、随机种子和散射。追迹控制可选择光源、分裂模式、偏振和相干探测。展开高级设置可筛选路径。只查看探测器结果时可取消勾选“保存光线数据库”。追加追迹、路径分析和相机分析需要完整数据库。",
                "Set analysis ray counts in source properties and trace limits, the random seed and scattering in scene settings. In Trace Control, choose the source, splitting, polarization and coherent detection. Expand Advanced settings to filter paths. Clear Save ray database for detector results only. Appending traces, path analysis and camera analysis require a full database.",
                "光源のプロパティで解析光線数を、シーン設定で追跡上限、乱数シード、散乱を設定します。追跡設定で光源、分岐モード、偏光、コヒーレント検出を選びます。詳細設定で経路を絞り込めます。検出器結果だけが必要な場合は「光線データベースを保存」をオフにします。追加追跡、経路解析、カメラ解析には完全なデータベースが必要です。"));

        yield return Chapter("analyses", "分析与结果", "Analyses and Results", "解析と結果", "运行和解释分析", "Run and Interpret Analyses", "解析の実行と解釈",
            "统一理解报告、光线、像差、波前、PSF、MTF、能量和图像分析。", "A common workflow for reports, rays, aberrations, wavefront, PSF, MTF, energy, and image analyses.", "レポート、光線、収差、波面、PSF、MTF、エネルギー、画像解析に共通する手順です。",
            S("分析页面", "Analysis pages", "解析ページ",
                "从分析功能区选择类型后，页面使用当前工程快照。设置视场、波长、采样、参考、偏振等参数并运行；工程修订变化后旧结果会失效或清除。锁定页面只控制更新行为，不改变计算定义。",
                "Choose an analysis from the ribbon to create a page using the current project snapshot. Set field, wavelength, sampling, reference, polarization, and other parameters, then run it. Old results become stale or clear after a project revision. Page lock controls updating, not calculation definitions.",
                "リボンから解析を選ぶと現在のプロジェクトスナップショットを使用するページが作成されます。視野、波長、サンプリング、基準、偏光などを設定して実行します。プロジェクト変更後、古い結果は無効化または消去されます。ロックは更新のみを制御します。"),
            S("查看计算进度", "Monitoring a calculation", "計算の進行状況",
                "局部优化、公差分析和图像模拟等任务超过半秒时会显示进度。点“收起”可在工作区顶部继续查看状态，并对照上一次结果。“展开”恢复居中显示。若当前阶段没有可计量的总量，进度条只表示任务仍在运行。取消后请等待任务退出。",
                "For tasks such as local optimization, tolerancing and image simulation, progress appears after half a second. Collapse the panel to compare the previous result while monitoring the task at the top of the workspace. Expand it to return to the center. A moving bar without a total indicates activity. After cancellation, wait for the task to finish.",
                "局所最適化、公差解析、画像シミュレーションなどが0.5秒を超えると進行状況を表示します。折りたたむと上部で進捗を見ながら前の結果と比較できます。展開すると中央に戻ります。総量が不明な段階ではバーは処理中を示します。キャンセル後は終了を待ってください。"),
            S("分析结构选择", "Analysis configuration selection", "解析の構成選択",
                "顺序分析的设置在多结构文件中显示“结构”，单结构时整项隐藏。“当前的”跟随活动结构，“1 / N、2 / N…”固定计算指定结构，不切换镜头数据。支持比较的分析还提供“所有”：点列、光线像差、MTF、RMS、能量等按结构叠加，结构矩阵按视场行、结构列显示。图例可独立开关；多结构结果的 CSV 保留独立结构号列。相干、偏振及多结构组合的实际支持范围以该分析的设置和提示为准；普通多波长强度叠加不等于相干电场叠加。结构或文件变化后选项会更新，旧结果标记过期或清除。",
                "Sequential analysis settings show Configuration only for documents with multiple configurations. Current follows the active configuration; 1 / N, 2 / N, etc. pin the analysis to a configuration without switching Lens Data. Supported comparisons also offer All: spot, ray-fan, MTF, RMS and energy results are overlaid, while Configuration Matrix uses field rows and configuration columns. Legends toggle independently and multi-configuration CSV results include a configuration-number column. Check the settings and scope notes for supported coherent, polarization, and multi-configuration combinations; ordinary polychromatic intensity addition is not coherent field summation. Options update when configurations or files change, and old results become stale or clear.",
                "順次解析では構成が複数ある場合のみ設定に構成が表示されます。現在の構成はアクティブな構成に追従し、1 / N、2 / N などはレンズデータを切り替えずに指定構成を計算します。対応する比較では、すべてを選ぶとスポット、光線収差、MTF、RMS、エネルギーを重ね合わせ、構成マトリクスは視野行・構成列で表示します。凡例を個別に切り替え、CSV に構成番号を保持します。コヒーレンス・偏光・複数構成の組合せは解析ごとの設定と制限を確認します。多波長の強度加算は電場のコヒーレント加算とは異なります。構成やファイルの変更で選択肢を更新し、古い結果を無効化または消去します。"),
            S("光线瞄准的继承", "Inherited ray aiming", "光線照準の継承",
                "分析使用工程保存或导入的光线瞄准状态。点列与离焦点列、几何 MTF、非相干照度、辐射强度、实像高转换，以及图像模拟的常规光线采样均沿用该状态；惠更斯 MTF 的显示约定与瞄准分别生效。单光线分析仍可使用其明确的独立瞄准选项。专用光阑积分和几何参考探针按各自定义处理，不能只为增加光线数量而统一改成强制瞄准。修改工程后重新计算，并在提供该字段的结果数据中核对实际瞄准状态。",
                "Analyses use the ray-aiming state saved in or imported into the project. Spot and through-focus spot diagrams, geometric MTF, incoherent irradiance, radiant intensity, real-image-height conversion and ordinary image-simulation ray sampling inherit it. Huygens MTF presentation conventions and aiming apply independently. Single Ray Trace retains its explicit independent aiming option. Specialized stop integrals and geometric reference probes follow their own definitions; do not force aiming merely to increase ray count. Recompute after project changes and check the actual aiming state in result data where that field is provided.",
                "解析は工程に保存またはインポートされた光線照準状態を使用します。スポット・デフォーカススポット、幾何 MTF、非コヒーレント放射照度、放射強度、実像高変換、画像シミュレーションの通常の光線サンプリングはこの状態を継承します。ホイヘンス MTF の表示規約と照準は独立です。単一光線追跡には明示的な個別照準設定があります。専用の絞り積分や幾何基準プローブは各定義に従い、光線数を増やすためだけに照準を強制しません。工程変更後は再計算し、該当項目を持つ結果データで実際の照準状態を確認します。"),
            S("离焦点列与结果对照", "Through-focus spots and result comparisons", "デフォーカススポットと結果比較",
                "有焦像方的离焦点列默认显示 −2Δ、−Δ、0、+Δ、+2Δ 五个离焦面；步长 Δ 为 50 µm 时，对应 −100、−50、0、+50、+100 µm。各面使用同一入瞳采样和工程瞄准策略，在各自离焦位置检验真实口径与有效光线。主光线参考与标准点列采用一致的参考定义。比较时核对结构、表面、视场、波长及权重、采样图案与密度、参考、偏振、离焦步长和瞄准状态，并确认 RMS/GEO 的单位与统计权重。真实渐晕和遮挡可能使有效点数减少；点数多不等于精度更高。",
                "For focused image space, Through-Focus Spot defaults to five planes: −2Δ, −Δ, 0, +Δ and +2Δ. A 50 µm step gives −100, −50, 0, +50 and +100 µm. Each plane uses the same pupil sampling and project aiming policy, with real apertures and ray validity evaluated at that defocus. Chief-ray reference follows the same definition as Standard Spot. Match configuration, surface, fields, wavelengths and weights, sampling pattern and density, reference, polarization, defocus step and aiming state before comparing results. Check RMS/GEO units and statistical weights. Real vignetting and obscuration may reduce valid point counts; more points alone do not imply higher accuracy.",
                "有焦点の像側では、デフォーカススポットの既定表示は −2Δ、−Δ、0、+Δ、+2Δ の 5 面を示します。刻み Δ が 50 µm なら −100、−50、0、+50、+100 µm です。各面は同じ瞳サンプリングと工程の照準方針を使用し、そのデフォーカス位置で実開口と光線の有効性を評価します。主光線基準は標準スポットと同じ定義に従います。比較時は構成、面、視野、波長と重み、サンプリングの配置と密度、基準、偏光、デフォーカス刻み、照準状態を揃え、RMS/GEO の単位と統計重みも確認します。実際のケラレや遮蔽により有効点数が減る場合があり、点数の多さだけでは精度を示せません。"),
            S("单位与导出", "Units and export", "単位とエクスポート",
                "以坐标轴和结果元数据给出的物理量与单位为准，不从标题文字猜测单位。导出数据前确认活动配置、结果修订、归一化、参考波长和采样密度。完整分析命令见本指南的“完整分析参考”。",
                "Use the quantities and units published by axes and result metadata; do not infer units from titles. Before export, confirm active configuration, result revision, normalization, reference wavelength, and sampling density. See Complete Analysis Reference for every analysis command.",
                "軸と結果メタデータが示す物理量・単位を使用し、タイトルから推測しないでください。エクスポート前に構成、結果リビジョン、正規化、基準波長、サンプリング密度を確認します。全解析は完全解析リファレンスを参照してください。"));

        yield return Chapter("optimization", "设计与验证", "Design and Verification", "設計と検証", "优化与评价函数", "Optimization and Merit Functions", "最適化とメリット関数",
            "建立变量和评价函数，选择优化器并检查约束。", "Create variables and merit functions, choose an optimizer, and inspect constraints.", "変数とメリット関数を作成し、最適化手法を選び、制約を確認します。",
            S("变量与操作数", "Variables and operands", "変数とオペランド",
                "可从镜头数据单元格、表面属性或批量命令设置曲率、厚度及支持参数为变量。评价函数编辑器用操作数、目标、权重和启用状态定义目标；操作数帮助列出每个代码的定义、参数和计算支持状态。",
                "Set radii, thicknesses, and supported parameters as variables from Lens Data cells, Surface Properties, or batch commands. The Merit Function Editor defines goals with operands, targets, weights, and enabled states. Operand Help documents every code, parameter, and calculation-support state.",
                "レンズデータセル、面プロパティ、または一括コマンドで曲率、厚さ、対応パラメーターを変数にします。メリット関数エディターはオペランド、目標、重み、有効状態で目標を定義します。オペランドヘルプに各コードの定義と対応状態があります。"),
            S("批量编辑操作数", "Editing multiple operands", "オペランドの一括編集",
                "单击行号，再按住 Shift 选连续行或按住 Ctrl 逐行增减。右键单击选区可复制、粘贴或删除。评价函数和公差表按原顺序插入副本。这两个表都可按 Ctrl+C 复制所选行，按 Ctrl+V 在目标选区下方粘贴。macOS 用 ⌘C 和 ⌘V。编辑单元格文字时只复制、粘贴文本。多重结构表只向兼容行写入各结构的值，目标行仍绑定原参数。",
                "Click a row number. Shift-click to extend a range or Ctrl-click to toggle individual rows. Right-click within the selection to copy, paste or delete. The merit and tolerance editors insert copies in source order. In either editor, press Ctrl+C to copy rows and Ctrl+V to paste below the selection (⌘C and ⌘V on macOS). During text editing these keys act on text only. In the multi-configuration editor, paste writes configuration values into compatible rows and retains the target parameter bindings.",
                "行番号を選び、Shift を押しながら範囲を指定するか、Ctrl を押しながら個別に選択を切り替えます。選択範囲を右クリックしてコピー、貼り付け、削除を行います。評価関数と公差表には元の順で挿入されます。どちらの表でも Ctrl+C で行をコピーし、Ctrl+V で選択範囲の下に貼り付けます。macOS では ⌘C と ⌘V を使用します。セルの文字編集中はテキストだけが対象です。多重構成表では互換行に各構成の値を書き込み、貼り付け先のパラメーターとの対応を保ちます。"),
            S("局部优化", "Local optimization", "局所最適化",
                "在“优化”页选择“执行优化”查看目标、变量和初始评价值。五种算法都能并行试算，内核数目是并发上限。点击“开始”后，自动模式按收敛情况停止，安全上限为 1000 次。结束时查看停止原因。手动次数为迭代上限。“停止”丢弃本次试算。“保存”和“载入”只处理优化设置。",
                "Choose Optimize → Run Optimization to inspect targets, variables and initial merit. Cores limits concurrent trials for all five algorithms. Select Start. Auto uses convergence checks with a safety limit of 1000 iterations. Manual counts are upper limits. Check the reason shown at the end. Stop discards the trial. Save and Load affect settings only.",
                "「最適化の実行」で目標、変数、初期メリット値を確認します。5手法ともコア数を上限に並列評価します。「開始」を押すと自動では収束状況に応じて停止します（安全上限1000回）。手動の回数は上限です。終了時に停止理由を確認してください。「停止」は試行を破棄します。保存と読み込みは設定のみが対象です。"),
            S("快速调整", "Quick Adjust", "クイック調整",
                "在“优化 → 快速调整”选择一个面及厚度、半径或曲率。选择后续评价面，以光斑或出射角 RMS 为标准。设置包含当前值的上下限后点“试算”，比较当前值和试算值。点“应用”才会修改镜头，可撤销。修改工程后需要重新试算。",
                "Open Optimize → Quick Adjust and choose a surface and its thickness, radius or curvature. Choose a later surface and spot or outgoing angle RMS. Set limits around the current value and select Preview. Apply commits an improvement in one undoable step. Preview again if the design changes.",
                "「最適化 → クイック調整」で面と厚さ、半径または曲率を選択します。後続の評価面とスポットまたは出射角の RMS を指定し、現在値を含む上下限で試算します。適用すると変更が反映され、元に戻せます。設計を変更した場合は再度試算してください。"),
            S("执行优化", "Run optimization", "最適化の実行",
                "快速聚焦用于焦面调整；DLS、随机扰动、优化向导、滑块和可视化优化器服务于不同设计阶段。运行前保存工程并检查变量边界、玻璃选择和评价函数；比较优化前后处方及多个分析，不只看单一评价值。",
                "Quick Focus adjusts focus. DLS, random perturbation, the optimization wizard, sliders, and the visual optimizer serve different design stages. Save first and inspect variable bounds, glass choices, and the merit function; compare prescriptions and multiple analyses before and after, not only one merit value.",
                "クイックフォーカスは焦点調整用です。DLS、ランダム摂動、最適化ウィザード、スライダー、可視化最適化は段階に応じて使います。事前保存し、変数境界、ガラス、メリット関数を確認し、単一値だけでなく処方と複数解析を比較します。"));

        yield return Chapter("tolerancing", "设计与验证", "Design and Verification", "設計と検証", "公差、制造与图纸", "Tolerancing, Manufacturing, and Drawings", "公差、製造、図面",
            "从公差定义到良率、可加工性和光学图纸的完整链路。", "The complete path from tolerance definitions to yield, manufacturability, and optical drawings.", "公差定義から歩留まり、製造性、光学図面までの流れです。",
            S("公差流程", "Tolerance workflow", "公差ワークフロー",
                "在公差数据编辑器中定义参数、分布、上下限、补偿量和评价指标，保存后运行分析。目录玻璃的 TABB 要求全部工作波长在 300–2500 nm 内。在公差分析设置中选择三项或五项拟合，可在数据查看器中核对系数与残差。数据查看器、报告、直方图和良率页面分别提供试验明细、文本汇总、分布和同时通过全部限值的总体良率。",
                "Define parameters, distributions, limits, compensators, and metrics in the Tolerance Data Editor, save, then run. TABB on catalog glass requires all wavelengths to be within 300–2500 nm. Select a three- or five-term fit in Setup to see coefficients and residuals in the viewer. Data Viewer, Report, Histogram, and Yield provide trial details, text summaries, distributions, and overall yield requiring simultaneous passage of all limits.",
                "公差データエディターでパラメーター、分布、限界、補償量、評価指標を定義して保存後に実行します。カタログガラスの TABB では全波長を 300–2500 nm に設定します。設定で 3 項または 5 項の近似を選ぶと、ビューアーで係数と残差を確認できます。データ表示、レポート、ヒストグラム、歩留まりは試行詳細、要約、分布、全限界同時合格率を示します。"),
            S("单片分析", "Lens DFM", "単レンズ分析",
                "在可加工性评估中选片，移动鼠标对照剖面和径向厚度。缺少成品外径时仅预览共同净口径。按图纸输入外径和直径总余量，点“重新评估”。选择带半径的检查项可定位风险，导出 CSV 包含所有镜片。临时外径不会修改处方。在“几何筛查”中点击“设置”调整五项阈值，点“确定”重新筛查。",
                "Select a lens in Manufacturability Assessment. Move the pointer to compare the section and thickness. When the finished OD is missing, only the common clear aperture is shown. Enter the OD and total diameter allowance and reassess. Select a check with a radius to locate it. CSV includes all lenses. Temporary sizes leave the prescription unchanged. In Geometry screening, select Settings to edit the five limits. Select OK to run the checks again.",
                "製造性評価でレンズを選び、ポインターを動かして断面と厚さを比較します。仕上げ外径がないときは共通有効径のみを表示します。外径と直径加工代を入力して再評価します。半径のある行を選ぶと位置が表示されます。CSV は全レンズを含み、仮の外径は処方に反映されません。「形状チェック」の「設定」で五つのしきい値を調整し、「OK」で再評価します。"),
            S("制造输出", "Manufacturing output", "製造出力",
                "可加工性评估检查曲面域、边厚、材料和其他制造约束。打开“光学制图”，在页面内选择 ISO 10110 或老国标 GB/T 13323—1991；切换标准共用当前元件、尺寸和公差参数，并更新图纸。生成图纸或 STEP 前必须复核单位、口径、材料、膜层、基准和标准版本。",
                "Manufacturability Assessment checks surface domains, edge thickness, materials, and other constraints. Open Optical Drawings and select ISO 10110 or legacy GB/T 13323—1991 inside the page. Switching standards preserves the element, dimensions, and tolerances and updates the drawing. Verify units, apertures, materials, coatings, datums, and standard version before drawings or STEP export.",
                "製造性評価は曲面領域、縁厚、材料などを確認します。光学製図を開き、ページ内で ISO 10110 または旧規格 GB/T 13323—1991 を選択します。規格の切替時も素子、寸法、公差を維持し、図面を更新します。図面または STEP 前に単位、開口、材料、コーティング、基準、規格版を確認します。"));

        yield return Chapter("libraries", "资源与模块", "Resources and Modules", "リソースとモジュール", "材料库、镜头库与内置模块", "Libraries and Built-in Modules", "ライブラリと内蔵モジュール",
            "使用材料、商业镜头、初始结构、镀膜和装调功能。", "Use materials, commercial lenses, initial structure, coating, and alignment features.", "材料、商用レンズ、初期構成、コーティング、組立調整機能を使用します。",
            S("膜层库与透过率", "Coating library and transmittance", "コーティングライブラリと透過率",
                "顺序和非序列模式都可打开“数据库 → 膜层库”。选择工程膜层、示例或导入的 .coating.json，输入波长或从系统波长中选择，查看平均、S、P 偏振的透过率、反射率和吸收率。“逐波长数据”可导出 CSV。单角度功率表仅在表内插值，非序列分光膜只显示给定波长。导入到个人库不会修改工程。",
                "Open Database → Coating Library in either mode. Choose a project coating, example or imported .coating.json file, then enter a wavelength or select a system wavelength. Inspect T, R and A for average, S or P polarization and export the wavelength data as CSV. Single-angle tables interpolate within the original range. Discrete non-sequential coatings only support the listed wavelengths. Importing a personal coating leaves the project unchanged.",
                "両モードでデータベースからコーティングライブラリを開けます。プロジェクト、サンプル、取り込んだ .coating.json から選び、波長を入力するかシステム波長を選択します。平均、S、P ごとの透過率、反射率、吸収率を確認し、CSV に出力できます。単一角度表は表の範囲内で補間し、ノンシーケンシャルの離散分光膜は記載波長のみを表示します。個人用ライブラリへの取込ではプロジェクトを変更しません。"),
            S("玻璃公式与 Nd/Vd 重算", "Glass formulas and Nd/Vd calculation", "ガラスの分散式と Nd/Vd 再計算",
                "公式名称对应实际色散求值模型，系数标签随 Schott、Sellmeier 等定义变化；表格材料使用其折射率表。额外源系数保留并标注是否参与求值。计算 Nd/Vd 使用未舍入的 F、d、C 谱线折射率，计算值与目录参考值分开显示。有效波段或表格不覆盖、模型不支持、数据无效或零色散时显示具体状态，不用外推值补齐。此操作不修改玻璃或当前工程；复制报告保留来源、源系数与当前计算状态。",
                "The formula name identifies the actual dispersion evaluator; coefficient labels follow Schott, Sellmeier or the declared model, while tabulated materials use their index table. Extra source coefficients are retained and marked for use. Calculate Nd/Vd uses unrounded F, d and C line indices and separates calculated values from catalog references. Missing wavelength coverage, unsupported models, invalid data or zero dispersion produce explicit states rather than extrapolated replacements. This does not edit the glass or project; copied reports retain provenance, source coefficients and calculation state.",
                "式名は実際の分散評価モデルに対応し、係数名は Schott、Sellmeier などの定義に従います。表形式材料は屈折率表を使用します。追加の原係数は使用有無とともに保持します。Nd/Vd 再計算は丸め前の F・d・C 線屈折率を使い、計算値とカタログ参照値を分けます。波長範囲外、未対応モデル、無効データ、ゼロ分散では状態を示し、外挿で補いません。材料とプロジェクトは変更せず、コピーしたレポートは出典、原係数、計算状態を保持します。"),
            S("数据库", "Databases", "データベース",
                "材料库提供折射率、色散和透过率数据以及色散图、玻璃图和无热化玻璃图。镜头库、库存镜头查看与匹配用于浏览或引入目录处方；导入后应核对材料目录、单位、口径和有效波长范围。",
                "Material Library provides refractive-index, dispersion, and transmission data plus dispersion, glass, and athermal maps. Lens Library, Stock Lens Browser, and Matching browse or introduce catalog prescriptions. After import, verify catalogs, units, apertures, and valid wavelength ranges.",
                "材料ライブラリは屈折率、分散、透過率と各種マップを提供します。レンズライブラリ、在庫レンズ表示、照合でカタログ処方を利用できます。インポート後に材料カタログ、単位、開口、有効波長範囲を確認します。"),
            S("内置实验室", "Built-in laboratories", "内蔵ラボ",
                "AI 初始结构生成并筛选候选起始处方，光学镀膜设计编辑膜系并计算 R/T/A，光学装调处理装调测量与流程。它们都是主程序内置模块，数据边界各自明确；候选或实验结果仍需回到主工作台验证。",
                "AI Initial Structure generates and screens starting prescriptions, Optical Coating Design edits stacks and calculates R/T/A, and Optical Alignment supports alignment measurements and workflow. All are built-in modules with explicit data boundaries; candidates and experiments still require validation in the main workbench.",
                "AI 初期構成は開始処方を生成・選別し、光学コーティング設計は膜系と R/T/A、光学組立調整は測定と手順を扱います。すべて内蔵モジュールでデータ境界があり、結果はメインワークベンチで検証します。"),
            S("光机与杂散光", "Optomechanics and stray light", "光学機構と迷光",
                "先在装配剖面检查镜片支承、装入方向和通光。展开“外部平行光扫描”，设定角度和每方向光线数。在 PST 曲线选中峰值方向，点“查看来源光路”。表格列出各组功率，剖面显示组内到达功率最高的一条代表光线。可导出杂散光来源 CSV。",
                "Check lens support, insertion direction and clearances in the assembly section. Set the angles and rays per direction in the external parallel beam scan. Select a peak on the PST curve and inspect its source paths. The table reports group power. The section shows the ray with the highest received power in that group. Export the sources to CSV for comparison.",
                "組立断面でレンズの支持、挿入方向、光束の通過を確認します。外部平行光の走査で角度と方向ごとの光線数を設定し、PST 曲線のピークを選んで発生経路を確認します。表は各グループのパワー、断面はその中で到達パワーが最大の光線を示します。迷光源は CSV に出力できます。"),
            S("微纳光学设计", "Micro/Nano Optics", "マイクロ・ナノ光学設計",
                "打开参考模型，选中结构并以 nm 修改尺寸。点“应用”后查看更新的光谱。在“仿真”中选择 RCWA 或 FDTD。先在相同入射角、偏振和波长下比较结果。需要单点复查时，在“仿真区域”启用逐波长 Bloch FDTD，把起止波长设成相同的整数，例如 574 nm。结构和求解设置保存在独立的 .micro.json 文件中。",
                "Open a reference model, select a structure and edit its dimensions in nm. Apply the changes to update the spectrum. Choose RCWA or FDTD under Simulation. Match incidence, polarization and wavelength when comparing results. For one wavelength, enable wavelength-by-wavelength Bloch FDTD in the simulation region and set both endpoints to the same integer, for example 574 nm. Save geometry and solver settings in a separate .micro.json file.",
                "参照モデルを開き、構造を選択して寸法を nm で編集します。適用するとスペクトルが更新されます。シミュレーションで RCWA または FDTD を選び、入射角、偏光、波長をそろえて比較します。単一波長では計算領域で波長別 Bloch FDTD を有効にし、開始と終了を同じ整数値（例 574 nm）に設定します。構造と計算設定は独立した .micro.json に保存します。"),
            S("微纳光学设计 · 光栅设计与仿真", "Micro/Nano Optics · Grating Design and Simulation", "マイクロ・ナノ光学設計 · 回折格子設計とシミュレーション",
                "在实验室打开微纳光学设计，从分束器、光谱仪或亚波长示例开始。修改周期或线密度可联动计算，也可输入目标级次与出射角反算周期。正角朝局部 +Y。参数扫描针对目标级次。理想二元相位屏效率仅用于正入射、两侧折射率相同、周期至少为介质中波长 10 倍的透射光栅，不含偏振或界面损耗。空白效率代表不适用。设计单独保存为 JSON，CSV 同时包含各级和扫描结果。",
                "Open Micro/Nano Optics in Laboratory and choose a splitter, spectrometer or subwavelength example. Edit the period or groove density, or solve for period from an order and angle. Positive angles point toward local +Y. Sweeps follow the target order. Ideal binary phase efficiency requires normal transmission, equal surrounding indices and a period of at least 10 in-medium wavelengths. It omits polarization and interface losses. Blank efficiencies are unavailable. Save the design separately as JSON and export orders and sweeps together as CSV.",
                "ラボでマイクロ・ナノ光学設計を開き、分岐格子、分光器、サブ波長の例を選びます。周期と刻線密度は連動し、目標次数と角度から周期を逆算できます。正の角度は局所 +Y 方向です。掃引は目標次数を対象とします。理想バイナリ位相格子の効率は垂直入射、両側が等屈折率、周期が媒質内波長の 10 倍以上の透過型に限り、偏光と界面損失は無視します。空欄は適用外です。設計を JSON に保存し、各次数と掃引結果を CSV に出力します。"),
            S("初始结构界面与操作", "Initial structure workspace", "初期構造の操作画面",
                "初始结构的设置按系统、目标、搜索分成卡片。系统页的“从预设开始”载入目标，“来源与适配说明”保留来源及限制；目标页集中片数、总长和像质门槛，几何后焦、玻璃目录、口径光阑按需展开；搜索页集中算法与预算，AutoLens 参数、起始形式和追加细化预算分别折叠。收起分组不删除参数或恢复默认值。开始、预检查、停止保存与记录操作在顶部，细化和导出位于候选旁，实际光线和详情在下方。窄窗口上下排列并滚动访问，不改变计算与验收规则。",
                "Settings use System, Targets and Search cards. Start from a Preset loads targets; Source and Adaptations retains provenance and limits. Targets groups element count, track and quality gates, with expandable geometry/back focus, glasses/catalogs and aperture/stop sections. Search groups strategy and budgets, with separate AutoLens, starting-form and refinement sections. Collapsing does not remove inputs or reset values. Run, precheck, stop/save and record commands are above; refine/export are beside candidates; actual rays and details are below. Narrow windows stack and scroll without changing calculations or acceptance rules.",
                "設定はシステム、目標、探索のカードに整理されています。プリセットから目標を読み込み、出典と調整内容で制約を確認します。目標には枚数、全長、画質基準を集め、形状・バックフォーカス、ガラス・カタログ、口径・絞りを展開できます。探索には手法と予算があり、AutoLens、初期形態、追加改良は別々に展開します。折りたたんでも値は消去・初期化されません。実行・事前確認・停止保存・記録操作は上部、改良・出力は候補の横、実際の光線と詳細は下部です。狭いウィンドウでは上下配置とスクロールになり、計算や合格基準は変わりません。"),
            S("AutoLens 搜索", "AutoLens search", "AutoLens 探索",
                "AI 初始结构统一使用 AutoLens 的 C# 自动求导实现；旧信赖域、启发式及原生目标精修选项已隐藏。新建、预设搜索、继续运行和候选细化只使用 AutoLens，原生目标精修预算为零，固定启用实体光阑与光线瞄准。旧算法及混合算法记录可查看、比较和导出，不能继续运行或细化；重新开始会新建 AutoLens 实验，不改写旧记录。",
                "AI Initial Structure uses only managed AutoLens automatic differentiation. Former trust-region, heuristic and native target-polish choices are hidden. New and preset searches, resume and refinement disable native target polish and require a physical stop with ray aiming. Legacy and hybrid records remain available for viewing, comparison and export; they cannot resume or refine. Starting again creates a new AutoLens run and preserves the original record.",
                "AI 初期構成は AutoLens の C# 自動微分実装のみを使用します。従来の信頼領域法、ヒューリスティック、ネイティブ目標精修の選択肢は非表示です。新規・プリセット探索、再開、候補改良ではネイティブ目標精修を無効にし、実体絞りと光線照準を使用します。旧・混合アルゴリズムの記録は表示・比較・出力のみ可能で、再開・改良はできません。再実行では元の記録を保持して新しい AutoLens 実験を作成します。"),
            S("GPU 计算设备", "GPU compute device", "GPU 計算デバイス",
                "在搜索页选择自动（优先 GPU）、GPU 或 CPU。新窗口默认自动，支持可用 NVIDIA CUDA 显卡的双精度瞄准、追迹和批量梯度；无设备或 GPU 范围限制时自动模式用 CPU 并记录原因，强制 GPU 不可用则阻止开始。预设保留设备选择，记录恢复原模式，手动切换会新建实验。候选详情显示实际设备。适用面型的正式光线、瞄准和密集物理验收共用 Core 的 CUDA 路径；原采样、裁光与验收标准不变。少数延拓分支的 CPU 恢复会单独计数，完整流程提速以相同输入实测为准。",
                "Choose Automatic (prefer GPU), GPU or CPU on Search. New windows default to Automatic and use an available NVIDIA CUDA device for double-precision aiming, tracing and batched gradients. Automatic records CPU fallback when a device or supported range is unavailable; forced GPU blocks instead. Presets keep the selected device, saved runs restore their mode, and manual changes start a new experiment. Candidate details show the actual device. Eligible surfaces use shared Core CUDA functions for formal rays, aiming and dense physical validation, with unchanged sampling, clipping and acceptance criteria. CPU recovery on exceptional continuation branches is counted separately; whole-workflow speed is measured with identical inputs.",
                "探索ページで自動（GPU 優先）、GPU、CPU を選択します。新しい画面では自動が既定で、利用可能な NVIDIA CUDA GPU で倍精度の照準、追跡、勾配を並列計算します。利用不可や範囲制限時は自動で CPU に戻り理由を記録し、GPU 指定時は開始を停止します。プリセットは選択デバイスを保持し、記録は元のモードを復元します。手動変更は新実験になります。候補詳細に実際のデバイスを表示します。対応面型の光線、照準、密な物理判定は共有 Core の CUDA 関数を使い、サンプリングと判定基準を維持します。例外的な延拓の CPU 復旧を別に数え、探索全体の速度は同一入力で測定します。"),
            S("AutoLens 官方目标预设", "AutoLens official target presets", "AutoLens 公式目標プリセット",
                "在 AI 初始结构的系统页选择官方目标预设并点击载入，再预检查和开始形式搜索。五个条目包含广角、全画幅、20 随机种子协议、F/1.2 相机及 120° 手机目标适配。载入只设置参数并清除旧结果，不自动运行、不修改主工程。它们是原生 C# CPU 目标，而非官方成功处方；缺失参数均为明确的本地补充，来源说明保留正文与图片说明的冲突。每次默认上限为 4000 次评价和 1 分钟，另做完整口径物理复核。20 种子条目在界面载入首个种子，完整系列由专用验收工具验证。未达标候选不可当作可用设计。",
                "On the AI Initial Structure System tab, choose an official target, load it, preflight, and start form search. Five entries cover wide-angle, full-frame, a 20-seed protocol, and adapted F/1.2 camera and 120° mobile targets. Loading only sets parameters and clears stale results; it neither starts a search nor changes the main project. These are native C# CPU targets, not official successful prescriptions. Missing parameters are explicit local choices and conflicting upstream descriptions are documented. Each run defaults to 4000 evaluations and 1 minute, followed by independent full-aperture physical verification. The 20-seed entry loads its first seed in the UI; a dedicated validation tool runs the complete series. Failed candidates are not usable accepted designs.",
                "AI 初期構成のシステムタブで公式目標を選んで読み込み、事前確認後に形式探索を開始します。5 項目は広角、フルサイズ、20 シード検証、および F/1.2 カメラと 120° モバイルの調整版です。読み込みはパラメーター設定と古い結果の消去のみで、自動実行や主プロジェクトの変更は行いません。C# CPU の目標であり公式の成功処方ではありません。不足仕様はローカル補完として明記し、公式説明の矛盾も保持します。各実行の既定上限は 4000 評価・1 分で、全開口の独立物理検証を別途行います。20 シード項目は UI で最初のシードを読み込み、全件は専用ツールで検証します。不合格候補を使用可能な合格設計として扱わないでください。"));

        yield return Chapter("workspace", "操作参考", "Operation Reference", "操作リファレンス", "窗口、布局与快捷键", "Windows, Layouts, and Shortcuts", "ウィンドウ、レイアウト、ショートカット",
            "管理停靠页面、保存布局并使用键盘高效操作。", "Manage docked pages, save layouts, and work efficiently with the keyboard.", "ドッキングページ、レイアウト保存、キーボード操作を管理します。",
            S("页面与布局", "Pages and layouts", "ページとレイアウト",
                "页面可停靠、分栏、浮动、平铺、层叠、克隆或锁定。保存默认布局和槽位布局用于显式恢复；普通启动只加载当前模式规定的基础页面，不自动恢复分析页。关闭其他页会保留镜头数据等基础页面。",
                "Pages can dock, split, float, tile, cascade, clone, or lock. Saved default and slot layouts are restored explicitly; normal startup loads only the base pages defined for the current mode and does not restore analysis pages automatically. Close Other Pages preserves base pages such as Lens Data.",
                "ページはドッキング、分割、フロート、整列、カスケード、複製、ロックが可能です。既定・スロットレイアウトは明示的に復元します。通常起動は基本ページのみで解析ページを自動復元しません。他ページを閉じてもレンズデータ等は保持します。"),
            S("窄窗口与隐藏标签", "Narrow windows and hidden tabs", "狭いウィンドウと隠れたタブ",
                "命令栏放不下时，单击箭头可小步移动，长按可连续移动。也可用滚轮或按住左键横拖，松开即停在原处。通过“更多”切换隐藏的标签。分析设置在两列放不下时改为单列，可滚动参数，操作按钮留在下方。镜头数据表的标签列可手动调宽。文字被截断时，可悬停或用键盘聚焦查看全文。",
                "Click an arrow to reveal the next command or hold it to keep scrolling. You can also use the wheel or drag the toolbar horizontally with the left mouse button. It stops where you release it. Use More to select hidden tabs. Analysis settings stack into one column when necessary. Scroll the parameters while the action buttons stay below. You can resize the label column in Lens Data. Hover or focus a clipped label with the keyboard to read it in full.",
                "矢印をクリックすると隣のコマンドが表示され、長押しすると連続で移動します。ホイールまたは左ボタンでの横ドラッグでも移動でき、離した位置で止まります。「その他」から隠れたタブを選べます。幅が足りない場合、解析設定は1列になり、操作ボタンを下に残してパラメーターをスクロールできます。レンズデータのラベル列は手動で調整できます。省略された文字列はマウスを合わせるかキーボードでフォーカスして確認します。"),
            S("拖动页面与停靠预览", "Dragging pages and docking previews", "ページのドラッグとドッキングプレビュー",
                "拖动文档页签，或平铺/层叠页面标题左侧的名称，到其他文档区域。十字方向提示提供上、下、左、右分割；鼠标移到方向按钮后，半透明灰框显示松开后的区域和尺寸。移到有效的中央按钮可合并为标签页；Esc 取消本次拖动。页面内容和设置不因移动而重建。调整后可显式保存默认布局或布局槽位。",
                "Drag a document tab, or the name on the left of a tiled/cascaded page title, over another document area. The compass offers top, bottom, left, and right splits; hovering a direction shows a translucent gray frame for the resulting position and size. Use an available center target to merge as tabs; Esc cancels the drag. Moving a page preserves its content and settings. Save the default layout or a layout slot explicitly to reuse the arrangement.",
                "文書タブ、または整列・カスケードページのタイトル左側の名前を、別の文書領域へドラッグします。十字ガイドで上下左右に分割でき、方向ボタンに重ねると配置後の位置とサイズを半透明の灰色枠で表示します。有効な中央ボタンでタブにまとめ、Esc でドラッグを中止します。移動しても内容や設定は保持されます。再利用するには既定レイアウトまたはスロットへ明示的に保存します。"),
            S("系统选项与文档区域", "System options and document area", "システムオプションと文書領域",
                "默认系统选项固定在左侧并占满工作区高度。文档只在右侧文档区域分割或合并，拖放方向和灰框不跨越侧栏，也不能把文档合并到系统选项中。侧栏仍可通过原有操作固定或浮动，宽度保持 240–280 DIP。旧的显式保存布局会补全停靠分组，但保留原来的布局位置；需要回到默认排列时使用重置系统布局。",
                "By default, System Options stays docked on the left at the full workspace height. Documents split or merge only within the document area on the right; docking targets and gray previews do not span the sidebar, and documents cannot merge into System Options. Existing sidebar pin and float actions remain available, with its width constrained to 240–280 DIP. Older explicitly saved layouts receive docking groups without changing their saved positions; reset the system layout to return to the default arrangement.",
                "既定ではシステムオプションは左側にドッキングし、作業領域の高さ全体を使用します。文書の分割・結合は右側の文書領域内に限定され、方向ガイドと灰色枠はサイドバーをまたぎません。文書をシステムオプションに結合することもできません。サイドバーの固定・フロート操作と幅 240–280 DIP は維持されます。以前に明示保存したレイアウトにはドッキンググループを補い、保存位置は変更しません。既定配置に戻すにはシステムレイアウトをリセットします。"),
            S("分析图表自动适配", "Automatic plot fitting", "解析グラフの自動フィット",
                "调整分栏或页面尺寸后，绘图区域会重新布局；空间不足时，图形、坐标、图例和底部说明统一等比缩小，扩大页面后恢复正常比例。此适配不修改分析数据、单位或设置，也不重置手动平移和缩放。数据和文本页保持正常字号并支持滚动。区域特别小时可扩大页面查看细节。",
                "Resizing a pane relays out its plot page. When space is limited, the plot, axes, legend, and footer scale down together; expanding the page restores the normal scale. This does not change analysis data, units, or settings, or reset manual pan and zoom. Data and Text tabs retain normal text size and scrolling. Enlarge a very small pane to inspect details.",
                "ペインのサイズ変更に合わせて描画ページを再配置します。狭い場合は図、座標軸、凡例、フッターをまとめて等比縮小し、広げると通常倍率に戻ります。解析データ、単位、設定、手動の移動・ズーム状態は変更しません。データ・テキストタブは通常の文字サイズとスクロールを維持します。細部はペインを広げて確認してください。"),
            S("常用快捷键", "Common shortcuts", "主なショートカット",
                "Ctrl+Q 打开命令面板；方向键选择，Enter 执行，Esc 关闭。常规文本编辑遵循平台快捷键。图表获得焦点后可用方向键平移、加号/减号缩放、Home 重置视图。",
                "Ctrl+Q opens the command palette; use arrow keys to select, Enter to run, and Esc to close. Text editing follows platform conventions. When a chart has focus, use arrow keys to pan, plus/minus to zoom, and Home to reset.",
                "Ctrl+Q でコマンドパレットを開き、矢印で選択、Enter で実行、Esc で閉じます。テキスト編集はプラットフォーム標準です。グラフは矢印で移動、＋／－でズーム、Home でリセットします。"));

        yield return Chapter("help", "操作参考", "Operation Reference", "操作リファレンス", "帮助系统与范围说明", "Help System and Scope", "ヘルプシステムと適用範囲",
            "区分用户指南、操作数帮助、状态提示和版本信息。", "Distinguish the User Guide, Operand Help, status messages, and version information.", "ユーザーガイド、オペランドヘルプ、状態メッセージ、バージョン情報を区別します。",
            S("帮助入口", "Help entries", "ヘルプ項目",
                "用户指南讲解完整工作流并自动列出全部注册命令和分析；操作数帮助逐项说明评价函数代码；关于页面显示产品版本与运行时。控件工具提示和不可用原因提供当前上下文说明。",
                "User Guide explains complete workflows and automatically lists every registered command and analysis. Operand Help documents merit-function codes. About shows product and runtime versions. Tooltips and unavailable reasons provide context-specific guidance.",
                "ユーザーガイドは全ワークフローと登録済み全コマンド・解析を一覧し、オペランドヘルプはメリット関数コードを説明します。バージョン情報は製品とランタイムを表示し、ツールチップは現在の状況を説明します。"),
            S("版本与更新", "Version and updates", "バージョンと更新",
                "在“帮助 → 关于”查看版本与构建编号，手动检查更新时显示进度及结果。“包含测试版”默认勾选，同版本测试包按更高的签名云端构建编号更新；同一构建不重复提示，不回退旧版本或旧构建。取消勾选只检查正式版。可信更新下载验证后，另行选择“安装更新并重启”；有未保存修改时可保存、不保存并继续，或取消更新。选择保存后取消保存对话框会停止本次更新，不强制关闭。开发/便携版、无可信签名仍需手动下载。旧稳定通道客户端先手动安装一次新引导包；日常检查、下载和安装都需主动操作。",
                "Help → About shows version and build numbers, visible check progress and results. Include test releases is checked by default. A same-version test package can update only to a higher signed cloud build number; the installed build is not offered again, and older versions/builds are rejected. Uncheck it for stable releases only. After a trusted download is verified, choose Install update and restart. For unsaved changes, choose Save, Don't save, or Cancel. Canceling a chosen save stops the update; windows are never forcibly closed. Development, portable or unsigned-metadata packages still require manual installation. Older stable-only clients need one manual installation of the new bootstrap. All update actions are user initiated.",
                "ヘルプ → バージョン情報でバージョン・ビルド番号を表示し、確認中の進捗と結果を明示します。「テスト版を含める」は既定で有効です。同じバージョンのテスト版は署名付きクラウドビルド番号が増えた場合のみ更新し、同一ビルドの再通知や旧版への逆戻りは行いません。解除すると安定版のみ確認します。検証後に「更新して再起動」を選択します。未保存の変更は保存、保存せずに続行、更新の中止を選べます。保存ダイアログのキャンセル時は更新せず、強制終了もしません。開発版・ポータブル版・署名情報なしは手動取得が必要です。旧クライアントは新しい導入版を一度手動インストールしてください。すべての更新操作は明示操作です。"),
            S("适用范围", "Scope", "適用範囲",
                "指南描述当前程序中实际可见和注册的功能，不把计划功能、兼容保留数据或外部软件行为写成已实现能力。具体算法限制、采样定义和验证范围以对应分析页、专题文档及版本状态为准。",
                "The guide describes features actually visible and registered in the current application. Planned features, compatibility-only data, and external-software behavior are not presented as implemented. Algorithm limits, sampling definitions, and validation scope remain governed by the relevant analysis page, topic documentation, and version status.",
                "本ガイドは現在のアプリで実際に表示・登録される機能を説明します。計画機能、互換保持データ、外部ソフトの動作を実装済みとは扱いません。アルゴリズム制限、サンプリング定義、検証範囲は各解析ページと専門文書、バージョン状態に従います。"));
    }

    private static GuideChapter Chapter(
        string id,
        string groupZh, string groupEn, string groupJa,
        string titleZh, string titleEn, string titleJa,
        string summaryZh, string summaryEn, string summaryJa,
        params GuideSection[] sections) =>
        new(
            id,
            T(groupZh, groupEn, groupJa),
            T(titleZh, titleEn, titleJa),
            T(summaryZh, summaryEn, summaryJa),
            id switch
            {
                "start" => UserGuideFigureKind.Workflow,
                "interface" => UserGuideFigureKind.Interface,
                "projects" => UserGuideFigureKind.ProjectFlow,
                "sequential-model" => UserGuideFigureKind.SequentialModel,
                "non-sequential-model" => UserGuideFigureKind.NonSequentialModel,
                "analyses" => UserGuideFigureKind.AnalysisFlow,
                "optimization" => UserGuideFigureKind.OptimizationLoop,
                "tolerancing" => UserGuideFigureKind.ToleranceFlow,
                "libraries" => UserGuideFigureKind.LibrariesAndModules,
                "workspace" => UserGuideFigureKind.WorkspaceLayout,
                _ => UserGuideFigureKind.HelpSystem
            },
            sections);

    private static GuideSection S(
        string titleZh, string titleEn, string titleJa,
        string bodyZh, string bodyEn, string bodyJa) =>
        new(T(titleZh, titleEn, titleJa), T(bodyZh, bodyEn, bodyJa));

    private static GuideText CommandName(AppAction action)
    {
        if (CommandNames.TryGetValue(action.Id, out var value)) return value;
        if (action.Id.StartsWith("example-", StringComparison.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(action.Id["example-".Length..]);
            return T($"打开示例：{name}", $"Open example: {name}", $"サンプルを開く：{name}");
        }
        return new GuideText(action.Text, action.Id.Replace('-', ' '), action.Id.Replace('-', ' '));
    }

    private static GuideText CommandDescription(AppAction action)
    {
        var name = CommandName(action);
        return T(
            $"从“{action.Category}”功能区或 Ctrl+Q 命令面板执行“{name.Chinese}”。命令标识：{action.Id}。具体输入、禁用原因和结果边界以打开页面或对话框中的说明为准。",
            $"Run {name.English ?? name.Chinese} from its ribbon area or the Ctrl+Q command palette. Command ID: {action.Id}. Inputs, disabled reasons, and result boundaries are defined by the opened page or dialog.",
            $"リボンまたは Ctrl+Q コマンドパレットから「{name.Japanese ?? name.Chinese}」を実行します。コマンド ID: {action.Id}。入力、無効理由、結果範囲は開いたページまたはダイアログの説明に従います。");
    }

    private static GuideText AnalysisDescription(AnalysisRibbonCommand command)
    {
        if (command.Kind == AnalysisRibbonCommandKind.NonSequentialClearDetectors)
            return T("清空当前会话的探测器结果与功率统计，为独立追迹准备。它不计算新的光路，也不改变实体和光源定义。",
                "Clear detector results and session power totals for an independent trace. This creates no new ray paths and does not change scene objects or sources.",
                "検出結果とセッションのパワー集計を消去します。新しい光路計算や物体・光源の変更は行いません。");
        if (command.Kind is AnalysisRibbonCommandKind.NonSequentialRayDatabaseViewer or AnalysisRibbonCommandKind.NonSequentialPathAnalysis)
            return T("读取已有光线数据库，按已记录的对象交互与路径筛选并统计。它不重新发射光线；先检查数据库与场景、材料及探测器几何的身份是否一致。",
                "Read stored ray interactions, filter paths and aggregate recorded data without launching new rays. First check database identity against scene, materials and detector geometry.",
                "保存済み相互作用を読み、経路を絞り込んで集計します。再発射はしません。シーン、材料、検出器形状との一致を確認します。");
        if (command.Kind == AnalysisRibbonCommandKind.NonSequentialLayout)
            return T("显示当前非序列几何及已有追迹光线；转动、缩放和配色不重新定义光学功率。需要新结果时使用追迹控制。",
                "Display scene geometry and existing traced rays. Rotation, zoom and colors do not redefine optical power; use Trace Control for new results.",
                "シーン形状と既存追跡光線を表示します。回転、拡大、配色は光学パワーを変更しません。新結果には追跡操作を使います。");
        if (command.Kind is AnalysisRibbonCommandKind.ImaBimViewer or AnalysisRibbonCommandKind.BitmapViewer)
            return T("此入口读取并显示图片文件，不执行光学计算。像素值和文件单位不自动成为当前工程的预测或实测结果。",
                "This viewer reads image files without calculating optics. File pixels and units are not automatically predictions or measurements of the current project.",
                "画像ファイルを表示する入口で、光学計算を行いません。画素と単位が現在の設計の予測や実測になるわけではありません。");
        var group = AnalysisGroupName(command.Group);
        return T(
            $"“{command.Label}”属于“{group.Chinese}”组。打开后设置页面参数并运行；它使用当前工程快照，且不会自动修改原处方。命令标识：{command.Id}。",
            $"This command belongs to the {group.English ?? group.Chinese} analysis group. Set its page parameters and run it; it uses the current project snapshot and does not automatically modify the prescription. Command ID: {command.Id}.",
            $"このコマンドは {group.Japanese ?? group.Chinese} 解析グループに属します。ページのパラメーターを設定して実行します。現在のプロジェクトスナップショットを使用し、処方を自動変更しません。コマンド ID: {command.Id}。");
    }

    private static GuideText AnalysisGroupName(string group) => group switch
    {
        "光线迹点" => T("光线迹点", "Ray Tracing and Spots", "光線追跡とスポット"),
        "报告" => T("报告", "Reports", "レポート"),
        "像差分析" => T("像差分析", "Aberration Analysis", "収差解析"),
        "波前" => T("波前", "Wavefront", "波面"),
        "点扩散函数" => T("点扩散函数", "Point Spread Function", "点像分布関数"),
        "MTF 曲线" => T("MTF 曲线", "MTF Curves", "MTF 曲線"),
        "RMS" => T("RMS", "RMS", "RMS"),
        "圈入能量" => T("圈入能量", "Encircled Energy", "包囲エネルギー"),
        "扩展图像分析" => T("扩展图像分析", "Extended Image Analysis", "拡張画像解析"),
        "光线追迹" => T("光线追迹", "Ray Trace", "光線追跡"),
        "探测器" => T("探测器", "Detectors", "検出器"),
        "光线数据库" => T("光线数据库", "Ray Database", "光線データベース"),
        "布局" => T("布局", "Layout", "レイアウト"),
        _ => new GuideText(group)
    };

    private static GuideText CategoryName(string category) => category switch
    {
        "文件" => T("文件", "File", "ファイル"),
        "示例" => T("示例", "Samples", "サンプル"),
        "编辑" => T("编辑", "Edit", "編集"),
        "面板" => T("面板", "Panels", "パネル"),
        "模式" => T("模式", "Modes", "モード"),
        "设置" => T("设置", "Settings", "設定"),
        "视图" => T("视图", "View", "表示"),
        "数据库" => T("数据库", "Databases", "データベース"),
        "加工与图纸" => T("加工与图纸", "Manufacturing and Drawings", "製造と図面"),
        "优化" => T("优化", "Optimization", "最適化"),
        "实验室" => T("实验室", "Laboratory", "ラボ"),
        "公差" => T("公差", "Tolerancing", "公差"),
        "布局" => T("布局", "Layouts", "レイアウト"),
        "窗口" => T("窗口", "Window", "ウィンドウ"),
        "工具" => T("工具", "Tools", "ツール"),
        "帮助" => T("帮助", "Help", "ヘルプ"),
        _ => new GuideText(category)
    };

    private static string Slug(string value) => string.Concat(value.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-'));
    private static string Current(GuideText text) => text.Value(CurrentLanguage());
    private static string CurrentLanguage() => UiLocalization.CurrentLanguage;
    private static GuideText T(string chinese, string english, string japanese) => new(chinese, english, japanese);

    private static readonly IReadOnlyDictionary<string, GuideText> CommandNames =
        new Dictionary<string, GuideText>(StringComparer.Ordinal)
        {
            ["new"] = T("新建空白系统", "New Blank System", "空のシステムを新規作成"),
            ["open"] = T("打开光学系统", "Open Optical System", "光学系を開く"),
            ["import-zemax"] = T("导入 Zemax ZMX", "Import Zemax ZMX", "Zemax ZMX をインポート"),
            ["save"] = T("保存项目", "Save Project", "プロジェクトを保存"),
            ["save-as"] = T("另存为", "Save As", "名前を付けて保存"),
            ["export-cad"] = T("导出 CAD（STEP）", "Export CAD (STEP)", "CAD（STEP）をエクスポート"),
            ["exit"] = T("退出", "Exit", "終了"),
            ["undo"] = T("撤销", "Undo", "元に戻す"),
            ["redo"] = T("重做", "Redo", "やり直す"),
            ["show-lens-editor"] = T("镜头数据编辑器", "Lens Data Editor", "レンズデータエディター"),
            ["scale-lens"] = T("镜头缩放", "Scale Lens", "レンズのスケーリング"),
            ["show-non-sequential-objects"] = T("非序列对象数据", "Non-Sequential Object Data", "ノンシーケンシャルオブジェクトデータ"),
            ["enter-sequential-mode"] = T("进入顺序模式", "Enter Sequential Mode", "シーケンシャルモードへ"),
            ["enter-non-sequential-mode"] = T("进入非序列模式", "Enter Non-Sequential Mode", "ノンシーケンシャルモードへ"),
            ["convert-to-non-sequential"] = T("转换为非序列", "Convert to Non-Sequential", "ノンシーケンシャルに変換"),
            ["show-system"] = T("系统属性", "System Properties", "システムプロパティ"),
            ["display-settings"] = T("软件选项", "Software Options", "ソフトウェアオプション"),
            ["options-language"] = T("界面语言", "Interface language", "表示言語"),
            ["options-theme"] = T("界面主题", "Interface theme", "テーマ"),
            ["options-font"] = T("界面字体", "Interface font", "表示フォント"),
            ["folder-locations"] = T("文件位置", "File locations", "ファイルの場所"),
            ["options-autosave-interval"] = T("自动保存间隔", "Autosave interval", "自動保存の間隔"),
            ["compute-settings"] = T("计算设置", "Compute Settings", "計算設定"),
            ["show-viewer"] = T("系统视图", "System View", "システムビュー"),
            ["show-viewer-2d"] = T("二维布局", "2D Layout", "2D レイアウト"),
            ["show-viewer-3d"] = T("三维布局", "3D Layout", "3D レイアウト"),
            ["show-solid-model"] = T("实体模型", "Solid Model", "ソリッドモデル"),
            ["show-material-library"] = T("材料库", "Material Library", "材料ライブラリ"),
            ["show-coating-library"] = T("膜层库", "Coating Library", "コーティングライブラリ"),
            ["show-lens-library"] = T("镜头库", "Lens Library", "レンズライブラリ"),
            ["show-stock-lens-catalog"] = T("库存镜头查看", "Stock Lens Browser", "在庫レンズ表示"),
            ["show-stock-lens-matching"] = T("库存镜头匹配", "Stock Lens Matching", "在庫レンズ照合"),
            ["show-material-dispersion-diagram"] = T("色散图", "Dispersion Diagram", "分散図"),
            ["show-material-glass-map"] = T("玻璃图", "Glass Map", "ガラスマップ"),
            ["show-material-athermal-map"] = T("无热化玻璃图", "Athermal Glass Map", "アサーマルガラスマップ"),
            ["show-material-transmission"] = T("内部透过率 vs. 波长", "Internal Transmittance vs. Wavelength", "内部透過率 vs. 波長"),
            ["show-material-dispersion-wavelength"] = T("色散 vs. 波长", "Dispersion vs. Wavelength", "分散 vs. 波長"),
            ["show-manufacturability"] = T("可加工性评估", "Manufacturability Assessment", "製造性評価"),
            ["show-optical-drawing"] = T("光学制图", "Optical Drawings", "光学製図"),
            ["show-analysis"] = T("分析面板", "Analysis Panel", "解析パネル"),
            ["show-optimization"] = T("优化面板", "Optimization Panel", "最適化パネル"),
            ["quick-focus"] = T("快速聚焦", "Quick Focus", "クイックフォーカス"),
            ["quick-adjust"] = T("快速调整", "Quick Adjust", "クイック調整"),
            ["optimization-slider"] = T("滑块", "Slider", "スライダー"),
            ["show-visual-optimizer"] = T("可视化优化器", "Visual Optimizer", "可視化オプティマイザー"),
            ["show-merit-editor"] = T("评价函数编辑器", "Merit Function Editor", "メリット関数エディター"),
            ["show-optimization-wizard"] = T("优化向导", "Optimization Wizard", "最適化ウィザード"),
            ["run-optimization"] = T("执行优化", "Run Optimization", "最適化を実行"),
            ["clear-optimization-variables"] = T("移除所有变量", "Remove All Variables", "すべての変数を削除"),
            ["set-all-radius-variables"] = T("设全部半径变量", "Set All Radius Variables", "全半径を変数に設定"),
            ["set-all-thickness-variables"] = T("设全部厚度变量", "Set All Thickness Variables", "全厚さを変数に設定"),
            ["run-random-perturbation"] = T("随机扰动搜索", "Random Perturbation Search", "ランダム摂動探索"),
            ["find-best-asphere"] = T("非球面位置推荐", "Find Best Asphere", "最適な非球面位置"),
            ["smart-glass-substitution"] = T("智能玻璃替换", "Smart Glass Substitution", "ガラス置換の比較"),
            ["glass-replacement-template"] = T("玻璃替换模板", "Glass Replacement Template", "ガラス置換テンプレート"),
            ["open-optical-assembly-lab"] = T("光学装调", "Optical Alignment", "光学組立調整"),
            ["micro-optics-lab"] = T("微纳光学设计", "Micro/Nano Optics", "マイクロ・ナノ光学設計"),
            ["launch-initial-structure-lab"] = T("AI 初始结构", "AI Initial Structure", "AI 初期構成"),
            ["launch-coating-design-lab"] = T("光学镀膜设计", "Optical Coating Design", "光学コーティング設計"),
            ["show-tolerancing"] = T("公差数据编辑器", "Tolerance Data Editor", "公差データエディター"),
            ["run-tolerancing"] = T("运行公差分析", "Run Tolerance Analysis", "公差解析を実行"),
            ["show-tolerance-wizard"] = T("公差向导", "Tolerance Wizard", "公差ウィザード"),
            ["show-tolerance-data-viewer"] = T("公差数据查看器", "Tolerance Data Viewer", "公差データビューアー"),
            ["show-tolerance-report"] = T("公差报告", "Tolerance Report", "公差レポート"),
            ["show-tolerance-histogram"] = T("公差直方图", "Tolerance Histogram", "公差ヒストグラム"),
            ["show-tolerance-yield"] = T("公差良率", "Tolerance Yield", "公差歩留まり"),
            ["show-field-editor"] = T("视场数据编辑器", "Field Data Editor", "視野データエディター"),
            ["show-multiconfig"] = T("多配置编辑器", "Multi-Configuration Editor", "マルチコンフィグレーションエディター"),
            ["reset-layout"] = T("重置为系统初始布局", "Reset to Initial Layout", "初期レイアウトにリセット"),
            ["save-layout-1"] = T("保存布局到槽位 1", "Save Layout to Slot 1", "レイアウトをスロット 1 に保存"),
            ["save-layout-2"] = T("保存布局到槽位 2", "Save Layout to Slot 2", "レイアウトをスロット 2 に保存"),
            ["load-layout-1"] = T("加载布局槽位 1", "Load Layout Slot 1", "レイアウトスロット 1 を読み込む"),
            ["load-layout-2"] = T("加载布局槽位 2", "Load Layout Slot 2", "レイアウトスロット 2 を読み込む"),
            ["analysis-dock-all"] = T("保留分栏停靠", "Keep Split Docking", "分割ドッキングを維持"),
            ["dock-single-pane"] = T("合并单窗格", "Merge into One Pane", "単一ペインに統合"),
            ["analysis-float-all"] = T("全部独立浮动", "Float All", "すべてフロート"),
            ["analysis-tile-all"] = T("平铺全部", "Tile All", "すべて並べて表示"),
            ["analysis-cascade-all"] = T("层叠全部", "Cascade All", "すべて重ねて表示"),
            ["analysis-clone"] = T("克隆分析", "Clone Analysis", "解析を複製"),
            ["toggle-page-lock"] = T("切换锁定", "Toggle Lock", "ロック切替"),
            ["close-all-pages"] = T("关闭其他页", "Close Other Pages", "他のページを閉じる"),
            ["save-default-layout"] = T("保存默认", "Save Default", "既定として保存"),
            ["restore-default-layout"] = T("载入默认", "Load Default", "既定を読み込む"),
            ["command-palette"] = T("命令面板", "Command Palette", "コマンドパレット"),
            ["show-user-guide"] = T("用户指南", "User Guide", "ユーザーガイド"),
            ["show-operand-help"] = T("操作数帮助", "Operand Help", "オペランドヘルプ"),
            ["recover-document"] = T("恢复未保存工程", "Recover Unsaved Project", "未保存プロジェクトを復元"),
            ["about"] = T("关于 Optical System Design", "About Optical System Design", "Optical System Design について")
        };

    internal sealed record GuideText(string Chinese, string? English = null, string? Japanese = null)
    {
        public string AllText => $"{Chinese}\n{English}\n{Japanese}";

        public string Value(string language) => language switch
        {
            UiLocalization.English => English ?? UiLocalization.Text(Chinese),
            UiLocalization.Japanese => Japanese ?? UiLocalization.Text(Chinese),
            _ => Chinese
        };
    }

    internal sealed record GuideSection(GuideText Title, GuideText Body, string? Screenshot = null, string? Formula = null, string? RelatedChapter = null);
    internal sealed record GuideChapter(
        string Id,
        GuideText Group,
        GuideText Title,
        GuideText Summary,
        UserGuideFigureKind Figure,
        IReadOnlyList<GuideSection> Sections);
}
