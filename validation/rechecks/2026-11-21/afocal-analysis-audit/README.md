# 无焦分析：算法域、单位与界面审计

日期：2026-11-21。范围是用户要求的“其他无焦分析是否误用有焦算法或单位”。这是目录级适用性、单位和显示链路审计，不是95支菜单镜头的新增数值认证；未新增原生程序捕获、操作用户桌面或重启应用。

## 发现与修复

| 位置 | 原问题 | 当前行为 |
|---|---|---|
| 五个图像入口 | 关闭相对照度后，Image Simulation可进入有限像面毫米像素映射，并把无焦角域PSF带入长度流程；其余入口表现为逆拟合失败或异常 | Image Simulation、Geometric Image、Geometric Bitmap、Partially Coherent Image、Extended Diffraction Image在源图像变换前统一返回NotApplicable。直接Core API也阻止该路径。原因明确为当前尚未实现角域图像映射，关闭相对照度不能绕过 |
| 惠更斯2D PSF图签 | 从格式化行读取数值并固定写µm，角域字段可能读成0 | Core原有值经typed DTO传递实际范围、质心、Strehl及单位，图签直接读取，波长仍正确使用µm |
| FFT及惠更斯2D PSF绘图 | 数据已是mrad，绘图控件坐标仍固定µm | 实际控件使用结果轴标签，离屏和普通PNG均显示mrad |
| 离焦点列 | 底部固定µm，从pane标题解析焦移；无焦中间物理面的汇总轴也误用全局D | pane携带数值及枚举单位，通过Mapper到实际绘图；最终无焦面使用D，中间物理面保持mm，有限面显示时换算µm。步长的既有数值语义保持：最终无焦输入50 mD = 0.05 D，其余面50 µm = 0.05 mm |
| 矩阵点列图签 | 固定µm，且从第一个“缩放标尺”行读取无焦情况下的停用长度字段0 | 单位取typed series；标尺宽度取实际typed绘图范围，避免停用字段和本地化行解析 |
| 参数及结果元数据 | 手动范围、FFT线/边缘范围、惠更斯MTF像素间距的停用长度字段仍带角域数值；部分参数把mrad或cycles/mrad写成µm/mm | 活动单位字段保留数值，另一域字段为0；PSF/MTF采样间距、频率、离焦步长按真实输入语义标注。历史设置键保留，不擅自改变输入值含义 |
| 不适用原因与指南 | 新英文原因在中文数据页仍原样显示，指南没有当前边界 | 非成功结果的已知分类值使用共同翻译；中英日指南增加角域/物理长度区分、图像入口边界、mD步长及无焦刀口说明。原27个计算章节、39组公式保留 |

没有把所有mm机械地改成角度。单光线实际交点、足迹、物理探测面辐照度、瞳孔和Y-Ybar仍使用物理长度；基面位置、焦距以及Seidel原始/横向/轴向距离系数保留其定义。Seidel在近准直时距离换算可能很大，这本身不能证明误用了角域像质算法。波前为waves或归一化瞳坐标，源分布不等于输出像域。

Foucault角域实现、网格畸变对象场切线坐标和衍射能量窗口当时也有并行任务修改。本审计核对了当前入口，但不把那些任务的算法修复或原生精度结果归作本轮交付。[并行专项](../afocal-riflescope-remaining/README.md)保留自身身份与设置。

## 可复查的范围

- [逐项80入口表](inventory-review.md)、[机器记录](inventory-review.json)。Afocal Riflescope首次扫描67个成功、8个明确不适用、5个15秒超时；五项显式缩小为3点/3×3网格后都成功。因此本轮最终诊断为72个有结果、8个不适用，所有输出绘图点有限。成功只表示本次显式设置下的执行与单位核查，不表示外部数值精度通过。
- [首次原始结果](riflescope-before.json)、[修复后扫描](riflescope-after.json)、[五项小网格复查](field-grid-recheck.json)。JSON保留每一项的实际参数、typed轴、范围摘要、标量、取消及原因。初始before/after同设置的成功项点数和范围摘要保持；这不是逐曲线比较，五个重跑项使用不同设置并单独标注。
- [禁用相对照度前](imaging-before.json)与[修复后](imaging-after.json)：同一份[显式设置](no-relative-illumination.json)，五个入口均明确不适用；原来的Success、Unavailable和异常均保留。
- [Beam Expander的24项](beam-expander.json)、[Binocular_System活动配置的21项](binocular-active.json)，共45个补查条目。只核查导入活动配置，没有把它称作全部配置或所有无焦文件认证。源文件未修改，[SHA-256及关键源代码身份](source-identity.json)。
- [最终实际界面与PNG](captures-final/capture-summary.json)：10个实际AnalysisPanel，9张普通PNG，包括FFT/惠更斯PSF、惠更斯截面/MTF、离焦及矩阵点列、不适用图像页。惠更斯2D覆盖浅色中文、深色英文、Isekai英文及900 DIP日文。采样是诊断设置，最终面板使用的显示值/文本随记录保存；不是独立精度曲线或完整主题/DPI认证。
- [早期实际捕获](captures/capture-summary.json)保留了由视图检查发现的PSF轴标签错误；`captures-final`是纠正后的结果。矩阵图签标尺在末轮另做修正与定向重查，见最终验证记录。

## 单位定义依据

[Ansys官方无焦像方说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Afocal_Image_Space.html)区分横向角度、纵向屈光度及每角度空间频率。[官方Seidel定义](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Seidel_Coefficients.html)保留镜头长度及波长单位，并说明近准直时距离系数的解释限制。[官方Incident Angle vs Image Height](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Incident_Angle_vs_Image_Height.html)评价实际主光线交点高度，因此该横轴仍是长度。

[官方Image Simulation](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Image_Simulation.html)对无焦图像有方向余弦像素语义；[Geometric Bitmap](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Geometric_Bitmap_Image_Analysis.html)也区分无焦单位。它们支持无焦图像不意味着本产品当前毫米像素管线已经实现同一映射，因此本轮先明确当前实现边界，没有用换标签代替算法实现。

## 验证日志与限制

[共享词库检查](localization-check.log)为4352条本地翻译、3952处UI出现、0缺失/错误。[最终默认输出Release构建](build-completed.log)成功，0警告、0错误。较早的`build-verified.log`有1条网络不可用时的NU1900包漏洞查询警告，保持原日志；没有降低持久构建/安全设置。

历史失败保留：最初47项检查有1项测试假定几何MTF视场扫描始终只有SpatialFrequency，实际无焦接口已有Frequency1等多频率参数；修改为验证实际频率参数后复验。中途新测试有一次Core/DTO同名枚举歧义编译失败；已明确DTO枚举。另一次重建期间源代码继续增加了DTO字段，旧引用导致CS1061，源稳定后默认输出构建通过。相关`tests*.log`及`build.log`保持原样，不计作通过。

最终[68项首批记录](results/afocal-audit-verified.trx)为67通过、1失败：有限矩阵图签错误地随内部绘图轴显示mm，而既有标尺需换算成µm。修复转换后，[3项相关复验](results/afocal-audit-caption-recheck.trx)全部通过，包括有限/无焦矩阵及有限五列离焦图。最终为[68项去重用例全部通过](verification.json)，不是将67和3相加。矩阵测试也核对实际Core标尺数值，避免只检查单位文字。

最终实际图纸包含无焦10个面板/9张PNG和[有限双高斯矩阵1个面板/1张PNG](captures-finite/capture-summary.json)，共11/10；有限标尺20 µm、无焦标尺2 mrad均与各自的绘图范围相符。未运行95镜头全矩阵、全部配置或报告格式专项。本轮改动不重新定义现有数值容差。

[末轮程序集身份回执](tested-app-identity.json)显示，相关测试目录与捕获目录使用相同App SHA-256；回执读取时默认目录已由并行任务再次重建，哈希不同，不能把那个后续二进制冒充本轮已测试身份。本轮默认目录构建通过以`build-completed.log`的实际运行记录为依据；未用隔离输出替代默认构建，也未关闭其他任务的进程。
