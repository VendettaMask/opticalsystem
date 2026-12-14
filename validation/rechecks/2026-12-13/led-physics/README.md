# LED 封装边缘的交点和绝对功率

反向入射的后续修复和定版结果见[12 月 14 日球冠接缝复验](../../2026-12-14/led-cap-entry/README.md)。以下保留原试验的范围和判定。

2026-12-13 至 14。使用原件 `Sources/led_model.ZMX`。本轮采用已归档的 [Zemax 探测器](../crystal/native-led-original.json)、[原生配对光线](../../2026-12-08/remaining-24/native-led-paired/native-led-paired.json) 与 [ZRD](../led-total/) 作对照，没有启动用户应用或重采基线。所有长度为 mm，功率为 W。[原始统计](audit.json) · [计算脚本](audit.py) · [产品定向测试](full-cap.trx)

## 本轮修改

`NonSequentialTracingEngine.IntersectLens` 在圆锥面求解完成后还会检查口径。对以赤道作边界的完整球冠或椭球冠，在边缘即使三维交点已经通过原方程校验，浮点 X²+Y² 仍可能大于边缘半径平方。现在在完整口径时以相同的 16 ε 相对残差复核隐式方程和顶点所在的片。机械切边和内孔仍按原边界。另一处是侧壁端点容差与有效曲面重合，当侧壁交点严格越过端点且与对应曲面距离在已有 64 ULP 的重合范围内时，使用真实曲面法向。没有按示例或发射条件选择代码路径。

[几何探针](probe/Program.cs) 对原件封装单体与完整模型分别测试，从 (0, 0, 1.6) 指向半径 2、球心 z=3 的球冠，每个轴向偏移扫 1800 个方位。反向从目标外 0.5 发射。每方向 9 个高度，从 0.001 到 1e−9，正向、反向各 16,200 条。误差大于 1e−11 或首面编号不对均计错，未发生额外遮挡。该设计只用于定位几何问题。

|项目|修前|当前|未合入候选|
|---|---:|---:|---:|
|正向错误数|839|0|0|
|最大位置差|6.535818016|3.736e−15|3.736e−15|
|反向错误数|9398|9398|0|
|反向最大位置差|2.600751476|2.600751476|3.208e−15|
|6 组绝对功率最大偏差|0.170956936|1.110e−15|1.110e−15|

[修前](before/edge.log)和[当前](after/edge.log)正向 839 处分成 730 处漏交和 109 处侧壁抢占。另见 [1 W 功率探针](power/Program.cs)。在原装配里用相同点源坐标、单位方向、Jones 线偏振和 460 nm 进行控制，关闭分裂和表面散射，单独测量从 PMMA 进入空气的 s 偏振透射功率，按法向导纳独立核对。前两根[修前](before/power.json)透过量为 1，[当前](after/power.json)为 0.8290430658718225 与 0.829043063975028，分别与解析值相差 8.88e−16 和 9.99e−16。第三根侧壁误判由 5.77e−10 变为 8.88e−16。

## 原模型和独立对照

[完整追迹](full/Program.cs) 使用原有 1,000,000 根、10 W、460 和 570 nm、原分裂、偏振、散射和截断设置，对 181×180 全部网格按两波功率之和逐格比较，不作归一化。修前和当前的记录仅有程序集 SHA 不同。两次都是 14,639,215 个分支，探测器 9.561787973111542 W，总差 +0.007492762131500342 W，MAE 3.406225383888276e−5 W，峰值 0.0004577025536995731 W。[修前](before/full.json) · [当前](after/full.json)

[逐根重放](replay/Program.cs) 以已存档的 512 和 8192 根 ZRD 原入射、功率、折射率和 Jones 矢量对照，另测固定五角度。修前与当前三份输出 SHA 全相等。两个样本探测功率依次为 9.598738104392282、9.566403574986943 W。固定五角度仍为 2/5，60°、120°、150° 的绝对功率差仍超出 1e−12 W，[高精度独立计算](../led-proof/README.md)与原生值也不在此范围内。先前 [14 条电极不匹配链](../led-input/README.md) 保持原判，未扩展弯头角度或跳过前方有效根。

## 未合入的无根重求试验

当前产品只复核已求出的交点。反向仍有 9398 条未通过的边缘控制，求解器本身没有提供正确的交点。[独立候选](candidate/experiment.txt) 在完整椭球度量下按最接近点前后求两个根，再校验原隐式残差和所在片，能通过[双向控制](candidate/edge.log)。[候选测试源](candidate/Bidirectional.cs.txt)及其[当时的测试记录](candidate/Bidirectional.trx)单独保留。

[候选的百万根输出](candidate/full.json) 额外命中[两个此前报 MaxIterations 的真实交点](candidate/roots.log)，相对赤道高度分别为 1.07249633e−6 与 5.64139377e−7，角度 71.628642°（全反射）、13.570971°（可透射）。10 个新增分支改变 16 格，峰值不变，总差 +0.007492762098199925 W，MAE 升到 3.4062277015083154e−5 W。它没有通过平均误差不增加的要求。因此整套无根重求逻辑未合入，未为个别光线或样本剔除有效根。

## 复核方式

从仓库根目录将 TEMP 和 TMP 均设为本目录下的 temp 后运行 `python validation/rechecks/2026-12-13/led-physics/audit.py`。需要 NumPy。完整光追探针使用隔离的 Core 构建，路径为本目录下的 isolated。按原样探针 Full 的工作目录为本目录，参数为 fixed。Edge、Power 与 Replay 的两个参数分别为仓库根目录和独立输出目录。定向测试包含 NonSequentialFullCapTests、NonSequentialClippedConicTests、NonSequentialConicRimTests、NonSequentialPowerComparisonTests、NonSequentialStandardLens、NonSequentialLambertian、NonSequentialGradient、NonSequentialLens。
