using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App;

public sealed partial class MainWindow
{
    private void RegisterActions()
    {
        string? RequiresSequential() => _application.Modes.CurrentMode == OpticalWorkbenchMode.Sequential
            ? null : "仅在顺序模式下可用";
        string? AlreadyActive(OpticalWorkbenchMode mode) => _application.Modes.CurrentMode == mode
            ? "当前工作模式" : null;

        _actions.Register("new", "新建空白系统", "文件", () => SwitchDocumentAsync(_application.Documents.NewBlank));
        RegisterSequentialExamples();
        RegisterNonSequentialExamples();
        _actions.Register("open", "打开光学系统", "文件", OpenAsync);
        _actions.Register("import-zemax", "导入 Zemax ZMX", "文件", ImportZemaxAsync);
        _actions.Register("save", "保存项目", "文件", () => TrySaveProjectAsync(StorageProvider));
        _actions.Register("save-as", "另存为", "文件", () => TrySaveProjectAsync(StorageProvider, saveAs: true));
        _actions.Register("create-project-archive", "创建工程归档", "文件", CreateProjectArchiveAsync);
        _actions.Register("restore-project-archive", "恢复工程归档", "文件", RestoreProjectArchiveAsync);
        _actions.Register("export-cad", "导出 CAD（STEP）", "文件", ExportCadAsync);
        _actions.Register("exit", "退出", "文件", Close);
        _actions.Register("undo", "撤销", "编辑", () => _application.Documents.Undo());
        _actions.Register("redo", "重做", "编辑", () => _application.Documents.Redo());
        _actions.Register("show-lens-editor", "显示镜头编辑器", "面板",
            () => _panels.Show(WorkspacePanelId.LensEditor), RequiresSequential);
        _actions.Register(
            "show-non-sequential-objects",
            "显示非序列对象数据",
            "面板",
            () => _panels.Show(WorkspacePanelId.NonSequentialObjectEditor));
        _actions.Register("nsc-design-prism", "棱镜设计", "零件设计", async () =>
        {
            if (_application.Modes.CurrentMode != OpticalWorkbenchMode.NonSequential) return;
            _panels.Show(WorkspacePanelId.NonSequentialObjectEditor);
            var editor = _panels.Factory.DocumentContent<NonSequentialObjectEditorPanel>(WorkspaceDockFactory.NonSequentialObjectDocumentId);
            if (editor is not null) await editor.ShowPrismDesignerAsync(TopLevel.GetTopLevel(editor) as Window ?? this);
        });
        _actions.Register("nsc-source-library", "光源库", "数据库", () => OpenSourceBrowser(true));
        _actions.Register("nsc-ray-library", "光线数据库", "数据库", () => OpenSourceBrowser(false));
        void OpenSourceBrowser(bool catalog)
        {
            if (_application.Modes.CurrentMode != OpticalWorkbenchMode.NonSequential) return;
            if (OwnedWindows.OfType<NonSequentialRayLibraryWindow>().FirstOrDefault(w => w.IsCatalog == catalog) is { } open)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return;
            }
            var browser = catalog ? new NonSequentialRayLibraryWindow(NonSequentialSourceLibrary.Default())
                : new NonSequentialRayLibraryWindow(_application);
            browser.Show(this);
        }
        _actions.Register(
            "enter-sequential-mode",
            "进入顺序模式",
            "模式",
            () => SwitchWorkbenchModeAsync(OpticalWorkbenchMode.Sequential),
            () => AlreadyActive(OpticalWorkbenchMode.Sequential));
        _actions.Register(
            "enter-non-sequential-mode",
            "进入非序列模式",
            "模式",
            () => SwitchWorkbenchModeAsync(OpticalWorkbenchMode.NonSequential),
            () => AlreadyActive(OpticalWorkbenchMode.NonSequential));
        _actions.Register("convert-to-non-sequential", "将当前顺序镜头转换为非序列场景", "模式",
            ConvertSequentialLensAsync, RequiresSequential);
        _actions.Register("show-system", "显示系统属性", "面板", () => _panels.Show(WorkspacePanelId.SystemProperties));
        _actions.Register("display-settings", "软件选项", "设置", ShowDisplaySettingsAsync);
        _actions.Register("options-language", "界面语言", "设置", () => ShowOptionsAsync(OptionsPage.Language));
        _actions.Register("options-theme", "界面主题", "设置", () => ShowOptionsAsync(OptionsPage.Theme));
        _actions.Register("options-font", "界面字体", "设置", () => ShowOptionsAsync(OptionsPage.Font));
        _actions.Register("compute-settings", "计算设置", "设置", () =>
            new ComputeSettingsWindow(_settings, _application.Modes.CurrentMode == OpticalWorkbenchMode.Sequential
                ? _application.Prescription : null).ShowDialog(this));
        _actions.Register("folder-locations", "文件位置", "设置", () => ShowOptionsAsync(OptionsPage.Folders));
        _actions.Register("scale-lens", "镜头缩放", "设置", ShowLensScaleAsync, RequiresSequential);
        _actions.Register("performance-test", "性能检验", "诊断", ShowPerformanceTestAsync, RequiresSequential);
        _actions.Register("show-viewer", "显示系统视图", "面板", () => _panels.Show(WorkspacePanelId.Viewer));
        _actions.Register("show-viewer-2d", "显示二维布局", "视图", () => _panels.ShowViewer(OpticSceneViewMode.TwoDimensional));
        _actions.Register("show-viewer-3d", "显示三维布局", "视图", () => _panels.ShowViewer(OpticSceneViewMode.ThreeDimensional));
        _actions.Register("show-solid-model", "显示实体模型", "视图", _panels.ShowSolidModel);
        _actions.Register("show-material-library", "打开材料库", "数据库", _panels.ShowMaterialLibrary);
        _actions.Register("show-coating-library", "打开膜层库", "数据库", _panels.ShowCoatingLibrary);
        _actions.Register("show-lens-library", "打开镜头库", "数据库", _panels.ShowLensLibrary);
        _actions.Register("export-markdown-report", "导出报告", "数据库", ShowMarkdownReportExport);
        _actions.Register(
            "show-stock-lens-catalog",
            "打开库存镜头查看",
            "数据库",
            _panels.ShowStockLensCatalog);
        _actions.Register(
            "show-stock-lens-matching",
            "打开库存镜头匹配",
            "数据库",
            _panels.ShowStockLensMatching);
        _actions.Register(
            "show-material-dispersion-diagram",
            "色散图",
            "数据库",
            () => _panels.ShowMaterialAnalysis(MaterialAnalysisKind.DispersionDiagram));
        _actions.Register(
            "show-material-glass-map",
            "玻璃图",
            "数据库",
            () => _panels.ShowMaterialAnalysis(MaterialAnalysisKind.GlassMap));
        _actions.Register(
            "show-material-athermal-map",
            "无热化玻璃图",
            "数据库",
            () => _panels.ShowMaterialAnalysis(MaterialAnalysisKind.AthermalGlassMap));
        _actions.Register(
            "show-material-transmission",
            "内部透过率 vs. 波长",
            "数据库",
            () => _panels.ShowMaterialAnalysis(MaterialAnalysisKind.InternalTransmission));
        _actions.Register(
            "show-material-dispersion-wavelength",
            "色散 vs. 波长",
            "数据库",
            () => _panels.ShowMaterialAnalysis(MaterialAnalysisKind.DispersionVsWavelength));
        _actions.Register("show-manufacturability", "可加工性评估", "加工与图纸", _panels.ShowManufacturability);
        _actions.Register(
            "show-optical-drawing",
            "光学制图",
            "加工与图纸",
            _panels.ShowOpticalDrawing);
        _actions.Register("show-analysis", "显示分析面板", "面板", () => _panels.Show(WorkspacePanelId.Analysis));
        _actions.Register("show-optimization", "显示优化面板", "面板", () => _panels.Show(WorkspacePanelId.Optimization));
        _actions.Register("quick-focus", "快速聚焦", "优化", QuickFocusAsync);
        _actions.Register(
            "quick-adjust",
            "快速调整",
            "优化",
            () => _panels.Show(WorkspacePanelId.LensEditor));
        _actions.Register("optimization-slider", "滑块", "优化", ShowOptimizationSliderAsync);
        _actions.Register(
            "show-visual-optimizer",
            "可视化优化器",
            "优化",
            () => _panels.Show(WorkspacePanelId.Optimization));
        _actions.Register(
            "show-merit-editor",
            "评价函数编辑器",
            "优化",
            () => _panels.Show(WorkspacePanelId.Optimization));
        _actions.Register(
            "show-optimization-wizard",
            "优化向导",
            "优化",
            ShowOptimizationWizardAsync);
        _actions.Register(
            "run-optimization",
            "执行优化",
            "优化",
            ShowLocalOptimizationAsync);
        _actions.Register("merit-macros", "ZPL 评价宏", "优化",
            () => new MeritMacroWindow(_application.Optimization, _application.Events).ShowDialog(this));
        _actions.Register("user-operand-programs", "UDOC 程序", "优化",
            () => new UserOperandProgramsWindow(_application.Optimization, _settings).ShowDialog(this));
        _actions.Register("construction-hologram", "全息构建光路", "优化",
            () => new ConstructionHologramWindow(_application.Optimization, _application.Events).ShowDialog(this));
        _actions.Register("recalculate-merit", "重新计算", "优化", () =>
        {
            _panels.Show(WorkspacePanelId.Optimization);
            _panels.Factory.OptimizationEditor.RefreshDisplaySettings();
        });
        _actions.Register(
            "clear-optimization-variables",
            "移除所有变量",
            "优化",
            () => UpdateAllOptimizationVariables(
                OptimizationVariableUpdateMode.ClearAll,
                "已移除所有变量"));
        _actions.Register(
            "set-all-radius-variables",
            "设全部半径变量",
            "优化",
            () => UpdateAllOptimizationVariables(
                OptimizationVariableUpdateMode.SetAllRadii,
                "已设置全部半径变量"));
        _actions.Register(
            "set-all-thickness-variables",
            "设全部厚度变量",
            "优化",
            () => UpdateAllOptimizationVariables(
                OptimizationVariableUpdateMode.SetAllThicknesses,
                "已设置全部厚度变量"));
        _actions.Register(
            "run-random-perturbation",
            "随机扰动搜索",
            "优化",
            () => RunRibbonOptimizationAsync(
                "Greedy Random Perturbation",
                120,
                "贪心随机扰动搜索"));
        _actions.Register("find-best-asphere", "非球面位置推荐", "优化", () => ShowDesignReviewAsync(false));
        _actions.Register("smart-glass-substitution", "智能玻璃替换", "优化", () => ShowDesignReviewAsync(true));
        _actions.Register(
            "glass-replacement-template",
            "玻璃替换模板",
            "优化",
            OpenGlassReplacementTemplate);
        _actions.Register("open-optical-assembly-lab", "光学装调（实验室）", "实验室", ShowOpticalAssembly);
        _actions.Register("open-camera-imaging-lab", "相机成像仿真（实验室）", "实验室", ShowCameraImaging);
        _actions.Register("open-stray-light-lab", "光机与杂散光（实验室）", "实验室", ShowStrayLight);
        _actions.Register("micro-optics-lab", "微纳光学设计", "实验室", ShowMicroOptics);
        _actions.Register("launch-initial-structure-lab", "AI 初始结构（实验室）", "实验室", () =>
        {
            Laboratories.OpenInitialStructure();
            _statusText.Text = "已打开内置初始结构模块";
        });
        _actions.Register("launch-coating-design-lab", "光学镀膜设计（实验室）", "实验室", () =>
        {
            Laboratories.OpenCoatingDesign();
            _statusText.Text = "已打开内置光学镀膜设计模块";
        });
        _actions.Register("show-tolerancing", "显示公差面板", "面板", () => _panels.Show(WorkspacePanelId.Tolerancing));
        _actions.Register("show-tolerance-wizard", "公差向导", "公差", () => _panels.ShowTolerancingWizardAsync(this));
        _actions.Register("run-tolerancing", "运行公差分析", "公差", () => _panels.RunTolerancingAsync(this));
        _actions.Register("show-tolerance-data-viewer", "显示公差数据查看器", "公差", _panels.ShowTolerancingDataViewer);
        _actions.Register("show-tolerance-report", "显示公差报告", "公差", _panels.ShowTolerancingReport);
        _actions.Register("show-tolerance-histogram", "显示公差直方图", "公差", _panels.ShowTolerancingHistogram);
        _actions.Register("show-tolerance-yield", "显示公差良率", "公差", _panels.ShowTolerancingYield);
        _actions.Register("show-field-editor", "视场数据编辑器", "面板",
            () => _panels.Show(WorkspacePanelId.FieldEditor), RequiresSequential);
        _actions.Register("show-multiconfig", "显示多配置面板", "面板",
            () => _panels.Show(WorkspacePanelId.MultiConfiguration), RequiresSequential);
        _actions.Register("reset-layout", "重置为系统初始布局", "布局", ResetLayout);
        _actions.Register("save-layout-1", "保存布局到槽位 1", "布局", () => SaveLayoutSlot(1));
        _actions.Register("save-layout-2", "保存布局到槽位 2", "布局", () => SaveLayoutSlot(2));
        _actions.Register("load-layout-1", "加载布局槽位 1", "布局", () => LoadLayoutSlot(1));
        _actions.Register("load-layout-2", "加载布局槽位 2", "布局", () => LoadLayoutSlot(2));
        _actions.Register("analysis-dock-all", "重新停靠所有页面并保留分栏", "窗口", _panels.DockAllWindows);
        _actions.Register("dock-single-pane", "合并所有页面到单一窗格", "窗口", _panels.DockToSinglePane);
        _actions.Register("analysis-float-all", "将所有页面分别独立浮动", "窗口", _panels.FloatAllWindows);
        _actions.Register("analysis-tile-all", "平铺所有页面", "窗口", _panels.TileAllWindows);
        _actions.Register("analysis-cascade-all", "层叠所有页面", "窗口", _panels.CascadeAllWindows);
        _actions.Register("analysis-clone", "克隆当前分析页", "窗口", _panels.CloneActiveAnalysis);
        _actions.Register("toggle-page-lock", "切换当前页面更新锁定", "窗口", _panels.ToggleActiveDocumentLocked);
        _actions.Register("close-all-pages", "关闭镜头数据以外的页面", "窗口", _panels.CloseAllDocuments);
        _actions.Register("save-default-layout", "保存默认布局", "窗口", () => _panels.SaveDefaultLayoutAsync());
        _actions.Register("restore-default-layout", "载入已保存的默认布局", "窗口", RestoreDefaultLayoutAsync);
        _actions.Register("command-palette", "命令面板", "工具", ShowCommandPaletteAsync);
        _actions.Register("show-user-guide", "用户指南", "帮助", _panels.ShowUserGuide);
        _actions.Register("show-operand-help", "操作数帮助", "帮助", _panels.ShowOperandHelp);
        _actions.Register("recover-document", "恢复未保存工程", "帮助", ShowDocumentRecoveryAsync);
        _actions.Register("about", "关于 Optical System Design", "帮助", ShowAboutAsync);
        foreach (var analysis in WorkbenchAnalysisCatalog.AllRibbonCommands)
        {
            _actions.Register(
                analysis.Id,
                analysis.Name,
                "分析",
                analysis.Kind switch
                {
                    AnalysisRibbonCommandKind.ImaBimViewer => OpenImaBimViewerAsync,
                    AnalysisRibbonCommandKind.BitmapViewer => OpenBitmapViewerAsync,
                    AnalysisRibbonCommandKind.NonSequentialTraceControl => OpenNonSequentialTraceControlAsync,
                    AnalysisRibbonCommandKind.NonSequentialDetectorViewer => OpenNonSequentialDetectorViewerAsync,
                    AnalysisRibbonCommandKind.NonSequentialClearDetectors => ClearNonSequentialDetectorsAsync,
                    AnalysisRibbonCommandKind.NonSequentialRayDatabaseViewer => () => OpenNonSequentialDatabaseAsync(false),
                    AnalysisRibbonCommandKind.NonSequentialPathAnalysis => () => OpenNonSequentialDatabaseAsync(true),
                    AnalysisRibbonCommandKind.NonSequentialLayout => OpenNonSequentialLayoutAsync,
                    _ => () =>
                    {
                        _panels.ShowAnalysis(analysis.Name);
                        return Task.CompletedTask;
                    }
                });
        }
    }

    private async Task ShowPerformanceTestAsync()
    {
        if (_application.Modes.CurrentMode != OpticalWorkbenchMode.Sequential)
        {
            _statusText.Text = UiLocalization.Text("请在顺序模式下运行性能检验。");
            return;
        }

        await new PerformanceTestWindow(_application.Performance).ShowDialog(this);
    }

    private async Task OpenNonSequentialTraceControlAsync()
    {
        await new Panels.NonSequentialTraceControlWindow(
            _application.NonSequential,
            _application.NonSequentialAnalysis).ShowDialog(this);
    }

    private Task OpenNonSequentialLayoutAsync()
    {
        _panels.OpenNonSequentialLayoutAnalysis();
        return Task.CompletedTask;
    }

    private Task OpenNonSequentialDetectorViewerAsync()
    {
        _panels.ShowNonSequentialDetectorViewer();
        return Task.CompletedTask;
    }

    private async Task ClearNonSequentialDetectorsAsync()
    {
        await _application.NonSequentialAnalysis.ClearDetectorsAsync();
        _statusText.Text = "非序列探测器和当前追迹结果已清空";
    }

    private Task OpenNonSequentialDatabaseAsync(bool showPathAnalysis)
    {
        new NonSequentialRayDatabaseWindow(_application.NonSequentialAnalysis,
            showPathAnalysis: showPathAnalysis, documentService: _application.NonSequential).Show(this);
        return Task.CompletedTask;
    }

    private async Task ConvertSequentialLensAsync()
    {
        if (_application.Modes.CurrentMode != OpticalWorkbenchMode.Sequential
            || !await ConfirmUnsavedToleranceChangesAsync("转换为非序列"))
            return;

        var result = await SequentialLensConversion.RunAsync(this, _application.NonSequential,
            _application.Events, _application.Documents, () => _panels.SaveCurrentSessionAsync());
        if (result is not null && !_closed)
            ActivateWorkbenchMode(OpticalWorkbenchMode.NonSequential);
    }

    private async Task SwitchWorkbenchModeAsync(OpticalWorkbenchMode mode)
    {
        if (_application.Modes.CurrentMode == mode
            || !await ConfirmUnsavedToleranceChangesAsync(
                mode == OpticalWorkbenchMode.NonSequential ? "进入非序列模式" : "返回顺序模式"))
        {
            return;
        }

        await _panels.SaveCurrentSessionAsync();
        ActivateWorkbenchMode(mode);
    }

    private void ActivateWorkbenchMode(OpticalWorkbenchMode mode)
    {
        _application.Modes.SwitchTo(mode);
        _settings.WorkbenchMode = mode.ToString();
        _panels.SwitchMode();
        RefreshModeChrome();
        if (!_settings.TrySave(out var errorMessage))
        {
            _statusText.Text = $"模式已切换；设置未保存：{errorMessage}";
        }
    }

    private void RefreshModeChrome()
    {
        if (_application.Modes.CurrentMode != OpticalWorkbenchMode.NonSequential)
            foreach (var window in OwnedWindows.OfType<NonSequentialRayLibraryWindow>().ToArray()) window.Close();
        var keepSettingsOpen = _settingsRibbonTab?.IsSelected == true;
        _ribbonHost.Content = BuildRibbon();
        if (keepSettingsOpen && _settingsRibbonTab is { } settingsTab)
            settingsTab.IsSelected = true;
        DisplayTypography.Apply(this);
        RefreshStatus();
    }
}
