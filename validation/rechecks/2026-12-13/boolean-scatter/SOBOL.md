# 椭圆发射和衍射散射的独立复核

## 光线起点和分布

逐一检查包内 NSC_SRCE，10 个原件、14 个椭圆源显式启用 Sobol。用临时副本将每源分析光线数设为 64，保存 14 组前 64 条 ZRD 的发射坐标与方向，完整光机的计数和功率比较另外使用原件全量预算。原生发射数据在 [sobol-native.json](sobol-native.json)。Wineglass 使用阵列，原生追迹有 0.015625 的 DeadRayErrors，只验证首个阵列单元对应的局部发射位置。Extraordinary dispersion、Wineglass、Fluorescence 的整机模型尚有其他不支持项，未计入全机验证。

归一化椭圆上令横坐标为 x。把原生发射位置代入半圆面积积分，反求两维采样坐标

```
u = 1/2 + (asin(x) + x sqrt(1−x²))/π
v = 1/2 + y / (2 sqrt(1−x²))
```

在 64 点中，两维方向数乘 128 分别为 [64,96,80,120,68,102,85] 和 [64,32,112,88,52,122,67]。前者使用一次递推，后者使用初始分子为 1、1 的二次递推。工作台按这个通用递推生成整段序列，用双精度牛顿法求 x，再沿垂直弦取 y。没有将 64 点写入产品。原生 896 个起点中最大的单坐标误差为 1.3700e−7 mm，聚焦方向在内的方向余弦单分量最大误差 1.3293e−8，发射强度最大误差 0。原生多色光源的单条波长会随机变化，记录了各发射波长及不同波长的数量，未声称逐条波长相等。

[独立逆变换及直通功率程序](source.py)只利用原件的发射椭圆、布尔投影轮廓和双线性像元分配，即可预测百万发中的直通部分 0.462828 W。其余散射后的再次命中由工作台的常规追迹计算。

## 实现边界

- 仅明确启用 Sobol、无内孔、虚点型角分布的椭圆源使用上述变换。波长保留第 1 维，位置使用第 2 和第 3 维。普通伪随机、内孔以及余弦、角高斯源继续使用原分布。
- 第一处交互若为带反射限定和朗伯概率的前面光栅，给每个反射级次分配独立数字移位。按发射序号直接索引 Sobol 第 4 至第 6 维，依次决定是否散射以及余弦分布的半径和方位角。级次权重与分裂总数不变。后续命中不复用首次发射的采样坐标。
- 保存用户原种子，不用命中顺序派生随机状态，不在不同种子间选优。首轮与重复对照都使用同一组工作台结果。引入新的场景哈希标签，旧缓存不能冒充新计算。

## 隔离前后对照

每一版全机追迹共 9,301,000 条源光线，7 个原件、13 块探测器，累计 214,602 个功率单元。用 [sobol_compare.py](sobol_compare.py) 逐单元比较，并在 [sobol-comparison.json](sobol-comparison.json) 中保留各组有符号功率差、最大值、平均值和 RMS。表中单位均为 W。六次原生对照分别计算全图绝对误差的平均值，再取六次平均。光管只有一份可用的全量原生历史对照，单独标注。

| 系统 | 探测器 | 原 MAE | 现 MAE | 原最大值的均值 | 现最大值的均值 |
|---|---:|---:|---:|---:|---:|
| Color Fringes | 4 | 7.66868e-7 | 7.28211e-7 | 9.64008e-6 | 9.69580e-6 |
| Interference Example 4 | 5 | 5.05390e-8 | 2.04006e-8 | 2.22081e-4 | 1.80202e-4 |
| Interference Example 4 | 6 | 1.96458e-8 | 1.96445e-8 | 1.92548e-4 | 1.92536e-4 |
| Grating Splits up Color | 3 | 5.24683e-7 | 5.24201e-7 | 4.46485e-5 | 4.41992e-5 |
| Polygonal lightpipes * | 14 | 1.06149e-6 | 1.52056e-11 | 1.50478e-5 | 3.01832e-9 |
| Polygonal lightpipes * | 15 | 1.90830e-6 | 4.34693e-10 | 2.42651e-5 | 8.92266e-7 |
| Polygonal lightpipes * | 16 | 2.23870e-6 | 2.28051e-10 | 1.86732e-5 | 8.79426e-7 |
| Polygonal lightpipes * | 17 | 2.56096e-6 | 6.31764e-10 | 1.75588e-5 | 8.25100e-7 |
| Polygonal lightpipes * | 18 | 1.32977e-6 | 1.11458e-10 | 2.74141e-5 | 4.42674e-7 |
| Boolean Example 3 | 5 | 2.09751e-7 | 2.64151e-11 | 3.06246e-6 | 2.71663e-8 |
| Boolean Example 3 | 6 | 2.89019e-7 | 2.87146e-7 | 8.79222e-5 | 7.60019e-5 |
| Ronchi test | 5 | 9.77800e-6 | 9.74307e-6 | 7.87279e-5 | 7.97989e-5 |
| Twyman-Green | 6 | 3.66167e-6 | 3.59151e-6 | 2.30159e-5 | 2.39651e-5 |

\* 光管新采原生数据的严格追迹在 DeadRayErrors 为 1e-6 时中断。完整数据取自 [2026-11-29 原生档案](../../2026-11-29/nsc-edit-trace/zemax-pipes.json)，档案记录 IgnoreErrors=true、DeadRayErrors=2e-6，未列为原生严格复核通过。

各探测器相对首轮原生以及相对所有原生轮次的平均 MAE 都下降。单独截取某次运行不能代表随机散射或随机偏振的统计变化。Color Fringes、Ronchi test、Twyman-Green 的峰值均值上升，Ronchi 的功率偏差约 −0.002363 W，仍需单独排查。光管的部分单元和布尔衍射探测器的总功率也有剩余差异。没有对上述结果增加豁免条件。

## 复测

1. 在独立授权的 ZOS-API 环境用 `native.py`、`controls.py`、`sobol_full.py`、`sobol_color.py`、`sobol_repeat.py` 采集。原生颜色探测器实际功率取自 GetColorDetectorData，第 1 个数据类型，对应 `sobol-color*.json` 及 `sobol*-color-*.json`。普通矩形接口对颜色探测器的零值不参与比较。另五轮原生数据逐个探测器按行存于 `sobol*-native.f64.gz`，解压后为小端双精度，长度见 [重复追迹记录](sobol-repeat.json)。
2. 本目录执行 `python probe/prepare.py` 与 `dotnet build probe/Probe.csproj -c Release` 可构建隔离复核器。该脚本仅将当前 Core 的计算入口复制到本目录 obj 下，添加两个试验开关。运行 `dotnet probe/bin/Release/net10.0/Probe.dll baseline sobol0 sobol2 sobol3 sobol5 sobol8 sobol9`，将首参换为 `cdf` 后再加入 `sobol6`，最后运行 `dotnet probe/bin/Release/net10.0/Probe.dll stratified sobol6`。其余六个原件没有此次适用的散射光栅，第二步结果即对应最终采样。布尔原件改动前的完整运行保存在 `core-before-sobol.json`。
3. `python sobol_compare.py` 对比隔离试验。仅变换椭圆位置时，布尔探测器 6 的六轮平均 MAE 为 2.89823e-7 W，比原 2.89019e-7 W 高。引入各衍射级次的低差异散射后降至 2.87146e-7 W。正式产品的完整结果由 `python compare.py` 单独核对。
