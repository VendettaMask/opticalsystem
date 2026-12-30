# Meep 与 libctl 源码对应

Windows 产品只编译 [C# 求解器](../../labs/MicroOptics)。以下记录本次迁移使用的上游文件和版本，便于复核。验证时单独读取原版程序的存档输出。产品不读取验证数据，不调用 Meep 动态库、Scheme 或 Python。

| 来源 | 版本和校验 |
| --- | --- |
| [NanoComp/meep](https://github.com/NanoComp/meep/tree/v1.25.0) | [v1.25.0 源码包](https://github.com/NanoComp/meep/archive/refs/tags/v1.25.0.tar.gz) 的 SHA-256 为 `3e5d6c6ef69a8cc7810bdd6d681ae494bfe7a4e91041abe5494f5c8a82d02e6f` |
| [NanoComp/libctl utils/geom.c](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c) | v4.5.1，SHA-256 为 `2b9577234f0afb89439ae67f59809de55ee1e332d2cee17e6636618b64bc88f4` |
| [NanoComp/libctl src/integrator.c](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c) | v4.5.1，SHA-256 为 `72fca923e3f56c5040e77b65d5e7e6b27cb856ddedaa21aef2bc02b9c8f8fb85` |

Meep 版权归 Massachusetts Institute of Technology，2005–2022，见 [COPYRIGHT](COPYRIGHT) 和 [GPL v2 正文](LICENSE)。本次涉及的 Meep 源文件采用 GPL-2.0-or-later。libctl 的几何代码标记为 LGPL-2.0-or-later，积分器标记为 GPL-2.0-or-later，包括 HIntLib 和 GNU GSL 的部分代码，见[逐文件声明](libctl-NOTICES.txt)。发布前仍需核对产品的分发方式和相应许可义务。

## 迁移范围

| 上游文件和函数 | 对应 C# 文件与适用条件 |
| --- | --- |
| [libctl geom.c](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c) 的 `tree_search`、`point_in_fixed_pobjectp`、`normal_to_object`、`box_overlap_with_object` 及 [integrator.c](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c) 的自适应积分 | [NanoYeeGeometry](../../labs/MicroOptics/NanoYeeGeometry.cs) 的轴向圆柱、轴对齐长方体、基底和 XY 周期图像 |
| [meepgeom.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/meepgeom.cpp) 的 `get_front_object`、`eff_chi1inv_matrix`，以及 [structure.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/structure.cpp) 的 `set_conductivity` | `Average` 分开查询平均体中心和边上的材料，`Point` 供非平均的材料极点查询 |
| [boundaries.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/boundaries.cpp#L88) 的 `fields::use_bloch` 与 [Scheme 的场初始化](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L472) | [BlochYee.Run](../../labs/MicroOptics/NanoFdtd.Bloch.cs)、`Curl` 以及正入射的 `AdvanceH`、`AdvanceE`。设置 k-point 后 Z 相位为 1，吸收层外侧仍作周期连接 |
| [structure.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/structure.cpp#L615) 的 `pml_x`、`use_pml`，[step_db.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_db.cpp#L55) 的方向选择，[step_generic.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_generic.cpp) 的 `step_curl` 和 `step_update_EDHB` | [NanoMeepPml](../../labs/MicroOptics/NanoMeepTime.cs) 与 [BlochYee.Curl](../../labs/MicroOptics/NanoFdtd.BlochYee.cs)，正入射及逐波长 Bloch 在两端空气区沿 Z 吸收。采用二次剖面和半网格采样，读取 [Scheme pml](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in) 的厚度、R-asymptotic 和 mean-stretch。积分 ∫u² = 1/3、∫u³ = 1/4，沿 Z 使用独立的 σ、κ 与纵向 W 更新 |
| [sources.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp#L72) 的 `gaussian_src_time::dipole`、`src_vol_chunkloop`，[meep.hpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/meep.hpp#L977) 的 `src_time::current` 和 [step.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L95) 的 `step_source` | [NanoMeepGaussian](../../labs/MicroOptics/NanoMeepTime.cs) 按非积分电流源构造面电流。长度由 nm 转为 µm，保留 float 截止比较 |
| [susceptibility.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/susceptibility.cpp#L188) 的 lorentzian_susceptibility::update_P 和 subtract_P | [Lorentz.Next、PolarizationRow.Update](../../labs/MicroOptics/NanoFdtd.Lorentz.cs) 用同一时刻的 E 更新所有极点，按 D − ∑P 还原 E。实场的 [Oscillator.Prepare 和 Apply](../../labs/MicroOptics/NanoFdtd.cs) 复用相同递推和宽带拟合 |
| [vec.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/vec.cpp#L1089) 的 grid_volume::icenter、[斜入射示例](https://github.com/NanoComp/meep/blob/v1.25.0/python/examples/refl-angular.py) 和 [Scheme 输入](https://github.com/VendettaMask/opticalsystem/tree/733498eaa4d4b490d209512188281399d0429818/inputs) | [SizeGrid](../../labs/MicroOptics/NanoFdtd.Grid.cs) 按整数 Yee 顶点定位晶格。[ScanBloch](../../labs/MicroOptics/NanoFdtd.Bloch.cs) 按每个目标频率重建相位，分别记录空场和样品场。固定角度全谱的时长和脉冲宽度沿用项目存档。原版示例说明单次运行内波矢固定 |
| [scheme/meep.scm.in](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L534) 的 `add-flux`，[meep.hpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/meep.hpp#L2030) 的 `add_dft_flux` 重载，[dft.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L244) 的 `update_dfts`、`update_dft`、`dft_flux::flux` 和 [loop_in_chunks.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/loop_in_chunks.cpp#L258) 的 `compute_boundary_weights` | [BlochYee.Run、Accumulate、Solve](../../labs/MicroOptics/NanoFdtd.Bloch.cs) 在 E 的整数步和 H 的半步积累场，逐波长空场相减后做功率加权。正入射宽带的 [Transform](../../labs/MicroOptics/NanoFdtd.Spectrum.cs) 同样每步采样，按空场的最终 DFT 扣除入射场 |

[monitor.cpp 的 fields::get_field](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L127)、[vec.cpp 的 grid_volume::interpolate](https://github.com/NanoComp/meep/blob/v1.25.0/src/vec.cpp#L558) 和 [boundaries.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/boundaries.cpp) 的周期定位与对称相位迁移到 [ProbeStencil](../../labs/MicroOptics/NanoFdtd.Fields.cs)。保留每个分量的实际 Yee 位置，转换 Z 方向时 Ez、Hx、Hy 变号，横向相位原点恢复到中心。FieldRecorder 采用 [dft.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L244) 的逐步正指数、时间错位和尺度。只记录截面引用到的 Yee 位置，末步再合并插值权重。对应[原版逐时刻和逐频率测量](../../validation/rechecks/2026-12-30/micro-meep/native/README.md)。

[高斯源时间](../../labs/MicroOptics/NanoMeepTime.cs)沿用 [gaussian_src_time](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp#L85-L110) 的截尾和 [last_time](https://github.com/NanoComp/meep/blob/v1.25.0/src/meep.hpp) 的单精度返回值。手动指定 σ 时按 [run-sources+](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L1291-L1304) 比较初始时窗。按 [init-fields](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L459-L471) 和 [step_source](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L299-L315) 的实场分支，当前笛卡尔单元在零横向波矢、实镜像相位时只注入实数电流。非零横向波矢保留复数注入。对应[三条源路径的逐项核对](../../validation/rechecks/2026-12-30/micro-meep/native/README.md#高斯脉冲与源结束时间)。

[时域记录](../../labs/MicroOptics/NanoFdtd.TimeProbe.cs)移植 [scheme/meep.scm.in 中的 run-until 和 stop-when-fields-decayed](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L1268-L1329) 的逐步采样和峰值统计，窗口比较使用 [fields::round_time](https://github.com/NanoComp/meep/blob/v1.25.0/src/meep.hpp#L1877) 的单精度时间。此处仅保留窗口数据，不以返回的布尔值提前停止端口积分。

[介电常数与折射率](../../labs/MicroOptics/NanoFdtd.Dielectric.cs)对应 [fields::get_chi1inv、get_eps](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L166-L212)、[structure_chunk::get_chi1inv_at_pt](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L264-L358) 和 [lorentzian_susceptibility::chi1](https://github.com/NanoComp/meep/blob/v1.25.0/src/susceptibility.cpp#L297)。当前非磁性介质取有效介电常数的平方根。对角洛伦兹材料按各分量的极点与强度计算，未附加极点的固定频率材料直接读出逆张量对角元，省去互逆的两次矩阵求逆。按 [set_conductivity](https://github.com/NanoComp/meep/blob/v1.25.0/src/structure.cpp#L866) 的分量存放约定，D 电导参与推进，不作为 E 电导加到材料读数。已对照[原版材料查询](../../validation/rechecks/2026-12-30/micro-meep/native/material-comparison.csv)。

Scheme 的标量频带重载向向量重载传递 `(true, true, 0)`。在此特定版本中向量重载的后三项依次为抽取间隔、对称性开关和居中开关，实际为每步记录、开启对称性、保留原 Yee 位置。其他接口和版本须单独核对。

软件以向下的 k 索引表示传播方向，复数采用双精度双通道。`PlaneFlux` 对整面按 E × H* 积分，另保留 XY 级次投影。监视面恰好位于 E 面时取相邻 H 平均，避免两组采样点数量不同。[原版索引复算](../../validation/rechecks/2026-12-30/micro-meep/NormalFlux.cs)保留未居中的单块读取顺序与同坐标读取的差别。几何与推进支持范围、宽带斜入射差异及验证记录见 [FDTD 工作区](../../docs/MICRO_OPTICS_FDTD.md)。

## 各组上游输入

- 逐波长 Bloch 的非平均取点和平均张量都按工程名义尺寸建模。[568 nm 的原版输入](../../validation/rechecks/2026-12-20/s4-meep-source/inputs/meep-r95-w568-d50-p.ctl)没有给柱半径额外留量。
- 正入射、未开启亚网格的宽带脉冲沿用 [ReferenceInputs.Meep](../../validation/rechecks/2026-12-18/micro-spectrum/s4-meep/ReferenceInputs.cs#L121) 的输入约定。以仿真盒中心为坐标原点，切向 E 的采样格与接触面错开半格。构造 Meep 输入时，基底和各结构中心 Z 加 10⁻⁹ µm，圆柱半径加 10⁻⁹ µm，长方体中心 X、Y 减 10⁻⁹ µm。转换集中在 [ForPulse](../../labs/MicroOptics/NanoYeeGeometry.cs)，不改动存盘模型。
- 固定角度的洛伦兹脉冲沿用基底和结构 Z 接触面的约定。居中模型使用名义横向尺寸。导入[归档输入](../../validation/rechecks/2026-12-30/micro-meep/Oblique.cs)时保留文件中的原点、长方体偏移和圆柱半径。原版空场时长为 12 倍脉冲宽度加 16 µm/c，样品时长含高斯源延迟和传播余量。
- 这些偏移会改变恰好落在边界上的点归属。不同模式需要各自对应的输入。尤其在窄共振处，不能把两组结果之差全算成求解器移植误差。
