# 顺序公差与 OpticStudio 26.1.0 对照

## 数据和单位

制造示例为应用内的 [Apochromatic_for_Cost_3_TDE_defaults.zmx](../../../../src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx)，SHA-256 为 `B08F276F4BE00FB0D578D3DF88FEECE2A0897E34B1F62169CB2C4DEC7DE0B40E`。该处方单位为 cm。原 TDE 有 COMP、TWAV 和 48 项制造误差。所有临时改动均使用副本。此目录的原生灵敏度结果在本机独立许可实例中运行，用 ZOS-API 的公差工具与数据查看器提取。比较程序只用原生列计算差值，不将其传给待测算法。

[48 项逐项对照](itemized.md) 同时列出光点、几何 MTF 和衍射 MTF 结果。[摘要](summary.csv) 逐组列出名义值和端点变化量的最大绝对差。每个 [原始表](native) 对应一个 [逐行结果](comparison)。组名依次表示采样、循环数、视场模式、准则及变体。0 次表示关闭装调。focus 表示近轴焦点，od 表示正交下降，其余正循环数组为阻尼最小二乘。fixedgap 删除原处方 MAZH 求解，split 同时输出汇总及四个视场。各组都使用线性差值，关闭强制光线瞄准，不使用拟合缓存。

- 原始数据的 position 从 0 开始，逐行结果从 1 开始。第 1 项对应原 TDE 第 3 行。field 0 为汇总，1–4 为单视场。rank 是本程序按最坏端点绝对变化量得到的排序。
- min、max 是相对名义值的有符号变化量。端点绝对值等于同列来源的名义值加变化量。error 统一按本地减 Zemax 计算。
- 光点半径及 X/Y 分量换算为 µm，波前为波，角度 RMS 为方向余弦，视轴误差为 rad，MTF 无量纲。MTF 组采用 50 周期/mm、全波长、子午与弧矢平均。
- 30 组、3,168 行、6,336 个端点。逐视场行和整机行共用同一组制造误差，不能把它们计为独立样件。

## 灵敏度结果

| 设置 | 变化量最大绝对差 |
| --- | ---: |
| RMS 半径，采样 3、6、9、12，DLS 一次，汇总 | 0.00004057 µm |
| RMS 半径，Y 和 XY 对称视场 | 0.00003947 µm |
| RMS 半径，近轴对焦和 OD，汇总 | 0.00004058 µm |
| RMS 半径，采样 3，DLS 一次，含逐视场 | 0.00011950 µm |
| RMS X / Y | 0.00004741 / 0.00000443 µm |
| 角度半径及 X/Y | 1.93 × 10⁻¹¹ |
| 视轴 | 1.97 × 10⁻¹⁴ rad |
| RMS 波前，采样 3 和 6 | 1.142 × 10⁻⁷ 波 |
| 几何 MTF，无补偿，采样 1 和 2 | 2.06 × 10⁻⁸ |
| 衍射 MTF，无补偿，采样 1–4 | 9.09 × 10⁻⁸ |
| 几何 MTF，采样 2，DLS 一次 | 1.04029e-06 |
| 几何 MTF，采样 2，OD 一次 | 9.84722e-09 |
| 衍射 MTF，采样 2，DLS 一次 | 9.89744e-08 |

逐视场差异最大的是 [第 36 项 TETY，第 4 视场](comparison/3-1-UserDefined-RMSSpotRadius-split.csv)。负端变化量为 Zemax 6.7054385824 µm，本程序 6.7055580777 µm。按 0.0001 µm 检查时此处超出，未将其隐去。复查脚本检查本次结果是否继续退化，摘要中已观察到的最大差值不代表用户设计的验收公差。

[波前逐光线示例](opdx/wizard.csv) 保存优化向导的 936 条 OPDX 行及其他控制行。[衍射采样探针](mtf-probes) 保存发生大像差的四个位置、各波长及网格结果，另有轴上离焦扫描。[对焦诊断](mtf-probes/FOCUS.md)记录主光线参考、阻尼及临界像距对照。低采样时会进入网格或零传递分支。分支规则依据测试样本识别，其他瞳形、遮拦和频率应单独验证。

## Monte Carlo 和良率

[各档良率和差值最大的 3 件](monte-carlo/README.md) 的光点半径均以 µm 表示。本次重新计算使用 [2026-12-27 原生样本](../../2026-12-27/manufacturing-monte-carlo-fixed) 保存的制造误差。下面两种统计分开报告。

| 50 µm 上限，装调一次 | 平均半径 µm | 通过件数 | 良率 |
| --- | ---: | ---: | ---: |
| Zemax 原始批次 | 28.092541 | 1,942 / 2,000 | 97.10% |
| 本地按相同制造误差回放 | 28.092543 | 1,942 / 2,000 | 97.10% |
| 本地独立抽样，种子 20261227 | 28.481227 | 1,935 / 2,000 | 96.75% |

[同样本 2,000 件](monte-carlo/replay-1-2000.csv) 最大半径绝对差 0.00015358 µm。[15 个阈值](monte-carlo/yield.csv) 共 30,000 个逐件判定，误收和误拒均为 0。[五循环 128 件](monte-carlo/replay-5-128.csv) 最大差 0.00007288 µm。[汇总](monte-carlo/summary.json) 和 [独立抽样](monte-carlo/mc-public.csv) 保留重新统计所需数据。独立抽样的件号不能配对比较。

[另 640 件波前和 MTF](criteria-monte-carlo/README.md)按 1 波上限或 0.05 下限验收，逐件判定一致。开启一次 DLS 后，64 件几何 MTF 最大差 6.043 × 10⁻⁷，64 件衍射 MTF 最大差 2.144 × 10⁻⁷。两批补偿后像距的最大差分别为 0.269 µm 和 1.969 µm。大像差下的衍射网格计算可能很慢，本次 64 件衍射回放约 10 分钟，含固定像距诊断及并行运行的其他测试，不能据此估算实际项目用时。

## 其他对照

- [附加处方](additional-systems/README.md) 覆盖 Cooke、非对称视场、偶次非球面和三个变焦配置。
- [面形](surface-forms/README.md) 包含 ISOA–D、TEZI 和 TEXI 的 118 个端点，另有 360 件按原生系数复算。
- [反向极限和反向增量](inverse/README.md) 对同一批 48 项分别按上限 17 µm 和增量 2 µm 反求。
- [波前和 MTF 蒙特卡洛](criteria-monte-carlo/README.md) 分开比较固定像距和优化后的测量，附镜组坐标间断对后间隔求解的复核。

## 复算

在已还原依赖的 Windows 仓库根目录用 PowerShell 7 执行以下命令。

```powershell
$check = './validation/rechecks/2026-12-30/tolerancing/Recheck.ps1'
& $check -Cases '1-0-UserDefined-DiffMTFAverage-split','3-1-UserDefined-RMSSpotRadius'
& $check -IncludeMonteCarlo
```

脚本构建 Release，检查 Core 和 Application 二进制哈希，输出至独立 artifacts 目录。仅复算本地结果不要求重采原生基准。Capture.cs、Focus.cs、Table.cs、Reference.cs 为独立 ZOS-API 采集工具，需已安装且有许可的 OpticStudio 和对应程序集。Manufacturing.TOL 是原生编辑器的文本导出。公开协议见 [Ansys 公差](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Tolerancing.html) 和 [公差操作数](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Tolerance_Operands.html)。
