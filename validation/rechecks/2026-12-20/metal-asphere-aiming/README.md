# Apple M4 第三阶段光瞳追迹、FFT PSF 与 FFT MTF 实测

2026-12-20，Apple M4（8 核 GPU），macOS 27.2.1，arm64，.NET SDK 10.0.300，运行时 10.0.8，默认 Release 输出。基于 `7491eb801ddd81b573cb54337009968c6f569a69` 加本地三阶段改动。全部离屏运行，原始镜头文件保持不变。

## 实测结论

五种配置下，批量追迹和完整 MTF 各 105 对均由 Metal 更快完成。完整 PSF 有 74 对 Metal 较快。圆锥互连 PSF 的 Metal 中位耗时增加了 10.683 ms，其他四组中位耗时缩短。不能从光瞳追迹的加速比推算 PSF 的总耗时。

每格时间为同一输入下 21 个样本的中位数。倍数为 CPU 中位数除以 Metal 中位数，低于 1 表示变慢。误差为所有比较项的最大绝对差，包括预热。保存了[全部 315 组配对数据](measurements.csv)，包括设备追迹数量和主机侧批处理计时。

| 镜头 | 任务 | CPU ms | Metal ms | 倍数 | Metal 较快 | 最大绝对差 |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 双面偶次非球面 | 批量追迹 | 153.823 | 38.383 | 4.01× | 21/21 | 0 |
| 双面偶次非球面 | PSF | 158.047 | 93.972 | 1.68× | 20/21 | 2.0817e-16 |
| 双面偶次非球面 | MTF | 126.430 | 48.724 | 2.59× | 21/21 | 2.2204e-16 |
| 中继镜头 | 批量追迹 | 58.443 | 17.177 | 3.40× | 21/21 | 0 |
| 中继镜头 | PSF | 100.821 | 74.490 | 1.35× | 13/21 | 6.1062e-16 |
| 中继镜头 | MTF | 94.822 | 31.477 | 3.01× | 21/21 | 5.0302e-16 |
| 中继镜头，瞄准 | 批量追迹 | 219.568 | 87.441 | 2.51× | 21/21 | 0 |
| 中继镜头，瞄准 | PSF | 118.615 | 103.028 | 1.15× | 16/21 | 6.8695e-16 |
| 中继镜头，瞄准 | MTF | 264.883 | 97.370 | 2.72× | 21/21 | 4.4409e-16 |
| 圆锥互连 | 批量追迹 | 65.039 | 10.723 | 6.07× | 21/21 | 0 |
| 圆锥互连 | PSF | 67.934 | 78.617 | 0.86× | 12/21 | 7.5495e-15 |
| 圆锥互连 | MTF | 116.768 | 25.518 | 4.58× | 21/21 | 3.6429e-16 |
| Cooke 三片镜，瞄准 | 批量追迹 | 239.251 | 96.469 | 2.48× | 21/21 | 0 |
| Cooke 三片镜，瞄准 | PSF | 146.927 | 116.203 | 1.26× | 13/21 | 1.5543e-15 |
| Cooke 三片镜，瞄准 | MTF | 301.231 | 112.498 | 2.68× | 21/21 | 3.9118e-16 |

圆锥互连的 PSF 三轮中位数分别为 53.412 / 96.574、153.692 / 78.617、124.081 / 41.900 ms（CPU / Metal）。合并后 Metal 在 12 对中更快，但两个分布各自的中位数顺序相反。保留了所有慢样本，没有按镜头名称设置选择策略。完整分析包含读回和数值结果构造。未单独隔离这些环节的耗时，无法将波动归因于其中某一环节。

## 镜头与测量口径

| 输入 | 光学特征 | 波长 nm | 真实光阑瞄准 |
| --- | --- | ---: | --- |
| `Objectives/Even Asphere.zmx` | 无限物距，两面带非零四次系数 | 550 | 关 |
| `Objectives/Relay lens.zmx` | 物距 250 mm，中央平面光阑前后三个折射面 | 486.1327 | 分别关、开 |
| `Interconnects/Conic interconnect.ZMX` | 物距 2 mm，两面圆锥系数约 −2.273 | 1000 | 关 |
| `Optic.CreateCookeTriplet()` | 无限物距，第 4 面为有光焦度的光阑面 | 480 | 开 |

前三个文件来自应用的 `Assets/SequentialExamples`，瞄准开关在内存副本中显式设置。轴上追迹与完整请求均使用第一个波长，完整请求选第一视场。各轮重新运行测试进程，每项预热两对，再交替先后顺序记录七对。首次内核编译、加载样例、创建副本与工作区、绘图及结果比较不计时。每次计算都使用独立的处方副本，完整请求另建分析服务与空缓存。

- **批量追迹**采用 256×256 圆瞳内的 50,617 个相同节点。从光线生成到最终追迹返回，包含按需瞄准、传输、读回、CPU 复核与回退。CPU 用 `GenerateNormalizedPupilSamples` 和 `TraceFinalSamples`，Metal 用正式光瞳入口 `TryTracePupil`。逐点对照发射原点、像面位置、出射方向、含相位光程、透射强度和发射强度，允许的绝对差为零。
- **完整 PSF 与 MTF**使用工作台 `AnalysisService.RunAsync`，从请求进入至正式结果返回。两者采样均为 256，PSF 显示为 512×512，按原自动间距拉伸光瞳。逐一比较所有输出系列的横坐标、纵坐标与可选数值，每个 PSF 对照 786,432 个标量，每个 MTF 对照 1,200 个。PSF 误差上限 1e-10，MTF 采用 3e-12。保留原相位采样拒绝与恢复机制。
- **设备证据**要求 Metal 设备标记和预期的实际追迹批数同时成立。瞄准开启时另要求设备探测数大于零。每次单色请求恰好一批，CPU 对照不允许提交。主机负责光线初始化、二维牛顿更新和验收，Metal 负责真实光阑截点与最终光线传播。计时为主机墙钟耗时，包含 CPU 协作部分。

| 配置 | 追迹或 MTF 独立传播数 | PSF 独立传播数 | 追迹或 MTF 光阑探测数 | PSF 光阑探测数 |
| --- | ---: | ---: | ---: | ---: |
| 未瞄准的三个轴上实例 | 12,782 | 1,624 | 0 | 0 |
| 中继镜头，瞄准 | 46,591 | 5,828 | 312,049 | 38,930 |
| Cooke，瞄准 | 47,723 | 5,990 | 387,475 | 48,368 |

独立传播数扣除了同一批内发射坐标、方向都严格镜像的重复光线。每个计时批次有一个奇数尾项由 CPU 标量后端处理，未发生额外的瞄准重求或交点重算。CPU 的 16 条最终核对光线及开启瞄准时的 16 条发射核对光线不计入回退数。CSV 的误差列是对应轮次内含预热的最大绝对差，批处理时间列是从发射到读回与复核的主机耗时。

## 精度与回归

1. 128×128 光瞳的 12,453 个节点逐项比较波前样本、参考光程及渐晕数。对有离轴视场的镜头另测归一化 Y=0.65。单视场圆锥互连还测试了开启瞄准的路径。另在中继镜头光阑前临时加入偶次非球面与圆锥面，并将四次系数从 2e-8 改成 −4e-8。两次瞄准和最终波前均与 CPU 一致。
2. 对上述五种配置分别以归一化视场 (0.1, 0.55)、128×128 光瞳和 256×256 变换比较整张强度图与子午、弧矢复 OTF。单视场样例仍使用其实际场定义。PSF 最大绝对差 7.674e-13，复 OTF 最大模差 4.4422e-16，低于 1e-10 和 3e-12。相位采样诊断、理想峰值比、采样间距及两轴频率相等。
3. 278 项定向回归、5 项新计时测试和 2 项既有计时测试共 285 个不同用例通过。另测未开启瞄准的 Cooke 三视场三波长完整 MTF，CPU 681.644 ms，Metal 225.795 ms，最大绝对差 4.441e-16。该复测未混入上表。
4. 本轮基准是项目原 CPU 路径。未跑全仓测试、95 个示例的全量外部精度验收、Windows 实机或发布验收。没有改动原处方文件、采样精度、失效判据和用户运行的应用。

## 复测与平台隔离

[求交与探测内核](../../../../src/OpticalSystemDesign.Core/Analysis/Metal/PupilTrace.metal) · [瞄准批处理](../../../../src/OpticalSystemDesign.Core/Analysis/Metal/MetalAnalysisDevice.Aiming.cs) · [光瞳追迹与核对](../../../../src/OpticalSystemDesign.Core/Analysis/Metal/MetalAnalysisDevice.PupilTrace.cs) · [硬件测试](../../../../tests/OpticalSystemDesign.Tests/MetalPupilTests.cs) · [适用边界](../../../../docs/RAY_TRACING_PERFORMANCE.md)

已还原依赖并准备测试夹具后，在 Apple Silicon 上构建 Release 测试项目。将下列命令的过滤器分别替换为[实测使用的三个过滤器](filters.txt)即可复测。第三阶段计时过滤器独立运行三次，计时时没有同时执行交叉构建。

```sh
dotnet build tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore -m:1 -nr:false
OPTICAL_SYSTEM_DESIGN_GPU_VALIDATION=1 dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-build --no-restore --filter 'FullyQualifiedName~MetalAnalysisTests.Phase3' --logger 'console;verbosity=detailed' -m:1 -nr:false
```

按[第一阶段 Windows 交叉构建命令](../metal-analysis/README.md#windows-隔离)复测。Mac 默认构建、Windows x64 和 Windows Arm64 均为 0 警告、0 错误。两个 Windows GUI 程序的 PE 架构正确。两份 Windows Core 均检出 ILGPU、CUDA、OpenCL、傅里叶和卷积内核，均未检出 Metal 设备、桥接、两份内嵌着色器、批量光瞳组装、瞄准、探测及非球面内核。Mac 测试与桌面输出的 Core 哈希一致。

| 文件 | SHA-256 |
| --- | --- |
| PupilTrace.metal | `0a9f917b007e4ed009b3ebf1b7cf8d6924a906b4ac7fd98fbddd085b5c7ca98b` |
| MetalAnalysisDevice.Aiming.cs | `d3906ac7047c1f4f89975a292424884d7f5ff02e37834813797c9b8e8852c457` |
| MetalAnalysisDevice.PupilTrace.cs | `ccc13dad6dfd418da031f7948cc0acb01a4595456511bd52949f337a8fa40f83` |
| Even Asphere.zmx | `e7523a0a2b8247667d53cd559eded64442af41318f2d985d61296d5c5d1756da` |
| Relay lens.zmx | `b7d9b8641d60a6898b54d7533a09b67108ed7085c5e0e28f6ac4fffb4a729ea2` |
| Conic interconnect.ZMX | `0d441b2eace043442820a79a18b5e6726c91cb87ed6c57cb879c2bd39adb3e33` |
| win-x64 Core | `625367fcdb2679954b90ae8ae73054fabb94b4101ed1ab451833899b8e2a66df` |
| win-arm64 Core | `5562c26f9645a2450d4c719a78f80f5c407311af46b12569a4d1d7a04e1ab5e3` |
| osx-arm64 Core | `c6b6cafe3c7d5de46cd487c1a7f2064e417e507baeae9f467bec6882351820f6` |
