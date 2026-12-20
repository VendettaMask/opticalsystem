# 本地矢量图标库

全项目设计与评审方法见[UI规范](UI_DESIGN_SPEC.md#全项目设计语言与工作方法)，功能造型以[图标语义规范](ICON_SEMANTIC_DESIGN.md)为准。光域后续纯投影 HUD 目标与已交付的 1.3 材质分开记录。

2026-11-03 起，全程序功能图标统一使用 **Optical Scientific Outline 1.3**：32×32 源网格、1.65 线宽、圆端点和圆连接，以及 `structure`、`signal`、`secondary` 三种信息角色。普通、黑洞及像素保持基础图形；光域采用科技HUD，异世界属于剑与魔法，使用魔导书、卷轴、法阵与炼金器具，各有236款独立主题SVG。工具栏、菜单、页面操作、命令搜索和内置实验室共用原生矢量渲染；主题切换时按当前主题重新取色，主题图形按独立资源身份缓存，几何按绘制线程缓存。

236 款专用图形包括 211 款新绘稿和 25 款确认稿。另有 1,748 款来自 `lucide-static 1.25.0` 的规范化通用 SVG，保留原始 ISC 许可。共 1,984 个可解析名称。

子窗口工具栏的功能按钮沿用分析区的双色图标，保留原有文字。分页、缩放等原有符号按钮保留紧凑尺寸。通过 `LocalIconLabel.Template` 为字符串按钮指定语义图标，保留 `Button.Content`、本地化及状态更新。暂停切换为继续时同步换图。已有图文内容只绘制一次。

下拉菜单和子菜单中的功能项配双色图标。右键菜单保留已有图标，原有纯文字项保持原样。普通参数列表、分隔线、单选标记、快捷键及子菜单箭头保持原样。原生菜单命令优先使用 `MenuItem.Icon`，已有图文标题只显示一个图标。共享命令根据入口决定是否创建图标。

[离线图库](assets/icons/index.html)和[五主题 SVG 包](assets/icons/scientific-outline-1.3.zip)收录 236 款专用图形和功能区、菜单及子窗口使用的 25 款通用图形。可切换五主题与普通主题的浅蓝底预览。包内含 1,305 份普通状态 SVG、261 份浅蓝底导出及 472 份主题母版。命令和物理数据颜色不随图标调整。

九项 MTF 曲线分别采用 `mtf-{fourier|huygens|geometric}-{frequency|focus|field}`。下降响应表示频率传递，穿焦峰表示离焦扫描，场点扇与场边响应表示随视场；频谱采样、次波圆弧和几何光线区分方法。三维 FFT MTF 与二维惠更斯 MTF 分别用频率曲面和频率等值图标识。二维视场 FFT 与几何 MTF 使用视场矩阵及不同的方法标记。详见[语义设计规范](ICON_SEMANTIC_DESIGN.md)和[本轮验证](../validation/rechecks/2026-11-03/semantic-icon-redraw/README.md)。

仓库文件：

- `scripts/data/lucide-icon-nodes.json`：仅离线重建备用SVG的节点输入，不嵌入产品；
- `scripts/data/lucide-package.json`：固定上游元数据；
- `Assets/Icons/LUCIDE-LICENSE.txt`：ISC 许可和 Feather 署名；
- `Assets/Icons/Scientific/Approved/*.svg`：25 个确认的原创稿；
- `Assets/Icons/Scientific/Designed/*.svg`：211 个按实际功能新绘的专用稿；
- `Assets/Icons/Scientific/Designed/manifest.json`：236 款专用图形与分析命令的设计元数据；
- `Assets/Icons/Scientific/Themes/{Lumen,Isekai}/*.svg`：各236款独立主题造型；
- `Assets/Icons/Scientific/Themes/manifest.json`：批准试稿、语法及材质；
- `Assets/Icons/Scientific/Glyphs/*.svg`：1,748 个规范化备用图标；
- `Assets/Icons/Scientific/catalog.json`：版本和来源元数据；
- `Controls/ScientificIconLibrary.cs`：有限内嵌目录、按需 SVG 加载、原生几何缓存；
- `Controls/LocalIcon.cs`：通用图标控件、禁用和强调前景适配；
- `Theming/ScientificIconPalette.cs` 与 `ThemeRegistry`：每个主题的角色配色；
- `scripts/build-scientific-icons.py`：离线、确定性的通用 SVG 制作脚本，不参与产品运行。
- `scripts/semantic_icon_designs.py`、`build-semantic-icons.py`、`export-semantic-icons.py`：本轮专用路径、绑定计划及图库导出。

熟悉的工具栏命令可使用纯图标，但必须提供 Tooltip：

```csharp
var resetButton = new Button
{
    Content = new LocalIcon { IconName = "rotate-ccw", Width = 18, Height = 18 }
};
ToolTip.SetTip(resetButton, "重置视图");
```

需要可见文字时使用：

```csharp
var saveButton = new Button
{
    Content = new LocalIconLabel("save", "保存")
};
```

新增图标名前先调用 `LocalIconLibrary.Contains`。该入口识别专用语义名和备用目录；`LocalIconLibrary.Names` 与 `ScientificIconLibrary.Names` 返回同一完整可解析目录，实际使用集以专用 manifest 和图库为准。未知名称显示同风格的 `circle-question-mark`，不会回退到旧像素图。业务代码不得按主题替换 `IconName`，也不得直接读取某个主题包。

## 主题配色

五个具体主题均注册 `ScientificOutline:<主题身份>` 图标包，画刷由各自 `IconPalette` 提供。普通、黑洞及像素共享基础几何；光域和异世界分别解析独立主题 SVG，不能仅换色。跟随系统解析为实际 Light 或 Dark。图标不改变文字、Chrome、主题身份或用户已选设置。

| 主题 | 结构 | 主信息 | 辅助 |
| --- | --- | --- | --- |
| 普通 Light | #8298A8 | #398FF0 | #28ADAF |
| 黑洞暗夜 Dark | TextMuted #A5978B | Accent #F0AE79 | PlotZeroLine #D5B89C |
| 光域 Lumen HUD | 钢色渐变 / #6C8D9D | #78DCFF | #C4F5FF，参考点金色 |
| 异世界 Isekai | #A18B5F | #EACC8B | #A6B48B |
| 像素 Pixel | TextSecondary | TextAccent | TextSuccess |

源图标为透明背景，不烘焙下拉箭头、控件选中背景或标签。禁用图标使用主题禁用色；白色或主题强调按钮前景、错误/警告/成功前景仍遵循宿主的可读性和状态语义。三维视角立方体沿用实际面的含义，轮廓和选中面按同一主题角色取色。光学曲线的波长、系列、材料标记和物面/光阑/像面角色色不属于功能图标配色。

背景对比度判断包含控件、内容呈现器、边框和面板。对不透明的 Pad 线性渐变，在该背景坐标中取色。普通主题先按图标中心的实际背景检查主信息色。对比度不足 3∶1 时，优先改用深灰蓝轮廓 `#4C6279`、蓝色动作 `#005BC7` 和青色参考 `#006F76`。浅蓝底与强调底都要求备选色各自达到 3∶1，仍无法达标时保留可读的宿主前景。菜单、右键菜单与子窗口使用相同规则。禁用与状态色优先，场景树和对象属性保留类别色。 见[五主题检查](../validation/rechecks/2026-12-20/icon-contrast/README.md)。

## 确认的专用语义与分析分类

公差编辑/查看分别使用表格加铅笔/眼睛；公差分析表示限值和响应；直方图使用相邻分箱；良率使用合格占比；报告使用文档和统计摘要。用户指南、操作数帮助、恢复未保存工程、关于分别采用手册、分类查询、历史恢复和信息符号。窗口管理使用确认的布局、分析克隆、更新锁定、多页关闭、默认布局保存和恢复语义。不要将这些专用命令名全局替换为有其他含义的通用名称。

2026-11-02 确认的九个分析分类图标在普通、黑洞及像素中保留基础几何，原始来源位于 [Assets/Icons/Analysis](../src/OpticalSystemDesign.App/Assets/Icons/Analysis/README.md)，活动目录中有同源的 `analysis-*` 矢量。光域和异世界使用对应的独立主题图稿；全部主题保持原显示尺寸、分类含义和菜单动作。Dark 使用已确认的黑洞暖色。

九类依次为光线迹点、报告、像差分析、波前、点扩散函数、MTF曲线、RMS、圈入能量和扩展图像分析；MTF为下降曲线，RMS为U形曲线，PSF为峰与衍射环。入口仍是原生下拉菜单，图标在左、文字在右，只有一个箭头；报告、波前、圈入能量后设置细分隔线。非序列模式、下拉项及其他工具栏同样使用新矢量包。

SVG 随标准 App 内嵌发布。解析器保留角色、组透明度和虚线，原生几何延迟到绘制环境初始化后建立并缓存，避免命令目录查询依赖图形平台。实际五主题、运行时切换、禁用状态及工作台验证见[本轮接入记录](../validation/rechecks/2026-11-03/theme-scientific-icons/README.md)。原九类接入的历史范围见[2026-11-02 记录](../validation/rechecks/2026-11-02/analysis-toolbar-svg/README.md)。

历史图形验证见[主题身份接入](../validation/rechecks/2026-11-03/icon-theme-identity/README.md)。本次单列两批共 15 款专用图形的分色像素及改动前就存在的 Apple Silicon 栅格差异，保留历史基准。

## 制作和来源保留

新增或改图须遵循[语义与主题造型规范](ICON_SEMANTIC_DESIGN.md#后续改图与文档同步)，同步五主题资源、完整图库与图包、原 Word/网页规范以及当前记录。光域的科技 HUD 和异世界的剑与魔法为长期设计要求，古典炼金器具属于异世界语汇。

新功能专用稿在 `semantic_icon_designs.py` 中定义并输出到 `Scientific/Designed`，写明实际含义、保持角色类名及 32×32 坐标；`Approved` 保留已有确认稿，不把新稿冒称已确认。新增图元必须同步原生解析验证。备用通用稿使用 `python scripts/build-scientific-icons.py` 从固定节点目录重建；脚本正确处理 SVG 弧线的紧凑标志位，统一坐标和角色，不访问网络，不修改专用路径。

按用户2026-11-05决定，旧`StandardLucide`、Game-icons与Farm-Fresh运行实现已退役；删除旧JSON/PNG、导入脚本、嵌入项及仅验证旧包的测试。`LocalIconLibrary`直接查询现行科学SVG目录，未知名称仍使用同风格问号；当时 221 款及五主题图形保留为 1.3 基线。

旧图标的提交历史保留，必要署名与许可移至[历史来源说明](../third_party/retired-icons/README.md)，不再随现行安装包分发。Lucide来源的规范化科学SVG仍使用ISC许可，其离线生成输入移到`scripts/data`，产品不再携带旧JSON解析器或运行目录。不能把旧作者署名转移到原创稿。
