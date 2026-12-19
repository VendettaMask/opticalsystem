# 斜入射二氧化钛纳米柱的共振峰位

2026-12-19 · [FDTD 原始功率](fdtd.csv) · [Meep](meep.csv) · [S4](s4.csv) · [运行产物及 SHA-256](artifacts.csv)

![三段波长内两种半径的斜入射透射率对照](tilt.png)

## 结果

半径 95 nm 的目标窄谷从 567 nm 移到 568 nm。该点透射率从 73.35% 变为 34.38%。10 nm 平滑 Meep 的长时窗结果为 33.48%。普通 S4 按七、九、十一、十三阶分别给出 33.22%、32.97%、36.03%、39.45%，在各自覆盖的相邻采样点中均以 568 nm 最低。谷深对阶数仍敏感。用上一轮的材料表重跑九阶得到 32.80%，与本机的绝对差由 40.54 降至 1.58 个百分点。

下表计算每个波长透射率差的绝对值再等权平均，单位为百分点。仅使用修改前后均通过时域检查、无截止替代且外部功率有效的共同点。

| 半径 | 波长 | 对照 | 点数 | 修改前 | 修改后 |
| --- | --- | --- | ---: | ---: | ---: |
| 95 nm | 566–570 nm | Meep 10 nm 平滑 | 5 | 19.27 | 3.49 |
| 95 nm | 563–573 nm | S4 十一阶 | 11 | 11.18 | 2.59 |
| 95 nm | 530–540 nm | S4 十一阶 | 11 | 9.35 | 2.31 |
| 95 nm | 490–700 nm 选点 | S4 十一阶 | 30 | 7.92 | 2.24 |
| 90 nm | 514–574 nm | S4 九阶 | 61 | 7.21 | 1.94 |

半径 95 nm 的另一处谷底从 535 nm 移到 533 nm。七、九阶 S4 为 534 nm，十一、十三阶为 533 nm。半径 90 nm 的对照中，两处谷底从 530、557 nm 移到 529、558 nm，与七、九阶 S4 一致。

**尚未解决的局部偏差**　半径 90 nm、574 nm 处，本机由 92.08% 变为 64.72%。七、九、十一、十三阶 S4 分别为 64.72%、86.69%、92.57%、94.35%。这个点对截断阶数敏感，修正后与高阶结果的差距增大。573 nm 附近的尖锐变化需要独立细化，不能把七阶和本机的一致当成收敛依据。

单独复算的 10 nm 平滑 Meep 在该点最后一次读数为 94.51%，但 s 偏振最后两次透射率仍相差 1.08 个百分点，略高于 1 个百分点的稳定判据。该点只作诊断，未纳入 Meep 误差统计。

20 nm 平滑 Meep 的目标谷在 569 nm，568 nm 的透射率为 63.97%。同一平滑方法下换用 10 nm 网格后的显著变化说明仍需空间网格核验。单次采样的峰位接近，不能给出连续解的误差上界。

## 复现条件

微纳光学设计 → 纳米柱阵列 → FDTD。开启“亚网格材料边界”，关闭自动网格，设 20 nm、200 fs，倾角 30°、方位角 90°，全半球接收。圆柱半径 95 nm、高 600 nm，正方晶格周期 300 nm，二氧化硅基底厚 300 nm，两侧为空气。第二组只把半径改为 90 nm。取两个正交偏振的等权平均。表中峰位指 1 nm 间隔的透射率采样最低点，未做插值。

对照使用时域原始功率。FDTD 的采样时长是下限，吸收层的截止稳定时间会把这组记录延长至 15,888 步。两处比较窗口均在截止区外，没有调用频域结果填补或移动时域曲线。

## 求解器改动

- [Meep 的 Bloch 边界](https://github.com/NanoComp/meep/blob/v1.25.0/src/boundaries.cpp#L87-L112)按波矢计算跨周期相位。[S4 的平面波基底](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/S4.cpp#L1362-L1365)把入射波矢与倒格矢相加。本机在延迟时间坐标下保持固定角度，位于交错网格上的场需相互插值。原两点平均对横向谐波 G 引入 cos(Gh/2) 的衰减，h 为该方向网格间距。
- [斜入射推进](../../../../labs/MicroOptics/NanoFdtd.Oblique.cs)在二维亚网格模式下对时间导数的三次插值做区间平均。四点权重为 (−1, 13, 13, −1)/24，均匀介质内的响应与 sinc(Gh/2) 在二次项上一致。向空气监视面过渡到原有的四点中心插值。空场和样品采用相同规则，避免再叠加载频近似。
- [材料与差分](../../../../labs/MicroOptics/NanoFdtd.cs)保留侧壁处的材料平均。沿侧壁切向的 Ez 在纯材料邻域使用横向差分修正，磁场采用负转置。横向电场跨侧壁可有跳变，保留紧凑差分。改动不依赖结构名称、半径、目标波长或外部光谱。[回归测试](../../../../tests/OpticalSystemDesign.Tests/NanoResonanceTests.cs)检查旋转晶格和两个窄共振窗口。
- 同时核对了 [Meep 的材料平均](https://github.com/NanoComp/meep/blob/v1.25.0/src/meepgeom.cpp#L1096-L1170)、[Lorentz 色散](https://github.com/NanoComp/meep/blob/v1.25.0/src/susceptibility.cpp#L297-L306)、[交错时间采样](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L244-L265)与[频域通量](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L528-L541)，以及 [S4 的正反向通量](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/rcwa.cpp#L1860-L1892)与[法向矢量分解](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/fmm/fmm_PolBasisNV.cpp#L230-L260)。

## 外部复算与数据口径

1. [主计算](https://github.com/VendettaMask/opticalsystem/actions/runs/50488517161)及[算例](https://github.com/VendettaMask/opticalsystem/tree/1c97ac67f5bafdde6d9c599549086fc39fb5d6ce)。普通 S4 的 lor7、lor9、lor11、lor13 分别用 15、19、23、27 个谐波沿每个横向轴展开。介电常数逐波长取自 FDTD 的 Lorentz 模型。table9 使用材料表。nv11 使用法向矢量分解，567 nm 处 s 偏振的 T + R 为 1.024，未通过功率检查，不采用这条记录判断最低点。
2. [长时窗与半径对照](https://github.com/VendettaMask/opticalsystem/actions/runs/50489109313)及[算例](https://github.com/VendettaMask/opticalsystem/tree/d5fe2ca054cb56cfb3fd2fa14350a3d36c93185d)。repeat9 复跑九阶，radius7 和 radius9 改用 90 nm 半径。Meep 在每个波长重新设置波矢和源相位，分别计算 p、s 的空场和样品。时间列用微米表示 ct。p 偏振最终取 340，s 偏振取 680。
3. [按阶数拆分的复算](https://github.com/VendettaMask/opticalsystem/actions/runs/50490348950)及[算例](https://github.com/VendettaMask/opticalsystem/tree/d11907faedacef0970cbb2688add7db2d31b7ade)。独立重跑 114 个波长与阶数的组合，记录为 rerun_ 前缀。逐偏振、逐功率与主计算之差均小于 10⁻⁹，未将重复结果计入平均值。
4. [修复后关键点复跑](https://github.com/VendettaMask/opticalsystem/actions/runs/50491226174)及[算例](https://github.com/VendettaMask/opticalsystem/tree/a2db9e2ce8c64ea512ea2cf5f0b565e047b2a563)。单独检查 95 nm 半径的 568 nm 和 90 nm 半径的 574 nm。point568 与原长时窗 10 nm 平滑 Meep 的各次功率读数相同。point574 使用 90 nm 半径，hold11 和 hold13 是同半径的 S4。

四次作业共 25 个压缩包，均核对了长度和 SHA-256。外部数据含 432 条 S4 和 132 条 Meep 记录，包括独立复跑、不同阶数和中间时间窗。2 条 S4 和 40 条 Meep 记录未通过功率检查。FDTD 表的 602 条记录覆盖两个半径的全谱。半径 95 nm 的修改前数据来自[上一轮对照](../micro-fdtd-resonance/README.md)使用的原始时域记录，90 nm 的修改前数据由本轮保留的原始源码计算。

Meep 的 raw20 使用 20 nm 网格、Lorentz 材料和点采样。smooth10、smooth20 在各自波长用相同 Lorentz 公式求介电常数，再用固定介电常数和电导表示，启用材料平滑。它们适合检查单频的空间离散变化，未检验整个时域色散递推。在相同波长下，两个网格仍可能给出不同的共振深度和位置。S4 固定为 [7fd00a2](https://github.com/victorliu/S4/tree/7fd00a231610bff51f5c7de5f723e3956eab7453)。

CSV 的功率均为比值。对这些弱吸收材料，单偏振 T、R 允许 10⁻¹⁰ 的负舍入差，要求 |T + R − 1| ≤ 0.01。Meep 另要求两个空场通量均为负且比值与 1 的差小于 0.02。steady_pair 要求连续两次累计读数均通过且 T、R 变化均不超过 0.01。最终两档平滑网格的 566–570 nm 五点都满足条件。未通过的原始记录保留在文件中。上述判据用于本次对照，不改变软件对吸收材料的验收条件。
