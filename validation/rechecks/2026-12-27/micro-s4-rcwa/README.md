# RCWA 主求解路径迁移与 S4 对照

2026-12-27。延续[单圆柱法向分解首轮迁移](../micro-s4-port/README.md)。本轮替换工作区 RCWA 仍沿用旧实现的部分。常规光谱、局部核验、衍射截止的 RCWA 复核共用同一求解路径。保留 1 个百分点的判据和原始功率检查。

## 迁移边界

依据 S4 `7fd00a231610bff51f5c7de5f723e3956eab7453`，压缩包 SHA-256 为 `ACA604E727D1DC42029A01B9B3362A9912EE795C7408372FFF9AFF67C9B4D487`。见[源文件、作者与许可](../../../../third_party/S4/S4-NOTICE.txt)和[原版构建记录](../micro-s4-port/README.md)。原版为独立 Windows x64 验证程序，使用 Lua 5.2.4、OpenBLAS 0.3.30 及 S4 自带的 KISS FFT，未启用 CHOLMOD。产品运行时使用 C#，不调用外部求解器。

| 上游源文件与函数 | 对应代码及适用条件 |
| --- | --- |
| `S4.cpp` 的晶格、平面波激励、解初始化，`gsel.c` 的 `Gsel_parallelogramic`、`Gcmp` | [NanoRcwa.cs](../../../../labs/MicroOptics/NanoRcwa.cs) 使用矩形周期、空气入射及出射、零级平面波。正入射按产品原有 X/Y 约定。相同模长按 .NET 排序，输出按 (m,n) 排序 |
| `pattern/pattern.c`、`fmm/fmm_closed.cpp` | 解析矩形与圆形傅里叶积分、位置相位及[标量材料矩阵](../../../../labs/MicroOptics/NanoRcwa.LayerModes.cs)。连续栅条使用一维乘积规则，Y 周期交换对应分量 |
| `pattern/intersection.c`、`pattern/pattern.c`、`kiss_fft`、`fmm/fmm_PolBasisNV.cpp` | 沿用[圆柱流场](../../../../labs/MicroOptics/NanoS4Flow.cs)、[傅里叶变换](../../../../labs/MicroOptics/NanoS4Fft.cs)和[单圆柱法向分解](../../../../labs/MicroOptics/NanoRcwa.Circular.cs)，在 S4 的 (Hx, Hy) 基底装配 |
| `rcwa.cpp` 的 `MakeKPMatrix`、`SolveLayerEigensystem_uniform`、`SolveLayerEigensystem` | [均匀层与图案层](../../../../labs/MicroOptics/NanoRcwa.LayerModes.cs)，完整复数傅里叶基，不做镜面对称约化 |
| `RNP/LinearSolve.h`、`TBLAS.h`、`TLASupport.h`、`Eigensystems.cpp` | [列主序矩阵和 LU](../../../../labs/MicroOptics/RcwaMatrix.cs)、[平衡、Hessenberg 化及右本征向量](../../../../labs/MicroOptics/RcwaMatrix.Modes.cs)、[复数 QR](../../../../labs/MicroOptics/RcwaMatrix.Qr.cs)。所有规模选用 RNP 的非分块约化和 `zlahqr_`，未移植多移位调度及外部 LAPACK。用 RNP 线性求解器对单位阵求解得到逆矩阵。向量指令和独立列并行仅加速基本矩阵运算 |
| `rcwa.cpp` 的 `SolveAll`、`MultKPMatrix`、`GetZPoyntingFluxComponents` | [界面矩阵、分块消元、双向波与功率通量](../../../../labs/MicroOptics/NanoRcwa.SolveAll.cs)。两偏振共用系数矩阵，分别求解。端口厚度为零，除以各自入射通量，反向通量取负号 |

产品保留原有场景检查、材料表、波长扫描、角度筛选、取消和[精度判定](../../../../labs/MicroOptics/NanoPrecisionBand.cs)。高阶预算按全矩阵维数和层数估计内存。二维 ±15 阶有 961 个平面波，层本征问题维数 1922。镜面对称影响可申请的阶数上限，不再减少矩阵维数。迁移覆盖软件已有各向同性矩形晶格 RCWA 功能。S4 的其他几何、材料张量、近场、其他分解选项和脚本接口不在产品这条求解路径内。本轮未迁移 Meep。

## 三个窄共振点

[输入参数](../../2026-12-20/s4-meep-source/inputs/s4-low.lua)保持不变。周期 300 nm，柱高 600 nm，石英层厚 300 nm，入射角 30°，方位角 90°。568 nm 用半径 95 nm，573、574 nm 用半径 90 nm。沿用逐波长复介电常数和方形截断。法向分解 `nv` 采用分辨率 8，直接法 `ref` 采用闭式傅里叶积分。

[运行程序](Run.cs)调用产品的 `NanoSpectrumSolver.Calculate`，每组运行三档法向分解与最高阶直接法。[产品原值](managed.csv)均为比例。[检查脚本](check.ps1)与同一版本[原版 S4 固定记录](../micro-s4-port/native.csv)按波长、方法和阶数匹配，独立重算判据。另用原版复跑 5、7、9 阶法向分解和 5、9 阶直接法，和固定记录的最大差为 1.91 × 10⁻⁹ 个百分点以内。

- 移植差取每组四次求解的 pT、pR、sT、sR 与原版同参数值的最大绝对差，共 6 组、96 项读数。574 nm 的 9 阶法向分解在两组各算一次。
- 三档变化取三对法向分解中最大的分偏振功率差。同阶差只比较最高阶法向分解和直接法。三个波长只有零级传播。表中差值均以百分点表示，平均 T 为两偏振透射率的算术平均。
- 三档变化及同阶差均须 ≤ 1 个百分点。四次计算的每个偏振还须满足 T + R ≤ 1 + 10⁻⁷。只要有一项不合格，保留有限原值并将主曲线留空。

### 产品复算与结论

| 波长 nm | 法向阶数 | 最大移植差 | 三档变化 | 法向最高阶平均 T | 同阶直接法平均 T | 同阶最大差 | 判定 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 568 | 5、7、9 | 1.531 × 10⁻⁹ | 22.1699 | 61.0183% | 32.8043% | 98.0000 | 未通过 |
| 568 | 11、13、15 | 1.377 × 10⁻⁸ | 7.0897 | 66.8531% | 41.4283% | 73.4034 | 未通过 |
| 573 | 5、7、9 | 2.358 × 10⁻⁹ | 9.0240 | 93.5849% | 61.8231% | 60.5537 | 未通过 |
| 573 | 11、13、15 | 5.481 × 10⁻⁸ | 3.9030 | 92.4698% | 48.6172% | 83.8164 | 未通过 |
| 574 | 5、7、9 | 3.019 × 10⁻⁹ | 1.1666 | 93.5191% | 86.0196% | 12.0417 | 未通过 |
| 574 | 9、11、13 | 3.517 × 10⁻⁹ | 0.9275 | 93.6262% | 94.2562% | 3.9457 | 未通过 |

**三个点均未通过 1 个百分点的同阶交叉核验。** 原版和产品在六组的功率检查、综合判定都一致。最大移植差出现在 573 nm 直接法 15 阶的 sR，约 5.48 × 10⁻⁸ 个百分点。上轮报告的“低于 10⁻⁸ 个百分点”仅适用于当时的部分迁移版和当时的对照集。

- 568 nm 的同阶最大差来自 sR，573 和 574 nm 来自 sT。574 nm 的平均 T 只差约 0.6300 个百分点，且法向分解三档变化已小于 1 个百分点，但 sT 仍相差 3.9457 个百分点。
- 三个点最高阶的法向分解均有偏振功率超限。568 nm 的 pT + pR 为 1.0011268，573 nm 的 sT + sR 为 1.0084697，574 nm 的 pT + pR 为 1.0001929。未做重新归一化、平滑、修正或替换。
- 这些差值说明在当前截断下，原版不同分解也会给出明显不同的答案。本次没有独立的连续极限真值，不能据此声称任一方法的绝对物理误差已小于 1 个百分点。

## 补充算例

[原版逐级次功率输入](orders.lua)使用 `GetGList`、`GetPowerFluxByOrder`，对应[多层逐级次测试](../../../../tests/OpticalSystemDesign.Tests/NanoModalTests.cs)和[截止回归](../../../../tests/OpticalSystemDesign.Tests/NanoResonanceTests.cs)。

- 574 nm、入射角 22°、方位角 31°。上下两层有横向错位。连续一维栅条检查两个传播级次，二维矩形上层和偏心圆柱下层检查四个传播级次。共 24 项分偏振、分级次 T/R，比较容差为 10⁻¹⁰（比例）。
- 480 nm、周期 320 nm 的方柱在 30° 入射时，一个空气级次恰好掠射。S4 用微米时纵向波数舍入到零，按纳米表达相同结构可得到有限结果。5 阶 pT、pR、sT、sR 约为 0.93408636、0.06591364、0.61657818、0.38342182。产品遇到端口零纵向波数时，一维改用周期单位，二维改用纳米，波长和角度不偏移。
- [500 nm 正入射原版复现](singular.lua)中，周期与波长相等，微米和纳米下的原版端口功率均为非有限值。若换算后仍有零纵向波数，扫描仅将该点标为“截止未核验”，不借用相邻点或其他求解器的结果。[500 和 550 nm 回归](../../../../tests/OpticalSystemDesign.Tests/NanoPrecisionTests.cs)覆盖常规和局部核验。其他异常仍按原规则处理。

## 复算

在本目录使用 PowerShell 7 和 .NET 10。将 `$s4` 设为固定版本的原版可执行文件。高阶计算需要较多内存和时间。运行脚本编译当前产品源码，生成的临时工程位于仓库的 `artifacts` 目录。运行时不读取对照 CSV。

```powershell
& $s4 ./orders.lua
& $s4 ./singular.lua
../micro-s4-port/native.ps1 -S4 $s4 -Form nv -Orders 5,7,9,11,13,15
../micro-s4-port/native.ps1 -S4 $s4 -Form ref -Orders 5,9,13,15
$low = ./replay.ps1 | ConvertFrom-Csv
$high = ./replay.ps1 -High | ConvertFrom-Csv
@($low) + @($high) | Export-Csv ./recomputed.csv -UseQuotes AsNeeded
./check.ps1 -Managed ./recomputed.csv | Format-List
./check.ps1 | Format-List
```

原版输出为阶数、波长、pT、pR、sT、sR，固定记录另在行首添加方法。若只复算一个波长，两次 `replay.ps1` 均传入 `-Nm 574`，并在检查新文件时指定 `-Wavelengths 574`。检查脚本会拒绝缺项、重复项、非有限功率及和原值不符的判定。结果中 `portMaxPP` 为移植差，`spreadPP` 为三档变化，`crossPP` 为同阶差。脚本正常运行仅表示数据和判定可核对，是否过线见 `accepted`。

## 工程检查

- 默认桌面构建曾因 Core 和 Application 两个 DLL 被占用而失败。文件锁释放后重新构建成功，默认和独立 Release 输出均为零警告、零错误。已核对默认目录中两份 DLL 的哈希，并用默认构建复跑 11 项关键用例，全部通过。
- 默认 Release 运行 139 项定向回归，全部通过。覆盖几何与入射角、光栅、层本征模、透反射与衍射级次、精度核验、截止复核、共用矩阵的时域相关调用、工程保存与界面。独立目录的 137 项和此前分组测试有重叠，不累加。未运行完整产品测试集，未操作用户窗口。
- 低阶整组在增补端口奇异点处理后再跑一次，输出与之前逐字节相同。高阶使用主求解路径迁移完成后已启动的三个独立任务。奇异点处理只在空气端口出现零纵向波数时触发，三个窄共振点均未触发。首次并发收集进度中断的空结果没有用于报告。
- 三语检查覆盖 6,494 条本地翻译，缺失和错误均为 0。已核对默认 Release 输出中的 S4、RNP、KISS FFT 许可和来源说明。
