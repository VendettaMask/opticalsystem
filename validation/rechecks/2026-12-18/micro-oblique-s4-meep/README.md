# 斜入射光谱对照

2026-12-18 · Windows Release 与 GitHub Actions 独立计算

[交互光谱](spectra.html) · [工况汇总](summary.csv) · [逐点结果及排除原因](comparison.csv) · [RCWA 分偏振抽查](polarization.csv) · [作业产物校验](artifacts.csv)

**同阶 RCWA 与 S4 的结果吻合。斜入射 FDTD 在复杂结构上仍有显著差异。** 平板的表现不适合用来估计光栅或圆盘的误差。下表列出功率百分数的绝对差，单位为百分点。CSV 中的 T、R 为 0 到 1 的功率比。

| 对照范围 | 有效点 / 计划点 | T 平均差 | T 最大差 | R 平均差 | R 最大差 |
| --- | ---: | ---: | ---: | ---: | ---: |
| RCWA / S4，15 组不同模型与角度 | 4515 / 4515 | 3.77×10⁻⁹ | 0.00001362 | 3.82×10⁻⁹ | 0.00001362 |
| FDTD / Meep，9 模型，30°、φ 90°、20 nm、200 fs | 42 / 63 | 1.9285 | 14.9776 | 2.0315 | 14.0540 |
| FDTD / Meep，石英平板，5 组角度与网格 | 35 / 35 | 0.0279 | 0.2181 | 0.0285 | 0.2521 |
| FDTD / Meep，3 种一维栅条，30°、φ 90°、20 nm、1200 fs | 19 / 21 | 3.7718 | 17.1511 | 3.7666 | 17.1586 |
| FDTD / 二维 Meep，3 种栅条，30°、φ 90°、10 nm、200 fs | 10 / 21 | 1.6835 | 7.2663 | 1.4929 | 7.2611 |
| FDTD / 二维 Meep，氮化硅与阶梯光栅，30°、φ 90°、10 nm、1200 fs | 13 / 14 | 2.4798 | 15.7044 | 2.3914 | 15.9337 |

各行范围有重叠。不同时间窗、网格下通过筛查的波长可能不同，不能用各行均值的变化直接判断收敛。

## 不同入射方向的补充对照

以下各组采用 20 nm 网格和 200 fs 时间窗。仅列出双方均通过检查的 FDTD 与三维 Meep 结果，差值单位为百分点。各方向使用的模型不同，不能将结构差异归因于角度。

| 结构 | θ | φ | 有效点 | 最大 T 差 | 对应波长 | 最大 R 差 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 石英平板 | 15° | 0° | 7 / 7 | 0.0306 | 500 nm | 0.0314 |
| 石英平板 | 45° | 37° | 7 / 7 | 0.0309 | 450 nm | 0.0291 |
| 石英平板 | 60° | 0° | 7 / 7 | 0.2181 | 450 nm | 0.2521 |
| 石英光栅 | −30° | 90° | 4 / 7 | 5.7436 | 450 nm | 5.7514 |
| 氮化硅光栅 | 25° | 53° | 6 / 7 | 13.6003 | 500 nm | 13.5599 |
| 方柱阵列 | 30° | 37° | 4 / 7 | 0.1372 | 650 nm | 0.1402 |

## 数值观察

- **RCWA**　所有 4,515 个正交偏振平均值均可比较。最大差在双层阶梯光栅 600 nm。另从相同 Release 程序集读取两个偏振各传播级次的功率，按偏振分别求和，每组抽查 7 个波长，共 210 点。p 和 s 的 T、R 最大绝对差分别小于 0.000027 和 0.0000013 个百分点。分偏振结果重新平均后与产品公开接口的功率比相差低于 10⁻¹¹。这只验证相同傅里叶截断时两套实现的一致性。
- **硅圆盘**　30° 入射、方位角 90°，700 nm，20 nm 网格、200 fs。C# FDTD 透射率为 62.5546%，Meep 为 47.5770%，相差 14.9776 个百分点。此处 C# RCWA 与 S4 的三阶结果均约为 74.98%。这些离散解尚不能确定连续极限。
- **双层阶梯光栅**　θ = 30°、φ = 90°，450 nm，200 fs。网格从 20 nm 缩小至 10 nm 后，C# FDTD 与二维 Meep 的透射率差从 13.9598 降到 7.2663 个百分点。20 nm、1200 fs 时仍差 13.9716 个百分点。这个波长对网格较敏感，仅延长采样时间没有明显改善。10 nm、1200 fs 时，600 nm 处 C# 的 T 与 R 之和约为 1.380，程序已标记为未收敛，未计入统计。
- **氮化硅光栅**　θ = 30°、φ = 90°，550 nm，20 nm。200 fs 的 C# 结果未通过时间窗或功率检查。1200 fs 时两边均通过，透射率仍分别为 38.9843% 和 56.1354%。10 nm、1200 fs 时，C# FDTD 为 29.2374%，二维 Meep 为 44.9418%，仍相差 15.7044 个百分点。
- **覆盖率**　9 模型基准共取 63 个点，C# 有 21 点未通过内部检查，其中 9 点的 Meep 单偏振功率也越界。42 个有效点的均值不含这些点。仅看阶梯、圆盘与氮化硅光栅的差异，无法分离材料边界采样、时空离散、脉冲、吸收边界和监视面处理的各自影响。

## 条件和排除规则

1. 使用九个内置模型。θ 从 −Z 轴量起，φ 在 XY 平面从 +X 向 +Y 量起。全部模型采用 θ = 30°、φ = 90°，另测平板 15°/0°、45°/37°、60°/0°，石英光栅 −30°/90°，氮化硅光栅 25°/53°，方柱阵列 30°/37°。负角用相反方位等价表示。比较空气侧总透射率和反射率，对两种正交偏振功率等权平均。
2. RCWA 与 [S4](https://github.com/victorliu/S4/tree/7fd00a231610bff51f5c7de5f723e3956eab7453) 均为 450–750 nm，每 1 nm 一点。同一组复介电常数。一维栅条保留 ±25 阶，二维阵列使用 7 × 7 个横向谐波，均匀层只保留零级。按 [S4 平面波接口](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/doc/source/lua_api.rst#L532-L552)配置极角和方位角，一维格栅的产品 Y 轴转到 S4 的 X 轴。改变 FDTD 网格或时间窗不会增加新的 RCWA 工况。四组仅改变网格的 C# RCWA 输出已逐字节核对。
3. C# FDTD 固定入射方向做宽带求解。根据 [Meep 的斜入射说明](https://meep.readthedocs.io/en/latest/FAQ/#how-do-i-create-an-oblique-planewave-source)，固定横向波矢时角度会随频率变动。Meep 1.25.0 按 450、500、550、600、650、700、750 nm 逐波长重设横向 Bloch 波矢和源面相位，分别做 p、s 空场及带结构计算。反射面扣除入射场，前后通量分别对空场归一化。使用与 C# 相同的 Lorentz 材料参数，关闭材料平滑。固定网格便于控制变量，200 fs 为本轮基准，1200 fs 为补算。各自采用求解器的稳定时间步与传播余量，时间步、激励、离散和吸收层实现并不完全相同。
4. 同时检查产品 Resolved 标志、数值有限性、Meep 空场通量同向且前后比值与 1 相差小于 2%，并要求参考的每个偏振 T、R 不低于 −10⁻¹⁰ 且 T + R ≤ 1.01。超出时保留原值，差值留空。status 按非有限值、空场、参考功率、产品未通过依次记录首要原因，其余标志见最后三列。光谱图中 C# 未通过的点留空。图中 × 表示该波长不计入统计。
5. 原三维 Meep 的 10 nm 栅条空场未通过检查。共 5 组，35 个点均保留原始数据并排除。 沿 X 不变且入射波矢的 X 分量为零时，将物理 Y、Z、X 映射到 Meep X、Y、Z，在 YZ 截面分别求解两种偏振，前监视面在空气内偏移四分之一格。该组以 Meep-YZ 单独列出。20 nm、200 fs 的两种表示共 21 点，T 的最大绝对差低于 10⁻¹¹ 个百分点，R 的最大绝对差小于 0.0243 个百分点。此检查未确定原空场异常的根因。

## 来源与复算

- C# 以正常 Release 的 OpticalSystemDesign.Application.dll 为输入，计算、补算和报表驱动所用副本的 SHA-256 均为 `6DA2537CD6E0EB69FF93DACF693DB9B24C27B556A483A31CEB507A1ECC6D54BB`。未修改产品或安装包。
- [S4 与 Meep 基准作业](https://github.com/VendettaMask/opticalsystem/actions/runs/50316615879) · [延长采样作业](https://github.com/VendettaMask/opticalsystem/actions/runs/50317167608) · [二维截面复算](https://github.com/VendettaMask/opticalsystem/actions/runs/50318558311)。独立验证分支仅包含生成的示例输入、脚本和工作流。[完整输入](https://github.com/VendettaMask/opticalsystem/tree/826fc9ba8f7c4d9dd2c3162be7e6d24fefb518de)的 92 个文件已与本地 Git 对象逐份核对。
- 本地已校验 15 份 ZIP，独立复核 47 组共 4,739 对数据的均值和极值，并在无头 Edge 中检查了 94 个 T/R 视图、188 个波长端点及无有效点时的显示。
- 从三个作业下载原始 ZIP，按 GitHub 产物摘要检查 SHA-256，将每个作业的结果分别平铺到工作目录中的 ref-作业编号 文件夹。然后在仓库根目录执行以下命令。重新计算请使用空的 product 目录，已有完整光谱将复用。

```powershell
$check = 'validation/rechecks/2026-12-18/micro-spectrum/s4-meep'
$root = 'artifacts/oblique-s4-meep'
dotnet build "$check/WaveCheck.csproj" -c Release -m:1 -o "$root/analysis"
foreach ($mode in 'rcwa','fdtd','long-fdtd','polarization','compare') {
    dotnet "$root/analysis/WaveCheck.dll" "angles-$mode" $root
    if ($LASTEXITCODE) { throw $mode }
}
```

工作流中的输入已保存在上方完整输入链接。重新生成时，分别在三个空目录运行 `angles-inputs`、`angles-long-inputs` 和 `angles-planar`，合并前两个目录中的 `inputs/cases.txt`，保留其余输入文件。生成器入口为 [ObliqueCheck.cs](../micro-spectrum/s4-meep/ObliqueCheck.cs)，三维及二维输入分别见 [ObliqueInputs.cs](../micro-spectrum/s4-meep/ObliqueInputs.cs) 和 [ObliquePlanar.cs](../micro-spectrum/s4-meep/ObliquePlanar.cs)。统计与偏振抽查见 [ObliqueComparison.cs](../micro-spectrum/s4-meep/ObliqueComparison.cs) 和 [ObliquePolarization.cs](../micro-spectrum/s4-meep/ObliquePolarization.cs)。
