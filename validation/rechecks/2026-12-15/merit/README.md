# 非序列原件评价函数的只读求值

[正式 Release 逐行回执](rows.json)保留原始行号、目标、权重、单位、执行状态和结果。评价使用当前对象表的一基编号、场景副本与材料快照，按行执行。每次调用仅使用本次追迹产生的探测器结果。原文件仍按原字节导出，两份文件的 SHA-256 均经复核。该入口不改写设计，不启动优化。

## Freeform optimization.zmx

17 行中 9 行是原始注释，8 行已执行。第 2 行清空全部探测器，第 4 行仅追迹对象 2 的 100,000 条分析光线，共传播 829,694 段。第 7、9 行分别读取对象 4 的角域 RMS 半径和位置域总通量，第 10 行取第 9 行的倒数。第 13、15、17 行根据对象 3 的真实三次样条计算长度和整个轮廓的极值，包括相邻控制点之间的驻点。

| 读数 | 结果 | 独立核对 |
|---|---:|---|
| 角域 RMS 半径 | 48.617437337251545° | 另一次实际追迹的 6,818 个非零角像元，经二维高斯积分，差 1.42×10⁻¹⁴° |
| 位置域总通量 | 0.990610397371 lm | 既有 OpticStudio 原件网格合计 0.990610251173 lm，绝对差 1.462×10⁻⁷ lm |
| 通量倒数 | 1.009478602944311 /lm | 用另一遍探测器总通量独立求倒数 |
| 长度、最大半径、最小半径 | 40、2、2 mm | 代入上限、上限、下限后返回 50、20、2 mm |

沿用[原生整机全部 10,201 格](../../2026-12-13/step-next/README.md)和第三方 CIE 1931 二度观察者表。最大格差 1.314×10⁻¹² W，仍有 69 格超过 10⁻¹² W。角域的对照是同一光学模型的独立积分，尚未取得商业软件该行的独立数值。未据此认定逐格或整套评价函数与商业软件等价。

## Lightning Trace Optimization Demonstration.ZMX

保留全部 7 行。标记和注释占 2 行，清空探测器占 1 行。第 4 行 NSLT 明确显示未实现，后续 2 行 NSDD 和 1 行 OPGT 因缺少输入而无数值。实际追迹次数为 0。另以两束已知功率的光线检查 OPGT 的达标和超差两种状态、重置、指定光源、位置及角度半径，并验证前次普通追迹不能填入 NSLT 分支。

## 复核与边界

在仓库根目录先运行 `pwsh -NoProfile -File validation/rechecks/2026-12-15/merit/verify.ps1`，再运行 `python -B validation/rechecks/2026-12-15/merit/verify.py`，得到[独立对照](check.json)。单元测试按 `FullyQualifiedName~ZemaxNscMeritTests` 筛选。

目前支持纯 NSC 单组、普通几何 NSTR、全部清空后的一次分析追迹、矩形探测器指定统计、前序行下限或倒数，以及 FREZ 的长度与两项半径约束。IgEr 保留原值，实际追迹若抛出错误则终止并报告。多次追迹叠加、分束、散射、偏振以及其余未接入的操作数或参数组合不生成模拟数值。操作数依据 [Ansys 非序列追迹和探测器定义](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Non_sequential_Ray_Tracing_and_Detector_Operands.html)及[评价函数操作数表](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Optimization_Operands_Alphabetically.html)。
