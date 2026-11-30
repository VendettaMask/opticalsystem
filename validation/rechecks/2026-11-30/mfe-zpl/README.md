# ZPLM 只读宏执行接通

2026-11-30，本轮接通 ZPLM，目录为 **371/383 受限执行、12 个保留代码**：CMFV/FICL/OSCD/LPTD/UDOC 五项功能、OGSS/SPHD 两项定义待核实、五项 Unused。不是全部兼容完成。

实现公开的实际 ZPL 源码子集与 Data=0 执行／Data>0 读返回槽协议，不是本地插件或外部标准输出的替代命名。六个参数、51 个有序槽、有限算术、分支、循环和只读处方查询可执行；OPEV/OPEW 直接调用正式 Core。返回数组按镜头隔离，单次评价内共享，失败调用不发布部分写入；新候选／结构必须先写入所读槽。缺失输入／不支持语法／非有限数／超限明确报错。完整支持范围与使用示例见 [ZPL 评价宏](../../../../docs/ZPL_MERIT_MACROS.md)。

新增评价编辑器原生窗口，支持实际源码编辑、文件草稿、编号往返、错误保留、应用／还原／移除、所有结构保存及撤销／重开。源列表冻结，按需 STAROPT v46／schema 14，低版本夹带拒绝；保留 NSC v45、POP v44 及更低版本门槛。来源导入行保持只读，未验证文本导出保护覆盖无源码的本地宏行。

集成检查发现保存宏源码时数据改变却未发出工程事件；已补共享通知到宏、分析和公差上下文，真实修改推进工程版本、重复保存不推进，修复未保存标记和依赖结果漏刷新。

## 定向证据

- `zpl-engine-initial.trx`：23/23，实际镜头单位／曲率／Core EFFL 查询、数学、循环冻结、分支、未知语句、无效值、预算、取消。
- `zpl-connected-initial.trx`：28 通过/1 失败，真实保存后工程版本没有推进，定位到缺少通知；保留原失败，修复产品行为。
- `zpl-integrated-initial.trx`：64/64，宏 MFE、正式 DLS、事务／保存／版本门槛，以及分析上下文回归和真实窗口。
- `connected-final.trx`：**238 通过、0 失败、0 跳过**。包含宏和多结构输入、正式优化、有序系统状态、原生快照校验、导入／导出保护、目录真实性、操作数说明、三语／指南映射和此前分析／公差上下文。
- 并发 Core 更新后，`latest-core-final.trx` 对同一范围复跑 **238/238**；最后共享语言目录同步后，`latest-resources-final.trx` 核验宏窗口和工程链 **9/9**。不增加不同用例总数。
- `ui-final.trx`：动态宏参数新增三语断言的两项失败。生成语言目录被并发加入的 `剖面` 标签缺译阻断，首轮仍嵌入旧目录。补齐共享标签并成功 sync 后重新编译，最后复验见 `ui-parameters-final.trx`。重复用例不累加到 238。

源编译阶段另修正新文件的命名空间和原生 Dock 枚举引用；一轮测试因另一后台非序列测试文件正在编辑而无法编译，待其恢复后执行。没有修改该非序列逻辑、停止进程、控制用户窗口或另设输出目录。

## 画面及交付

[420 DIP](ui/zpl-editor-420.png)、[820 DIP](ui/zpl-editor-820.png) 为实际原生离屏窗口。五主题、中英日、草稿、按钮范围和不改工程数据通过检查；中文源码注释不翻译，使用共享代码/数字字体角色，普通正文保持字号。并非原生多显示器 DPI 认证。

默认 `src/OpticalSystemDesign.App/bin/Release/net10.0` 的 Prepare、Verify 和原启动入口只读检查见 `release-prepare.txt`、`release-verify.txt`、`launcher-check.txt`；产品与最新测试的 App/Application/Core 哈希见 `binary-hashes.json`。并发构建曾使 App 回执失效，原失败保留在 `release-verify-initial.txt`／`launcher-check-initial.txt`，重新 Prepare 后通过；另一轮发现 Core 测试副本落后，复跑后相同。没有启动用户程序、全量 95 镜头精度矩阵或新增商业软件环境采集。95 示例/464 配置回执仅证明发布资源完整。

最终构建 0 警告/0 错误，Prepare/Verify/原启动入口检查均通过，App/Application/Core 三个 SHA-256 全部与最新测试副本一致。最终语言 check：4910 条翻译、4288 静态出现点、0 missing、0 errors。动态窗口另由上述真实三语用例验证。

剩余机制：FICL 仍需独立的源/接收光纤模型及射线/Huygens 耦合归一化链，不能直接使用 POP 或强度核；CMFV 缺真实构造光学与回放全息面的依赖；OSCD 缺 Welford/Shack 两套完整公式与参数证据；LPTD 的斜率条件已有公开资料但返回残差定义仍不足；UDOC 需真实外部 API 会话、返回数组、隔离副本与退出／超时，当前本地宏不提供该协议。

主要公开协议：[ZPLM 与传参](https://optics.ansys.com/hc/en-us/articles/43071134436883-Optimization-using-a-ZPL-Macro-the-ZPLM-operand)、[宏优化返回数组](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Optimizing_with_ZPL_Macros.html)、[数值函数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Numeric_Functions.html)、[外部 API 操作数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Optimizing_with_programs_written_using_ZOS_API.html)。源码语法和本地生命周期验证不等于完整语言或商业执行认证。
