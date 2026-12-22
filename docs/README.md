# 项目文档索引

本索引于 2026-12-21 核对。当前操作、计算定义、代码入口、三语应用内帮助与 PDF 按同一实现维护。各阶段实际结果见[当前状态](CURRENT_STATUS.md)，历史通过数和旧命令保留在[历史索引](history/README.md)及各自证据中；专项通过不替代全部镜头或任意参数的精度验收。

## 从这里开始

| 任务 | 入口 |
| --- | --- |
| 使用产品 | [用户指南](USER_GUIDE.md)、[桌面工作流](GUI_QUICKSTART_REFACTOR.md)、[能力矩阵](PARITY_MATRIX.md) |
| 查看材料库与CDGM数据来源 | [材料库操作](USER_GUIDE.md#材料库目录与参数)、[内置数据说明](../src/OpticalSystemDesign.Core/Materials/Data/README.md)、[CDGM官方原件](../third_party/material-catalogs/cdgm/README.md) |
| 构建、测试与安装 | [构建发布](BUILD_AND_RELEASE.md)、[Windows 安装/恢复](WINDOWS_INSTALLATION_UPGRADE_2026-10-12.md)、[云发布](GITHUB_CLOUD_RELEASE.md)、[Mac OTA](MAC_OTA.md) |
| 核对精度与未关闭问题 | [数值验收规则](NUMERICAL_PARITY.md)、[问题清单](OPEN_ISSUES_2026-10-08.md)、[95 示例分类交接](EXAMPLE_ACCURACY_HANDOFF_2026-11-01.md) |
| 维护实现 | [架构](ARCHITECTURE.md)、[代码地图](CODE_READING_MAP.md)、[UI 规范](UI_DESIGN_SPEC.md)、[协作约束](../AGENTS.md) |
| 接通操作数 | [分批计划](OPERAND_COMPATIBILITY_PLAN.md)、[视场／波长多配置行](MULTI_CONFIGURATION_SYSTEM_OPERANDS.md)、[评价函数支持](ZEMAX_OPERAND_SUPPORT.md)、[ZPL 评价宏](ZPL_MERIT_MACROS.md) |
| 设计与改进界面 | [全项目设计语言与工作方法](UI_DESIGN_SPEC.md#全项目设计语言与工作方法)、[走查与确认记录](UI_DESIGN_REVIEW.md)、[主题包规范](THEME_PACKAGES.md)、[图标语义](ICON_SEMANTIC_DESIGN.md) |
| 维护文档 | [文档生命周期与检查](DOCUMENTATION_MAINTENANCE.md)、[历史报告索引](history/README.md) |

## 本轮常用入口

| 内容 | 当前说明与证据 |
| --- | --- |
| 选择计算设备 | [自动使用 GPU](USER_GUIDE.md#工作区显示与导出)、[Metal 批量追迹和变换](RAY_TRACING_PERFORMANCE.md)、[M4 实测范围](../validation/rechecks/2026-12-20/metal-concurrency/README.md) |
| 编辑操作数和运行局部优化 | [批量操作](USER_GUIDE.md#用右键插入复制粘贴或删除操作数)、[停止与复核](USER_GUIDE.md#局部优化)、[算法](OPTIMIZATION_ALGORITHMS.md) |
| 核对周期结构的功率 | [微纳设计工作区](USER_GUIDE.md#微纳光学设计)、[逐波长网格核验](../validation/rechecks/2026-12-20/micro-bloch-grid/README.md)、[独立求解器对照](../validation/rechecks/2026-12-20/micro-interfaces/README.md) |
| 从杂散光峰值追查路径 | [非序列 PST](USER_GUIDE.md#非序列-pst-扫描与溯源)、[光机与杂散光实验室](USER_GUIDE.md#光机与杂散光实验室) |
| 调整工作区 | [窗口与工具栏](GUI_QUICKSTART_REFACTOR.md)、[计算进度](USER_GUIDE.md#查看和收起计算进度)、[主题和字号切换检查](../validation/rechecks/2026-12-20/display-switch-bindings/README.md) |
| 几何图像分析 | [直接追迹、显示及兼容边界](GEOMETRIC_IMAGE_ANALYSIS.md)、[专项验证](../validation/rechecks/2026-12-03/geometric-image/README.md) |
| 物方与像方远心度 | [操作、定义与范围](TELECENTRICITY_ANALYSIS.md)、[实际页面和验证](../validation/rechecks/2026-11-26/telecentricity/README.md) |
| 镜头倍率与单位 | [镜头缩放](USER_GUIDE.md#镜头缩放与长度单位)、[实现与专项验证](../validation/rechecks/2026-11-21/lens-scaling/README.md) |
| 表面外观、隐藏与行色 | [表面属性](SURFACE_PROPERTIES_EDITOR.md)、[操作说明](USER_GUIDE.md#表面绘图属性) |
| 玻璃公式、源系数与 Nd/Vd | [材料库](USER_GUIDE.md#材料库目录与参数)、[计算契约](COMPUTATION_GUIDE.md) |
| FFT 按需加密与能量曲线 | [采样策略](USER_GUIDE.md#fft采样验证)、[双高斯专项](../validation/rechecks/2026-11-21/fft-energy-recovery/README.md) |
| 三语帮助与计算 PDF | [同源维护和检查方法](DOCUMENTATION_MAINTENANCE.md)、[计算目录](COMPUTATION_COVERAGE.md) |
| 精度结论的适用范围 | [95 支复跑与专项处置](../validation/rechecks/2026-11-08/menu-all95-current-replay/README.md)、[数值验收规则](NUMERICAL_PARITY.md) |

## 离线手册

| 语言 | 完整指南 | 计算原理 |
| --- | --- | --- |
| 简体中文 | [PDF](../output/pdf/Optical-System-Design-Complete-Guide-zh-CN.pdf) | [PDF](../output/pdf/Optical-System-Design-Calculations-zh-CN.pdf) |
| English | [PDF](../output/pdf/Optical-System-Design-Complete-Guide-en-US.pdf) | [PDF](../output/pdf/Optical-System-Design-Calculations-en-US.pdf) |
| 日本語 | [PDF](../output/pdf/Optical-System-Design-Complete-Guide-ja-JP.pdf) | [PDF](../output/pdf/Optical-System-Design-Calculations-ja-JP.pdf) |

2026-12-21 从应用内帮助导出。完整指南含 84 章，使用主窗口实际注册的 400 个命令生成参考。计算原理单册含 28 章、39 组公式，覆盖[106 个分析入口](COMPUTATION_COVERAGE.md)。截图保留拍摄时的界面。参阅[维护与复核步骤](DOCUMENTATION_MAINTENANCE.md)及[文件指纹与逐册页数](../validation/rechecks/2026-12-21/documentation/README.md)。

## 当前指南与功能契约

- [系统偏振分析](POLARIZATION_ANALYSES.md)：五项偏振分析、独立输入、光瞳积分和相位参考。

### 计算、工程与交付

- [计算指南](COMPUTATION_GUIDE.md)、[数学附录](COMPUTATION_FORMULAS.md)、[目录覆盖](COMPUTATION_COVERAGE.md)
- [格式和插件](FILE_FORMATS_AND_PLUGINS.md)、[STAROPT 版本](STAROPT_FILE_FORMAT.md)、[操作数支持](ZEMAX_OPERAND_SUPPORT.md)
- [工程单文件归档](PROJECT_ARCHIVES.md)：创建与恢复 STARPACK、实验资料和结果收集。
- [顺序面型支持与导入](SEQUENTIAL_SURFACE_SUPPORT.md)
- [CDGM官网2026年9月目录：合并、字段与39项验证](../validation/rechecks/2026-11-04/material-library-details/README.md)，仅对应这一批材料库更新，不代替全仓或全部镜头精度认证。
- [优化算法](OPTIMIZATION_ALGORITHMS.md)、[公差](TOLERANCING.md)、[制造图纸](MANUFACTURING_DRAWINGS.md)
- [设计报告](MARKDOWN_REPORT_EXPORT.md)、[内置模块交付](BUILT_IN_MODULES_2026-10-13.md)
- [分析及二维/三维窗口适配与重复限制审计](DIAGRAM_VIEWPORT_FIT_2026-11-02.md)

### 初始结构、镀膜与相机

- [初始结构当前范围](INITIAL_STRUCTURE_LAB_PLAN.md)、[内置模块操作](../labs/InitialStructure/README.md)、[GPU 支持域](AUTOLENS_GPU.md)
- [镀膜计算契约](COATING_DESIGN_LAB.md)、[膜系编辑/光谱/堆栈/停靠操作](../labs/CoatingDesign/README.md)
- [镀膜OT/QW/FW、历史与双面设计](COATING_EDITOR_DUPLEX_2026-11-02.md)、[该批实施计划](COATING_EDITOR_DUPLEX_PLAN_2026-11-02.md)
- [镀膜独立λ₀、公式、剪贴板、异常恢复与双面解析优化](COATING_WORKFLOW_ANALYTIC_2026-11-02.md)、[实施计划](COATING_WORKFLOW_ANALYTIC_PLAN_2026-11-02.md)
- [膜系编辑器：按TFStudio重排](COATING_EDITOR_LAYOUT_2026-11-03.md)
- [相机与 NSC→RAW/ISP](CAMERA_IMAGING_LAB.md)、[单色/多波长局部斜边 SFR](MONOCHROME_SLANTED_EDGE_SFR.md)
- [物方棋盘：预算内全幅逐源谱、线性交换与多 ROI 双方向 SFR](SCENE_SLANTED_EDGE_SFR.md)，原例 5000×3000/ROM 与独立对照尚未验收
- [非序列工作流](NON_SEQUENTIAL_TRACING.md)、[会话/数据库与杂散光](NONSEQUENTIAL_PHASE2_STRAY_LIGHT.md)、[光源](NONSEQUENTIAL_SOURCES.md)
- [非序列文件导入](NONSEQUENTIAL_IMPORT.md)：现行映射、106 个示例的逐文件结果与资源需求。
- [非序列场景工作区](NONSEQUENTIAL_WORKSPACE.md)：结构／光学／仿真导航、模型与表格联动、分组／选择集及批量编辑。
- [光学装调](OPTICAL_ASSEMBLY_LAB.md)、[后续非序列路线图](NONSEQUENTIAL_ZEMAX_PARITY_ROADMAP.md)

### 正在推进的计划

- [微纳光学工作区](USER_GUIDE.md#微纳光学设计)与[一维光栅开发与验收方案](MICRO_OPTICS_GRATING_PLAN.md)分别说明当前操作、解析算例及 RCWA 和 FDTD 的验证边界。
- [初始结构搜索阶段计划](INITIAL_STRUCTURE_SEARCH_IMPLEMENTATION_PLAN_2026-10-30.md)：按最新进度区分已交付、暂缓及仍未实现项。
- [Ansys 场景斜边与 ROM/黑盒计划](ANSYS_SCENE_SFR_IMPLEMENTATION_PLAN_2026-11-02.md)：现有局部 PSF/SFR 不代表该物方场景工作流已经完成。

已完成的镀膜停靠计划、M0–M6 首版拓扑计划及其他阶段验收放在历史索引，现行操作分别由模块指南维护。AutoLens 上游对齐只作来源与兼容证据，不再作为产品开发目标。

<details>
<summary>更多现行专门指南</summary>

- [系统架构](ARCHITECTURE.md)
- [AutoLens GPU 计算](AUTOLENS_GPU.md)
- [AutoLens 官方目标的原生预设与验证](AUTOLENS_OFFICIAL_EXAMPLES.md)
- [应用品牌资源](BRANDING.md)
- [构建与发布](BUILD_AND_RELEASE.md)
- [初始结构与镀膜设计：统一产品交付（2026-10-13）](BUILT_IN_MODULES_2026-10-13.md)
- [相机成像仿真实验室](CAMERA_IMAGING_LAB.md)
- [镀膜设计：计算与实现契约](COATING_DESIGN_LAB.md)
- [全仓库代码阅读地图](CODE_READING_MAP.md)
- [分析入口与计算章节对应](COMPUTATION_COVERAGE.md)
- [计算公式附录](COMPUTATION_FORMULAS.md)
- [软件如何计算](COMPUTATION_GUIDE.md)
- [当前实现与验证状态](CURRENT_STATUS.md)
- [文件格式与插件](FILE_FORMATS_AND_PLUGINS.md)
- [GitHub 云端构建与发布](GITHUB_CLOUD_RELEASE.md)
- [GUI 工作流与重构对照](GUI_QUICKSTART_REFACTOR.md)
- [初始结构内置模块：范围与后续计划](INITIAL_STRUCTURE_LAB_PLAN.md)
- [老国标光学零件图逐项核对](LEGACY_GB1991_OPTICAL_PARTS_REVIEW.md)
- [打包镜头库](LENS_LIBRARY.md)
- [界面语言](LOCALIZATION.md)
- [本地矢量图标库](LOCAL_ICONS.md)
- [按功能名称设计图标：语义与五主题造型规范](ICON_SEMANTIC_DESIGN.md)
- [图标风格规范 Word 版](assets/icons/图标风格规范.docx)
- [Mac OTA](MAC_OTA.md)
- [可制造性审查与光学制图](MANUFACTURING_DRAWINGS.md)
- [单透镜可加工性分析引擎（Lens DFM）](LENS_DFM.md)
- [光学设计报告导出](MARKDOWN_REPORT_EXPORT.md)
- [斜边图像到 SFR：单色与镜头多波长](MONOCHROME_SLANTED_EDGE_SFR.md)
- [非序列第二阶段：杂散光基础链路](NONSEQUENTIAL_PHASE2_STRAY_LIGHT.md)
- [Lambertian BSDF、采样统计与 NSC→RAW/ISP](LAMBERTIAN_BSDF_2026-10-31.md)
- [实测 BSDF 文件、插值、采样与 BTDF](MEASURED_BSDF_BTDF_2026-10-31.md)
- [商业 BSDF 文本、固定材料轴与相机链路](COMMERCIAL_BSDF_AXES_2026-10-31.md)
- [Speos 二进制、Zemax 镜面中心 BSDF 与相机链路](BINARY_ZEMAX_BSDF_2026-10-31.md)
- [Speos v11、原生镜面配准/White Specular 与校准 XYZ](SPEOS_V11_XYZ_2026-10-31.md)
- [非序列光源](NONSEQUENTIAL_SOURCES.md)
- [非序列模式 Zemax 工作流对齐路线图](NONSEQUENTIAL_ZEMAX_PARITY_ROADMAP.md)
- [非序列工作模式与光线追迹](NON_SEQUENTIAL_TRACING.md)
- [数值验证与冻结历史回归](NUMERICAL_PARITY.md)
- [计算精度与发布待解决问题分类](OPEN_ISSUES_2026-10-08.md)
- [光学装调实验室](OPTICAL_ASSEMBLY_LAB.md)
- [优化算法真实性与兼容策略](OPTIMIZATION_ALGORITHMS.md)
- [产品能力与格式兼容矩阵](PARITY_MATRIX.md)
- [镜头数据求解入口](RADIUS_SOLVE_EDITOR.md)
- [大规模光线追迹性能](RAY_TRACING_PERFORMANCE.md)
- [赛德尔系数报告与非球面计算](SEIDEL_COEFFICIENT_REPORT.md)
- [STAROPT 工程格式](STAROPT_FILE_FORMAT.md)
- [表面类型与属性分类面板](SURFACE_PROPERTIES_EDITOR.md)
- [主题包开发规范](THEME_PACKAGES.md)
- [公差分析](TOLERANCING.md)
- [产品字体](TYPOGRAPHY.md)
- [界面语言、本地词库与漏译检查](LOCALIZATION.md)
- [UI 设计规范](UI_DESIGN_SPEC.md)
- [用户指南](USER_GUIDE.md)
- [Windows 未签名交付与升级保护（2026-10-12）](WINDOWS_INSTALLATION_UPGRADE_2026-10-12.md)
- [Zemax 分析设置与实现方式参考](ZEMAX_ANALYSIS_REFERENCE.md)
- [Zemax 基准配置边界](ZEMAX_BASELINE_CONFIGURATION_BOUNDARY.md)
- [Zemax 顺序模式操作数支持规范](ZEMAX_OPERAND_SUPPORT.md)

</details>

### 专题与配套资料

- [表面几何与相位](SURFACE_ANALYSIS.md)、[梯度折射率剖面](GRIN_PROFILE_ANALYSIS.md)、[激光束分析](LASER_BEAM_ANALYSES.md)、[图像模拟采样](IMAGE_SIMULATION_SAMPLING.md)
- [场景显示](SCENE_RENDERING.md)、[非序列彩色条纹](NSC_COLOR_FRINGES.md)、[外部操作数接口](USER_OPERAND_API.md)
- [图标资源与规范](assets/icons/README.md)、[帮助截图记录](assets/user-guide/README.md)、[异世界主题参考资料](assets/themes/isekai/references/README.md)、[非序列场景树交互提案](assets/ui-proposals/2026-11-23/non-sequential-scene-tree/README.md)

## 模块、工具和样例入口

- [初始结构](../labs/InitialStructure/README.md)、[镀膜设计](../labs/CoatingDesign/README.md)、[相机样例](../samples/camera-imaging/README.md)
- [顺序镜头样例](../samples/lenses/README.md)、[非序列样例](../samples/non-sequential/README.md)、[材料数据](../src/OpticalSystemDesign.Core/Materials/Data/README.md)
- [Zemax/Workbench 比较工具](../tools/OpticalSystemDesign.ZemaxComparison/README.md)、[原生采集工具](../tools/zemax_parity/README.md)、[参考与准备输入核验](../tools/validation/README.md)

验证工具不进入产品运行依赖；普通构建不启动 Zemax。

## 历史报告与阶段提案

[完整历史索引](history/README.md)保留原分组和补齐的阶段报告。旧材料是否保留取决于实际消费者、独有证据与替代情况；不能因标为 frozen 自动永久保留，也不能仅因日期较早删除仍在使用的参考。
