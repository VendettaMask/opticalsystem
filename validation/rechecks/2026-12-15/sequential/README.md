# 顺序分析与网格介质复核

本次用正常 Release 的 Core `d7b37362` 和 Application `e4d6c234` 重新导入安装示例，计算 8 项 MTF 和 11 项 FFT PSF。光学参考取自已有的两档 OpticStudio 原生采集。没有启动 OpticStudio 或重新运行全部 3,024 项。[逐项数据、程序集和输出哈希](summary.json)保留原判定与专项复核的区别。

## 网格介质的性能

同一份不可变网格内，只有所有节点的 C2 至 C6 均为零时才跨波长共用样条表。n0 和 C1 可随位置变化。每个新波长仍检查 Schott 各项是否有限，每个网格最多缓存四个波长。并发读取复用已完整发布的表和线程安全的延迟导数。自然边界样条沿每条网格线重新求解，工作数组在同一轴内复用。向量路径上展开四个横向权重的读取，保持轴向每一对乘加的顺序。

[积分探针](GridBench.cs)在 21×21×21 的内置网格上追到 3.8 mm 平面，最大步长 1 mm，采用默认误差限。单波长为 550 nm，八波长为 420 至 700 nm，间隔 40 nm，逐条轮换。每种配置各运行十轮，表中为最后七轮中位数。分配量只统计计时区间内当前线程的托管分配。每轮在计时结束后校验所有光线到达平面，并对完整返回结果序列化后取 SHA-256。探针关闭中间路径保留。

| 组合 | 每轮微分求值 | [改前](grid-before.jsonl) | [改后](grid-after.jsonl) | 每轮分配字节改前 → 改后 |
|---|---:|---:|---:|---:|
| 单波长 484 条 | 976,153 | 104.60 ms | 106.19 ms | 240,104 → 240,104 |
| 八波长 64 条 | 129,529 | 81.43 ms | 13.92 ms | 156,616,664 → 37,416 |

八波长组耗时缩短约 83%，单波长组本次耗时增加约 1.5%。两组各自的改前、改后及[关闭 AVX 的对照](grid-scalar.jsonl)全部十轮结果哈希和求值次数一致。多波长组反映工作波长数超过缓存容量时的行为，不能据此推断单波长的整项衍射耗时。[上次完整分析](../../2026-12-13/grin/README.md)中的 #499 和 #502 尚缺适用的外部数值基准。

[新增测试](../../../../tests/OpticalSystemDesign.Tests/GridGradientIntegrationTests.cs)覆盖随位置变化的 C1、会导致 Schott 幂项溢出的极端波长、并发轮换九个波长，以及仅末节点 C2 至 C6 中一个系数非零的五组对照。

## 原始矩阵的 8 项求值错误

8 项固定 64×64 采样的最大相邻相位步长为 0.59324 至 1.30140 波，均超过原 0.5 波限制。正式 Workbench 对这 8 项均返回不可用且不绘制曲线。随后单独指定 `FourierSamplingMode=Automatic`，#2567 返回 512 格，其余七项返回 1024 格。每项保留弧矢和子午两个方向各 300 个频率点，覆盖 0 至 50 周期/mm。

两档原生结果互比、产品对较低档、产品对较高档的最大单方向 NRMSE 分别为 0.00098945、0.00099830、0.00035980，均在原 0.01 限制内。产品对较高档的 4,800 个值全部满足逐点容差，对较低档有 40 个值超出。#1989 与 #2679 的原生来源按历史封存的文件路径绑定，其余六项有原生侧来源字节哈希。未把显式加密的结果填回原固定采样。

## 原始矩阵的 41 项差异

[12 月 12 日的原表](../../2026-12-12/accuracy/study-95/requests.csv)仍为 2,528 项通过、20 项接近、41 项差异、8 项求值错误和 427 项不可比。[核验脚本](verify.py)按编号核对镜头、配置和对应证据，41 项分为三组。

- 31 项有[独立验收记录](../../2026-11-08/menu-frozen-differences-disposition/by-request.csv)。复核了 9 个历史报告文件的哈希、31 份原输出及请求指纹，并逐项检查 15 条网格介质、9 条衍射收敛和 7 条等效定义回执。#448、#500、#2162 的[原生报告](../../2026-11-08/menu-frozen-differences-disposition/profile-physical-coverage.json)均比 32 个产品像素中心多打印一个端点，已校验三份原生文件哈希，未补造该端点。本轮没有重做这 31 项的独立实验。
- 9 项 FFT PSF 差异重算了 8 条截面和一张二维图，共 17,992 个值。另重算[同组](../../2026-12-13/seq/fft.csv)的 2 项接近，共计 34,577 个值。三组整体 NRMSE 对照均满足原门槛，截面为 0.003，二维图为 0.01。对较高原生档的最大值为 0.00240125。9 项差异中仍有 7,364 个值超出逐点容差，计入两条接近后共 14,510 个。截面使用原生报告覆盖范围内的线性插值，保留所有 201 个产品坐标。二维图按 128×128 格逐点核对物理轴，无裁剪和外推。
- #984 的[分束器入射角修正记录](../../2026-12-13/seq/incidence.json)中最大绝对误差为 4.711×10⁻¹⁰ 度，低于 10⁻⁶ 度。本次核对该记录，未重新采集报告。

## 从仓库根目录复验

先准备好本工作区正常 Release。下列命令只编译独立探针。结果写入临时目录，保留本次校验记录。脚本用[原请求清单](../../2026-11-08/fft-default-phase-recovery/converged-native-comparison.json)核对原始输入、原生档案、设置回读以及[比较配置](../../../../tools/OpticalSystemDesign.ZemaxComparison/comparison-settings.json)的 SHA-256，并用[映射表](../../2026-12-12/accuracy/study-95/request-mapping.json)关联导入前后的请求。

```powershell
$env:TEMP = Join-Path $PWD "artifacts/desktop-temp/$env:USERNAME"
$env:TMP = $env:TEMP
$env:DOTNET_PROCESSOR_COUNT = "5"
$out = Join-Path $env:TEMP "seq-replay"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$dir = "validation/rechecks/2026-12-15/sequential"
$probe = "$dir/bin/Release/net10.0/Probe.dll"
dotnet build "$dir/Probe.csproj" -c Release -m:1 -nr:false
if ($LASTEXITCODE) { throw "Build failed" }
dotnet $probe . $out --mtf
if ($LASTEXITCODE) { throw "MTF failed" }
dotnet $probe . $out --psf
if ($LASTEXITCODE) { throw "PSF failed" }
dotnet $probe . --grid | Set-Content -Encoding utf8 "$out/grid-after.jsonl"
if ($LASTEXITCODE) { throw "Grid failed" }
$avx = $env:DOTNET_EnableAVX
try {
    $env:DOTNET_EnableAVX = "0"
    dotnet $probe . --grid | Set-Content -Encoding utf8 "$out/grid-scalar.jsonl"
    if ($LASTEXITCODE) { throw "Scalar grid failed" }
} finally { $env:DOTNET_EnableAVX = $avx }
python "$dir/verify.py" $out
```
