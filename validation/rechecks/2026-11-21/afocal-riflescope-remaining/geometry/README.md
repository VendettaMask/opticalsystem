# Afocal Riflescope：结构与几何/场扫描28项复核

同一内置原文件SHA-256：`36db5e0bd00f9435dbd0495d0bff5f5ccfa121ae95114dc75b11efdccf66570b`。

本组逐图查看了旧图库两侧，核对当前冻结设置、原生JPG/CFG身份及物理单位；对可运行的24个分析以现有产品入口重算数据。布局3项只核对既有真实视图；色焦移复用同日已通过15项VSTest的独立修复及真实面板。所有旧图与原生图保留。逐项完整原因、原设置、SHA和证据见[audit-geometry.json](audit-geometry.json)。

## 已改的真实缺陷

- **RMS vs Field / RMS Wavefront vs Field**：无焦单色波前应相对本色主光线方向求RMS；旧实现把主波长共同方向用于每条单色曲线，将横向色差混为单色倾斜。现单色各用自己的方向，复色Poly另用共同方向，保持真实横向色差。两入口逐点一致，普通内置有焦系统的参照球回归不变。Poly另加显式图例，真实面板4个复选框中可独立隐藏/恢复该曲线。
- **Zernike vs Field**：显示项数和拟合基底项数原来混用。App使用产品既有完整37项Fringe拟合，只显示请求的8项；Core新增独立可选fitTermCount，默认保持原有行为，拒绝拟合少于显示项。相同主波长、12环采样和参照下，前8项与既有Fringe系数表的37项拟合逐项一致。原生私有完整拟合阶数未公开，未把37项写成已复现其私有算法的结论。
- **Grid Distortion typed轴**：实际绘制object f-tan斜率，却声明mm。角度视场现标无量纲tan(field angle)，物高视场仍标mm；点坐标、映射和畸变百分比不变。原生网格图签0.9612%与本产品0.961184151%一致。
- **Through Focus单位标签（引用最新共享修复）**：旧矩阵底部硬编码µm，但平面已为D。当前读typed DefocusUnit，最终实际面板断言底部D、各列D，点列mrad。[实际检查](through-focus-aligned-unit-check.json)。
- **Color Focus Shift（引用已修成果）**：旧图库仍有有限焦距相减产生的µm极点；当前采用无焦屈光度差，最大变化0.158470469044D，原生图签0.1585D。见[该独立任务](../../afocal-color-focus-shift/README.md)。

## 设置和证据边界

波长RMS的旧软件是spot/centroid/mrad，原生是wavefront/chief/waves；Through Focus步长是0.05D对5D；全视场像差是颜色图对图标。已通过现有设置入口出对应检查图，保留默认值；切到图标后，本产品仍使用sqrt(abs(coefficient)/max)和最小3px画圈，原生图标取0起点范围，内圈大小不完全相同，未改真实系数来追图。

RMS Field Map的原生图约20个显示单元，不能直接据此确认样本节点数。软件21×21节点包含轴上点、显示20×20单元，节点最小值0.114926868waves；补20×20采样检查（19×19显示单元）得到0.136928506/0.736860817waves，原生图签0.1364/0.7385waves。该检查展示了节点/图像汇总位置的影响，不能称完整设置对齐；原生精确采样/汇总参考无raw导出，故不称数值通过、不反调物理算法。

Through Pupil / Through Field的原生JPG和CFG均与通用Angle vs Image Height逐字节相同，实际是重复配图，并不是两个扩展模式的原生捕获。当前扩展模式各自固定视场/光瞳并按其输入扫描；明确记为missing_native，不把模式改成通用分析来模仿错配图。

场曲原生图签的.5284/.2194等于当前主色场曲相对轴上值.528405470/.219419271D；其遗留mm术语不改变D图轴。原生最大畸变.9683%等于当前主色曲线max .968329582%，软件全色汇总1.112382920%采用不同汇总范围。

其他图主要是视角、窗口排列、物理单位换算、光瞳采样或配色差异。点列原生角秒转换mrad与当前图签舍入相符；瞳像差两侧都接近零，数值瞄准残差不能被当作物理像差加回。

## 验证

[verification.json](verification.json)和[checks.json](checks.json)记录**9组直接调用xUnit断言全部通过**：3色跨RMS接口、有焦跨接口、角度/物高网格单位、复色共同主光线、入口与处方不变、Fringe系数表完整基底、默认项数与边界。真实面板另检查了两个RMS入口的Poly勾选框：4条→3条→4条。

主测试项目成功编译，但VSTest在90秒后无法连接testhost，运行已中止，见[日志](logs/vstest.log)与[trx](test-results/afocal-rms-reference.trx)。没有把该次VSTest计为通过。离屏小项目还原日志有NU1900（受限网络无法查询NuGet漏洞数据）；并非C#编译警告。完整App构建由主智能体统一执行。

原生仅现有JPG/CFG；图片图签舍入比较、视觉比较、跨本产品接口一致性都不等同新的原生数值精度认证。没有DeepSeek调用，没有操作或重启用户前台程序。

## 28项覆盖

| 索引 | 输出 | 结论 |
|---:|---|---|
| 1 | 2D Layout | 显示差异 |
| 2 | 3D Layout | 显示差异 |
| 3 | Solid Model | 显示差异 |
| 4 | Seidel Diagram | 显示差异 |
| 5 | Spot Diagram | 核对通过（限定见JSON） |
| 6 | Full Field Spot Diagram | 核对通过（限定见JSON） |
| 7 | Matrix Spot Diagram | 显示差异 |
| 8 | Configuration Matrix Spot Diagram | 显示差异 |
| 9 | Ray Fan | 设置差异 |
| 10 | Footprint Diagram | 设置差异 |
| 11 | Grid Distortion | 修复 |
| 12 | Field Curvature and Distortion | 核对通过（限定见JSON） |
| 13 | Field Curvature | 显示差异 |
| 14 | Color Focus Shift | 修复 |
| 17 | Full Field Aberration | 设置差异 |
| 22 | Pupil Aberration | 核对通过（限定见JSON） |
| 23 | RMS vs Field | 修复 |
| 24 | RMS vs Wavelength | 设置差异 |
| 25 | RMS vs Focus | 显示差异 |
| 26 | RMS Field Map | 设置差异 |
| 27 | RMS Wavefront vs Field | 修复 |
| 28 | Zernike vs Field | 修复 |
| 29 | Through Focus | 修复 |
| 40 | Angle vs Image Height | 核对通过（限定见JSON） |
| 41 | Angle vs Image Height - Through Pupil | 缺对应原生模式捕获 |
| 42 | Angle vs Image Height - Through Field | 缺对应原生模式捕获 |
| 43 | Vignetting Diagram | 核对通过（限定见JSON） |
| 47 | Y-Ybar | 显示差异 |

## 重跑

从仓库根目录执行，先使用主智能体已统一构建的Release DLL：

```powershell
dotnet build validation/rechecks/2026-11-21/afocal-riflescope-remaining/geometry/render/Capture.csproj -c Release -p:BuildProjectReferences=false -m:1 --disable-build-servers
dotnet validation/rechecks/2026-11-21/afocal-riflescope-remaining/geometry/render/bin/Release/net10.0/OpticalSystemDesign.Tests.dll checks
dotnet validation/rechecks/2026-11-21/afocal-riflescope-remaining/geometry/render/bin/Release/net10.0/OpticalSystemDesign.Tests.dll render
```

`data`模式重算24项分析，`render`模式输出修复图和设置对齐图。捕获使用产品AnalysisPresentationKind和真实BuildResultContent，非人工重绘。RMS map物理数据本轮未改，因再次重算触发45/120秒人工捕获预算，最终读取已成功计算的未舍入AnalysisData，复用原Runtime格式化与产品专用显示重新渲染；相应*-render-data-source.json保留来源。其余图正常算后捕获。图标模式当前采用平方根绝对值半径和3px最小圆，这与原生零起点图标大小映射不同；均值和最大离焦系数分别在.0210/.3043waves图签舍入内一致，未声称复现私有图标规则。

目录根部`rms-field-6/12/24.json`、`rms-focus.json`等为最初探索数据，不是新的验收基准；逐项证据只使用JSON中显式列出的文件。
