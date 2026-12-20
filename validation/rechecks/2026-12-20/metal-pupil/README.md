# Apple M4 第二阶段光瞳追迹与完整 PSF、MTF 复测

2026-12-20。在同一台 Apple M4（8 核 GPU）上离屏运行，macOS 27.2.1，arm64，.NET SDK 10.0.300，运行时 10.0.8，Release。基于 `7491eb801ddd81b573cb54337009968c6f569a69` 加本地第一、第二阶段改动。未操作用户打开的桌面实例。

## 完整工作台分析

[第一阶段](../metal-analysis/README.md)的单视场单波长完整 MTF 开启 GPU 后曾从 109.376 ms 变为 121.739 ms。本次对照沿用相同的工作台请求并增加复色光负载。下表用每轮实测的 CPU 和 Metal 数据汇总，倍数等于两列中位数之比。机器负载和 CPU 耗时会变化，不跨阶段相除。

| Cooke 工作台分析 | CPU ms | Metal ms | 倍数 | Metal 较快 | 最大绝对差 |
| --- | ---: | ---: | ---: | ---: | ---: |
| PSF，轴上、480 nm | 103.563 | 61.387 | 1.69× | 17/21 | 9.159e-16 |
| MTF，轴上、480 nm | 71.883 | 25.456 | 2.82× | 21/21 | 5.172e-16 |
| PSF，14°、三波长 | 173.952 | 101.895 | 1.71× | 21/21 | 1.943e-16 |
| MTF，三视场、三波长 | 710.869 | 218.200 | 3.26× | 21/21 | 4.441e-16 |

三轮都保留了慢样本。单波长 PSF 有四组开启 GPU 后更慢。完整 MTF 两种负载的所有配对都提速，本次结果限于这些输入及硬件。下表每格为该轮 CPU / Metal 的中位数，单位为 ms。

| 分析 | A | B | C |
| --- | ---: | ---: | ---: |
| 单色 PSF | 104.209 / 61.373 | 121.839 / 59.898 | 73.997 / 61.407 |
| 单色 MTF | 104.663 / 23.470 | 75.501 / 27.050 | 69.621 / 25.456 |
| 复色 PSF | 173.328 / 88.109 | 207.310 / 115.490 | 172.497 / 110.720 |
| 复色 MTF | 740.465 / 215.790 | 735.009 / 229.913 | 666.089 / 218.200 |

- 光瞳采样 256×256，PSF 显示 512×512，MTF 补零长度 512。复色波长为 480、550、650 nm，完整多视场 MTF 覆盖 0°、14°、20°。保留原光谱权重、物理间距和采样检查。
- 每次新建工作台，CPU 和 GPU 请求之间不共享先前光线缓存。每轮每项预热两组，交替先后顺序计时七组，共三轮。计时覆盖 `RunAsync` 的准备、光瞳生成、追迹、傅里叶计算、读回和结果构造，剔除工作台创建、界面绘制与对照统计。首次使用会有额外编译开销。开发中曾观测到首次包含内核编译的单批处理约 554 ms，未计入热运行中位数。
- 每一对都要求分析成功，检查设备标记及独立的批量追迹计数。CPU 组无 Metal 提交。GPU 组逐次断言单色各 1 批、复色 PSF 3 批、复色 MTF 9 批。所有输出系列逐点比较 X、Y 和数值，含预热的最大绝对差均小于原 1e-10 门槛。
- [每组原始样本](measurements.txt)还保留了每次实际提交给 GPU 的独立光线数和批处理耗时。上表四项依次为 1,624、12,782、7,113、190,956 条，包含可能交回 CPU 复算的候选。批处理时间含发射准备、命令执行、读回和 CPU 核对。这四项批处理时间的中位数依次为 2.987、13.118、12.721、101.203 ms。

## 精度与适用范围

[实现说明](../../../../docs/RAY_TRACING_PERFORMANCE.md)和[追迹源码](../../../../src/OpticalSystemDesign.Core/Analysis/Metal/MetalAnalysisDevice.PupilTrace.cs)说明具体适用条件。加速限于满足条件的无限物距、同轴球面和平面折射系统的标量 FFT 光瞳。有限物距、真实光阑瞄准、偏振和不支持的面型仍用原追迹器。小网格可独立使用第一阶段的 FFT。

光程保留 53 位有效精度。Metal 以整数实现正规 binary64 数和零的四则运算与平方根，按最近偶数舍入。只有真实发射位置与归一方向均满足严格镜像的节点才复用同批传播结果，每个节点仍独立参与光瞳计算。歧义交点和奇数尾项由原求解器处理。每批另外用 CPU 核对 16 个实际发射点的最终位置、方向、强度和光程，差异触发整批 CPU 回退。相邻相位判定沿用原逻辑。未修改外部参考或原测试的通过门槛。

- 在执行 Metal 追迹的八组光瞳上逐点核对 329,240 条完整采样记录，位置、方向、光程差、强度和遮挡结果一致。覆盖 Cooke 轴上、双轴离轴、全视场三个波长、奇数边长、Tessar 及处方变更。将第一面有效孔径半径改为 3.5 后，两条路径都截去 25,800 条。恢复孔径并修改曲率后，RMS 改变且与 CPU 一致。
- 单独验证非零圆锥系数、有限物距和 CPU 预算作用域没有调用 Metal 追迹。保留取消、缓存、标量尾项、批量追迹、傅里叶窗口和第一阶段硬件回归。
- 双轴离轴的 128² 光瞳、256² 网格下，Cooke 和 Tessar 的 PSF 最大绝对差分别为 5.373e-14、5.969e-13，均小于 1e-10。复 OTF 最大差为 5.153e-16、7.460e-16，均小于 3e-12。相位采样诊断、理想峰值参考、采样间距和两条频率轴一致。
- 本轮用原 CPU 作为后端对照。未复跑 95 个示例的全量外部精度验收，也未执行全仓测试。

## 复测与构建

[硬件测试和计时代码](../../../../tests/OpticalSystemDesign.Tests/MetalAnalysisTests.cs)要求进程能够访问 Metal。默认 Release 构建为 0 警告、0 错误，166 项定向回归通过。两项计时测试各跑三轮且全部通过，合计 168 个不同用例，0 跳过。先按仓库要求还原依赖、准备夹具和 PowerShell。最后一条命令独立运行三次，计时期间不同时执行构建或其他回归。

```sh
project=tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj
dotnet build "$project" -c Release --no-restore -m:1 -nr:false
export OPTICAL_SYSTEM_DESIGN_GPU_VALIDATION=1
filter='FullyQualifiedName~AnalysisGpuTests|FullyQualifiedName~ImageSimulationFullPsfTests.CompleteGridInterpolationKeepsTheSamePowerAndEdgesOnHardware|FullyQualifiedName~MetalAnalysisTests.Asymmetric|FullyQualifiedName~MetalAnalysisTests.OutOfRange|FullyQualifiedName~FourierPupilCorrelationTests|FullyQualifiedName~FftPsfIntensityScaleTests|FullyQualifiedName~FftMtfProjectionTests|FullyQualifiedName~FourierResultValidationTests|FullyQualifiedName~ImagePsfSafetyRepairTests|FullyQualifiedName~ImageSimulationFullPsfTests.Degenerate|FullyQualifiedName~ImageSimulationFullPsfTests.InvalidKernels|FullyQualifiedName~ImageSimulationFullPsfTests.SparseAndDenseRows|FullyQualifiedName~ProductDependencyArchitectureTests.ProductProjectReferencesStayInsideProduct|FullyQualifiedName~MetalAnalysisTests.LargeKernels|FullyQualifiedName~MetalAnalysisTests.InverseTransform|FullyQualifiedName~MetalAnalysisTests.BatchedPupil|FullyQualifiedName~MetalAnalysisTests.OffAxis|FullyQualifiedName~FftSamplingReferenceRepairTests|FullyQualifiedName~WavefrontTraceBatchTests|FullyQualifiedName~HighPerformanceTracingTests.SelectedSurfaceTraceMatchesSerialAndParallelExecution|FullyQualifiedName~HighPerformanceTracingTests.ManagedBatchBackendHandlesSimdTailAndTotalInternalReflection|FullyQualifiedName~PupilLaunchCacheTests|FullyQualifiedName~VignettedWavefrontPhaseTests|FullyQualifiedName~SequentialTraceMeasurementTests|FullyQualifiedName~FourierWindowTests|FullyQualifiedName~FftPupilPhaseParityTests.FourierBoundary'
dotnet test "$project" -c Release --no-build --no-restore --filter "$filter" --logger 'console;verbosity=detailed' -m:1 -nr:false
dotnet test "$project" -c Release --no-build --no-restore --filter 'FullyQualifiedName~MetalAnalysisTests.MatchedInputTimingAndPrecision|FullyQualifiedName~MetalAnalysisTests.FullSpectrumTimingAndPrecision' --logger 'console;verbosity=detailed' -m:1 -nr:false
```

在 Mac 上沿用[第一阶段的 Windows 交叉构建命令](../metal-analysis/README.md#windows-隔离)，两个桌面目标均为 0 警告、0 错误。生成的 Windows GUI 可执行文件架构分别为 x86-64、AArch64。两份 Core DLL 都保留 ILGPU、CUDA、OpenCL 及原有 FFT 和卷积内核，均未检出 Metal 桥接、两份着色器资源、追迹内核、光瞳组装或专用发射入口。Mac 的 Core 含上述 Metal 标记，测试与默认桌面输出哈希一致。未在 Windows 真机上运行或测试驱动。

| 文件 | SHA-256 |
| --- | --- |
| macOS arm64 Core | `91cc17c1c1f0cb7d80288d6360935655322d80aaa4759f1371cc3fa50e4a3b2a` |
| Windows x64 Core | `5b5d52995a7cd22f0a526db8439b3759c66dba355a37f29dd01f4effae82e583` |
| Windows Arm64 Core | `2724574e0886aa9dd078ccab23f8f74d51cfc3c55486ebec10e09515adcc560a` |
| PupilTrace.metal | `5a786cfecccacad3b5f3ea5954ea9054039408aaf050757e97c184e5fe6b67ee` |
