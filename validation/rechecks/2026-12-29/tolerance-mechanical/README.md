# 制造公差导入、单面误差与机械支点复核

2026-12-29 · OpticStudio 26.1.0 · Optical System Design Release

使用[同一支复消色差制造镜头](../../../../src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx)。原表有 48 个制造项、1 个补偿器和 1 个检测波长控制行。原表不含单面倾斜、机械支点及多种滚转公差，所以另在处方副本中替换公差表，检查这些操作能否正确载入和计算。未修改随软件发布的示例。

## 逐项结果

| 范围 | 结果 | 最大绝对差 | 明细 |
| --- | --- | --- | --- |
| 关闭补偿，48 项、96 个上下限 | 平均绝对差 0.000001704 µm | 0.000040574 µm，第 38 行 TETY 上限 | [无补偿灵敏度](uncompensated.csv) |
| 一轮 DLS，48 项、96 个上下限 | 平均绝对差 0.000001703 µm | 0.000040567 µm，第 38 行 TETY 上限 | [原表灵敏度](original-sensitivity.csv) |
| 原表 2,000 件补偿后 RMS | Zemax 均值 28.09254072 µm，本地 28.09254328 µm | 0.000153576 µm | [逐件 RMS 和第 5 面后间隔](original-2000.csv) |
| 原表验收 | 50 µm 时双方均为 1,942/2,000，97.10%。15 个限值共 30,000 次判定无分歧 | 0 个百分点 | [逐档良率](yield.csv) |
| 原表独立抽样 2,000 件 | 本地 1,935 件通过，96.75%，较原生样本低 0.35 个百分点 | 两批抽样不同，无法逐件配对 | [独立样件](independent-2000.csv) |
| 另取五轮 DLS 的 128 件同样本 | 50 µm 时双方均为 124/128，逐件判定一致 | RMS 差 0.000072877 µm，补偿位置差 0.107174 µm | [五轮补偿](multi-cycle-128.csv) |
| 扩展 43 组、86 个上下限 | 逐组检查导入行数、启用状态、名义值及两端变化量 | 0.000014191 µm，TUTX 下限 | [逐组灵敏度](endpoints.csv) |
| 扩展 15 组、30 个上下限 | 环曲面、浮动光阑和倾斜坐标系 | 0.000069541 µm，TUTX 上限 | [补充灵敏度](stress.csv) |
| TRAD + TSTX 同样本 200 件 | 13.6 µm 时双方均为 151/200，75.50% | 0.000000907 µm | [修复前后逐件判定](mixed-200.csv) |
| 5 种 MPVT 共 60 件及 4 种径向公差共 8 件 | 68 件逐件核对 | 0.000002100 µm | [全部 268 件](samples.csv) |

灵敏度对比的是各自上下限 RMS 减名义 RMS，逐件对比的是绝对 RMS。带符号的差为本地值减 Zemax 值。第 5 面后间隔单列为 mm，原表一轮 DLS 的 2,000 件中补偿位置的最大差为 0.008129 µm。五轮 DLS 使用另一批输入，不能直接据此判断增加轮数的影响。合格条件使用未舍入的 RMS 光斑半径小于等于限值。50 µm 和 13.6 µm 都是对照用的验收线，原文件没有指定生产验收线。

按两个端点中较大的 RMS 增量降序排列，关闭补偿和一轮 DLS 两种设置下，双方的 48 项排名均一致。最敏感的是第 30 行第 3 面 TETY。第 38 行第 5 面 TETY 是两款软件之间的最大差异所在。原生输入和结果详见[原表两种设置](../../2026-12-27/manufacturing-sensitivity-fixed/README.md)。

独立抽样使用本地公差服务、一轮 DLS、种子 20261227 和 12 个工作线程。独立样件文件中 CriterionValue 为 mm，限值是 0.05 mm。统计请使用逐件 Passed 标志，界面百分比仅显示一位小数。

### 漏算单面倾斜的影响

在第 2 面半径 ±0.002 cm 和第 1 面倾斜 ±0.1° 同时存在的副本中，原先导入后漏算 TSTX，导致 183 件通过，良率高估 16 个百分点，逐件有 44 个判定分歧。修复后这 200 件的分歧为零。单独对 TSTX 测得下限响应 −0.20888654 µm，上限响应 +0.26901764 µm。无法完整映射的导入行现在会在分析前报出行号和原记录，必须明确替换或删除。

### 扩展组的覆盖范围

- [原生灵敏度输入与结果](native-endpoints.csv)逐行保留公差指令、视场方向和是否插入零值坐标间断。原生结果取自本次 ZOS-API 输出。扩展组采样 3，不做补偿。按组检查单面倾斜与跳动、曲率、通光半径、X/Y 偏心和径向偏心、绕 Z 轴旋转、滚转角与滚转跳动、支点控制、坐标间断偏心与倾斜。43 是测试组合数，含切换视场方向、镜组范围和滚转面的情况。
- 五种 MPVT 在第 1 至 2 面的单项 TETX 灵敏度结果相同。对第 3 至 4 面各取 12 件蒙特卡洛样件，原生保存镜头的支点相对第 3 面顶点依次为 0、0.21、−0.09300506、0.28214917 和 0.105 cm。单项和蒙特卡洛分别按实测行为处理。
- [原生样件输入与结果](native-samples.csv)中的 mixed 使用前次故障复现时采集的 200 组数据。其余 68 件为本次采集。TSDR、TEDR、TARR、TRLR 每组取两件能从原生保存镜头还原方位角的样件。方位角单位为弧度。长度从 cm 转到 mm，角度保持度。只用实取扰动和方位角作为输入，原生 RMS 用于比较。原表沿用[此前原生数据及补偿设置](../../2026-12-27/manufacturing-monte-carlo-fixed/README.md)，本轮重新运行本地 Release。配对试验检验给定误差下的光学结果，未验证两款软件各自从种子生成相同随机序列。
- **另有 12 组没有有效的 Zemax 双端点。** 第 1 至 2 面和第 3 至 4 面各以镜组首面为滚转面时，TARX、TARY、TARR、TRLX、TRLY、TRLR 未能取得有效双端点，见[未计入通过数的原生记录](native-failures.csv)。前三种操作数出现曲率读取和追迹错误，后三种出现跳动转换失败。第 1 至 2 面改用第 2 面作滚转面后，六种都能得到有效结果。该轴对称示例中 TETZ、TUTZ 接近零，两组 TSDI（第 1 面 ±0.002 cm，第 2 面 −0.19 至 +0.002 cm）的 RMS 变化都为零，不能据此推断非对称系统或实际截光时的精度。
- 参考 Ansys 的[公差操作数](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Tolerance_Operands.html)、[表面跳动](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/TIRX_TIRY_Tolerance_on_Surface_TIR.html)、[滚转跳动](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/TRLX_TRLY_TRLR_Tolerance_on_Roll_TIR.html)和[分段随机种子](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26104/en/OpticStudio_User_Guide/OpticStudio_Help/topics/SEED_Seed_the_Random_Number_Generator.html)说明。上述数值和支点表现来自本机实测。

## 结构编辑和非轴对称复核

[95 支顺序示例](catalog.csv)逐个通过文档服务打开，按每个源文件的非占位公差记录数检查导入数、启用数和预检结果。仅制造镜头带 50 条正式记录，其余 94 支在切换后均无残留公差。该项只检查导入。

镜面插入、成组粘贴、插入坐标间断、删除、撤销、重做和保存重开时，镜组首末面、滚转面和厚度调整面都需要指向原来的镜面。控制参数、单位和 Zernike 项次保持不变。测试同时检查导入表和已修改的编辑表。删除被引用的镜面时，导入定义留在未映射行，分析预检阻止继续。编辑中的表保留缺失标记，在同一行号插入新镜面不会自动接管旧引用。另覆盖了 TTHI 调整面 −1 和真正越界的调整面。

### 15 组补充试验

对照 [ZOS-API 参考数据与文件散列](native-stress.csv)、[修复前结果](stress-before.csv) 和[修复后结果](stress.csv)。每次重建镜头副本后核对其 SHA-256，再经导入和正式灵敏度计算。与前 43 组使用相同的采样 3、无补偿设置和 0.0001 µm 复核限值。以下是直接比较的 30 个端点，最大绝对差为 0.000069541 µm，出现在 TUTX 上限。名义值最大绝对差为 0.000085196 µm。

| 试验 | 发现和结果 |
| --- | --- |
| 两组浮动光阑 | 第 3 面通光半径为 7 mm 或 5 mm，偏差分别为 ±0.25 和 ±0.10 mm。修复前 F/8 曲率求解没有随入瞳更新，最大名义值误差 34.799011 µm，最大端点差 8.791442 µm。修复后分别小于 0.00000035 和 0.00000006 µm。 |
| 四组环曲面 | 在第 1 或第 4 面换用环曲面并增加 X 视场，TETZ 和 TUTZ 各取 ±3°。最大响应约 0.2690 µm，四组端点的最大绝对差小于 0.000000004 µm。 |
| 九组偏心且倾斜的处方 | 在原第 4 面前插入 X/Y 偏心 0.12/0.05 mm、X/Y/Z 倾斜 0.2°/0.3°/0.1° 的坐标间断。镜组和单面按局部轴扰动。TETZ 的虚假变化由约 0.04857 µm 降至浮点舍入量级。TTHI 的最大差由约 0.000180 降到 0.000000027 µm。 |

### 滚转支点形状预检

对制造镜头第 2 面分别采用标准球面、圆锥常数 −0.05、带非零系数的偶次非球面、双曲率环曲面以及两种单轴曲率为零的 TOROIDAL 表示。第 1 至 2 面为镜组，第 2 面为支点，分别运行 TARX、TARY、TARR 和 TRLY。保留[输入散列、原生诊断、ZTD 数值和抽样记录统计](native-profiles.csv)及[本地预检结果](profiles.csv)。每份输入重建后按 SHA-256 校验。24 组预检均与报告一致。

- 4 组标准球面均可运行，已包含在 43 组直接对照中。原生各运行 12 件，48 件滚转取值均非零。各组前两件保存镜头中每件都有两个坐标间断。
- 其余 20 组在原生报告中明确标为无效，ZTD 仍给出数值。若直接使用这些数值，圆锥面 TARY 的上限会出现约 1.36 µm 的表观差异。另作原生抽样，240 件的滚转量均为零，40 份保存镜头均没有新增坐标间断。本地预检现在会指出该支点面并阻止分析。上述 20 组不参与光学误差统计。
- [滚转角说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/TARX_TARY_TARR_Tolerance_on_Roll_Angles.html)和[滚转跳动说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/TRLX_TRLY_TRLR_Tolerance_on_Roll_TIR.html)还提到 X、Y 单轴公差可使用柱面。此处只对本机 26.1.0 测过的具体文件表示下结论。尚未找到可直接对照的有效柱面滚转支点，当前只开放标准球面。支点限制不要求镜组内所有面均为球面。

### 首面滚转的独立光学检查

原生操作数报错的 12 组沿用失败记录。[22 份独立镜头的名义 RMS 和几何参数](front-models.csv)来自本机另建的显式坐标间断模型。每个镜组共享零角度名义模型，径向下限为零，非零端点各建一个镜头。比较时本地仍使用原始 TOL 行。以每个原生模型的 RMS 减同组名义值得到[参考变化量](native-front.csv)，[24 个端点](front.csv)最大差 0.000001077 µm。这验证了同一物理滚转在这两组球面镜片上的效果，不能算作 12 组原生操作数执行成功。

- 模型将坐标原点沿局部 Z 轴移到首面曲率中心，旋转后返回首面顶点，追迹镜片，在同一支点作反向旋转后返回原光轴。首面半径、镜片厚度与末面后原间隔分别记为 R、d、g，插入的几段轴向距离依次为 R、−R、d、R−d、d+g−R。使用坐标间断上的物理转角直接建模。取公差工具的名义 RMS，不取辅助微小 TRAD 的上下限。
- 对给定滚转角的 TAR 模型，实际转角为首面半径 R 的符号乘输入角。X 方向采用 Y 轴负转角，Y 方向采用 X 轴正转角。两组首面的曲率符号相反。
- 对跳动模型，设末面半径为 r，半口径为 a，指定跳动为 t。独立参考按球面两边缘矢高差求中心横移 `c = −sign(r) × t × sqrt((r²−a²−t²/4)/(4a²+t²))`，再求 `θ = asin(−c/(d+r−R))`。建模前用两边缘矢高回代检查。产品使用投影曲面迭代。径向灵敏度按 +Y 方向。参见[滚转角](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/TARX_TARY_TARR_Tolerance_on_Roll_Angles.html)与[滚转跳动](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/TRLX_TRLY_TRLR_Tolerance_on_Roll_TIR.html)。

## 复算

Release 编译为 0 警告、0 错误。公差、蒙特卡洛、处方编辑、坐标间断、撤销重做和界面回归共 490 项，489 项通过，多行报告翻译在高负载下超时。改用固定分隔符匹配并保留参数原文后，定向复测 81/81 通过。两轮重复 79 项，新增支点形状和换行保留两项，合计 492 个不同测试的最近结果均通过。见[逐项测试记录](tests.txt)。早期回归还修复了公差行配色、界面初始化超时和英文自动保存提示中的数字格式，未更改自动保存行为。

最终 Release 另从[公开服务入口](../../2026-12-27/manufacturing-sensitivity-fixed/evidence/public.ps1)核对一轮补偿的[48 项、192 个结果值](public-48.csv)。每项的负端、正端、最坏端与变化量按 G12 格式均与内核一致。该文件中单位为 mm。2,000 件复算后增加的滚转支点预检不涉及原表的 48 项。新增检查后重算的原表灵敏度与此前逐值一致。核对了主程序、样件重放、扩展试验、示例检查和定向回归使用的 Core 程序集，SHA-256 均为 `74F0D449E2D6842F2D475ABB2C946110562BFAD3A5CC029082060B1860BA1F02`。

在仓库根目录使用 PowerShell。每次在 artifacts 新建独立输出目录。扩展脚本使用已保存的原生数据，要求 58 组直接对照、12 组独立模型对照和 268 件全部有效，单次差异小于 0.0001 µm，并检查 200 件混合误差的合格数与逐件判定、24 组支点预检及关闭补偿的 96 个端点。原表复核还运行 128 件多轮补偿对照。独立抽样可指定 12 个工作线程复现本次设置。

```powershell
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release
& ./validation/rechecks/2026-12-29/tolerance-mechanical/CheckCatalog.ps1
& ./validation/rechecks/2026-12-29/tolerance-mechanical/Recheck.ps1
& ./validation/rechecks/2026-12-27/manufacturing-monte-carlo-fixed/Recheck.ps1 -Workers 12 -IncludeIndependent
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --filter "FullyQualifiedName~Toleranc|FullyQualifiedName~MonteCarlo|FullyQualifiedName~MeritOperandRowPaletteTests|FullyQualifiedName~SurfaceBlock|FullyQualifiedName~SurfaceCopy|FullyQualifiedName~CoordinateBreak|FullyQualifiedName~PrescriptionService|FullyQualifiedName~MultiConfigurationOperand|FullyQualifiedName~UndoRedo|FullyQualifiedName~LocalUiCatalogTests|FullyQualifiedName~LocalUiTemplateReplacementTests|FullyQualifiedName~UiLocalizationTests|FullyQualifiedName~LocalizationPerformanceTests"
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --filter "FullyQualifiedName~LocalUiCatalogTests|FullyQualifiedName~LocalUiTemplateReplacementTests|FullyQualifiedName~UiLocalizationTests|FullyQualifiedName~LocalizationPerformanceTests|FullyQualifiedName~ToleranceSurfaceReferenceTests|FullyQualifiedName~TolerancingPanel|FullyQualifiedName~MeritOperandRowPaletteTests|FullyQualifiedName~MechanicalToleranceTests"
```
