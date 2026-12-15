# FFT PSF 截面、图像坐标和逐点误差

本轮使用正常 Release 的 Core `9b77cd3f`。光学输入取自安装示例，参考取自历史封存的 OpticStudio 原始文件。参考、采样、相位检查和数值容差均保持原值。原生数据由两批档案提供，没有重新启动 OpticStudio。

## 修正的产品问题

**非对称光束的图像标尺。** 正负边缘光线相对主光线的数值孔径为 NA₊ 和 NA₋。该轴的傅里叶跨度取两侧之和，对应的方向 F 数为 1 / (NA₊ + NA₋)。原先用均方根孔径计算采样间距，导致倾斜或偏心系统的窗口范围偏大或偏小，也会让本应保留的光瞳边缘节点落到网格之外。现按每个方向的实际跨度建立网格，报告中的工作 F 数仍按原均方根定义。显式像面间距、密集截面和流式窗口沿用相同的方向约定。

在有限表面上，若某轴只有一侧完整边缘光线可用，用该侧的数值孔径确定该轴标尺。主光线必须存在，两轴各至少有一侧可用，否则沿用原先的缩区策略。此规则只用于有限标量 FFT PSF 标尺。它不补造失去的光瞳样本，不改变正式追迹中的遮拦、通光状态、一般工作 F 数或 MTF 的定义。

**对数截面。** 原流程先在热图换算为 dB，提取截面时将负数截为零，再次取对数，导致八组 Cooke 三片镜对照都呈现 -120 dB 的水平线。修正后先提取线性辐照度、按理想峰值定标并插值，最后只做一次 dB 换算。横纵两轴、单色和复色、两种归一化共 2,056 个点，最大偏差从 120 dB 降为零。线性数组的哈希全部不变。[原输出](log-before.json)和[新输出](log-after.json)保留每组的极值、偏差及哈希。

## 独立复核

[完整记录](summary.json)和[复核脚本](verify.py)覆盖 87 个原生 32×32 X 截面。每条保留 201 点，共 17,487 点。以同序号的原生辐照度做诊断，超出逐点容差的点从 699 减至 339，逐条均未新增超差。物理坐标另行逐点比较，防止因端点变化掩盖标尺误差。9 条的相邻相位步长仍超过 0.5 波，产品继续拒绝该档，离线有限和只用于数值排查。

| 原请求 | 改前 | 改后 |
|---|---:|---:|
| #1325 双抛物面，最大坐标差 | 0.119775 µm | 0.00000496 µm |
| #2183 Twyman–Green 干涉仪，超差点 | 164 | 0 |
| #2569 倾斜透镜，超差点 | 25 | 0 |
| #2599 离轴抛物面，最大坐标差 | 0.156722 µm | 0.00000494 µm |
| #2621 Offner 中继，超差点 | 171 | 0 |

#2569 自动窗口的正端点从 43.87678111 µm 修正到 43.87898958 µm，与原生打印的 43.87899 µm 一致。#2599 独立按抛物面反射定律计算，法线斜率为半径除以 1000 mm，反射角变化为法线角变化的两倍。代入 60 mm 偏心和 35.5 mm 半孔径，窗口正端点为 105.92201410054 µm，产品为 105.92201410202 µm。

### 剩余 339 个超差点

| 原生截面 | 负坐标 | 正坐标 | 最差位置 | 最大绝对差 | 整体 NRMSE |
|---|---:|---:|---:|---:|---:|
| #739 倾斜像面第 2 配置 | 86 | 83 | −1.648672 µm | 0.00368457 | 0.00077949 |
| #2725 倾斜反射镜 | 86 | 84 | −3.100617 µm | 0.00368356 | 0.00077927 |

两条中心均达标。各自的全部超差下标和 24 组光瞳边缘试验见 [summary.json](summary.json) 的 `crossSections.residuals` 和 `crossSections.edgeControls`。两条在方向余弦归一化后，横纵数值孔径之差均为零。使用包含圆周的理想网格共 709 个节点，#2725 超差会降到零，#739 却从 169 个增至 176 个。只把纵向伸长系数改为 1 之后的下一个双精度数，圆内剩 699 个节点，#739 超差降到零，#2725 回到 170 个，另两组对照 #195、#247 也各新增 170 个。没有独立依据决定何时取其中一种边缘约定，故保留原判据。区分两者还需要原生侧实际采样节点或同一处方在孔径边缘两侧的受控采集。#559 的原始窗口最大坐标差仍为 0.00061 µm。

## 11 项 FFT 的两档对照

沿用[上一轮](../sequential/README.md)的 9 条截面和 2 张二维图，复核原档及另两档原生采集。每项都选单个波长、线性辐照度和未经实像峰值归一化的输出。所有输入文件、原始请求、两档原生数据及设置回读均校验哈希。截面在原输出坐标上对两边分别做线性插值，不外推。图像保留相同的 128×128 坐标，不缩放、不平移。

- **相同采样的有限和。** 原档为 32 或 64，11 项均因相位欠采样不能直接发布。两档加密实际使用 512 至 4096。对每个原生档分别使用相同档位和光瞳约定，完整数组共 200,722 个原生高档辐照度样本，全部按原序号满足逐点容差。投影回每档 34,577 个原输出物理位置后，两档共 69,154 个值也全部满足逐点容差。
- **产品的按需加密。** 该路径按相位和整组结果收敛性选择光瞳密度与补零区间，相同的名义采样数也可能使用不同的光瞳间距。两档原生互比、产品分别对两档的整体 NRMSE 都满足原门槛，截面为 0.003，图像为 0.01。对较高原生档仍有 14,509 个逐点超差，上一轮为 14,510 个。
- **两档参考之间的差别。** 每个参考值的允许半径取原绝对容差加原相对容差乘该值的绝对值。若两档数值之差大于两个半径之和，同一个输出值不可能同时满足两档逐点要求。34,577 个位置中有 18,419 个满足这一条件，其中两张图分别占 8,699 和 9,411 个。该计数独立于产品输出，不用于改判历史结果。

## 从仓库根目录复验

预先准备正常 Release。需要 Python 3.11 或以上及 NumPy。复验使用两个独立探针，结果写入当前工作区的临时目录。原版对照为[完整截面记录](controls-before.zip)，分析程序和测试分别见[数值探针](Program.cs)和[回归测试](../../../../tests/OpticalSystemDesign.Tests/FftPsfIntensityScaleTests.cs)。本组 10 条新增回归在正式测试中全部通过。

```powershell
$env:TEMP = Join-Path $PWD "artifacts/desktop-temp/$env:USERNAME"
$env:TMP = $env:TEMP
$env:DOTNET_PROCESSOR_COUNT = "5"
$base = Join-Path $env:TEMP "fft-accepted"
New-Item -ItemType Directory -Force -Path $base | Out-Null
$dir = "validation/rechecks/2026-12-15/fft-detail"
$other = "validation/rechecks/2026-12-15/sequential"
foreach ($project in $dir, $other) {
    dotnet build "$project/Probe.csproj" -c Release -m:1 -nr:false
    if ($LASTEXITCODE) { throw "Build failed" }
}
$probe = "$dir/bin/Release/net10.0/OpticalSystemDesign.Tests.dll"
dotnet $probe $base log | Set-Content -Encoding utf8 "$base/log-after.json"
if ($LASTEXITCODE) { throw "Profile test failed" }
dotnet $probe $base cones | Set-Content -Encoding utf8 "$base/cones-after.jsonl"
if ($LASTEXITCODE) { throw "Cone test failed" }
dotnet $probe $base rim | Set-Content -Encoding utf8 "$base/rim.jsonl"
if ($LASTEXITCODE) { throw "Rim test failed" }
dotnet $probe $base matched
if ($LASTEXITCODE) { throw "Matched grids failed" }
dotnet "$other/bin/Release/net10.0/Probe.dll" . "$base/adaptive" --psf
if ($LASTEXITCODE) { throw "Adaptive grids failed" }
python "$dir/verify.py" $base "$base/adaptive"
```
