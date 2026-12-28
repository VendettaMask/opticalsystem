# 像面补偿与自定义分布复核

2026-12-28 至 29 日，OpticStudio 26.1.0 与本地 Release。使用同一支 [Apochromatic for Cost 制造示例](../../../../src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx)。[第一轮报告](README.md)保留修改前的结果。

共做三组对照。完整处方用于检查 48 项公差及良率。另两组分别只改变第 5 面的轴向间隔和 Y 轴倾角，便于区分优化器和随机分布的影响。每组单独判定，样件序号仅在本组有效。

## 完整处方

沿用[原生输入和设置](../../2026-12-27/manufacturing-monte-carlo-fixed/README.md)。4 个视场、13 个波长、采样 3、保留处方求解，第 5 面后间隔可调 ±5 mm，全部优化 DLS 一轮。逐件输入 Zemax 记录的公差扰动和面形系数，本地独立计算光斑及补偿位置。[2,000 件逐件对比](before-after.csv)及[48 项灵敏度](sensitivity.csv)保留原始精度。下表的数值均为与 Zemax 的绝对差，单位为 µm。

| 项目 | 修改前平均 | 修改后平均 | 修改前最大 | 修改后最大 |
|---|---:|---:|---:|---:|
| 2,000 件，第 5 面后间隔 | 0.337311 | 0.000917 | 2.902048 | 0.008129 |
| 2,000 件，补偿后 RMS 半径 | 0.00001561 | 0.00000941 | 0.00030349 | 0.00015358 |
| 48 项各取上下限，96 个 RMS 变化量 | 0.00000278 | 0.00000170 | 0.00004063 | 0.00004057 |
| 另取 128 件，DLS 五轮的第 5 面后间隔 | 0.023049 | 0.019939 | 0.256945 | 0.107173 |

一轮补偿的间隔绝对差第 95 百分位为 0.002934 µm，最大差在第 229 件。与修改前相比，1,938 件的间隔绝对差减小。第一轮报告中偏差最大的第 883 件，间隔绝对差从 2.902048 µm 降至 0.001223 µm。五轮使用另一批样件，不能从这两批的最大值推断增加轮数对某件产品的影响。

以补偿后 RMS 半径 ≤ 50 µm 为例，两边均为 1,942 件通过、58 件未通过，良率 97.10%。在 15、20、25、30、35、40、45、50、55、60、65、70、80、90、100 µm 共 15 档验收线上，30,000 次判定全部一致。50 µm 是沿用的示例验收线。

## 单独验证补偿位置

[Ansys 公差分析说明](https://ansyshelp.ansys.com/public/Views/Secured/corp/v271/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Tolerancing.html)给出全部优化 DLS 的执行顺序。先做一轮正交下降，再做指定轮数的阻尼最小二乘。平面像面、单个轴向补偿器和 RMS 光斑半径的组合使用[专用求解](../../../../src/OpticalSystemDesign.Core/Tolerancing/RadialImageFocus.cs)。每件从扰动后的间隔加名义补偿量出发，正交下降比较 RMS，DLS 计算各光线相对质心的径向距离及导数。最终位置通过实际追迹复核。若线性外推失效，则使用通用优化器。

公开资料未给出完整的迭代细节。试探步长、停止条件和阻尼参考本机 ZOS-API 实验。例如一份保存的蒙特卡洛镜头从 8.449517234845 cm 起步，依次试探 8.534012407193 和 8.312801173149 cm，正交下降取 8.418585568243 cm，DLS 随后试探 8.418593986828 cm。该诊断镜头用于观察求解过程，产品代码不读取这些记录。

将原公差表替换为 `COMP 5` ±5 mm 与 `TTHI 5 5` ±2 mm。用 OpticStudio 新生成 [2,000 组数据](axial.csv)，三列依次为光斑 RMS、补偿后间隔、扰动后间隔，原始单位均为 cm。复算只将第三列作为样件输入。中间版本在第 1,185 和 1,515 件的间隔偏差分别为 0.35084 和 0.33227 µm。收紧抛物线插值的使用条件后，这两件的绝对差分别为 0.000673 和 0.000616 µm。全组间隔平均绝对差 0.000325 µm，最大 0.001601 µm，光斑 RMS 最大绝对差 0.00000090 µm。

## STAT 3 自定义分布

按 [Ansys UDD 格式](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/User_Defined_Statistical_Distribution.html)，在统计行选择自定义分布，用紧随的 `TCMM skewed.udd` 指定文件。此次使用的概率表为

```text
0    0
0.5  1
0.75 2
1    4
```

各段按梯形面积累积，概率比为 2∶3∶6。OpticStudio 生成的 2,000 个倾角在三段内分别为 370、543、1,087 个。将每段分别归一到 [0,1] 后，段内均值依次为 0.481、0.499、0.489，均接近区间中点。[本地抽样](../../../../src/OpticalSystemDesign.Core/Tolerancing/UserDefinedDistribution.cs)在各段累计概率之间线性反查。只保留 `TETY 5 5` ±1.04248402°，不启用补偿。[原生数据](skewed.csv)第一列是 RMS 半径（cm），第二列是倾角（度）。

| 测试方式 | RMS 均值（µm） | RMS ≤ 16 µm | 良率 |
|---|---:|---:|---:|
| OpticStudio 原生抽样 | 17.4342084 | 691 / 2,000 | 34.55% |
| 本地用相同倾角复算 | 17.4342280 | 691 / 2,000 | 34.55% |
| 本地单独抽样，种子 20261227 | 17.4191746 | 713 / 2,000 | 35.65% |

同一倾角下 RMS 平均绝对差 0.00001955 µm，最大 0.00004107 µm，合格判定全部一致。独立抽样的良率相差 1.10 个百分点。两份随机序列不同，独立抽样只能比较统计结果。16 µm 用于区分这个小范围倾角实验中的样件。

## 复跑

在项目根目录运行以下 PowerShell 命令。每个脚本在首行打印新生成的输出目录。完整处方输出 `replay-1-2000.csv`、`replay-5-128.csv`、`sensitivity.csv` 与 `summary.json`。单轴和分布脚本分别输出 `axial-comparison.csv` 与 `skewed.csv`。

```powershell
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release
& ./validation/rechecks/2026-12-27/manufacturing-monte-carlo-fixed/Recheck.ps1 -Workers 14
& ./validation/rechecks/2026-12-28/tolerance-prescription/Recheck.ps1 -FocusOnly -Workers 12
& ./validation/rechecks/2026-12-28/tolerance-prescription/Recheck.ps1 -UddOnly -Workers 8
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --filter "FullyQualifiedName~Toleranc|FullyQualifiedName~MonteCarlo"
```

[回归测试](../../../../tests/OpticalSystemDesign.Tests/ToleranceDistributionAndFocusTests.cs)包含不等距 UDD、无效输入、文件变更后的离线复算、调焦边界和五组单轴实测起点。本次筛选 331 项通过，无失败或跳过。数值结论限于本例所列设置。曲面像面、多补偿器、MTF 和波前准则未在本轮逐件对比。
