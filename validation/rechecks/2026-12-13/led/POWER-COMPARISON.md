# 非序列功率与原生读数并列核算

新增 [NonSequentialPowerComparison.Replay](../../../../src/OpticalSystemDesign.Core/NonSequential/NonSequentialPowerComparison.cs) 供程序调用。默认追迹、能量收支、物理功率、界面和原有严格对照均保持原样。额外的比较功率用于复现读数，不能用于能量守恒、优化或物理验收。

## 正常 Release Core 复核

使用 80 组矩形偏振探测器和 48 组 LED 追迹，按原生逐段标量、实时探测器总功率和独立 80 位物理结果分别计分。两道绝对门槛均为 1e-12 W。每组取各光段及探测器误差的最大值。

|C# 输出|对 80 位物理值|最大差 W|对原生读数|最大差 W|
|---|---:|---:|---:|---:|
|物理功率|128/128|1.90064e-15|60/128|2.52565e-12|
|比较功率|60/128|2.52573e-12|128/128|1.15463e-14|

比较功率与原生读数的最大差发生在 120° 第 9 步，矩形探测器最大差为 6.66e-16 W。[本地 C# 预测](csharp-predictions.json)、[逐条差值](csharp-dual.csv)、[汇总](csharp-dual.json)均已保存。28 组的两种目标值相距超过 2e-12 W，两个验收区间互不相交。不能把两列各自的 128/128 合并成一个物理功率与 Zemax 完全一致的结论。

[新增 C# 测试](../../../../tests/OpticalSystemDesign.Tests/NonSequentialPowerComparisonTests.cs)还覆盖初始 [5 条 LED 光路](comparison-led.json)，以及偏振开启时的 [20 组探测器](comparison-components.json)共 960 像素。比较功率对 LED 各段最大差 1.11e-15 W，探测器对原生末段最大差 3.66e-15 W。20 组分量总功率及逐像素最大差 3.33e-16 W。原始物理对照仍有 3 条 LED 和 8 组偏振超差，未改判。测试核对调用前后的完整追迹序列化结果相同。

## 来源和适用范围

- [C# 预测程序](comparison-replay/Program.cs)由本地 LED 样例和设定的发射角、方位角、输入偏振、步长生成场景，使用产品追迹得到的光段长、介质折射率及波长。预测过程不读原生捕获。矩形探测器为本地场景，方向由 (0.12, 0.06, 1) 归一化得到。
- [80 位独立核算](power_order_model.py)直接解球冠、圆柱和镜面相交，按本地 PMMA 色散参数及金属复折射率计算 s、p 功率。[原始固定条件](analytic-summary.json)的光学界面命中位置和光程与原生最大差 1.63e-15 mm、2.01e-15 mm，物理功率与 Core 最大差 1.18e-15 W。
- [分离预测](predict-closure.py)先生成[独立预测文件](closure-predictions.json)，再由[评分脚本](score-closure.py)读取 [128 组捕获](native-closure.json)。仅按预设角度计算时，独立算法的比较读数最大误差 9.84e-15 W。改用旧 ZMX 处方中保存的 NSOD 入射方向时，最大差 4.45e-15 W。两组都没有读取 ZRD 的命中、方向、光程、复场或功率作为预测输入。此前已查看过捕获数据，这是输入隔离复核。详见[评分](closure-comparison.json)。
- 一种能解释这些读数的运算顺序，是在双精度相位 φ 上计算 sin(φ) 和 sin(φ+π/2)。大相位加四分之一周期会舍入，两者平方和偏离 1。比较列沿界面累积这个量。全量探测器测到末段标量功率，分量投影再包含末段的场模平方偏差。这个模型仅由观测推断，未确认原生内部源码。[六种计算顺序](analytic-order.csv)和[相位误差](analytic-phase.csv)显示，正交归一化、常规正余弦或 80 位计算都会消除这项物理偏差，同时恢复原来的严格对照差异。
- 调用前需提供同一文档的完整、确定性、无分裂、非相干偏振追迹。仅用于普通介质透射或镜面反射后到达吸收型探测器的路径。禁止使用随机选支。追迹结果没有保存请求中的选支模式，调用方须确认原请求。未完整保留分支、相干探测、未到达终点、分裂以及不支持的交互会明确报错。

## 复现

在已有 Release Core 输出的仓库根目录运行。Python 脚本使用 mpmath 1.3.0。测试环境变量 `NSC_POWER_COMPARISON_EVIDENCE` 可指定另存两组初始条件的逐条结果目录。

```powershell
$folder = 'validation/rechecks/2026-12-13/led'
python -B "$folder/analytic-order.py"
python -B "$folder/predict-closure.py"
python -B "$folder/score-closure.py"
dotnet run -c Release --project "$folder/comparison-replay/ComparisonReplay.csproj" -- "$PWD"
python -B "$folder/score-csharp.py"
```
