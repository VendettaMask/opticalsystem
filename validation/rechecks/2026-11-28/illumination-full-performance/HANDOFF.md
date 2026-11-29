# 照度全开性能优化交接：尚未验收

> 2026-11-28目录合并后：当前源码为 `D:/Projects/opticalsystem`；原文路径保留交接时身份。ignored的before-core基线已完整迁移，原SHA-256复核一致。正常App已在最终目录构建，相关准备／缓存／几何相位测试已纳入合并定向验证；本文所列镜像复用专门数值控制及四文件RGB／相位对照仍是独立待办，未由目录合并宣布通过。见[合并回执](../source-consolidation/README.md)。

2026-11-28，按用户授权的源码合并协调请求停止后续修改和新后台测试。所有改动留在 `D:\Projects\opticalsystem-ci-repair-20261121`，没有移动目录、关闭或控制用户应用，也没有调用 DeepSeek。源码合并后的路径和启动入口由协调对话统一处理，本任务没有提前向目标路径写入。

## 已完成的四文件测量

Release、BelowNormal、4 个逻辑处理器、独立计时进程；计时不含界面呈现。各请求保留原保存的 RGB、64×48 输出、32×32 光瞳、32×32 PSF、3×3 PSF 网格、9×9 畸变网格、照度开启、固定口径开启。没有降低采样或改变原精度门槛。

| 文件 | 本轮原版 s | 最后已测版本 s |
| --- | ---: | ---: |
| Example 2, Double Gauss Experimental Arrangement | 55.9299534 | 46.5666735 |
| Example 1, A singlet eyepiece | 1.7387458 | 0.9379700 |
| Double Gauss 28 degree field | 40.9291898 | 34.7156871 |
| Example 6, tilted image plane | 41.6968551 | 38.6993098 |

四份来源 SHA-256、各自全部合并设置及成功状态相同。共 12,288 个 RGB 像素、36,864 个通道值，最大绝对差为 0；完整 PlotSeries SHA-256 也相同。明细见 [comparison-handoff.json](comparison-handoff.json)、各 `before*` 子目录和 `after-second/full.json`。这不是外部原生精度验收或完整 95 镜头认证。

119.832444 秒属于旧 checkout 前一轮版本。本轮当前源码基线为 55.93 秒，两个历史版本已有输出差异，不能把本轮逐像素一致性扩大为与历史 119 秒版本一致，或将它们当作仅本轮修改的提速倍率。`after-first/full.json` 是第一阶段记录；`before-phase/phase.json` 是四类 Huygens 控制的原版结果，修改后相位对照尚未启动。

## 当前源码的验证边界

最后已测 Core：`27FE17353567099431B33A2DB2BDA3C94B3FAC06680838C56CA8F70E756B9C7A`。它包含局部瞄准准备/主光线复用、原范围内从近到远的浮点收尾、基础交互值状态运输、精确波长玻璃缓存，以及显式几何/功率追迹的相位声明。

**随后加入的镜像视场积分复用尚未进行数值和性能验证**，涉及 `IlluminationMetrics.Symmetry.cs` 与 `EvaluateFields` 调度。它按居中、轴对称、标量材料、无渐晕因子、无偏振等物理条件筛选，只合并精确符号伙伴；仍需逐场独立比较和倾斜/偏心/孔径/材料/偏振/取消等失效控制。不能将上表时间归因于该修改，也不能宣称其已验收；专门回归尚未编写。

当前 Core 源码 Release 编译：0 警告、0 错误；日志 `.tmp/illumination-performance/build-handoff.log`，当次产物 SHA-256 为 `DDE53CAF67C6194C3760FD21518F55BD953525F7B652BA9A8708387EF6FAB0AB`。该新文件首次编译遗漏 Domain using，3 个编译错误已修正。**本轮新增测试尚未编译或运行，不能宣称测试通过。**

较早的正常 App 构建成功，日志 `.tmp/illumination-performance/build-first.log`；之后源码继续改变，它不是当前源码的最终 App 验证。交接时正常 App/Core、Core/bin 和诊断/Core 身份不同；不得以早期构建收据宣称最新正常输出已验证，也不能用诊断输出启动产品。

## 本轮文件清单

以下清单均以 `D:\Projects\opticalsystem-ci-repair-20261121` 为根目录。

```text
src/OpticalSystemDesign.Core/Analysis/ImageSimulationEngine.cs
src/OpticalSystemDesign.Core/Analysis/Rays/SpotAnalysisSupport.cs
src/OpticalSystemDesign.Core/Coatings/CoatingModels.cs
src/OpticalSystemDesign.Core/Domain/OpticalSurface.StateTracing.cs
src/OpticalSystemDesign.Core/Interactions/ParaxialLensInteractionModel.cs
src/OpticalSystemDesign.Core/Materials/CatalogGlassMaterial.cs
src/OpticalSystemDesign.Core/Materials/SpectralValueCache.cs
src/OpticalSystemDesign.Core/Raytrace/RayGenerator.cs
src/OpticalSystemDesign.Core/Raytrace/RayGenerator.StopAiming.cs
src/OpticalSystemDesign.Core/Raytrace/RayTraceCache.cs
src/OpticalSystemDesign.Core/Raytrace/SequentialRayTracer.cs
src/OpticalSystemDesign.Core/Raytrace/SequentialRayTracer.ApertureDiagnostics.cs
src/OpticalSystemDesign.Core/Raytrace/SequentialRayTracer.Batched.cs
src/OpticalSystemDesign.Core/Raytrace/StopAimingSolver.cs
src/OpticalSystemDesign.Core/Raytrace/TraceRequest.cs
src/OpticalSystemDesign.Core/Services/IlluminationMetrics.cs
src/OpticalSystemDesign.Core/Services/IlluminationMetrics.Support.cs
src/OpticalSystemDesign.Core/Services/IlluminationMetrics.Symmetry.cs
tests/OpticalSystemDesign.Tests/GeometryPowerTraceTests.cs
tests/OpticalSystemDesign.Tests/IlluminationAimingPerformanceTests.cs
tests/OpticalSystemDesign.Tests/SpectralValueCacheTests.cs
tools/diagnostics/ImageSimulationPerformance20261128/Program.cs
tools/diagnostics/ImageSimulationPerformance20261128/ImageSimulationPerformance20261128.csproj
docs/RAY_TRACING_PERFORMANCE.md
docs/CURRENT_STATUS.md
validation/rechecks/2026-11-28/illumination-full-performance/
```

`SequentialRayTracer.cs`、`RayGenerator.StopAiming.cs`、`StopAimingSolver.cs` 和两份文档开始时已有其他任务的未提交修改，须合并保留。`MaterialRegistry.cs`、`SurfaceProbeTests.cs`、启动器脚本/测试及其他工作区改动不属于本轮，不得回退。本任务没有修改另一 checkout 的源码；只选取移入前一轮的相位功能补丁、一个测试文件、两个诊断源码文件及保存设置。

## 保留材料与待完成工作

- 本轮原版 Core 唯一暂存副本：`D:\Projects\opticalsystem-ci-repair-20261121\.tmp\illumination-performance\before-core\OpticalSystemDesign.Core.dll`，SHA-256 `F8037D487D90412E42884C0E3246E1636CA35C4C242B6D769CCF7E19B8DCAF5E`。这是 ignored 文件，迁移重放时须显式保留，不能只依赖 Git 文件列表。
- 诊断工具当前运行时仍使用上表最后已测 Core，而非当前含镜像复用的 Core。保存设置以本目录 `selected-settings.json` 为准；工具支持从运行子目录的上级读取。早期三个 `before*` 子目录还保留相同设置副本，尚未去重。
- 合并后先编译并运行新增测试，验证镜像复用的物理条件、数值、取消和失效控制；如不合格须修正或撤下本轮这部分草稿，不得改宽容差。
- 重新运行当前源码完整 RGB/32×32/照度开启四文件对照、修改后相位控制及相关定向回归。本轮未运行完整 95 镜头矩阵。
- 最后经统一正常 Build 入口构建 App、验证产物身份并同步精确结果；不得启动或关闭用户应用。

交接时，本任务启动的所有构建和诊断进程均已结束，**没有本任务仍在运行的后台进程**；未对其他对话的进程作此保证，也没有停止它们。交接后不继续写入或开启新后台测试，等待合并后的继续安排。
