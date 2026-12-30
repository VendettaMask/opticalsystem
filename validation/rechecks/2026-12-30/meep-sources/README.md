# FDTD 点源、纳米柱和 80° 石英平板复核

2026-12-30 · [使用说明与剩余工作](../../../../docs/MICRO_OPTICS_FDTD.md) · [Meep 源码对应与许可](../../../../third_party/meep/README.md)

独立运行 Debian 12 的 Meep 1.25.0-2、libctl 4.5.1、Guile 3.0.8。Windows 上用 .NET 10 Release 单独运行产品源码。原版脚本、提取表与对照程序仅用于验证。场值为 Meep 单位，误差为绝对差，复数取差的模。T、R 均以 1 表示 100%。移植对照与时域、网格收敛分开报告。

## 有限器件

打开[电偶极子工程](finite-Ey.micro.json)或[磁偶极子工程](finite-Hy.micro.json)，点击“运行”。[离屏截图](finite-Hy.png)显示 3 × 3 阵列的 Hy 激励和 Hy 监视器。电偶极子沿用 v11，磁偶极子写入 v12。

| 原版输入 | 方向 | 器件 |
| --- | --- | --- |
| [air.ctl](air.ctl) | Hx | 空气 |
| [array.ctl](array.ctl) | Hz | 石英基底与 2 × 2 石英柱 |
| [grid.ctl](grid.ctl) | Hy | 石英基底与 3 × 3 石英柱 |

与[电偶极子输入](../meep-finite/)相比只改源分量。计算域 400 × 360 × 440 nm，网格 20 nm，六面 PML 各 80 nm。点源坐标 (7, −14, 73) nm，中心波长 600 nm，宽度 0.5 fs。每例 3,973 步。在第 60、140、220、450 步采样 11 个位置的六个分量，覆盖源点、器件区、吸收层的面、棱和角。另在 (40, 40, 20) nm 记录 600 nm 的 Hy 复场。

[磁源逐项结果](magnetic-comparison.csv)中 792 个瞬时读数最大差 6.25×10⁻¹³，三个复场最大差 6.97×10⁻¹⁵。保留[原有比较程序](../meep-finite/Compare.cs)的 2×10⁻¹² 和 10⁻¹³ 上限。电偶极子重跑最大瞬时差 6.82×10⁻¹³。此处未做双网格验收。

## 周期纳米柱

[pillar.ctl](pillar.ctl)沿用[原版输入 pillars-fine-x.ctl](https://github.com/VendettaMask/opticalsystem/blob/921a589bb28a6b0aaca2c99a40baccd21f24e47a/inputs/pillars-fine-x.ctl) 的材料、网格、界面微偏移、激励及运行时长。只增加柱内点采样和频域读数。TiO₂ 柱标称半径 95 nm、高 600 nm，正入射，网格 10 nm，关闭介电常数平均。Meep 坐标 (0.04, 0.02, −0.015) µm 对应工程坐标 (40, 20, 300) nm。

- [时域原始表](trace.csv.gz)包含初始状态和 40,696 个时间步。Ex 最大差 4.72×10⁻¹⁵，Hy 最大差 7.98×10⁻¹⁵。
- 原版脚本以 get-field-point 取值，沿用电源对照脚本的频域累加，Ex 按整步、Hy 按提前半步取相位。[产品复算](Pillar.cs)在同一次传播中记录两个分量、七个频点。450 至 750 nm 每隔 50 nm [对照复场](pillar-comparison.csv)，最大差 6.41×10⁻¹⁵，最大相位差 1.56×10⁻¹⁴ rad。
- [原版通量](power.csv)另存。以上结论限于一个柱内探针，未验证其他位置的场，也未判定窄共振网格收敛。

## 80° 入射、方位 145° 的 300 nm 石英平板

| 配置 | 原版与产品同网格对照 | 产品时域检查 | T 最大差 | R 最大差 |
| --- | --- | --- | --- | --- |
| [原设置](grazing-errors.csv)，每端 160 nm PML | 450 至 750 nm，每 1 nm，p、s | 0 / 602 | 3.04×10⁻¹⁴ | 6.31×10⁻¹⁴ |
| [长脉冲](long-comparison.csv)，每端 1000 nm PML | 450、600、750 nm，p、s | 6 / 6 | 1.43×10⁻¹⁴ | 1.60×10⁻¹⁴ |

两组均采用 10 nm 网格。[原设置输入](../micro-meep/native/07-450-p.ctl)只替换波长，并在样品运行结束后读取两个位置的电磁场。保留 100 fs 时窗、14,847 步空场和 13,994 步样品。[原版](grazing-native.csv)和[产品](grazing-product.csv)的前监视面中心、平板内部，分别位于工程 Z = 850 和 −155 nm。共比较 7,224 个末步复场，最大差 1.39×10⁻¹³，出现在 571 nm 的 s 偏振、板内 Hx。未对整段时序逐点比较。

全部 602 组均有场漂移。以 571 nm 的 s 偏振为例，原版 T + R 约 1.2052，不能作为收敛透射率和反射率使用。保留各点的原始通量和失败原因，原回归仍失败。

[长脉冲工程](../micro-meep/plate-80.micro.json)用 100 fs 脉冲宽度、关源后 100 fs 时窗、PML 渐近反射系数 10⁻⁶⁰。按[输入 17](../micro-meep/native/17-long-p.ctl)仅改波长，每次空场和样品各 82,659 步。[此前的长脉冲全谱](../micro-meep/glancing-spectrum.csv)对照解析值。后续[原版全谱复核](../meep-extended/long-comparison.csv)已覆盖所有 301 个波长的两个偏振。

## 复现方法

仓库根目录，PowerShell 7。前两条命令分别校验电、磁偶极子。第三条校验柱内探针，第四条输出长脉冲检查。全谱计算用四个工作线程，最后一条命令单独比较两套数据。只复核存档时，可直接给 grazing.py 传入本目录的 grazing-product.csv。

```powershell
$dir = 'validation/rechecks/2026-12-30'
./validation/rechecks/2026-12-30/meep-finite/replay.ps1
./validation/rechecks/2026-12-30/meep-finite/replay.ps1 -Magnetic
./validation/rechecks/2026-12-30/meep-finite/replay.ps1 -Pillar
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -LongBand
./validation/rechecks/2026-12-30/meep-finite/replay.ps1 -GrazingBand | Set-Content artifacts/grazing-product.csv -Encoding ascii
python "$dir/meep-sources/grazing.py" artifacts/grazing-product.csv
```

重新生成原版基准时，在 Debian 12 使用 Bash、findutils、Meep 和 Python 3.11，进入本目录并使用全新的日志目录。提取脚本会重新写入对应基准表和误差表。文本文件按 LF 核验，[校验清单](inputs.sha256)中的压缩文件按二进制核验。

```bash
logs=$(mktemp -d)
bash native.sh "$logs/native" 4
python3 collect.py "$logs/native"
bash grazing.sh "$logs/short" 8
python3 grazing.py grazing-product.csv "$logs/short"
```

[定向测试记录](tests.csv)共 68 项，全部通过。覆盖有限器件、长脉冲工程的三个波长、场监视器、PML、导出、参考工程、视图与离屏交互。此次没有执行仓库全量测试，80° 历史失败未计入 68 项。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~NanoFiniteTests|FullyQualifiedName~NanoMeepTimeTests|FullyQualifiedName~NanoFieldMonitorTests|FullyQualifiedName~NanoFdtdCsvTests|FullyQualifiedName~NanoPmlTests|FullyQualifiedName~NanoViewportTests|FullyQualifiedName~MicroOpticsFiniteArrayRunsOnlyOnRequest|FullyQualifiedName~MicroOpticsExamplesTests'
```
