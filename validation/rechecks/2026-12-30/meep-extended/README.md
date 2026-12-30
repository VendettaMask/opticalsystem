# FDTD 扩展复核

2026-12-30 · [操作手册](../../../../docs/MICRO_OPTICS_FDTD.md#自定义有限器件) · [上游版本与许可](../../../../third_party/meep/README.md#有限器件的几何分布源和监视器)

在独立的 Debian 12 环境运行 Meep 1.25.0-2、libctl 4.5.1 和 Guile 3.0.8。单独用 Windows .NET 10 Release 执行产品代码。下列复场误差是同坐标、同离散参数下复数之差的模，功率以 1 表示 100%。复算工具和参考数据仅供验证。

## 原版与移植一致性

### 斜截面、体源和布尔几何

[原版输入](device.ctl)和[产品入口](Device.cs)使用 240 nm 立方体，六面各 40 nm PML。Courant 为 0.4，介质不做子像素平均。中心波长 600 nm，源中心 (7, −8, 43) nm，实振幅 1.25。关源后记录 100 fs。斜截面中心 (3, 5, 9) nm，宽 60 nm、高 80 nm，法线倾角 30°，方位角 40°。原版由 libctl 的 rotate-vector3 生成点坐标。四组各对照 25 点，分别比较第 60、140、220、450 步的六个分量和关源后最终 Hy 复场。

| 工程与原版参数 | 网格 | 步数 | 瞬时场最大差 | 复场最大差 |
| --- | --- | --- | --- | --- |
| [石英棱柱](device.micro.json)，model=0 res=50 | 20 nm | 3,973 | 1.11×10⁻¹⁶ | 1.17×10⁻¹⁶ |
| 同一棱柱，model=0 res=100 | 10 nm | 7,945 | 2.58×10⁻¹⁶ | 7.38×10⁻¹⁷ |
| [连续波线源](continuous-line.micro.json)，model=1 res=50 | 20 nm | 4,048 | 3.73×10⁻¹⁴ | 2.36×10⁻¹⁴ |
| [高斯脉冲体源](volume.micro.json)，model=2 res=50 | 20 nm | 3,973 | 2.82×10⁻¹⁸ | 1.38×10⁻¹⁸ |

- 面源为 Ex，尺寸 67 × 25 × 0 nm，宽度 0.5 fs。棱柱材质为色散石英，减去贯穿圆柱后与椭球取交。原版用 material-function 组合 point-in-object? 判定，并把色散石英列入 extra-materials。
- 线源为 Hy，尺寸 33 × 0 × 0 nm。连续波结束时间为 8 fs，过渡宽度 0.2 fs。体源为 Hy，尺寸 67 × 25 × 15 nm，宽度 0.5 fs。两者单独在空气中核验。
- [瞬时读数](device-samples.csv)、[坐标与复场](device-native.csv)、[四组误差](device-comparison.csv)合计 2,400 个瞬时值和 100 个复场值，按原有绝对差上限 2×10⁻¹² 和 10⁻¹³ 检查。

### 有限器件的双网格判定

复场一致性与网格收敛分开计算。固定采样位置和物理盒子，细网格间距为粗网格的一半。以同一截面的复场向量 F、G 计算 max|F−G| / max(max|F|, max|G|)，上限 1%。此规则迁移自 Meep 的 ApproxComparisonTestCase.assertClose。两图都为零时直接按绝对差判定，CSV 中的相对差留空。

本例最大绝对差 0.002100448，相对差 **16.7306%**，判为未通过。原版 Meep 在两档分别给出相同的差异。保留失败案例，用以验证运行日志、[导出的两档复场](device-field.csv)与[界面提示](finite-pair.png)。此结果不能作为网格收敛的证明。

[进一步细化](Refine.cs)仍使用同一石英器件和激励，截面尺寸和旋转角保持不变，每张图在两档网格上均取 7 × 9 个点。测量步数为 7,945 与 15,890。[原版输入](device.ctl)设 refine=1 时还在器件下方同步取样。产品分别打开两个截面计算。

| 截面中心 Z | 网格 | 最大绝对差 | 相对差 | 1% 判定 |
| --- | --- | --- | --- | --- |
| [9 nm](prism-inside.micro.json) | 10 → 5 nm | [0.000304176](prism-inside.csv) | 2.3872% | 未通过 |
| [−55 nm](prism-below.micro.json) | 10 → 5 nm | [0.000060485](prism-below.csv) | 2.9899% | 未通过 |

[原版的两档复场](dense-native.csv)和[产品对照](dense-comparison.csv)共 252 个复数值。同档最大绝对差为 2.12×10⁻¹⁶。按原版复场独立计算相对差，两个截面都超过 1%。20 → 10 nm 和 10 → 5 nm 使用的采样点数不同，每一对内部均对齐坐标。

### 柱内四个位置的六个场分量

[原版输入](probes.ctl)沿用[首轮探针](../meep-sources/pillar.ctl)的正入射、10 nm 网格和未做界面平均的二氧化钛柱。[产品读数](Probes.cs)用同一次传播记录 Ex、Ey、Ez、Hx、Hy、Hz。四个位置依次为 (40, 20, 300)、(−30, 50, 120)、(70, −35, 480)、(0, 0, 300) nm。原版坐标原点在盒中心，Z 坐标比工程值小 315 nm。

[原版逐步采样](probes.csv.gz)每行是步号及 24 个值，按位置、分量排列。起始步 0 至末步 40,696 均保留。[频域复场](probes-dft.csv)每个分量在 450–750 nm 间按 50 nm 间隔取七点。编号从 0 起算，等于位置序号 × 6 加分量序号。原版从第 1 步开始累积，电场按整步、磁场按提前半步取相位，按 dt / √(2π) 加权。对接近零的分量只比较复场绝对差。

[逐位置与频率对照](probes-comparison.csv)共 976,728 个时域值和 168 个复场值，最大绝对差分别为 1.25×10⁻¹⁴、1.08×10⁻¹⁴。原版在同一日志混写 Guile 数值与 C++ 进度信息。[解析脚本](check.py)仅剔除完整的步进耗时行和 mympi.cpp 的运行耗时消息，随后检查所有步号、列数、分量、频率和有限值。

### 80° 长脉冲全谱

[同一石英平板工程](../micro-meep/plate-80.micro.json)厚 300 nm，入射角 80°，方位角 145°，10 nm 网格，高斯宽度 100 fs，关源后 100 fs，PML 每端 1000 nm，渐近反射系数 10⁻⁶⁰，平均拉伸 1。原版使用 [p 偏振](../micro-meep/native/17-long-p.ctl)和 [s 偏振](../micro-meep/native/17-long-s.ctl)的输入文件，只替换波长。产品[重新加载工程并计算](Long.cs)。每组空场与样品各 82,659 步。

[原版空场、透反射率与步数](long-native.csv)和[逐波长误差](long-comparison.csv)覆盖 450–750 nm，间隔 1 nm，301 个波长、两个偏振。产品 602 组均通过时域检查。透射率的最大绝对差为 2.51×10⁻¹⁴（675 nm，p），反射率为 4.43×10⁻¹⁴（483 nm，s）。本次对照为单网格。此前的[双网格检查](../micro-meep/README.md#80-不同吸收系数下的网格和功率检查)仅覆盖 450、600、750 nm。原始短脉冲设置的[602 组时域漂移](../meep-sources/grazing-errors.csv)单独保留。

## 复现

[输入与基准文件指纹](inputs.sha256)采用 SHA-256。文本按 LF 换行计算，压缩文件按原始字节计算。

在仓库根目录用 PowerShell 7 运行。产品独立求解，不依赖原版进程。每个模式的产品结果生成后，用 check.py 对照本目录中的原版表格。四组均为完整计算，其中 Long 会对 301 个波长运行两个偏振。

```powershell
$dir = 'validation/rechecks/2026-12-30/meep-extended'
& "$dir/replay.ps1" -Mode Device | Set-Content artifacts/device-product.csv -Encoding ascii
python "$dir/check.py" device artifacts/device-product.csv
& "$dir/replay.ps1" -Mode Refine | Set-Content artifacts/refine-product.csv -Encoding ascii
python "$dir/check.py" refine artifacts/refine-product.csv
& "$dir/replay.ps1" -Mode Probes | Set-Content artifacts/probe-product.csv -Encoding ascii
python "$dir/check.py" probes artifacts/probe-product.csv
& "$dir/replay.ps1" -Mode Long | Set-Content artifacts/long-product.csv -Encoding ascii
python "$dir/check.py" long artifacts/long-product.csv
```

重新生成原版基准时，在本目录使用 Debian 12、Meep 1.25.0、Bash 5 和 Python 3.11。原版脚本不读取产品数据。若只生成原版日志，前三条 bash 命令之后即可停止。带 --logs 的比较会重新写入本目录的原版表格与误差表，要求已将上面的产品输出放在相同仓库相应路径。

```bash
logs=$(mktemp -d)
bash observe.sh "$logs/obs"
bash refine.sh "$logs/dense"
bash long.sh "$logs/long" 13
python3 check.py device ../../../../artifacts/device-product.csv --logs "$logs/obs"
python3 check.py refine ../../../../artifacts/refine-product.csv --logs "$logs/dense"
python3 check.py probes ../../../../artifacts/probe-product.csv --logs "$logs/obs"
python3 check.py long ../../../../artifacts/long-product.csv --logs "$logs/long"
```

[Release 定向检查](tests.csv)共 111 项，全部通过。可在仓库根目录复现。包含场分布、导出、版本兼容、防止跨模式误读、离屏编辑与运行、产品依赖检查。不包含全库回归或历史失败的短脉冲全谱测试。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~NanoFiniteTests|FullyQualifiedName~NanoMeepTimeTests|FullyQualifiedName~NanoFieldMonitorTests|FullyQualifiedName~NanoFdtdCsvTests|FullyQualifiedName~NanoPmlTests|FullyQualifiedName~NanoViewportTests|FullyQualifiedName~MicroOpticsFiniteArrayRunsOnlyOnRequest|FullyQualifiedName~MicroOpticsExamplesTests|FullyQualifiedName~NanoExtendedFdtdTests|FullyQualifiedName~MicroOpticsFiniteBoolean|FullyQualifiedName~ProductDependencyArchitectureTests|FullyQualifiedName~MicroOpticsFieldMonitorOnlyPublishesTheSelectedRun'
```
