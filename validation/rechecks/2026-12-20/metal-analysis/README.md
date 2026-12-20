# Apple M4 的 Metal 计算实测（第一阶段）

以下记录保留加入批量光瞳追迹之前的代码和计时范围。后续对照见[第二阶段实测](../metal-pupil/README.md)。

2026-12-20，在 8 核 GPU 的 Apple M4 上离屏运行。环境为 macOS 27.2.1、arm64、.NET SDK 10.0.300、运行时 10.0.8、Release。源码基于 `7491eb801ddd81b573cb54337009968c6f569a69` 加本次改动。测试目录和桌面默认输出中的 Core DLL 完全一致。未关闭或重启用户的程序。

## 相同输入的耗时和差异

下表以毫秒列出各后端全部测量值的中位数。倍数为 CPU 中位数除以 Metal 中位数，小于 1 表示启用 Metal 更慢。最后两列是实测最大绝对差和本次对照采用的原精度门槛。复数使用差值的模。参见[每轮原始计时和硬件输出](measurements.txt)与[计时代码](../../../../tests/OpticalSystemDesign.Tests/MetalAnalysisTests.cs)。

| 任务 | CPU ms | Metal ms | 倍数 | Metal 较快的组数 | 最大差 | 门槛 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 二维复数 FFT 512² | 12.704 | 3.650 | 3.48× | 21/21 | 1.981e-10 | 1e-7 |
| 二维复数 FFT 1024² | 45.420 | 12.108 | 3.75× | 21/21 | 1.033e-9 | 1e-7 |
| 光瞳自相关，两轴复数 OTF | 7.099 | 1.758 | 4.04× | 14/14 | 5.527e-16 | 3e-12 |
| Cooke 完整 FFT PSF 分析 | 106.257 | 95.117 | 1.12× | 13/21 | 9.159e-16 | 1e-10 |
| Cooke 完整 FFT MTF 分析 | 109.376 | 121.739 | 0.90× | 11/21 | 5.172e-16 | 1e-10 |
| 全视场 PSF 插值卷积，含外圈 | 48.018 | 12.244 | 3.92× | 21/21 | 3.053e-14 | 1e-12 |
| 带符号分量的密集卷积 | 49.421 | 14.527 | 3.40× | 21/21 | 2.931e-14 | 1e-12 |

每轮每项先预热两组，再交替先后顺序计时七组。汇总 A、B、C 三轮的单次值，保留全部慢样本。独立两轴测量从 B 轮加入。每次调用都检查设备记录，CPU 必须为空，GPU 必须为 Metal。计时含输入到设备的转换、调度、读回和运行时检查，排除设备首次初始化、构造测试输入及逐项比对。误差统计包含预热。未设速度通过门槛。

- FFT 使用实部和虚部幅度各为 0.5 的解析复数输入。两轴测量使用 256² 非对称相位光瞳，补零至 512，比较两轴的完整复数序列。
- 完整分析每次创建独立的 Cooke 工作台，第一视场、第一波长，光瞳采样 256²，PSF 显示 512²。计时覆盖 `RunAsync`，含追迹和结果构造，剔除创建工作台与界面绘制。逐点比较系列的 X、Y 和数值。此处仅将同处方 CPU 作为计算后端对照。
- 卷积使用 256×192 输入、20×20 密集核、角度栅格。第一项为 2 行 3 列场点、边缘采样、含一圈输出像素。第二项含一个带符号分量。对比全部输出像素、校正数量和最大负质量。

## 完整分析的波动

| 轮次 | PSF CPU / Metal ms | MTF CPU / Metal ms | 两轴 CPU / Metal ms |
| --- | ---: | ---: | ---: |
| A | 144.929 / 139.940 | 155.197 / 369.617 | 未单独计时 |
| B | 106.966 / 99.627 | 104.350 / 93.243 | 7.864 / 1.808 |
| C | 84.190 / 94.260 | 73.615 / 74.845 | 5.644 / 1.716 |

完整分析仍有光瞳生成、光线追迹及结果整理等 CPU 工作。三轮中只有 B 轮的完整 MTF 中位数更快，合并后的 Metal 耗时高约 11%。PSF 在 C 轮也有减速。测试时未独占机器，无法把某一次波动归因于单一因素。现有硬件回归中仅三个有效位置的稀疏卷积也出现减速，最后一次并行回归的两例分别为 8.90 / 20.17 ms 和 1.50 / 2.45 ms。这些是功能测试的单次观察，未混入密集卷积基准。

## 精度和回退

[共享 Core](../../../../src/OpticalSystemDesign.Core/Analysis/Metal/) 使用系统 Metal。一个标量拆成高低两个单精度数，用残差补偿加法和乘法，禁用快速数学重排。该表示仍有别于原生 FP64。原 CPU 算法、光瞳采样、零点、归一化、频率刻度和既有测试容差不变。未将这组后端对照扩展为 95 个示例的外部参考验收。

- 设备启动时执行二维 FFT 自检。二维 FFT 从 128 阶的二次幂网格开始，轴向 MTF 的补零长度须大于 128。仍受原资源限制、线程组内存和 256 MiB 工作缓冲上限约束。物理窗口和裁剪读出保留原路径。
- 拆分时非零标量幅度限于 1e-25 至 1e25。FFT 输入实虚部绝对值之和上限为 1e6，能量相对偏差上限为 1e-11。卷积沿用工作量筛选，核最多 4096 个位置，源和输出强度限于 0 至 4，带符号分量最多 32 个。数值、条件或资源检查未通过时保留原输入交给 CPU，取消向调用方传播。
- 原 512² FFT 正变换最大误差 3.962e-10，往返为 4.218e-14，门槛分别为 1e-7 和 1e-11。另以幅度 0.001 的复数输入在 CPU 上正变换，在新会话中独立验证 Metal 逆变换，误差 4.492e-17。
- 离轴 97² 奇数光瞳、256² 网格的 PSF 最大差 3.197e-14，复 OTF 最大差 3.331e-16，采样间距和两条频率轴一致。原工作台用例的 PSF 和 MTF 最大差分别为 4.302e-16 和 3.331e-16。
- 原四个全视场网格硬件用例最大差为 3.497e-14。64² 核为 6.301e-14，均在 1e-12 内。负质量处于校正阈值 1e-12 两侧紧邻浮点值时，回到 CPU 做精确判定。另覆盖越界、取消后恢复、异常输入和小网格 CPU 路径。

## 构建与复测

Mac 默认 Release 构建通过，0 警告、0 错误。最后一次定向回归 112 项通过，独立计时 1 项通过，共 113 个不同用例，0 跳过。未运行全仓测试。按仓库流程准备好依赖、夹具和 PowerShell 后，在仓库根目录执行。运行硬件测试的进程需可访问本机 Metal。

```sh
project=tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj
dotnet build "$project" -c Release --no-restore -m:1 -nr:false
export OPTICAL_SYSTEM_DESIGN_GPU_VALIDATION=1
filter='FullyQualifiedName~AnalysisGpuTests|FullyQualifiedName~ImageSimulationFullPsfTests.CompleteGridInterpolationKeepsTheSamePowerAndEdgesOnHardware|FullyQualifiedName~MetalAnalysisTests.Asymmetric|FullyQualifiedName~MetalAnalysisTests.OutOfRange|FullyQualifiedName~FourierPupilCorrelationTests|FullyQualifiedName~FftPsfIntensityScaleTests|FullyQualifiedName~FftMtfProjectionTests|FullyQualifiedName~FourierResultValidationTests|FullyQualifiedName~ImagePsfSafetyRepairTests|FullyQualifiedName~ImageSimulationFullPsfTests.Degenerate|FullyQualifiedName~ImageSimulationFullPsfTests.InvalidKernels|FullyQualifiedName~ImageSimulationFullPsfTests.SparseAndDenseRows|FullyQualifiedName~ProductDependencyArchitectureTests.ProductProjectReferencesStayInsideProduct|FullyQualifiedName~MetalAnalysisTests.LargeKernels|FullyQualifiedName~MetalAnalysisTests.InverseTransform'
dotnet test "$project" -c Release --no-build --no-restore --filter "$filter" --logger 'console;verbosity=detailed' -m:1 -nr:false
dotnet test "$project" -c Release --no-build --no-restore --filter 'FullyQualifiedName~MetalAnalysisTests.MatchedInputTimingAndPrecision' --logger 'console;verbosity=detailed' -m:1 -nr:false
```

## Windows 隔离

在本机按 Windows 打包条件交叉编译桌面项目，两种架构分别使用独立的中间目录和临时依赖锁。两次构建均为 0 警告、0 错误。复测命令中的 `rid` 分别设为 `win-x64` 和 `win-arm64`。

```sh
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release -r "$rid" \
  --artifacts-path ".tmp/metal-cross-$rid" -p:SelfContained=true -p:UseAppHost=true \
  -p:WindowsPackage=true -p:RestoreLockedMode=false "-p:NuGetLockFilePath=obj/packages.$rid.lock.json" -m:1 -nr:false
```

Windows 的两份 Core DLL 均包含 `ILGPU`、`CudaDevice`、`CLDevice`、`LoadFourierKernels`、`LoadConvolutionKernels`。两份均未检出 `MetalNative`、`MetalAnalysisDevice`、`MTLCreateSystemDefaultDevice`、`OpticalSystemDesign.Core.Analysis.metal` 和 `kernel void fftRows`，Mac 版均包含这些标记。未在 Windows 真机运行或验证驱动。

| Core DLL | SHA-256 |
| --- | --- |
| macOS arm64 | `0f267cce8c6441f7153955bec53e06941bad5b2ac39911812c4265721ed2cc3d` |
| win-x64 | `7a2e24a8313565b28d98cf546aa338985c6ab06d728f356aef0a0486df4e627b` |
| win-arm64 | `92be0ebaa9ceaaa0fb9375f766fb723bff2f0429db79515c39c995f89e0cbf6c` |
