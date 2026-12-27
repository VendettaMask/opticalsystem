# 二维纳米柱窄共振高阶核验

本次延续[上一轮 S4 与 Meep 对照](../micro-s4-forms/README.md)。固定 568 nm 的柱半径为 95 nm，573、574 nm 为 90 nm。方形周期 300 nm，柱高 600 nm，基底厚 300 nm，空气入射与出射。入射极角 30°、方位角 90°。这三个点只有零级传播。各列功率为比例，差值为百分点。s 偏振电场沿 X 轴，p、s 各自按入射功率归一化。

## 来源和运行范围

- S4 `7fd00a231610bff51f5c7de5f723e3956eab7453`，[源码映射和许可证](../../../../third_party/S4/S4-NOTICE.txt)。[原版构建](../micro-s4-port/README.md)沿用 Lua 5.2.4、OpenBLAS 0.3.30 和 KISS FFT。独立进程使用[原控制文件](../../2026-12-20/s4-meep-source/inputs/s4-low.lua)，仅替换截断阶数。所有阶数都采用闭式直接法、矩形截断，无平滑。产品的高阶数据由[工作区求解器](../../../../labs/MicroOptics/NanoRcwa.cs)计算。
- S4/RNP/Eigensystems.cpp 的 `zlahqr_` 右乘 H 与 Z，见[托管实现](../../../../labs/MicroOptics/RcwaMatrix.Qr.cs)。在支持 AVX 的处理器上同一条指令处理两行，标量处理尾行。S4/RNP/TBLAS.h 的 `MultMM`、`SolveTrM` 和 LinearSolve.h 的行交换见[矩阵运算](../../../../labs/MicroOptics/RcwaMatrix.cs)。大矩阵独立右端项每八列分组，逐列的运算顺序不变。[局部核验](../../../../labs/MicroOptics/NanoPrecisionBand.cs)对镜面对称单点使用更高的计算预算。仍检查矩阵内存占用、层数和波数。二维多点、任意方位角及常规 301 点扫描的限制不变。
- Debian 12 原版 Meep 1.25.0-2，libctl 4.5.1-2，Guile 3.0.8，Meep 许可 GPL-2.0-or-later。独立验证，不随产品加载。用[原始 Meep 输入](../../2026-12-20/s4-meep-source/inputs)每微米 60 格、120 格的脚本，按[上一轮规则](../micro-s4-forms/meep-inputs.ps1)从同一 S4 输入读取材料，取介电常数实部及 D 电导率 2π × (1000 / λnm) × Im(ε) / Re(ε)。保留原有 X 镜面对称、周期 Bloch 相位、0.4 Courant 数、子像素平均、光源、PML、监视面和空场扣除。每周期 18 和 36 格，无奇数补格。
- 两档均先算空场至 56，样品 p 算至 340，s 算至 1020，每 170 输出一次，单位为 µm/c。保留每个检查点，不按结果提前截断。单独列出上一轮每微米 100 格的末次通量，供比较 10 nm 到 8.333… nm 的变化。

## 核验规则

1. 逐波长逐阶比较软件和原版 S4 的 pT、pR、sT、sR。每级输入均要求完整且有限。移植检查要求同参数最大差小于 10⁻⁵ 个百分点，且两边功率检查结论一致。
2. 同一组连续三档奇数阶按各通量两两比较，15 阶基准来自[上一轮原始功率](../micro-s4-forms/high-managed.csv)。三档各偏振功率非负，T + R ≤ 1 + 10⁻⁷，四项中最大的阶数变化不超过 1 个百分点。
3. Meep 要求空场前后通量为负，二者比值与 1 的差小于 2%。末次功率非负，|T + R − 1| 和末次相对前一时窗的变化均不超过 1 个百分点。原版脚本记录通量，不据此声称复场相位已收敛。16.667… nm 到 8.333… nm 是原有两倍间距的配对网格检查，10 nm 到 8.333… nm 的相邻网格比较不代替它。
4. 两种方法的差值固定比较同一最高阶和 8.333… nm 网格的末次通量。仅当两边内部检查均通过、四项差值均不超过 1 个百分点，才判作通过。平均透射率只供参考。

## 复算

在本目录运行 PowerShell 7。指定与上面构建记录一致的 S4 可执行文件。软件使用 .NET 10 和产品源码。高阶单点用时和内存较大，先确保每档均在当前设备预算内。

```powershell
$orders = @(17,19,21)
./native.ps1 -S4 $S4 -Orders $orders | Set-Content native.csv -Encoding ascii
../micro-s4-forms/replay.ps1 -Forms Closed -Orders $orders | Set-Content managed.csv -Encoding ascii
python check.py --s4-only
foreach ($d in 60,120) {
    ../micro-s4-forms/meep-inputs.ps1 -Destination (Join-Path $PWD "runs/d$d") -Resolutions $d
}
```

在 Debian 环境使用新建的运行目录执行下列命令。并发数可根据机器负载调整。提取脚本核对版本、波长、网格、实际时窗、输出数量、有效数值和补格消息。校验脚本会重建结论表，成功退出只表示记录完整且通过移植检查。

```bash
bash run-meep.sh runs/d60 1
bash run-meep.sh runs/d120 4
python3 collect.py runs .
python3 check.py
```
