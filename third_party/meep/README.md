# Meep、libctl、Harminv 与 MPB 源码对应

Windows 产品只编译 [C# 求解器](../../labs/MicroOptics)。以下记录本次迁移使用的上游文件和版本，便于复核。验证时单独读取原版程序的存档输出。产品不读取验证数据，不调用 Meep 动态库、Scheme 或 Python。

| 来源 | 版本和校验 |
| --- | --- |
| [NanoComp/meep](https://github.com/NanoComp/meep/tree/v1.25.0) | [v1.25.0 源码包](https://github.com/NanoComp/meep/archive/refs/tags/v1.25.0.tar.gz) 的 SHA-256 为 `3e5d6c6ef69a8cc7810bdd6d681ae494bfe7a4e91041abe5494f5c8a82d02e6f` |
| [NanoComp/libctl utils/geom.c](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c) | v4.5.1，SHA-256 为 `2b9577234f0afb89439ae67f59809de55ee1e332d2cee17e6636618b64bc88f4` |
| [NanoComp/libctl src/integrator.c](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c) | v4.5.1，SHA-256 为 `72fca923e3f56c5040e77b65d5e7e6b27cb856ddedaa21aef2bc02b9c8f8fb85` |

Meep 版权归 Massachusetts Institute of Technology，2005–2022，见 [COPYRIGHT](COPYRIGHT) 和 [GPL v2 正文](LICENSE)。本次涉及的 Meep 源文件采用 GPL-2.0-or-later。libctl 的几何代码标记为 LGPL-2.0-or-later，积分器标记为 GPL-2.0-or-later，包括 HIntLib 和 GNU GSL 的部分代码，见[逐文件声明](libctl-NOTICES.txt)。发布前仍需核对产品的分发方式和相应许可义务。

## 有限器件的材料、光源、边界与本征频率

以下对应 Meep v1.25.0 和 libctl v4.5.1。[原版记录与复算](../../validation/rechecks/2026-12-30/meep-materials/README.md)包含未通过的饱和旋磁算例。

| 上游文件与函数 | C# 对应与适用条件 |
| --- | --- |
| `src/meepgeom.cpp` 的 `sym_matrix_invert`、`sym_matrix_rotate`、`eff_chi1inv_matrix` 以及 `src/anisotropic_averaging.cpp` 的 `set_chi1inv` | [NanoMeepMedium](../../labs/MicroOptics/NanoMeepMedium.cs)、NanoYeeGeometry。有限器件自定义张量的亚网格平均限受支持的盒体、圆柱和基底界面。 |
| `src/meepgeom.cpp` 的 `material_grid_val`、`tanh_projection`、`cinterp_tensors`、`epsilon_material_grid`，libctl `utils/geom.c` 的 `to_geom_box_coords` | [NanoMaterialGrid](../../labs/MicroOptics/NanoMaterialGrid.cs) 按 U_DEFAULT 插值，限轴对齐盒体或有限基底，关闭亚网格平均。 |
| `src/step_generic.cpp` 的 `step_curl`、`step_update_EDHB`，`src/susceptibility.cpp` 各类 `update_P`，`src/monitor.cpp` 的 `get_chi1inv_at_pt` | [NanoFdtd.Media](../../labs/MicroOptics/NanoFdtd.Media.cs)、NanoFdtd.Dielectric。实场、电磁张量、电导、Lorentz、Drude 和旋磁。噪声使用 `src/random.cpp` 的 `gaussian_random` 和 `support/mt19937ar.c`，见 [NanoMeepRandom](../../labs/MicroOptics/NanoMeepRandom.cs) 和 [MT19937 声明](MT19937-NOTICE.txt)。 |
| `src/meepgeom.cpp` 的 `make_multilevel_sus` 和 `src/multilevel-atom.cpp` 的 `init_internal_data`、`update_P`、`invert` | [NanoFdtd.Atom](../../labs/MicroOptics/NanoFdtd.Atom.cs) 及 [NanoMeepLapack](../../labs/MicroOptics/NanoMeepLapack.cs)。小矩阵求逆按 [Reference-LAPACK v3.11.0](https://github.com/Reference-LAPACK/lapack/tree/v3.11.0) 的 DGETRF、DGETRF2、DGETRI、DTRTRI、DTRTI2 和配套 BLAS 路径移植，限 64 阶。源码包 SHA-256 为 `4b9ba79bfd4921ca820e83979db76ab3363155709444a787979e81c22285ffa9`，见 [LAPACK 许可](LAPACK-LICENSE.txt)。 |
| `src/sources.cpp` 的 `gaussianbeam::get_fields`、`amp_file_func`，`src/fields.cpp` 的 `linear_interpolate` 和 `src/meep.hpp` 的 `custom_src_time` | [NanoMeepSource](../../labs/MicroOptics/NanoMeepSource.cs)、NanoMeepTime 和 NanoFdtd.Finite。由内存数组传入复振幅和半步电流采样。 |
| `src/boundaries.cpp` 的 `set_boundary`、`use_bloch`、`locate_point_in_user_volume`，`src/dft.cpp` 的 `add_dft_energy`、`dft_energy` 和 `src/dft_ldos.cpp` 的 `update` | [NanoFiniteBoundaries](../../labs/MicroOptics/NanoFiniteBoundaries.cs)、NanoFdtd.Finite、[NanoFdtd.Energy](../../labs/MicroOptics/NanoFdtd.Energy.cs)、NanoFdtd.Radiation。有限器件周期边界限 k = 0，通量可选居中网格。 |
| `src/cw_fields.cpp` 的 `estimate_eigfreq`、`solve_cw`，`src/structure.cpp` 的 `use_pml`、`src/step_db.cpp` 和 `src/update_eh.cpp` | [NanoFdtd.Cw](../../labs/MicroOptics/NanoFdtd.Cw.cs) 按 PML 分块保留所需的辅助场和金属面更新，分别记录线性残差与频率变化。 |

## 有限器件与分析模块

使用 [Harminv v1.4.2](https://github.com/NanoComp/harminv/tree/v1.4.2) 和 [MPB v1.11.1](https://github.com/NanoComp/mpb/tree/v1.11.1) 的上游标签源码包。SHA-256 依次为 `e92bfb6b7e40542e18658298bfec4441af24c4a77451f047a98026525eab45b1` 和 `7311fc525214c1184cad3e0626b8540c0b53b3c31c28e61ce6ec2860088eca46`。两者均为 GPL-2.0-or-later，见 [Harminv 版权声明](HARMINV-COPYRIGHT)、[MPB 版权声明](MPB-COPYRIGHT) 和 [GPL v2 正文](LICENSE)。

| 上游文件与函数 | C# 对应与适用条件 |
| --- | --- |
| libctl `utils/geom.c` 的 `geom_fix_object_ptr`、`point_in_fixed_pobjectp` | [NanoYeeGeometry](../../labs/MicroOptics/NanoYeeGeometry.cs) 的圆台上下半径、起始向量与有符号扇角。沿 +Z 轴，保留物体叠放顺序。 |
| Meep `src/meepgeom.cpp` 的 `eff_chi1inv_matrix`，`src/structure.cpp` 的 `add_susceptibility` | [FiniteYee](../../labs/MicroOptics/NanoFdtd.Finite.cs) 中现有洛伦兹材料的瞬时 ε 和 μ 均为 1。有限器件只需单位张量，色散极点仍在各自 Yee 边上取样。这个结论不用于有介电常数台阶的连续波模型。 |
| `src/step_generic.cpp` 的 `calc_nonlinear_u`、`step_update_EDHB`，`src/update_eh.cpp` 的 `update_eh` | 同文件的 `Nonlinear`。电场使用 D−P，磁场使用 B。横向分量取四个交错位置，读取全部分量后才改写输出。二阶项按物理方向恢复反号。 |
| `src/meep/vec.hpp` 的 `PLOOP_OVER_IVECS` 与 `src/step_generic.cpp` | `AdvanceSlab` 和 `UpdateSlab` 可用 .NET Parallel.For 分片，每个阶段结束时同步。仅共享内存。 |
| `src/dft.cpp` 的 `add_dft`、`dft_flux::flux`，`src/near2far.cpp` 的 `add_dft_near2far`、`farfield_lowlevel`、`green3d` | [SurfaceRecorder](../../labs/MicroOptics/NanoFdtd.Radiation.cs) 按 Scheme 单频非居中积分面记录正法线通量和等效面电流、磁流。三维均匀真空、一个观察点，未做周期复制。对 E 序列长于 H 的面提前报错，禁止越界。 |
| `src/stress.cpp` 的 `add_dft_force`、`stress_sum`，`src/dft_ldos.cpp` 的 `update`、`ldos` | 同文件按原生网格及居中网格分别计算对角和非对角项，保留自动抽取周期。LDOS 保留源重叠、归一化与源电流时间差分。 |
| [harminv.c](https://github.com/NanoComp/harminv/blob/v1.4.2/harminv.c) 的 `generate_U`、`harminv_solve_once`、`harminv_solve_again`、频率误差及振幅计算，Meep `src/bands.cpp` 的 `do_harminv` | [NanoHarminv](../../labs/MicroOptics/NanoHarminv.cs) 和 [PointRecorder](../../labs/MicroOptics/NanoFdtd.TimeProbe.cs)。复对称内积不取共轭，ZGEEV 接口使用项目已有的 C# RNP 特征分解。按 Scheme 默认值筛选。 |
| [maxwell.c](https://github.com/NanoComp/mpb/blob/v1.11.1/src/maxwell/maxwell.c) 的 `maxwell_set_planewave`，Meep `src/mpb.cpp` 的 `get_eigenmode(dp)`、`eigenmode_amplitude`、`add_eigenmode_source`、`get_eigenmode_coefficients` 与 `src/dft.cpp` 的 `get_overlap` | [VacuumMode、Project](../../labs/MicroOptics/NanoFdtd.Modes.cs) 与 [FiniteYee.Build](../../labs/MicroOptics/NanoFdtd.Finite.cs)。限 G=0、+Z、真空 XY 截面。周期场为常量，保留 Yee 高度处的相位、单位功率归一化和双向重叠。通用 MPB 迭代本征求解未移植。 |
| `src/cw_fields.cpp` 的 `fields_to_array`、`array_to_fields`、`fieldop`、`solve_cw`，`src/bicgstab.cpp` 的 `bicgstabL` | [NanoFdtd.Cw](../../labs/MicroOptics/NanoFdtd.Cw.cs) 交错存储实虚部，保留 D/B、U、W、E/H，求解后再推进一步。C# 缩放范数使用 double 累加。无色散、无电导、同频连续源，可选本征频率反迭代见上表。 |

[原版输入、原始输出与 C# 复算](../../validation/rechecks/2026-12-30/meep-advanced/README.md)单独存放。以上条目按所列条件核验，不表示已移植整个依赖库。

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

## 多源、多截面与体素

- [step.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L295-L318) 的 `fields_chunk::step_source` 逐源累加电流或磁流。[bands.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/bands.cpp#L35-L41) 的 `fields::last_source_time` 和 [meep.hpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/meep.hpp) 的 `src_time::last_time_max` 取所有源结束时间的最大值。[有限器件](../../labs/MicroOptics/NanoFdtd.Finite.cs)沿用同一 D、B 时序、分布权重和时窗起点。界面允许 16 个实振幅的均匀分布源。
- [dft.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp) 的 `fields::update_dfts`、`dft_chunk::update_dft` 和 [monitor.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp) 的 `get_field` 对应[各监视器的取样和复数积分](../../labs/MicroOptics/NanoFdtd.Fields.cs)。同一偏振和推进条件下共用一组场，每个监视器保留各自的频率、分量和空间坐标。
- [libctl geom.c](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L300-L330) 的 `point_in_fixed_pobjectp` 涉及 `BLOCK_SELF` 和 `COMPOUND_GEOMETRIC_OBJECT`。工作区的[体素输入](../../labs/MicroOptics/NanoScene.cs)按实心格展开为同种材料的长方体组，由[有限几何](../../labs/MicroOptics/NanoYeeGeometry.cs)判断材料。只表达离散方块，不对边界做曲面拟合。
- [原版输入及对照](../../validation/rechecks/2026-12-30/meep-functions/README.md)覆盖电流面源与磁流线源同时工作、两个不同频率的倾斜截面和逐步探针。工程存档、列表编辑和 CSV 列格式属于产品功能，原版仿真不读取这些文件。

## 有限器件的几何、分布源和监视器

本轮继续使用上表的 Meep v1.25.0 和 libctl v4.5.1。libctl 标签包 SHA-256 为 `570aa1a17e9ec059668be72c6430c3db366e6ccad0325f0a721fec3aa9e2b4fe`，解包后的 geom.c 与上表指纹相同。Meep 的实现与测试按 GPL-2.0-or-later 记录，geom.c 采用 LGPL-2.0-or-later。下列链接指向本次核对的上游版本。[同输入数值对照](../../validation/rechecks/2026-12-30/meep-extended/README.md)包含单网格与双网格的不同结论。

| 上游源码 | 工作区对应位置与适用条件 |
| --- | --- |
| [libctl geom.c 的 point_in_fixed_pobjectp](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L262)、[intersect_line_with_segment、intersect_ray_with_segment、node_in_or_on_polygon、point_in_or_on_prism](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L1958-L2133) | [NanoPrism](../../labs/MicroOptics/NanoPrism.cs) 和 [NanoYeeGeometry.MaterialAt](../../labs/MicroOptics/NanoYeeGeometry.cs)。有限盒内的轴对齐椭球、沿 +Z 等截面挤出的多边形。保留微米单位、单精度 t、THRESH、共线分支及默认边界包含规则。 |
| [point-in-object?](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.scm#L247) 和 [Meep material-function](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in) | [原版 Scheme 模型](../../validation/rechecks/2026-12-30/meep-extended/device.ctl)在材料函数中组合物体内外判定。C# 在相同的电场 Yee 位置按树顺序计算并、差、交，一个阵列为一个操作数。布尔顺序是工程输入，未在原版外添加曲面求交内核。 |
| [sources.cpp 的 add_volume_source 和 src_vol_chunkloop](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp#L441-L466)、[loop_in_chunks.cpp 的 compute_boundary_weights](https://github.com/NanoComp/meep/blob/v1.25.0/src/loop_in_chunks.cpp#L257-L306) | [NanoSourceProfile.Boundary](../../labs/MicroOptics/NanoFiniteExtensions.cs) 与 [FiniteYee.VolumeSource](../../labs/MicroOptics/NanoFdtd.Finite.cs)。固定笛卡尔网格、均匀实振幅。零宽方向按分辨率缩放，非零宽方向保留单格、双格和长区间的积分权重。 |
| [continuous_src_time::dipole](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp#L128-L146)、[continuous-src](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L310-L324) | [NanoMeepTime](../../labs/MicroOptics/NanoMeepTime.cs)。从 0 开始，按用户指定时间关源，单精度比较结束时刻，保留 cutoff 3 和平滑开关。沿用原版前向差分及 B、D 时间错位。 |
| [Vector3.rotate](https://github.com/NanoComp/meep/blob/v1.25.0/python/geom.py#L229-L244)、[get_field](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L127) | [NanoSection.Point、FieldRecorder 和 ProbeStencil](../../labs/MicroOptics/NanoFdtd.Fields.cs)。将局部点依次绕 Y 和 Z 轴转动，直接在三维坐标读取 Yee 复场和材料。原版输入用 libctl 的 rotate-vector3 生成独立测点。 |
| [ApproxComparisonTestCase.assertClose](https://github.com/NanoComp/meep/blob/v1.25.0/python/tests/utils.py#L23-L30) | [NanoFieldMeshReview.Compare](../../labs/MicroOptics/NanoFiniteExtensions.cs) 对展平后的复场使用无穷范数和上游默认 ε = 0.01。仅用于两次运行的场图比较。双网格的排程、保存粗场和显示结果均为工作区功能，未改变时域更新和周期功率门槛。 |

## 有限器件与点偶极源

本轮复核上表的 v1.25.0 标签包。以下文件的版权归 Massachusetts Institute of Technology，2005–2022，许可为 GPL-2.0-or-later。数值对照见[原版运行与逐步读数](../../validation/rechecks/2026-12-30/meep-sources/README.md)。

| 上游源码 | 对应位置 |
| --- | --- |
| [meep/vec.hpp 的 iyee_shift](https://github.com/NanoComp/meep/blob/v1.25.0/src/meep/vec.hpp#L1132)、[loop_in_chunks.cpp 的 compute_boundary_weights](https://github.com/NanoComp/meep/blob/v1.25.0/src/loop_in_chunks.cpp)、[sources.cpp 的 src_vol_chunkloop 和 add_volume_source](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp#L233) | [FiniteYee.VolumeSource](../../labs/MicroOptics/NanoFdtd.Finite.cs) 对点源按 Yee 分量偏移。E 沿本轴错半格，H 沿另两轴错半格。映射到数组向下的 Z 轴时 Ez、Hx、Hy 反号。每个零尺寸方向乘一次分辨率，支持单个非积分高斯源或定时关断的连续源。 |
| [step.cpp 的 fields::step 和 fields_chunk::step_source](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L64)、[sources.cpp 的 gaussian_src_time::dipole](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp) | [PointIncrement](../../labs/MicroOptics/NanoMeepTime.cs) 和 [FiniteYee.Run、Inject](../../labs/MicroOptics/NanoFdtd.Finite.cs)。在 B 更新后、H 更新前按整数时刻注入磁流，在 D 更新后、E 更新前按半步时刻注入电流。 |
| [step_db.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_db.cpp) 与 [step_generic.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_generic.cpp) | FiniteYee.Advance 和 UpdateFields 分轴保留 U、W，覆盖 PML 的面、棱与角。不开启 Bloch 周期连接。介质沿用现有 Lorentz 极点，μ 为 1。 |

## 各组上游输入

- 逐波长 Bloch 的非平均取点和平均张量都按工程名义尺寸建模。[568 nm 的原版输入](../../validation/rechecks/2026-12-20/s4-meep-source/inputs/meep-r95-w568-d50-p.ctl)没有给柱半径额外留量。
- 正入射、未开启亚网格的宽带脉冲沿用 [ReferenceInputs.Meep](../../validation/rechecks/2026-12-18/micro-spectrum/s4-meep/ReferenceInputs.cs#L121) 的输入约定。以仿真盒中心为坐标原点，切向 E 的采样格与接触面错开半格。构造 Meep 输入时，基底和各结构中心 Z 加 10⁻⁹ µm，圆柱半径加 10⁻⁹ µm，长方体中心 X、Y 减 10⁻⁹ µm。转换集中在 [ForPulse](../../labs/MicroOptics/NanoYeeGeometry.cs)，不改动存盘模型。
- 固定角度的洛伦兹脉冲沿用基底和结构 Z 接触面的约定。居中模型使用名义横向尺寸。导入[归档输入](../../validation/rechecks/2026-12-30/micro-meep/Oblique.cs)时保留文件中的原点、长方体偏移和圆柱半径。原版空场时长为 12 倍脉冲宽度加 16 µm/c，样品时长含高斯源延迟和传播余量。
- 这些偏移会改变恰好落在边界上的点归属。不同模式需要各自对应的输入。尤其在窄共振处，不能把两组结果之差全算成求解器移植误差。
