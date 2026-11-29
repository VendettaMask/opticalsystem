# 最后六项变量：动态主光线与模型玻璃

2026-11-21，接续[前阶段16项补齐](../remaining-variables.md)。本轮接通原棱镜文件S2/S5/S11的X倾斜变量，以及原消色差物镜S3的模型玻璃Nd、Vd、dPgF。新状态进入实际计算和优化，并与依赖、变量身份一起保存；产品计算不调用原生软件。

## 实现

坐标链新增类型化主光线求解记录（参数、视场、波长）及原生参数拾取依赖。每次优化写入后，按序更新普通拾取、调用共享追迹器取得实际入射主光线、更新坐标断点的X/Y偏心及X/Y倾斜，再重建后续坐标。两个操作顺序决定求解顺序；倾斜解选择当前分支附近的真实根，失效光线、平行不相交、无实根或循环依赖明确报错，不沿用旧解。主波长引用0保留为主波长语义，字段/波长和依赖随JSON/STAROPT保存。独立评价快照和撤销状态重新绑定自己的Optic，不引用原工程的追迹器。

`ModelGlassMaterial`使用独立、不可变的三参数Conrady材料，协议为`conrady-nd-vd-dpgf/1`，明确区别于同名目录玻璃和既有两参数松弛玻璃。三项更新都会重建实际材料并同步后续入射介质，支持多配置独立变量和拾取。新保存保留名义参数、三个变量标志和计算协议，原生ZMX交换写回完整GLAS模型求解记录。Vd=0明确为无色散情形；需要变化色散时先设正Vd，避免在不连续边界上冒充有限导数优化。

Conrady形式为`n(λ)=A+B/λ+C/λ^3.5`，λ为µm，见[官方色散公式](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/The_Conrady_Formula.html)。本机API数据表明模型求解采用该形式，并由Nd/Vd/dPgF线性生成其系数。以下系数为从独立参数基组识别出的十进制常量；它们是本次实现的推断及校准结果，未复制厂商程序源码：

```text
D = (Nd - 1) / Vd
A = 1 + D * (-1.431304222 + 0.98511546058*Vd + 8.84931*dPgF)
B = D * ( 0.499823474 + 0.01163400714*Vd - 6.91677*dPgF)
C = D * ( 0.090308377 - 0.00076432603*Vd + 0.454415*dPgF)
```

官方[模型玻璃说明](https://optics.ansys.com/hc/en-us/articles/42661781831571-How-to-use-the-Model-Glass)仅公开描述量与用途，完整估计函数没有列出。这里没有用其它玻璃替代后宣称等价，而是以独立原生指数参考验证生成的整条曲线。名义Nd与严格d线重算值的微小差别也沿用实际模型曲线，不私自改正厂商舍入常量。此模型仍是设计用色散模型，不能当作实测目录或任意波段的材料认证。

新材料和动态坐标依赖要求快照schema 11 / STAROPT 29；容器仍为2。旧工程可读，新语义夹带低版本会在迁移/构造前拒绝。无效协议、变量标志、参数身份、视场/波长、拾取源与重复控制也被拒绝。保存含动态坐标链的工程继续使用原生格式；当前ZMX导出仍明确拒绝丢失坐标链。

## 原生核对

使用本机已安装的2026 R1 / build 260127 / Enterprise API创建独立服务器实例，关闭的仅是该实例；未连接或控制用户已有窗口、修改原文件或复制专有DLL。

- [模型玻璃参考](model-glass-native-holdout.json)：13组参数，各43个波长点，合计559点，包含原文件参数、独立保留组合及Vd=0边界。识别使用前四组，后九组独立检查；测试直接比较Core材料输出与原生数据。首轮7组的全部字段和值均为此参考的精确子集，内容核对后退役重复载荷，阶段哈希及逐组结果留在[核对收据](model-glass-reference-retention.json)。
- [棱镜主光线与坐标参考](prism-chief-native.json)：原文件及4组倾斜扰动，保存每个表面坐标矩阵和坐标断点参数，验证原生拾取和主光线偏心/倾斜求解的共同更新。
- 原生探针源码：[模型玻璃](ModelGlassCapture.cs)、[棱镜](PrismChiefCapture.cs)。它们仅在验证阶段运行，产品及日常测试不依赖原生API。

先前沙箱内API的本地IPC被拒绝，保留[错误](model-glass-native-sandbox-error.json)；获准使用独立沙箱外后台API后成功。棱镜探针首次试图读取普通表面无效的参数列，保留[错误](prism-chief-native-cell-error.json)，修正为只读坐标断点有效数值列后成功。没有把这些失败计为通过。

## 验证

[首轮专项TRX](dynamic-first.trx) / [日志](dynamic-first-tests.log)共22项通过，包括559个指数点、5组原件扰动的全部坐标、模型玻璃三参数的实际光谱INDX目标联合优化、3个倾斜参数的实际DLS联合优化，以及保存重开后求解仍随参数变化。原生数据只用于测试断言，不能作为运行时结果或导数来源。

扩展回归还覆盖清除/撤销、文档服务保存、多配置非活动模型变量、新版本/协议拒绝，以及此前半径、厚度、圆锥、非球面、GRIN、多配置和95文件标记核对。最终计数与指标在本页后续结果段列出。本轮是这六项及其依赖的专项验收，不是完整95镜头光学精度矩阵，也没有放宽既有数值参考或容差。

## 最终结果

[最终TRX](dynamic-default-runtime.trx) / [日志](dynamic-default-runtime-tests.log)：正式主测试项目18个相关测试类共 **420通过、0失败、0跳过**。最后六项新增26个用例；另含前阶段已有回归和23项坐标/折叠光路数值用例。三处倾斜联合优化使用各棱镜实际光线入射角RAID目标，并检查收敛后的倾斜、主光线约束和重开状态；模型玻璃三参数使用三个波长的真实INDX目标联合优化。非活动配置另验参数身份及实际材料更新。

[95文件完整清单](complete-corpus.json)按源文件独立扫描变量标记，与实际模型、配置变量及保存重开状态核对：**95/95完成，220/220同步，未支持0，遗漏0**。此计数仅是该输入集合，不声称任意ZMX特性都已支持；其它未映射求解仍明确记录，不转成冻结的优化变量。

[数值指标](native-comparison-metrics.json)：559个折射率点最大绝对差 **4.440892098500626e-16**（固定门槛2e-13）；5组棱镜扰动共75个表面坐标架，最大位置差 **2.1647925570545028e-14 mm**（门槛1e-8 mm），最大方向余弦差 **6.684427777288335e-16**（门槛1e-10）。每组逐项比较包括保存重开后的状态。

[默认Release构建](app-final-build.log)成功，0错误；1个NU1900警告来自既有包审计缓存中的网络源不可达。Core、Application及主程序均为默认产品输出；测试副本与产品程序集的字节核对和输入指纹见[最终收据](receipt.json)。没有安装、发布或重启用户程序；已丢失变量标记的旧工程需要从原始ZMX重新导入。

## 过程与复验

前次[扩展构建](dynamic-expanded-tests.log)被并行工作尚未补齐的散焦DTO阻断，该字段随后由共享源码补齐。[主测试首次构建](dynamic-final-tests.log)发现散焦测试断言的枚举歧义，本轮仅将该断言限定到正确的Application枚举。[定向构建](dynamic-focused-final-tests.log)曾缺少坐标测试所用的全仓根目录助手，因此恢复原定向项目，最终使用正式主测试项目。

[第一次完整420项](dynamic-verified.trx)为419通过、1个新夹具失败：非活动模型玻璃用例没有清除原文件的半径/厚度变量，却断言所有变量都属于非活动配置。夹具现明确隔离这三个模型参数；产品算法与原门槛未变。[后续构建](dynamic-accepted-tests.log)因其它后台testhost锁住默认测试输出而失败，未关闭该进程。首次隔离目录放在仓库外，[记录](dynamic-isolated-accepted.trx)暴露既有测试的源目录定位假设；最终隔离到仓库内被忽略的`.tmp/zemax-variable-tests`，同一个正式项目全部通过。这些失败不计入最终通过数。

输出隔离只通过[测试输出配置](test-output.targets)改变主测试项目的OutDir；产品项目保持默认输出，`BuildProjectReferences=false`复用已经验证的默认Release程序集。测试运行时不归档为证据，也不复制产品源码或建立另一套引擎。复验使用18类过滤器：`ZemaxVariableAuditTests`、`ZemaxVariableImportTests`、`ZemaxShapeVariableImportTests`、`ZemaxRemainingVariableTests`、`ZemaxDynamicVariableTests`、`ZemaxSurfaceFrameTests`、`OpticalTestingPropagationTests`、`GradientIndexEditingTests`、`ZemaxGradient1ImportTests`、`ZemaxCrossColumnPickupTests`、`UnresolvedZemaxGlassTests`、`OpticSnapshotValidationTests`、`RadiusSolveTests`、`SurfaceSolveTests`、`MultiConfigurationVariableTests`、`MultiConfigurationOperandTests`、`MultiConfigurationPickupTests`、`ZemaxImportParameterAndSurfaceMappingTests`。过滤条件按`FullyQualifiedName~类名`用`|`连接：

第一份完整通过原件为[420项记录](dynamic-complete.trx)。记录指纹时发现共享默认输出已由其它任务更新，因此刷新隔离目录内的产品程序集后，用`--no-build`执行同一420项集合，最终结果如上。所验程序集与复制时的默认产品逐字节一致；验证期间其它任务随后再次重建共享路径，该后续快照不冒充同一次测试，收据同时保留复制时与随后观察的哈希。[文档严格核对](documentation-audit.json)覆盖2274份文档，失效链接、指南重复段落和Markdown围栏问题均为0；唯一失败阶段和旧输出差异保留在收据中。

```powershell
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release --no-restore -m:1
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore -m:1 --filter $testFilter
```

若默认测试目录被占用，在第二条命令增加`-p:BuildProjectReferences=false`、`-p:CustomBeforeMicrosoftCommonTargets=<仓库绝对路径>/validation/rechecks/2026-11-21/zemax-variable-import/last-six/test-output.targets`和`-p:ZemaxVariableTestOutput=<仓库绝对路径>/.tmp/zemax-variable-tests/`。独立输出仍须位于仓库内，使现有源文件定位规则有效。
