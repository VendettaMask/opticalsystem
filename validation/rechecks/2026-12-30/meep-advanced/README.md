# 有限器件高级功能复核

2026-12-30。产品计算为纯 C#/.NET。独立验证环境运行 Debian 的 Meep 1.25.0-2、libctl7 4.5.1-2 和 libharminv3 1.4.1-4。产品移植对照的 Harminv 标签为 v1.4.2，MPB 为 v1.11.1。[上游版本、许可、函数对应与适用条件](../../../../third_party/meep/README.md#有限器件与分析模块)单独列出。原版模式算例由 Meep 调用 MPB 迭代，产品在均匀真空、正入射的特例中使用原版零级平面波分支。

## 物理输入与结果

相同离散条件下检查 [原版数值](native.csv) 与 [产品数值](managed.csv)。[逐值比较表](comparison.csv) 按行号和分量索引记录 119 个标量的绝对误差及断言上限。步数必须相同。各物理量的检查尺度不同。以下为移植一致性记录，未作网格收敛判定。

| 算例 | 参考输入与原始日志 | 检查结果 |
| --- | --- | --- |
| [石英圆台和扇形柱](radiation.micro.json) | [输入](advanced.ctl) · [原版日志](advanced.native.txt) | XY 面。通量和力最大绝对差 4.78×10⁻¹⁸，六个远场分量的实、虚部最大绝对差 6.08×10⁻¹⁸，LDOS 绝对差 1.15×10⁻¹³。[导出](radiation.csv) |
| [电、磁二阶及三阶非线性](nonlinear.micro.json) | [输入](nonlinear.ctl) · [原版日志](nonlinear.native.txt) | XZ 面。四项系数依次为 2×10⁻⁵、7×10⁻⁹、10⁻⁵、4×10⁻⁹。远场实、虚部最大绝对差 6.94×10⁻¹⁸，LDOS 绝对差 2.05×10⁻¹⁴。[导出](nonlinear.csv) |
| [真空零级模式](modes.micro.json) | [输入](modes.ctl) · [原版日志](modes.native.txt) | +Z 方向，Ex 激励，源尺寸 85×80 nm。分别比较 EVEN-Y 和 ODD-Y 的前向、后向复振幅及群速度。最大标量绝对差 2.75×10⁻¹³。原版日志含 MPB 晶格尺寸按像素取整提示。[导出](modes.csv) |
| [无色散连续波](cw.micro.json) | [输入](cw.ctl) · [原版日志](cw.native.txt) | 200 nm 立方区域，介质块为 42×36×30 nm，εᵣ 为 2.25。L 为 4，相对残差上限 10⁻¹⁰。双方均迭代 47 次，原版残差 6.31619×10⁻¹¹，C# 为 9.50384×10⁻¹¹。三个点六个复场分量的实部及虚部最大绝对差 3.89×10⁻⁹。[导出](cw.csv) |
| 双共振合成信号 | [输入](harminv.ctl) · [原版日志](harminv.native.txt) | 4,000 个复样本，时间间隔 0.008，分析区间 1.5–1.9 µm⁻¹。两个 Q 约为 165.187 和 90.194。最大 Q 绝对差 3.71×10⁻¹⁰。此处独立验证频率、衰减、Q、复振幅和误差估计，未把合成信号当作器件的实测共振。 |

前三个器件使用边长 320 nm 的立方盒、20 nm 网格、六面 40 nm PML、Courant 0.4、600 nm 中心波长和 0.5 fs 高斯宽度，源结束后运行 100 fs。共 3,973 步。圆台上下半径分别为 11、26 nm，扇形柱按 −225° 扫过。积分面为 95×90 nm。每个面的贡献单独计算，未合成闭面。

`surface` 行依次为通量和三个力分量。`density` 行依次为 LDOS、F 与 J 的实部和虚部。F 的量级约为 10⁷，其最大绝对差为 4.48×10⁻⁸。`radiation` 按 Ex、Ey、Ez、Hx、Hy、Hz 逐项列出实部和虚部。前缀 n 和 m 分别表示非线性和模式源。连续波的观测点依次为 (−40, 0, 20)、(0, 0, 20)、(20, −20, 20) nm，每行一个场分量。

## 复算

在仓库根目录运行以下命令。脚本将当前产品源码直接编入单独的 .NET 10 验证程序，输出到 `artifacts/meep-adv-replay`。对照脚本需要 Python 3.10 或更新版本，只使用标准库。

```powershell
./validation/rechecks/2026-12-30/meep-advanced/replay.ps1
python validation/rechecks/2026-12-30/meep-advanced/check.py validation/rechecks/2026-12-30/meep-advanced
```

不传目录时仅比较归档的 `native.csv` 与本次复算值。传入本目录会同时检查归档原版输出。重跑原版时，在独立验证环境执行以下命令，并向 `check.py` 传入新日志目录。验证时单独保留生成的数据，不会改写归档的原版基准。

```sh
export GUILE_AUTO_COMPILE=0 OPENBLAS_NUM_THREADS=1 OMP_NUM_THREADS=1
mkdir -p logs
for case in advanced nonlinear harminv cw modes
do
    meep "$case.ctl" </dev/null >"logs/$case.log" 2>&1 || exit 1
done
python3 check.py logs
```

## 共享内存并行

调用 `replay.ps1 -Benchmark` 可重复[单线程与三线程对照](benchmark.csv)。800×800×760 nm 的同一模型使用 60,800 个单元，每次都逐值比较 1,369 个复场值和 3,974 个探针样本。两轮四次运行均一致。与其他回归同时运行时三线程耗时 18.32–20.33 秒，单线程 14.75–15.58 秒。第二轮三线程 5.54–5.79 秒，单线程 10.00–10.53 秒。默认单线程，可在网格属性更改。此项测试未使用 MPI。


## 工程和界面回归

[第一轮 153 项测试](tests-before-modes.csv)覆盖连续波和多语言界面。加入真空模式和线程数设置后，[146 项定向测试](tests.csv)全部通过。最后修正稳态预览的迭代上限显示，[10 项复测](tests-ui-final.csv)也全部通过。各批次有重叠。离屏操作覆盖选择参考模型、应用属性、计算、类型检查、切换示例及失效结果清理。[积分面及探针](finite-radiation.png) · [稳态及两线程设置](steady-state.png)

这组用例尚未覆盖任意介质的波导本征模、分布式 MPI、多周期近远场、圆柱坐标、连续波本征频率反迭代或周期器件的窄共振精度。已归档的对照结果与参考程序输出只供测试和复核。运行软件无需安装外部求解器。
