# 序列公差复核 · 2026-12-28

本页保留第一阶段结果。后续已接入 STAT 3 并修改单轴补偿，当前数据和范围见[补偿位置及 UDD 复核](FOCUS-UDD.md)。

以随程序提供的 [Apochromatic for Cost 制造示例](../../../../src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx) 为基础。全处方和单一倾角实验采用不同的公差表及验收线，良率应在各自表内比较。

## 制造示例

使用[前次保存的 OpticStudio 输入和结果](../../2026-12-27/manufacturing-monte-carlo-fixed/README.md)，本地 Release 重新计算。原处方共 50 行，含 1 行 COMP、1 行 TWAV 及 48 项制造误差。保留原有求解，采样 3，补偿 1 轮。

| 对照项目 | 结果 |
|---|---|
| 48 项单项灵敏度的 96 个端点 | 相对名义值的 RMS 变化量平均绝对差 0.00000278 µm，最大 0.00004063 µm |
| 2,000 件同样本 RMS | 平均绝对差 0.00001561 µm，最大 0.00030349 µm |
| 50 µm 验收线 | 各通过 1,942 件，良率 97.1% |
| 15 档验收线 | 30,000 次合格判定一致 |
| 第 5 面补偿位置 | 平均绝对差 0.33731 µm，最大 2.90205 µm |

第 883 件的 RMS 与补偿位置差异均最大。保留这一件的扰动，重新扫描第 5 面间隔，不再优化其他参数。[扫描记录](focus-883.csv)包含原焦点两侧 ±0.1 至 ±5 µm 的实算值。

| 第 5 面间隔 | 光斑 RMS |
|---|---|
| Zemax 选取的 85.722216782 mm，Zemax 结果 | 29.63202833 µm |
| 同一间隔，本地重算 | 29.63200200 µm |
| 本地选取的 85.725118830 mm，本地重算 | 29.63172484 µm |

固定到相同间隔后，这件的 RMS 绝对差降为 0.00002632 µm。本地焦点两侧 0.1 µm 处的 RMS 均高于本地焦点。本次保留各自求得的补偿位置。另组 128 件各做 5 轮补偿时，位置平均绝对差 0.02305 µm，最大 0.25695 µm。两组样件不同，不能据此推断每件都能获得相同改善。

## 三种 STAT 分布

只保留第 5 面 TETY ±1.04248402°，前置一行 [STAT](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/STAT_Define_Statistics.html)。4 个视场，13 个波长，采样 3，无补偿，保留 F/8 及 MAZH。OpticStudio 26.1.0 导出每组 1,000 件。CSV 原始两列依次为 RMS 半径（cm）和倾角（度）。本地采用 16 µm 上限判定。

| 分布 | Zemax 通过数 | 本地同角度通过数 | 逐件判定差异 | RMS 最大绝对差（µm） | 本地独立抽样通过数 |
|---|---:|---:|---:|---:|---:|
| [STAT 0 3，截断正态](normal3.csv) | 857 | 857 | 0 | 0.00003849 | 870 |
| [STAT 1 0，均匀](uniform.csv) | 475 | 475 | 0 | 0.00004110 | 490 |
| [STAT 2 0，抛物线](parabolic.csv) | 100 | 100 | 0 | 0.00004111 | 91 |

回放只从 Zemax 读取倾角，将其转换为对应分布的随机输入。原生 RMS 只用于比较。独立抽样使用本地种子 20261227，随机序列与 Zemax 各自独立。修复前，STAT 1 在导入时失效，种子相同的本地试验通过 677 件。修复后通过 490 件，与手动指定均匀分布的试算一致。回放验证相同输入下的光学结果，独立抽样和自动测试另行检查分布特性。

## 边界与错误处理

- 第 20 行 TEDX 单独设为 [0, 5] mm，均匀抽样 12 件，种子 20261227。第 1、3、6 件 TRCX 追迹失败。其余 9 件满足 50 µm 条件，良率 9/12 = 75%。失效样件可以保存和复算。
- 第 8 行 TTHI 设为 [−0.10, 2.60] mm，面 2 最小间隔 −0.04262005 mm。第 8、9 行同时设为 ±1.40 mm，面 2 最小间隔 −0.24262005 mm。两种输入均被预检拒绝。无穷远物面和像面之后的无效间隔也会提示。
- 第 7 行 TRAD ±0.2 mm 保留 F/8 时两端 RMS 均与名义值接近。冻结该求解后，负端和正端分别变化 +0.00449、−0.00443 µm。重新运行默认设置可恢复原结果，源处方保持不变。
- [回归用例](../../../../tests/OpticalSystemDesign.Tests/TolerancePrescriptionTests.cs)覆盖分布次序、保存与读取、抽样范围与二阶矩、失效试验、间隔联动和求解行为。Release 版按 `FullyQualifiedName~Toleranc|FullyQualifiedName~MonteCarlo` 筛选，315 项通过，0 项失败或跳过。

## 复跑

在项目根目录用 PowerShell 运行，计算输出保存到独立的 artifacts 子目录。

```powershell
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release
& ./validation/rechecks/2026-12-28/tolerance-prescription/Recheck.ps1 -Workers 12
& ./validation/rechecks/2026-12-27/manufacturing-monte-carlo-fixed/Recheck.ps1 -Workers 15
```

以上数值对照覆盖该制造示例的 RMS 点列半径。其他镜头、MTF、波前和多配置联合良率仍需单独对照。第一阶段尚未接入 STAT 3。间隔预检覆盖轴向厚度，尚未验证倾斜镜片之间的三维机械干涉。
