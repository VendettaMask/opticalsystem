# 三维体素、混合源和多截面验证

2026-12-30 · [打开含结果的工程](mixed-results.micro.json) · [仅模型](mixed.micro.json) · [操作说明](../../../../docs/MICRO_OPTICS_FDTD.md#保存和恢复结果) · [上游对应](../../../../third_party/meep/README.md#多源多截面与体素)

在微纳结构工作区打开含结果的工程，选“场分布”，用上方列表切换 Hy 和 Ex。下方时域探针随截面切换。也可从“仿真 → 参考模型 → 体素石英 · 双源与双截面”加载相同模型，点击“运行”重新计算。

[模型和光源列表](finite-mixed.png) · [第二个截面和中心探针](mixed-map.png)

## 输入

- [原版输入](mixed.ctl)使用 Debian 12 的 Meep 1.25.0、libctl 4.5.1。计算区域为边长 240 nm 的立方体，六面 PML 厚度各 40 nm。网格间距 20 nm，Courant 数 0.4，未启用亚网格平均。分层掩膜展开为 6 个边长 27 nm 的石英长方体。材料沿用产品的洛伦兹极点。
- Ex 高斯面源位于 (7, −8, 43) nm，尺寸 67 × 25 × 0 nm，波长 600 nm，时间宽度 0.5 fs，实振幅 1.25。Hy 连续波线源位于 (−7, 8, −43) nm，尺寸 33 × 0 × 0 nm，波长 550 nm，过渡宽度 0.2 fs，结束时间 8 fs，实振幅 −0.75。在最后一个源结束后继续推进 100 fs。
- 两个截面均为 60 × 80 nm，倾角 30°、方位角 40°，各取 5 × 5 点。中心位置分别是 (3, 5, 9) 和 (3, 5, −11) nm。每个截面在中心放置一个时域探针。

## 同网格对照

[原版逐步探针](trace.csv)包含第 0 至 4048 步。[原版复场](phasor.csv)按 Hy、Ex 排列，坐标单位为 µm。Scheme 逐步读取原版场值，按 Meep 的 DFT 权重累加，磁场采用半步偏移。[产品复算](Mixed.cs)先写出并读取模型，计算后保存工程，再从重新打开的工程导出 CSV。[比较脚本](check.py)核对监视器、步数、频率对应的波长、采样坐标和原始场值。

| 监视器 | 分量及波长 | 探针读数 | 最大绝对差 | 复场点数 | 最大复数差的模 |
| --- | --- | ---: | ---: | ---: | ---: |
| 1 | Hy 600 nm | 4,049 | 2.00×10⁻¹⁴ | 25 | 3.02×10⁻¹⁵ |
| 2 | Ex 550 nm | 4,049 | 2.35×10⁻¹⁴ | 25 | 1.95×10⁻¹⁵ |

[逐项汇总](comparison.csv)中两项最大差均小于对应的 2×10⁻¹² 和 1×10⁻¹³ 阈值。这里只验证这个单网格模型的场与存档一致性。有限器件输出总场，不提供平面波透射率或反射率。结果不能用于判定网格收敛或纳米柱窄共振的误差。

## 容量与兼容性

[兼容性检查](Compatibility.cs)对[12 份工程](compatibility.csv)逐份执行读取、另存和重新读取，检查模型、光谱点数与截面数量。早期 v1 模型按照原来的兼容规则重新保存为 v4。原文件保留在各自目录。

在同一个模型中将两个源分别拆成 8 个位置相同、振幅为原值 1/8 的源，将每个截面复制 8 次。运行后保存并恢复 16 个源、16 个监视器。逐一核对编号、数据长度和读数，64,784 个时域值与 400 个复场值的最大绝对差为 2.51×10⁻¹⁴、2.97×10⁻¹⁵。这是容量上限处的叠加和存档检查，沿用原版双源读数作为参考。

## 复算

在仓库根目录用 PowerShell 7、.NET 10 和 Python 3.11 或更高版本运行。产品 CSV 位于 `artifacts/meep-mixed`，默认对照本目录保存的原版读数。

```powershell
./validation/rechecks/2026-12-30/meep-functions/replay.ps1
python validation/rechecks/2026-12-30/meep-functions/check.py
./validation/rechecks/2026-12-30/meep-functions/replay.ps1 -Compatibility
```

若要重新采集原版读数，在已安装上述版本 Meep 的 Linux 环境进入本目录执行第一条命令。第二条命令应在已生成产品 CSV 的仓库中运行。可将日志复制到 Windows 后用 `python check.py mixed.log` 执行。传入日志会重新生成两张原版读数表。

```sh
GUILE_AUTO_COMPILE=0 OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 meep mixed.ctl > mixed.log 2>&1
python3 check.py mixed.log
```

## 功能回归

[147 项 Release 定向测试](tests.csv)全部通过，未跳过。包括有限器件和周期单元、同次记录与单独记录、模型版本、结果恢复、无效数据拒绝、CSV 和离屏界面。与原版的独立复算另计。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false --filter 'FullyQualifiedName~NanoFiniteTests|FullyQualifiedName~NanoMeepTimeTests|FullyQualifiedName~NanoFieldMonitorTests|FullyQualifiedName~NanoFdtdCsvTests|FullyQualifiedName~NanoPmlTests|FullyQualifiedName~NanoViewportTests|FullyQualifiedName~MicroOpticsFiniteArrayRunsOnlyOnRequest|FullyQualifiedName~MicroOpticsExamplesTests|FullyQualifiedName~NanoExtendedFdtdTests|FullyQualifiedName~MicroOpticsFiniteBoolean|FullyQualifiedName~ProductDependencyArchitectureTests|FullyQualifiedName~MicroOpticsFieldMonitorOnlyPublishesTheSelectedRun|FullyQualifiedName~NanoProjectTests|FullyQualifiedName~NanoSceneTests|FullyQualifiedName~GratingDesignTests|FullyQualifiedName~LaboratoryRibbonTests.MicroOptics'
```
