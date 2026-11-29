# 图像模拟通用追迹性能修复

2026-11-28，接续[慢路径排查](../image-simulation-performance/README.md)。本轮修改共享Core，依据调用方消费的物理量省略无用计算，并消除只读追迹内重复的模型检查。没有镜头文件名、系统名或示例编号分支，也没有改变处方、采样、瞄准求解顺序、残差、孔径、传输或照度积分定义。

## 最终实现

- `TraceRequest.ComputeOpticalPhase`默认为true。几何点列、图像几何PSF、图像畸变参考及照度只读积分显式选择几何/功率请求，省略近轴面的光束OPD积分。衍射、波前和原有完整追迹继续计算相位；没有相位的请求不能用于OPD归一化或表面数据记录。
- 追迹缓存身份包含此标志，避免几何缓存被完整相位请求复用。交点、方向、材料传输、偏振支持范围和原孔径遮挡保持。
- 整套镜头及逐面支持检查在已冻结的追迹、瞄准求解或只读积分入口完成。其内部试射不再反复分配检查集合；直接表面接口及后续新请求仍自行检查。数值计算和实际介质/几何异常检查继续执行。

曾试验改变浮点邻域访问顺序，保留了[阶段276项结果](phase-stencil.trx)，随后撤销该试验。**最终`StopAimingSolver`及其旧测试与本轮开始时一致**；最终版本只减少不被结果消费的相位工作与重复检查。阶段产物不计入最终通过数。

## 性能与原请求

采用相同源文件及保存参数，后台低优先级运行。下表均为两个逻辑处理器；同机其它负载、JIT及调度使秒数具有波动，不是稳定产品加速倍率。

参数只保留[原始权威快照](../image-simulation-performance/selected-settings.json)；本轮8份相同副本逐字节核对后退役，路径和哈希见[别名记录](settings-aliases.json)。各捕获JSON仍完整记录自己的实际合并参数。

| 对照 | 文件 | 修复前 | 最终版本 |
| --- | --- | --- | --- |
| RGB、32×32、关闭照度 | 实验双高斯 Example 2 | 22.686 s | 3.865 s |
| 同上 | 单透镜目镜 Example 1 | 1.551 s | 1.342 s |
| 同上 | 普通28°双高斯 | 0.254 s | 0.172 s |
| 单波长、8×8、开启照度 | 实验双高斯 Example 2 | 180.060 s取消，未完成 | 10.948 s完成 |
| 同上 | 单透镜目镜 Example 1 | 1.178 s | 1.089 s |
| 同上 | 普通28°双高斯 | 11.887 s | 10.542 s |
| 同上 | 倾斜像面 Example 6 | 9.700 s | 7.543 s |

开启照度的对照同时固定32×24图像、32×32 PSF及3×3 PSF网格；只在诊断请求中显式设置单波长/8×8，以便取得旧实现的多文件完整输出，前后设置逐项一致。它不是产品默认值，也没有被用来冒充原RGB／32×32请求。源文件及设置身份见[机器汇总](summary.json)。

**原始请求已完整完成**：[原件](delivery/full.json) / [日志](delivery/full.log)。保留64×48图像、RGB、32×32光瞳/像面、3×3 PSF、相对照度、原固定孔径及瞄准状态，在四个逻辑处理器的后台运行中用时 **119.832444 s**，实际CPU时间379.203125 s，返回Success。该原请求没有完整的旧实现基准，不计算其加速比；它仍是分钟级的高成本照度积分，没有宣称全部设置秒出。两处理器的中间限时运行保留在`after/`、`final/`和`optimized/`，未计作完成。

## 数值与多文件验证

实验双高斯、单透镜目镜、普通28°双高斯及倾斜像面四种系统均纳入。全部可完成的前后对照为：3组RGB几何图像、3组开启照度图像、4组离轴惠更斯PSF。所有图像序列哈希一致；4组9×9惠更斯强度矩阵共324值，逐点最大差为 **0**。实验双高斯带照度的旧实现未完成，不能声称该项具有完整旧图像对照。

完整原件：[最终几何图像](delivery/no-ri.json)、[最终照度图像](delivery/comparison.json)、[最终惠更斯PSF](delivery/phase.json)；旧参照为[原几何图像](../image-simulation-performance/no-ri.json)、[原照度图像](before/comparison.json)、[实验双高斯延长限时](reference/comparison.json)、[原惠更斯PSF](before/phase.json)。`Example 4`在该保存视场设置下，前后均报相同的“Distortion-grid ray did not reach the image surface”，保留为错误控制，不计通过或新增回归。

维护中的正式主测试项目执行[275项相关集合](phase-delivery.trx)和[6项能力边界](capability-delivery.trx)，去重 **281通过、0失败、0跳过**。包含8项新增用例、既有独立原生方向/相位控制、波前批量、照度/偏振、瞄准一致性、光阑相交、缺失材料及缓存身份。原数值门槛未改。[主日志](tests-delivery.log)、[能力日志](tests-capability.log)。这是专项验证，不是95镜头光学精度矩阵或新的原生认证。

首次新增夹具假设近轴面支持偏振，造成[2项失败](phase-first.trx)；现同时断言完整和几何/功率路径保留原有不支持错误。没有为通过测试新增偏振模型。随后阶段及最终检查均保留原件，不混入最终计数。

## 构建与运行身份

[默认Core Release](core-accepted-build.log)及[默认主程序Release](app-default-final.log)均零警告、零错误。最初默认输出因程序占用而出现[复制失败](app-build.log)；最终正常构建已成功，本任务没有关闭或控制用户窗口。另有[独立目录构建](app-delivery-final.log)，不替代默认路径结论。

默认Core、默认App内Core、正式测试副本、诊断副本及独立App内Core字节一致，身份与本轮源文件哈希见[机器汇总](summary.json)。没有新增外部光学引擎、降低产品参数、重打安装包或发布。现有进程不会热替换已载入的程序集，重新启动后使用新构建。

[文档严格检查](documentation-audit.json)覆盖2243份文档，失效链接、指南重复段落和Markdown围栏问题均为0；本轮源文件差异检查通过。已完成的6份中间诊断运行时已[退役](temporary-runtime-retirement.json)，保留当前默认产品及最终测试/诊断程序，不把依赖重复归档为数值证据。

## 复验

[诊断源码](../../../../tools/diagnostics/ImageSimulationPerformance20261128/Program.cs)直接引用产品程序集，允许用`CoreAssemblyPath`指定独立基准。冻结结果留在本目录；运行时和重新物化的参数放仓库忽略的`.tmp`，不把依赖复制进证据。

```powershell
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release --no-restore -m:1
dotnet build tools/diagnostics/ImageSimulationPerformance20261128/ImageSimulationPerformance20261128.csproj -c Release -p:NuGetAudit=false
# 在临时输出目录物化参数，保留原证据。
New-Item -ItemType Directory -Path .tmp/phase-performance-replay -Force
Copy-Item validation/rechecks/2026-11-28/image-simulation-performance/selected-settings.json .tmp/phase-performance-replay/selected-settings.json
dotnet tools/diagnostics/ImageSimulationPerformance20261128/bin/Release/net10.0/ImageSimulationPerformance20261128.dll <仓库绝对路径> <仓库绝对路径>/.tmp/phase-performance-replay full 300 'Example 2' 4
```

专项过滤器为`GeometryPowerTraceTests`、`ImageSimulationRepairTests`、`ParaxialLensModelTests`、`WavefrontTraceBatchTests`、`BatchedTraceParityTests`、`SequentialTraceMeasurementTests`、`IlluminationMetricTests`、`PolarizedIlluminationTests`、`RelativeIlluminationTests`、`FiniteIlluminationGridTests`、`SampledRayAimingConsistencyTests`、`StopAimingIntersectionTests`、`UnresolvedZemaxGlassTests`，另独立运行`OpticCapabilityPreflightTests`。构建锁定时可用[输出配置](output.targets)仅隔离目标项目，产品引用仍来自默认路径。
