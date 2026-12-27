# S4 傅里叶分解和原版 Meep 交叉核验

2026-12-27，接续[RCWA 主路径迁移](../micro-s4-rcwa/README.md)。使用同一组周期结构、入射条件和逐波长材料。下面分别检查源码迁移、截断收敛和两种求解方法的差异。原始功率为比例，表中差值为百分点。所有数据只供验证，产品不读取这些文件。

## 三个波长的结论

**三点均未通过完整的 1 个百分点核验。** 下面固定用 15 阶闭式直接法和原版 Meep 1.25.0 的 10 nm 网格。单独比较两份输出，574 nm 的四项差值均小于 1 个百分点。573 nm 仅看平均 T 差会忽略 s 偏振差异。568 nm 的最大差在 s 反射。

| 波长 nm | RCWA 平均 T | Meep 平均 T | 平均 T 差 | pT 差 | pR 差 | sT 差 | sR 差 | 四项最大差 |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 568 | 41.4283% | 33.5569% | 7.8714 | 2.0699 | 2.0698 | 13.6729 | 13.7028 | **13.7028** |
| 573 | 48.6172% | 47.7165% | 0.9007 | 0.3416 | 0.3414 | 1.4598 | 1.3819 | **1.4598** |
| 574 | 94.7857% | 94.6662% | 0.1194 | 0.1572 | 0.1580 | 0.0816 | 0.0780 | **0.1580** |

| 波长 nm | RCWA 11/13/15 阶最大变化 | Meep 20 nm 最后时段变化 | Meep 10 nm 最后时段变化 | Meep 两网格最大变化 |
| ---: | ---: | ---: | ---: | ---: |
| 568 | 13.6935 | 0.0146 | 0.0185 | 56.2570 |
| 573 | 17.7215 | 0.1328 | 0.0830 | 71.9415 |
| 574 | 4.7850 | 0.2356 | 0.0226 | 22.0410 |

两个网格的空场归一化、末次功率平衡与最后时段的功率变化均通过本次通量检查。网格细化引起的变化远超 1 个百分点，RCWA 加阶也未稳定。上述差值只能描述这两次计算之间的差距，不能据此给出真实误差上限。未改动默认分解，未按结果选阶、校正波长或填补未通过的点。

原始记录包括 [12 份控制文件指纹](controls.csv)、[66 组 Meep 通量检查点](meep.csv)、[时窗和功率平衡](windows.csv)、[60 组跨方法比较](comparison.csv)。[原版 S4](high-native.csv)与[产品高阶输出](high-managed.csv)可逐行核对。[五组对照](parity.csv)共 1,548 项功率，产品与原版 S4 同参数最大差约 5.48 × 10⁻⁸ 个百分点。默认 Release 的 165 项定向回归通过，包括分解组合、功率异常、圆形截断、双层偏置、工程版本、局部核验及离屏操作。另检查了 1280 × 800 与 1586 × 992 的参数面板。三语目录检查 6,515 条翻译，缺失和错误均为零。

## 迁移范围

S4 提交 `7fd00a231610bff51f5c7de5f723e3956eab7453`，源码包 SHA-256 为 `ACA604E727D1DC42029A01B9B3362A9912EE795C7408372FFF9AFF67C9B4D487`。[原版构建](../micro-s4-port/README.md)使用 Lua 5.2.4、OpenBLAS 0.3.30、KISS FFT，未启用 CHOLMOD。[源码和许可](../../../../third_party/S4/S4-NOTICE.txt)随项目保留。产品只使用托管代码。

分派遵循 `S4/S4.cpp` 的 `Simulation_ComputeLayerModes` 第 1910–1936 行。对现有标量材料、矩形周期、轴对齐矩形和圆柱，十种有效组合如下。

| 数据标记 | S4 源码，位于 S4/fmm | 托管路径 |
| --- | --- | --- |
| Closed | fmm_closed.cpp | [NanoRcwa.LayerModes](../../../../labs/MicroOptics/NanoRcwa.LayerModes.cs) |
| Normal、Vector、Jones | 闭式后依次可选 fmm_PolBasisNV.cpp、fmm_PolBasisVL.cpp、fmm_PolBasisJones.cpp | [NanoRcwa.Fourier](../../../../labs/MicroOptics/NanoRcwa.Fourier.cs)、[RcwaMatrix](../../../../labs/MicroOptics/RcwaMatrix.cs) 内的 Jones 三角矩阵操作 |
| Fft、FftNormal、FftVector、FftJones | fmm_FFT.cpp，后面可接上述一种偏振基 | [NanoRcwa.Discrete](../../../../labs/MicroOptics/NanoRcwa.Discrete.cs) 和 NanoRcwa.Fourier |
| Subpixel | fmm_kottke.cpp 的 FMMGetEpsilon_Kottke 和 sym2x2rot | NanoRcwa.Discrete |
| Experimental | fmm_experimental.cpp 的 FMMGetEpsilon_Experimental | NanoRcwa.LayerModes |

- 后缀 L 表示使用 `fmm_common.cpp` 的 Lanczos 平滑，宽度 1.25、幂次 2。解析积分与离散 FFT 各自保持上游的频差索引顺序。Kottke 和实验分支直接返回，不与偏振基或 Lanczos 叠加。分辨率固定为 8。
- `gsel.c` 的矩形和圆形截断见 [NanoRcwa](../../../../labs/MicroOptics/NanoRcwa.cs)。圆形按 (2M+1)² 的请求数取完整的同模长组，可能减少实际平面波数。仍检查所有传播级次。局部对照保持相同截断方式。
- `pattern.c`、`intersection.c` 的单元交叠面积、界面法向、切向交点和矩形晶格矢量场见 [NanoS4Flow.Geometry](../../../../labs/MicroOptics/NanoS4Flow.Geometry.cs)、[NanoS4Flow](../../../../labs/MicroOptics/NanoS4Flow.cs)。[NanoS4Fft](../../../../labs/MicroOptics/NanoS4Fft.cs) 按上游 KISS FFT 支持两轴格数不同的网格。未改写原版的界面或偏振公式来修正异常功率。
- 产品限制保留在输入和输出端。离散分支按首个结构为中心检查跨界裁切。网格须容纳所有频差并能半周期移位，超过内存预算或矢量场无效时报错。不引入材料张量、非正交晶格、任意多边形、近场或脚本运行时。原 FDTD 截止复核保留既有独立的闭式配置。
- 场景新增 [S4 设置](../../../../labs/MicroOptics/NanoS4Options.cs)。出现扩展设置时保存 v6。未启用时保留原 v4、v5 与单圆柱法向快捷选项。FDTD 的亚网格选项独立。

## 算例和判定

568 nm 柱半径 95 nm，573 和 574 nm 柱半径 90 nm。TiO₂ 柱高 600 nm，周期 300 × 300 nm，熔石英基底厚 300 nm，两个空气端口。倾角 30°，方位角 90°，两偏振分开。三个波长只有零级传播，记录 pT、pR、sT、sR。平均 T 是两偏振 T 的算术平均。平均值不用于抵消偏振误差。

1. 对照原版 S4 的同阶四项功率。矩形 M=3、5、7、9 及圆形 M=3 都跑十种分解与八种平滑组合。额外用[双层偏置结构](../micro-s4-rcwa/orders.lua)核对 574 nm、22°/31° 入射下的一维栅条和二维非方形周期，比较每个传播级次。Lua 打印阈值从 10⁻⁸ 降至 10⁻¹²，包含两个很弱的透射级次。此改动只控制导出。
2. 在 5、7、9 阶计算每项功率的最大值减最小值，取四项的最大差。在 9 阶与无平滑的闭式直接法比较，仍分别检查各偏振的透射和反射。任一偏振 T + R 超过 1 + 10⁻⁷，或任一差值超过 1 个百分点即未通过。额外检查直接法 9/11/13 及 11/13/15 阶。原始异常值全部保留。
3. 原版 Meep 1.25.0（Debian 12、libctl 4.5.1、Guile 3.0.8）用[原控制文件](../../2026-12-20/s4-meep-source/inputs)的源、Bloch 相位、PML、监视面及空场扣除。用 [s4-low.lua](../../2026-12-20/s4-meep-source/inputs/s4-low.lua) 的逐波长介电常数，D 电导率取 2π × (1000 / λnm) × Im(ε) / Re(ε)。不混用旧的洛伦兹材料结果。20 nm 每周期 15 格，关闭 X 镜面对称以免自动补格。10 nm 每周期 30 格，保留 X 镜面对称。空场运行至 56，样品 p 到 340、s 到 1020，时间单位为 µm/c。
4. 对每档 Meep 网格检查空场两通量同为负且比值与 1 的差小于 2%，末次 T、R 非负，|T + R − 1| 及最后 170 时间单位的功率变化不超过 1 个百分点。两网格的四项最大差也须不超过 1 个百分点。原控制文件导出通量，不能据此检验复场相位收敛。以细网格末次输出给出方法间差值。如果网格、时窗、功率或 S4 阶数不通过，该值只作为诊断，不能作为相对真值的误差。

## 截断与分解检查

[按分解的逐项偏差](parity.csv)和[各波长三档比较](convergence.csv)可分别复算。矩形 M=3 的 216 项、圆形 M=3 的 216 项、两套偏置结构的 432 项和矩形 M=5、7、9 的 648 项，最大移植差依次为 3.55 × 10⁻¹⁰、3.95 × 10⁻¹⁰、4.35 × 10⁻¹⁰、1.12 × 10⁻⁸ 个百分点。

三个波长各有 5 组设置通过三档功率检查。进一步同时要求三档变化及同阶对照各不超过 1 个百分点，**通过 0/54**。例如 574 nm 的 Kottke 亚像素平滑在三档间最大变化只有 0.5503 个百分点，但与同阶无平滑闭式直接法相差 12.4425 个百分点。仅凭三档稳定会漏掉这个差异。没有按波长挑选分解或调整阈值。

原版 Meep 的[首轮运行记录](preflight.csv)来自 1.17.1。每微米 120 格的 6 组在空场中失败，100 格中 5 组在切换到样品后失败，另 1 组中止。50 格的 573 nm p 在样品阶段出现非有限场，完全相同输入的单独重跑也失败。以上结果未与 Debian 的 1.25.0 混用。1.25.0 每微米 50 格的初次复算报告 X 方向补格，单独使用完整晶胞复算这一档。120 格没有可用结果，不作为精度依据。

闭式直接法另用 11、13、15 阶复算。新增 36 项功率与原版同阶最大差 5.48 × 10⁻⁸ 个百分点。三档最大变化为 13.6935、17.7215、4.7850 个百分点，全部出现在 s 偏振透射。三个波长的 15 阶平均 T 依次为 41.4283%、48.6172%、94.7857%。与[上轮](../micro-s4-rcwa/README.md)相比，这次 574 nm 也算到了 15 阶，13 阶原值仍可在[高阶原始结果](high-managed.csv)查看。

原版 Meep 1.25.0 每微米 50 格使用镜面对称与完整晶胞的[末次功率比较](mirror.csv)最大相差 4.33 × 10⁻⁸ 个百分点。正式对照采用完整晶胞，保留实际 15 格。复现补格检查可单独执行 `./meep-inputs.ps1 -Resolutions 50 -KeepOddMirror -Destination <目录>`，用同一脚本运行，比较每组最后一行。

## 复算

在此目录使用 PowerShell 7 和 .NET 10，指定独立构建的原版 S4 可执行文件。表内原始行顺序不影响检查。高阶原版 13 和 15 阶直接法沿用[同版本、同参数的原始输出](../micro-s4-port/native.csv)中 form=ref 的行，改名 Closed。也可全部重跑。

```powershell
$cases = @{
    low = @{ Orders = @(3) }
    circular = @{ Orders = @(3); Circular = $true }
    layers = @{ Layers = $true }
    band = @{ Orders = @(5,7,9) }
    high = @{ Forms = @('Closed'); Orders = @(11,13,15) }
}
foreach ($key in $cases.Keys) {
    $opts = $cases[$key]
    ./native.ps1 -S4 $S4 @opts | Set-Content "$key-native.csv" -Encoding ascii
    ./replay.ps1 @opts | Set-Content "$key-managed.csv" -Encoding ascii
}
python check.py --s4-only
./meep-inputs.ps1 -Destination (Join-Path $PWD 'runs')
```

在装有 Debian 原版 `meep` 的 Linux 环境进入同一目录。使用新的运行目录，防止复用旧日志。第二个参数为并发任务数，按内存带宽调整。

```bash
bash run-meep.sh runs 3
python3 collect.py runs .
python3 check.py
```

[collect.py](collect.py) 检查实际时间、版本、波长、空场记录和所有预期输出。若粗网格单独运行，可将完整单元的运行目录作为第三个参数。[check.py](check.py) 从原始功率重建对照表，拒绝重复或缺失的样本及非有限值。检查脚本执行成功只表示对照记录完整且代码移植符合数值容差，精度结论看对应表中的独立判据。
