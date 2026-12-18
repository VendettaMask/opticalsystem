# C# RCWA、FDTD 与 S4、Meep 光谱对照

2026-12-18，Windows Release，9 个内置参考结构。桌面软件的两种计算仍由 C# 完成。外部工具在 GitHub Actions 独立求解。当前结果支持复核这批输入，不能据此推断全部几何、角度和波长已达到相同精度。

[按模型汇总](summary.csv) · [全部 4592 行逐点数据](comparison.csv)

## 结果

表中绝对差均以百分点表示。CSV 的 T、R 和差值以 0 到 1 的功率比为单位。补算单列，不计入基准均值。

| 对照组 | 有效点 / 计划点 | T 平均绝对差 | T 最大绝对差 | R 平均绝对差 | R 最大绝对差 |
| --- | ---: | ---: | ---: | ---: | ---: |
| RCWA 与 S4 原生设置，9 模型 | 2709 / 2709 | 0.17249 | 3.75217 | 0.17249 | 3.75217 |
| FDTD 与 Meep，20 nm，9 模型 | 61 / 63 | 2.38920 | 26.70735 | 2.10912 | 26.73574 |
| FDTD 与 Meep，10 nm，纳米柱和硅圆盘 | 14 / 14 | 0.01090 | 0.04140 | 0.00310 | 0.01882 |
| C# 五阶与 S4 等效条带单元，3 种一维光栅 | 903 / 903 | 3.33×10⁻¹² | 3.70×10⁻¹⁰ | 1.81×10⁻¹² | 6.33×10⁻¹¹ |
| C# 五阶与 S4 一维 25 阶，3 种光栅 | 903 / 903 | 0.55758 | 4.88212 | 0.55757 | 4.88212 |

- **RCWA**　平板、膜系和四种二维阵列共 1806 点的 T、R 最大绝对差低于 3×10⁻⁹（功率比）。三种一维光栅是主要差异来源。阶梯光栅 617 nm 处，C# 五阶的 T 为 45.7558%，S4 原生五阶为 42.0037%，原生 25 阶为 40.8737%。把 S4 改用与产品一致的直接傅里叶卷积后差异降至数值舍入量级。相同截断下吻合仍不能证明已收敛。
- **FDTD**　默认 20 nm 网格下，TiO₂ 纳米柱 500 nm 处，C# 的 T 为 58.1420%，Meep 为 31.4346%。改用 10 nm 后分别为 24.3140% 和 24.3168%。硅圆盘 450 nm 处，20 nm 的差为 20.8402 个百分点，10 nm 的差为 0.00012 个百分点。细化也改变了时间步长和 PML 的物理厚度，无法仅据此定位粗网格差异的唯一原因。建议对这两类结构使用 10 nm 起步并检查进一步细化后的变化。其他七个结构没有做 10 nm 对照。
- **排除项**　阶梯光栅 600 nm 的 Meep Y 偏振 T + R 为 1.012535，超出筛查上限。二维矩形光栅 750 nm 的 C# FDTD 未通过筛查。两点均保留在明细。产品的全波段 FDTD 共 2709 点，未通过筛查的 52 点分别来自阶梯光栅 14 点、方柱 10 点、矩形光栅 28 点。其中仅矩形光栅 750 nm 落在本轮 Meep 抽样波长上。
- **版本**　结果固定使用本机 20:35:36 的 Release 程序集 `OpticalSystemDesign.Application.dll`，SHA-256 为 `46B294B8842A7FFA91864E83B875E3F8937580AA2C344940071F2BA7449D88CD`。对照期间其他工作更新了计算代码。先后两次旧构建的未通过点数为 33、51。表格、CSV 与交互图统一使用最终固定版本的完整复算。未更新主分支、桌面程序、默认网格或求解算法。
- **图表检查**　离屏 Edge 渲染，切换 26 组数据的 T 和 R，共 52 张图，核对了 104 个波长端点和基准组两处排除提示。

## 数据来源和重现方法

使用 [独立验证分支](https://github.com/VendettaMask/opticalsystem/tree/921a589bb28a6b0aaca2c99a40baccd21f24e47a) 的输入。全部 30 份输入的 Git 对象哈希与选定 C# 构建重新生成的文件一致。公开分支只包含示例参数与运行脚本。产品求解器以 C#/.NET 在 Windows 上运行，未引入外部运行依赖。

| 计算 | GitHub Actions | 产物 ID | 压缩包 SHA-256 |
| --- | --- | --- | --- |
| S4 基准 | [S4 作业](https://github.com/VendettaMask/opticalsystem/actions/runs/50294986085/job/155134342004) | 17226187540 | `b5c7bd9310d6c0d31996aedcf8e4fa778a8c72707d4da2c827f0934f9e1cca6c` |
| Meep 基准 | [主体模型](https://github.com/VendettaMask/opticalsystem/actions/runs/50295705999/job/155136772278) | 17224663931 | `0cb32b73296e9f25fdcb438b7dd4ec300ec82b9af0b885f78784d038aca85978` |
| Meep 基准 | [二维矩形光栅](https://github.com/VendettaMask/opticalsystem/actions/runs/50295705999/job/155136771886) | 17226466172 | `28ac5afc69bb1ac33cde9d4ec328d3917886c1314a518a14ca052ab0939b30fd` |
| S4 一维补算 | [条带和高阶](https://github.com/VendettaMask/opticalsystem/actions/runs/50296263698/job/155138668626) | 17225407814 | `d31f7832377a7886554ca2c36633ec38b7af12c353406c0e6920cd5509c79cba` |
| Meep 10 nm | [圆柱结构](https://github.com/VendettaMask/opticalsystem/actions/runs/50296263698/job/155138668396) | 17225333424 | `20ba7d537620eb41d2a777fa8faa7722930be76e3571203ad3a721c592a4d72c` |

首次工作流的 S4 作业成功，同次 Meep 安装失败。随后 Meep 1.29 的部分空场通量为非有限值，[该轮数据](https://github.com/VendettaMask/opticalsystem/actions/runs/50295156697) 全部弃用。有效数据来自 Debian bookworm 的 Meep 1.25.0 材料色散计算。透射监视器在空气中向结构方向移动 1/4 个网格，增加空场两端通量同向、比值偏差低于 2% 以及输出有限性检查。两个条件同时改动，未单独确定首轮非有限值的成因。

### 物理设置

- 九个模型均为空气中正入射、两侧空气端口、300 nm 石英基底。采用周期单元，对两个正交入射偏振的总功率取算术平均。横向交换对称的结构在时域只算一个等价偏振。未验证斜入射、有限阵列、相位或单个衍射级。
- [S4](https://github.com/victorliu/S4/tree/7fd00a231610bff51f5c7de5f723e3956eab7453) 在 450–750 nm 每隔 1 nm 计算一次，逐波长导入相同的复介电常数。平板及连续膜只需零级。二维结构为正负三阶的方形截断，一维光栅沿周期方向为正负五阶。基准使用 S4 原生的一维接口。
- [S4 的一维专用傅里叶因子分解](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/fmm/fmm_closed.cpp#L109-L145) 与 C# 当前直接构造介电常数卷积矩阵的方法不同。`S4-matched` 在连续方向引入 40 nm 的辅助周期，条带无缝填满该方向。最短的额外倒格矢大于三个光栅第五阶倒格矢，S4 的圆形截断仅选取沿原周期方向的 11 个谐波。该组诊断了因子分解差异。`S4-n25` 使用原生一维正负 25 阶，仍与 C# 五阶比较，高阶参考本身未经充分收敛验证。
- [Meep](https://meep.readthedocs.io/en/latest/Scheme_User_Interface/) 以 450、500、550、600、650、700、750 nm 七个频点采样。采用与产品一致的 Lorentz 极点、XY 周期边界、Z 向两端各 16 个网格的 PML。20 nm 网格的 Courant 数为 0.4，10 nm 为 0.471495。光栅和矩形阵列使用 1200 fs 时间窗，其余 600 fs，均另加传播余量。先记录空场，再在反射端减去入射场，按相应端口的空场通量归一化。靠近网格边界的几何采用 10⁻⁹ μm 量级的偏移消除边界点归属歧义。两个程序在场采样、激励、吸收边界及时间窗处理上仍可能存在差异。
- 未通过 C# 自身检查的点标为 `product-unresolved`。任一参考偏振满足 T + R > 1.01 或功率比低于 −10⁻¹⁰ 时标为 `reference-power`。非有限值标为 `nonfinite`。排除点保留数值，差值列留空，不插值。平均绝对差按有效点等权统计。筛查不能证明网格、阶数及时间窗已收敛。

### 重现步骤

在仓库根目录使用与源码匹配的正常 Release 构建，运行以下命令。验证程序使用产品程序集，无需启动桌面应用。

```powershell
$check = 'validation/rechecks/2026-12-18/micro-spectrum/s4-meep'
$scratch = 'artifacts/wave-reproduction'
dotnet build "$check/WaveCheck.csproj" -c Release
$driver = "$check/bin/Release/net10.0/WaveCheck.dll"
dotnet $driver inputs $scratch
dotnet $driver product $scratch
dotnet $driver fine $scratch
```

云端分别执行 [S4 基准](https://github.com/VendettaMask/opticalsystem/blob/e346fce3b9db0ce4658002a25b5493554dd19f06/.github/workflows/wave-check.yml)、[Meep 基准](https://github.com/VendettaMask/opticalsystem/blob/4fa4028955395103aa61862674746a0aa3c20ff3/.github/workflows/wave-check.yml) 和[补算](https://github.com/VendettaMask/opticalsystem/blob/921a589bb28a6b0aaca2c99a40baccd21f24e47a/.github/workflows/wave-check.yml)。该分支最后一个提交只触发补算。手动复现时，将 `inputs/` 与 `run-reference.sh` 放到各作业独立工作目录，使用 `bash run-reference.sh s4` 计算含补算的全部 S4 数据，再以 `meep`、`meep-rectangles`、`meep-fine` 三个参数分别运行 Meep。S4 需 curl、g++、make、liblua5.2-dev、liblapack-dev、libblas-dev。Meep 使用 Debian bookworm 的串行 meep 包。将各组结果合并到 `$scratch/results`。

```powershell
dotnet $driver controls $scratch
```

上述命令输出 `comparison.csv`、`summary.csv` 和可离线打开的 `spectra.html`。如只做基准，可跳过 fine，用 compare 代替 controls，输出两份基准 CSV。原始光学常数和模型依据见[微纳光学计算说明](../README.md)。
