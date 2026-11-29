# 图像模拟慢路径排查

本页保留修复前的只读诊断。后续通用计算路径已优化，最终多文件对照、原始高采样请求及默认构建结果见[修复记录](../image-simulation-phase-performance/README.md)。下文“未修复”描述本阶段状态。

2026-11-28。用户截图为 `Image Simulation/Example 2, Double Gauss Experimental Arrangement.ZMX`，几何图像模拟仍在计算，网格畸变与相对照度页面已完成。本轮回答文件之间为何快慢不同、是否存在文件名特判；仅增加后台诊断工具，没有修改产品计算算法或降低采样。

## 结果

读取当前用户保存的图像模拟参数：[参数快照](selected-settings.json)。输入为64×48内置图像、RGB三通道、32×32光瞳/像面采样、3×3 PSF网格、几何像差、固定孔径开启、相对照度开启。源文件处方未修改；这里不是用户窗口当前后台任务的逐线程计时，也不包含未保存的处方修改。

所有诊断以BelowNormal优先级、两个逻辑处理器运行，每项45秒取消限时，未操作用户窗口或写回偏好。耗时随同机负载和JIT变化，不作为稳定速度倍率或产品精度认证：

| 原始菜单文件 | 关闭相对照度 | 开启相对照度 |
| --- | --- | --- |
| 实验双高斯 Example 2 | 22.686 s | 45.097 s取消，未完成 |
| 单透镜目镜 Example 1 | 1.551 s | 3.679 s完成 |
| 普通28°双高斯 | 0.254 s | 45.004 s取消，未完成 |

原始数据：[关闭照度](no-ri.json)、[开启照度](full.json)，各自日志为[关闭照度日志](no-ri.log)、[开启照度日志](full.log)。限时取消不能算完成时间或通过。普通28°双高斯在开启同一照度设置后也慢，不能以文件名概括为该文件永远快。

## 实际热点

实验双高斯第1物理面为 `PARAXIAL`，原文件 `PARM 1=100`、`PARM 2=1`，有限物距100 mm。正式通用追迹在近轴面交互时调用 `ParaxialPhaseTrace.Evaluate`；其光束积分反复调用 `Beam.Aim` 和 `TraceIncidentGeometry`。几何图像的PSF/点列追迹仍计算这项相位，相对照度的9×9网格又按波长重复触发。

[调用栈诊断](stacks.json)在每10000次取消检查中采一次栈，记录3056个保留样本，其中2832个含 `ParaxialPhaseTrace`；检查点总数30815565。它是定位调用路径的证据，**不是CPU时间百分比**。此运行19.301秒，含观测开销，不能直接用它计算优化收益。热点主要位于近轴光程积分；此前仅从有限物距与瞄准开关推测不足以解释全部差异。

相关维护源码：[近轴相位积分](../../../../src/OpticalSystemDesign.Core/Raytrace/SequentialRayTracer.ParaxialPhase.cs)、[正式表面追迹](../../../../src/OpticalSystemDesign.Core/Raytrace/SequentialRayTracer.cs)、[近轴交互](../../../../src/OpticalSystemDesign.Core/Interactions/ParaxialLensInteractionModel.cs)、[图像模拟](../../../../src/OpticalSystemDesign.Core/Analysis/ImageSimulationEngine.cs)。波前/衍射分析需要实际相位；本轮没有把相位归零、关闭瞄准或减少采样来冒充修复。

## 名称对照与边界

审查图像模拟的Application工厂、Core算法、近轴交互及相位追迹，未发现以这些文件名、系统名或示例编号选择快慢计算路径的条件。`SourceFile`在图像模拟中表示输入位图，不是选择镜头算法的文件名开关。

将三份导入模型的系统名改为 `Anonymous system`，同一设置下的图像数值输出哈希全部与原名一致，耗时仍随物理系统变化：[改名原件](rename.json) / [日志](rename.log)。该控制直接验证系统名；镜头文件名分派的结论同时依据源码审查，不把系统名控制夸大为任意路径控制。四轮使用同一Core哈希，Application实际身份分别记录。[机器汇总](summary.json)包含各原文件、参数、输出及程序集身份。

根因已定位，性能瓶颈尚未修复。此前变量导入回归保证变量同步、优化和保存身份，不代表图像模拟性能验收；本轮也没有重跑95镜头光学精度矩阵、捕获新原生数值、重建产品或发布。

## 复验

[诊断工具](../../../../tools/diagnostics/ImageSimulationPerformance20261128/Program.cs)直接引用默认Release主程序目录中的产品程序集，不另建光学引擎。先构建默认产品，再构建该工具；将需要比较的参数字典放到输出目录的 `selected-settings.json`，运行：

```powershell
dotnet build tools/diagnostics/ImageSimulationPerformance20261128/ImageSimulationPerformance20261128.csproj -c Release -p:NuGetAudit=false
dotnet tools/diagnostics/ImageSimulationPerformance20261128/bin/Release/net10.0/ImageSimulationPerformance20261128.dll <仓库绝对路径> <输出目录> no-ri
```

其余模式为 `full`（相对照度沿用参数）、`rename`（关闭照度并改系统名）、`stacks`（实验双高斯关闭照度的调用栈抽样），以及直接分段的 `axis`、`grid`、`basis`。后三种本轮未运行，不计验证。不要覆盖不同设置的既有原件。首次工具构建缺少Domain命名空间的[错误记录](probe-build.log)保留；[成功构建](probe-build-final.log)有一条已修正的可移植性警告，[剖析版本构建](probe-build-profile.log)因本任务自己的前一后台探针尚未结束而重试，最终成功，未关闭用户进程。
