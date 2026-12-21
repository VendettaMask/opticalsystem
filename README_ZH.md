<p align="center">
  <img src="src/OpticalSystemDesign.App/Assets/Brand/AppIcon.png" alt="Optical System Design 应用图标" width="104" />
</p>

<p align="center">
  <a href="README.md">English</a> · <strong>简体中文</strong>
</p>

<h1 align="center">Optical System Design</h1>

<p align="center">
  <strong>光学系统设计与仿真工作台</strong><br />
  在同一桌面应用中完成顺序与非序列建模、光线追迹、成像分析、优化与公差分析。
</p>

<p align="center">
  <a href="https://github.com/VendettaMask/opticalsystem/actions/workflows/ci.yml"><img src="https://github.com/VendettaMask/opticalsystem/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI 实时状态" /></a>
  <a href="global.json"><img src="https://img.shields.io/badge/C%23%20%2F%20.NET-10-512BD4?style=flat-square" alt="C# / .NET 10" /></a>
  <a href="docs/ARCHITECTURE.md"><img src="https://img.shields.io/badge/Avalonia-Desktop-7C3AED?style=flat-square" alt="Avalonia 桌面界面" /></a>
  <a href="https://github.com/VendettaMask/opticalsystem/releases"><img src="https://img.shields.io/badge/Release-Preview-D99A3D?style=flat-square" alt="下载预览版" /></a>
</p>

<p align="center">
  <a href="#功能一览"><strong>功能一览</strong></a> ·
  <a href="#安装与启动"><strong>下载与安装</strong></a> ·
  <a href="#开发者快速开始"><strong>快速开始</strong></a> ·
  <a href="docs/README.md"><strong>阅读文档</strong></a> ·
  <a href="https://github.com/VendettaMask/opticalsystem/issues"><strong>反馈问题</strong></a>
</p>

<br />

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/readme/2026-12-21/workbench-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/readme/2026-12-21/workbench-light.png" />
    <img src="docs/assets/readme/2026-12-21/workbench-light.png" alt="Optical System Design 主窗口中的变焦镜头数据、二维布局与系统选项" width="1120" />
  </picture>
</p>

<p align="center">
  <sub>2026 年 12 月 21 日的工作台实图。内置变焦镜头的镜头数据与二维布局并排显示。</sub>
</p>

---

## 当前源码中的变化

以下功能以 12 月 21 日的源码为准。使用安装包时，可在 **帮助 → 关于** 查看构建来源，再对照[版本记录](packaging/windows/RELEASE_NOTES.md)。

- **在 Apple 芯片 Mac 上运行 FFT 分析。** 在“设置 → 计算设置”开启自动使用 GPU。追迹与变换可分别选择设备，完成后在 PSF 或 MTF 的状态栏确认是否实际使用 GPU。[调度条件与实测](docs/RAY_TRACING_PERFORMANCE.md)
- **比较局部优化算法。** 从同一处方开始，设置内核上限，比较函数评价次数、最终评价值和停止原因。自动模式按收敛情况停止，最多迭代 1,000 次。[操作步骤](docs/USER_GUIDE.md#局部优化)
- **复核窄共振。** 把起止波长设为同一个数，即可用逐波长 Bloch FDTD 复查单点。分别改变网格和记录时长，再检查 RCWA 对傅里叶阶数的敏感性。[收敛检查](docs/USER_GUIDE.md#微纳光学设计)
- **在窄窗口中工作。** 用箭头查看其余命令，用“更多”选择隐藏标签。计算期间可收起进度卡，对照上一次结果。[工作区操作](docs/USER_GUIDE.md#工作区显示与导出)

## 12 月 19 日测试版新功能

- **批量编辑操作数。** 按住 Shift 点击行号可连选，按住 Ctrl 可跳选。在选区内右键即可批量复制、粘贴或删除。评价函数和公差表按原行序插入副本，多配置表把各配置值写入兼容行，并保留目标参数绑定。[操作指南](docs/USER_GUIDE.md#用右键插入复制粘贴或删除操作数)
- **复核衍射截止附近的光谱。** 在微纳光学设计中设置入射角，按出射角查看衍射级次，比较两档网格间距下的 FDTD 结果。“亚网格材料边界”和“双网格收敛核验”可分别开启。数据表保留原始时域功率，方便对照。[计算设置和适用范围](docs/USER_GUIDE.md#微纳光学设计)
- **追查杂散光来源。** 在非序列模式下按角度扫描点源透射率（PST），对峰值附近的角度加密采样，查看各条路径对峰值的贡献。[PST 扫描与溯源](docs/USER_GUIDE.md#非序列-pst-扫描与溯源)
- **按文件名识别镜头。** 在顺序模式打开或导入 ZMX 文件时，窗口标题显示原文件名和扩展名，文件内的镜头标题保持原样。

**窄共振精度提示**　测试版 `dd6ae0c2` 中，纳米柱算例在 572 nm 处的透射率偏差为 6.19 个百分点，超出该测试的 5 个百分点容差。使用前请查阅下方版本记录中的入射角、网格和参考值。

[下载测试版](https://github.com/VendettaMask/opticalsystem/releases/tag/v1.0.4-test.20261219) · [版本记录](packaging/windows/RELEASE_NOTES.md)

## 桌面工作台

镜头编辑器、二维和三维布局及分析页支持停靠、分栏与浮动。**实验室** 菜单提供 AI 初始结构、光学镀膜设计、相机成像仿真、光学装调、[光机与杂散光](docs/USER_GUIDE.md#光机与杂散光实验室)和[微纳光学设计](docs/USER_GUIDE.md#微纳光学设计)。

界面支持简体中文、英语和日语，可跟随系统外观，也可选择普通、暗夜、光域、异世界或像素主题。异世界主题采用英文界面和 Almendra 字体。各主题使用项目自绘的[科学 SVG 图标](docs/LOCAL_ICONS.md)。

从 **文件 → 示例** 浏览 [14 类、95 支顺序镜头](docs/USER_GUIDE.md#镜头示例)。这 95 支镜头构成精度验收基准，可查阅[逐镜头数值对照](validation/rechecks/2026-11-08/menu-all95-current-replay/README.md)和[当前状态](docs/CURRENT_STATUS.md)。

非序列模式也提供 **文件 → 示例**，收录 16 类、106 个 ZMX 示例。完整支持的设计直接打开。若显示源对象表，请先核对追迹限制和所需资源。导入失败时保留当前场景。[示例范围](src/OpticalSystemDesign.App/Assets/NonSequentialExamples/README.md)

其中 Color Fringes 已支持 ZMX 导入、波片模式追迹和彩色探测器显示。[使用方法与光谱拟合范围](docs/NSC_COLOR_FRINGES.md)

**设置 → 镜头工具 → 镜头缩放** 可对受支持的表面范围及全部配置按倍率缩放，或切换镜头表长度单位。表面绘图支持颜色、透明度、隐藏及行色设置。FFT PSF、MTF 和衍射圈入能量提供在原物理范围内按需加密，保留采样与收敛诊断。[当前操作](docs/USER_GUIDE.md) · [计算定义](docs/COMPUTATION_GUIDE.md)

## 功能一览

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>🔭 镜头建模与布局</h3>
      <p>编辑曲率、厚度、材料、面型、孔径、视场和波长，设置变量、解与拾取。多配置可在镜头表头前后切换，并与系统选项、布局和撤销/重做联动。</p>
      <a href="docs/GUI_QUICKSTART_REFACTOR.md">桌面工作流 →</a>
    </td>
    <td width="50%" valign="top">
      <h3>📈 追迹与成像分析</h3>
      <p>按视场、波长和镜头配置计算几何像差、波前、干涉条纹、PSF、MTF、包围能量和相对照度。</p>
      <a href="docs/PARITY_MATRIX.md">分析与模型一览 →</a>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🎯 优化与公差</h3>
      <p>通过变量、评价函数和约束驱动优化。用双侧灵敏度、反向公差、镜组补偿和 Monte Carlo 评估制造偏差，查看多配置联合分析的直方图、良率与报告。</p>
      <a href="docs/OPTIMIZATION_ALGORITHMS.md">优化算法</a> · <a href="docs/TOLERANCING.md">公差分析 →</a>
    </td>
    <td width="50%" valign="top">
      <h3>🧩 初始结构设计</h3>
      <p>根据设计规格生成或检索起始镜头，开展自主拓扑搜索、受约束补偿及胶合结构搜索。使用托管 AutoLens 的 CPU 或 CUDA 路径生成候选，通过检查点续跑，并将按规格验收的方案收录到方案库。</p>
      <a href="labs/InitialStructure/README.md">内置模块说明 →</a>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🌈 光学镀膜设计</h3>
      <p>设计减反、高反和窄带膜系，编辑膜厚与 n/k 材料，计算 R/T/A 和 OD 光谱。支持膜厚优化、膜系结构搜索、制造公差分析及实验保存。</p>
      <a href="labs/CoatingDesign/README.md">内置模块说明 →</a>
    </td>
    <td width="50%" valign="top">
      <h3>🛠️ 工程、材料与制造资料</h3>
      <p>使用材料库和镜头库，以 .staropt 保存工程。将工程输入、实验记录和所选结果创建为单文件 .starpack 归档，供分享和恢复。导出处方和分析 CSV、PNG 图像、Word/PDF/Markdown/HTML 设计报告、制造图纸和分面 STEP。文件指南列出 ZMX、SEQ、LEN 的交换格式与字段。</p>
      <a href="docs/FILE_FORMATS_AND_PLUGINS.md">文件与交换格式</a> · <a href="docs/MARKDOWN_REPORT_EXPORT.md">设计报告 →</a>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🔦 非序列与杂散光</h3>
      <p>在独立对象文档中编辑光源、光学对象、机械 STL 网格与探测器；通过分支追迹、光线数据库、路径筛选和探测器重建检查传播与能量。</p>
      <a href="docs/NON_SEQUENTIAL_TRACING.md">非序列工作流</a> · <a href="docs/NONSEQUENTIAL_PHASE2_STRAY_LIGHT.md">杂散光链路 →</a>
    </td>
    <td width="50%" valign="top">
      <h3>📷 相机成像仿真</h3>
      <p>将三维直射、标量衍射及非序列探测功率接入传感器、RAW/ADC 和基础 ISP。比较 A/B 成像结果，按波段生成场景图像，并对多个斜边区域测量 SFR。</p>
      <a href="docs/CAMERA_IMAGING_LAB.md">相机成像实验室</a> · <a href="docs/SCENE_SLANTED_EDGE_SFR.md">场景斜边分析 →</a>
    </td>
  </tr>
</table>

### 分析与显示

| 工作 | 当前可用内容 |
| --- | --- |
| 几何像质 | 点列、光线扇形、场曲/畸变、横向色差、RMS 随视场/波长/焦点变化、赛德尔系数及柱形图自动量程 |
| PSF、MTF 与能量 | FFT 和惠更斯 PSF，傅里叶、惠更斯和几何 MTF，包围能量与相对照度。傅里叶 MTF 随视场支持六个可独立设置的频率，另有三维 FFT MTF、二维惠更斯 MTF 和二维视场 FFT/几何 MTF |
| 波前与干涉 | 波前图提供曲面、等高线、二维热图；干涉图提供灰度、伪彩色、等高线及两光束、倾斜、分析面和子孔径设置 |
| Zernike 系数 | Fringe、Standard、Annular 三种具名系数表与拟合统计，另有系数随视场分析；波前分布通过“波前图”查看 |
| 交互与导出 | 切换绘图、数据和文本页，调整曲线、图例与线宽，缩放或平移图像。图幅可自动适应或固定为 16:9、4:3，支持适应窗口、原始大小查看及完整 PNG 导出 |
| 布局与实体 | 二维布局、三维布局与实体模型，支持视角预设、方向指示、光线显示及 PNG 导出 |

分析设置见[用户指南](docs/USER_GUIDE.md)，干涉条纹的采样与计算见[干涉条纹说明](docs/INTERFEROGRAM_2026-10-26.md)。

## 安装与启动

### 下载安装包

打开 [GitHub Releases](https://github.com/VendettaMask/opticalsystem/releases)，在预览版的 **Assets（附件）** 中选择对应安装包。

| 平台 | 附件标识与格式 |
| --- | --- |
| Windows x64 | `win-x64` · EXE |
| Windows ARM64 | `win-arm64` · EXE |
| Mac Apple Silicon（M 系列） | `osx-arm64` · DMG |

安装包内含 .NET 运行时、内置实验室和应用字体。版本记录随安装包发布。

### 使用 Windows 安装包

运行对应架构的 EXE，按向导安装。完整安装包也可用于原位升级。安装、修复和恢复步骤见 [Windows 安装指南](docs/WINDOWS_INSTALLATION_UPGRADE_2026-10-12.md)。

### 使用 Apple Silicon Mac 版

打开 `osx-arm64` DMG，将 **Optical System Design.app** 拖入“应用程序”。首次启动步骤见 [Mac 安装说明](packaging/macos/README.txt)。

### 软件更新与用户指南

在 **帮助 → 关于** 检查并下载更新，再选择 **安装更新并重启**。**包含测试版**开关用于接收预览版更新。

在 **帮助 → 用户指南** 中搜索功能、分析和操作步骤。

可按当前章节、全部计算原理或完整指南导出 PDF，也可直接查阅中、英、日三种语言的[离线手册](docs/README.md#离线手册)。

### 从源码启动

安装 [global.json](global.json) 指定的 .NET SDK，在仓库根目录运行以下命令。

```powershell
dotnet restore OpticalSystemDesign.slnx --locked-mode
dotnet build OpticalSystemDesign.slnx -c Release --no-restore /m:1 /nr:false
dotnet run --project src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release --no-build
```

Windows 直接双击 [Run-OpticalSystemDesign.cmd](Run-OpticalSystemDesign.cmd)。脚本优先使用配置过的统一工作区入口；产品源码或资源变化时先构建正常Release输出，成功并校验后才启动，未变化时跳过编译。构建失败不会回退旧产物。加 `--check` 只校验，不编译、不打开界面。macOS 使用 [Run-OpticalSystemDesign.command](Run-OpticalSystemDesign.command) 构建并启动应用。

## 开发者快速开始

根解决方案包含主程序、内置模块及回归测试。

```powershell
# 在上面的 Release 构建后运行测试
dotnet test OpticalSystemDesign.slnx -c Release --no-build --no-restore /m:1 /nr:false

# 构建 Windows 安装包
.\Build-Installer.cmd
```

打包所需工具与命令见[构建指南](docs/BUILD_AND_RELEASE.md)。

<details>
<summary><strong>展开查看代码结构</strong></summary>

| 路径 | 职责 |
| --- | --- |
| `src/OpticalSystemDesign.Core` | 共享光学模型、材料、追迹、分析、优化、公差与文件内核 |
| `src/OpticalSystemDesign.Application` | 无 UI 的应用服务、事务、工作区与 DTO 映射 |
| `src/OpticalSystemDesign.App` | 桌面工作台、内置模块 UI 与恢复入口 |
| `src/OpticalSystemDesign.Modules` | 内置模块显示适配，复用共享计算与规范 DTO |
| [`labs/`](docs/ARCHITECTURE.md#内置实验室) | 内置实验室的专用计算引擎 |
| `tests/`、`tools/` | 回归测试、离线验证与维护工具 |
| `docs/` | 当前指南、功能契约与带日期的阶段报告 |
| `validation/`、受版本管理的 `artifacts/` | 保留文件、设置、版本及哈希身份的验证证据 |

[系统架构](docs/ARCHITECTURE.md) · [代码地图](docs/CODE_READING_MAP.md) · [协作说明](AGENTS.md)

</details>

## 参与改进

欢迎通过 [Issues](https://github.com/VendettaMask/opticalsystem/issues) 提交问题与建议，或通过 [Pull Requests](https://github.com/VendettaMask/opticalsystem/pulls) 参与改进。

报告计算问题时，请附上软件版本、分析设置、复现步骤、预期结果和实际结果。有可公开分享的最小示例工程时，也欢迎一并附上。代码贡献流程见[协作说明](AGENTS.md)。

## 项目定位与致谢

**Optical System Design** 是由 **S.T.A.R. Labs** 维护的非商业项目。感谢以下项目及其贡献者。

- **运行与桌面界面**：[.NET](https://github.com/dotnet/runtime)、[Avalonia](https://github.com/AvaloniaUI/Avalonia)、[Dock](https://github.com/wieslawsoltes/Dock)、[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)。
- **图形、文字与平台适配**：[SkiaSharp / HarfBuzzSharp](https://github.com/mono/SkiaSharp) 及其上游 [Skia](https://skia.org/)、[HarfBuzz](https://github.com/harfbuzz/harfbuzz)，以及 [Avalonia ANGLE](https://github.com/AvaloniaUI/angle)、[MicroCom](https://github.com/kekekeks/MicroCom)、[Tmds.DBus](https://github.com/tmds/Tmds.DBus)。
- **光学算法与交互参考**：[Optiland](https://github.com/optiland/optiland)、[AutoLens](https://github.com/AI4Optics/AutoLens)、[DeepLens](https://github.com/vccimaging/DeepLens)、[TFStudio](https://github.com/aai2k/TFStudio)、[tmmcore](https://github.com/aai2k/tmmcore)。感谢其在光学建模、初始结构与镀膜设计方面的工作。
- **开放材料数据**：[refractiveindex.info database](https://github.com/polyanskiy/refractiveindex.info-database)。
- **字体**：[DM Sans](https://github.com/google/fonts/tree/main/ofl/dmsans)、[思源黑体](https://github.com/adobe-fonts/source-han-sans)、[JetBrains Mono](https://github.com/JetBrains/JetBrainsMono)、[Noto Sans CJK](https://github.com/notofonts/noto-cjk)、[Inter](https://github.com/rsms/inter)、[Fusion Pixel Font](https://github.com/TakWolf/fusion-pixel-font)、[Almendra](https://github.com/google/fonts/tree/main/ofl/almendra)、[STIX Two Math](https://github.com/stipub/stixfonts)。字体用途与许可见[字体说明](docs/TYPOGRAPHY.md)。
- **图标**：桌面界面采用项目自绘的[科学 SVG 图标](docs/LOCAL_ICONS.md)。[Lucide](https://github.com/lucide-icons/lucide) 通用图标作为备用资源随应用分发，[许可文件](src/OpticalSystemDesign.App/Assets/Icons/LUCIDE-LICENSE.txt)保留 Lucide 的 ISC 许可和源自 [Feather](https://github.com/feathericons/feather) 的图标署名及许可。
- **构建、测试与测试依赖**：[MSBuild](https://github.com/dotnet/msbuild)、[NuGet](https://github.com/NuGet/NuGet.Client)、[PowerShell](https://github.com/PowerShell/PowerShell)、[VSTest / .NET Test SDK](https://github.com/microsoft/vstest)、[xUnit.net](https://github.com/xunit/xunit)、[Coverlet](https://github.com/coverlet-coverage/coverlet)、[Newtonsoft.Json](https://github.com/JamesNK/Newtonsoft.Json)、[Inno Setup](https://github.com/jrsoftware/issrc)。
- **离线验证与报告工具**：[Python](https://github.com/python/cpython)、[NumPy](https://github.com/numpy/numpy)、[SciPy](https://github.com/scipy/scipy)、[Matplotlib](https://github.com/matplotlib/matplotlib)、[Pillow](https://github.com/python-pillow/Pillow)、[pythonnet](https://github.com/pythonnet/pythonnet)、[python-docx](https://github.com/python-openxml/python-docx)、[ReportLab](https://pypi.org/project/reportlab/)、[FreeCAD](https://github.com/FreeCAD/FreeCAD) / [Open CASCADE Technology](https://github.com/Open-Cascade-SAS/OCCT)、[Node.js](https://github.com/nodejs/node)。

来源、署名与许可见[算法参考声明](third_party/autolens/AutoLens-NOTICE.txt)、[镀膜参考归档](third_party/coating-reference/README.md)和[材料目录说明](src/OpticalSystemDesign.Core/Materials/Data/README.md)。

<p align="center">
  <sub>Optical System Design · S.T.A.R. Labs</sub>
</p>
