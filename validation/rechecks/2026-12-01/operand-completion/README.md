# 五项评价路径和扩展语言：功能验证

2026-12-01。用户选择 UDOC 使用本软件 API 重新编译外部程序；原厂 API EXE 二进制互换不在本实现范围。所有验证在默认 Release 和离屏环境完成，没有控制用户窗口。

## 当前结果

最终 [merit-extensions-final.trx](merit-extensions-final.trx) 为 **318 个不同检查，318 通过，0 失败，0 跳过**，不是累计多次执行数。覆盖新计算、正式优化、外部真实进程、版本门槛、导入保护、保存及相关原有 Core 路径；不代表全仓库测试或商业精度矩阵通过。

目录实际计数为 376／383 项受限执行、7 项保留。OGSS/SPHD 仍缺公开定义，另五项为 Unused。完整 ZPL、Shack 分带定义、偏振/CFG 光纤、曲面/体全息及 HLGV 等未实现范围仍明确拒绝，见[当前功能边界](../../../../docs/MERIT_EXTENSIONS_2026-12-01.md)。

| 验证范围 | 直接证据 |
|---|---|
| UDOC 实际客户端、双向 Core 查询、隔离改值、高槽、冻结绑定、DLS、失败/退出/取消/超时/并行会话 | UserOperandProcessTests，包含真实编译示例 EXE，而非进程 mock |
| FICL 相干复振幅、解析截断高斯、相位失焦、NA 失配、实际截光、快速/Huygens 及真实像距 DLS | SingleModeFiberCouplingTests |
| Gradient 5 内部斜率反号、驻点、四次分布、单位、实际系数 DLS | GradientIndexMonotonicityTests |
| 记录光路解析光程/梯度、实际回放方向、CMFV 行/RMS、冻结替换、保存和桌面撤销 | ConstructionHologramTests |
| Welford OSC′ 公开处方的符号与标度、像面和单位不变、失败定义保护 | SineConditionOffenseTests |
| 数组/字符串、跳转/子程序、预算、PRINT/FORMAT、真实 RAYTRACE、独立写镜头、拾取、注释/逻辑非和预览 | ZplLanguageTests、ZplMeritProgramTests、ZplMeritOperandTests、ZplOpticalCommandTests |
| 旧/新 schema、坏宏数据拒绝、五种原行重开不解除只读、STAROPT 48 降版本拒绝 | ExtendedMeritPersistenceTests 及原有快照/工程回归 |
| UDOC/构建光路/宏编辑：五主题、三语言、420/820 DIP，正常字号、路径换行、可达操作 | UserOperandProgramsWindowTests、ConstructionHologramWindowTests、ZplMacroWindowTests |

## 默认产物

[Prepare 日志](default-release-prepare.log)、[Verify](default-release-verify.json) 和[原构建回执](default-build-receipt.json)均为本仓库正常 `src/OpticalSystemDesign.App/bin/Release/net10.0`，不使用替代产品目录。构建零编译警告/错误，保留 **95 个示例、464 份窗口配置**。这两个数量验证资源完整性，不代表重新执行了 95 示例光学精度矩阵。

[最终身份核对](final-output-identity.json)：App、Application、Core、Modules、四个实验室相关库共 **10 个产品/测试程序集逐字节相同**；真实外部示例携带的 Core 也与产品相同。源输入指纹为 `5732728735685e57f4676cab5c2ab88cb04e74cec85a2e2d35dbdec431d0a0d7`。构建自当前工作区，版本字符串保留既有提交身份，实际源码身份以回执中的完整输入清单为准。

[锁定恢复](locked-restore.log)完成整个解决方案；[本地词库检查](localization-check.log)为 4994 条翻译、4336 处 UI 文本、0 缺失、0 错误。没有新的外部依赖或 Python 产品计算。

## 画面

实际使用可用记录平面，核对宽窄布局和源文本身份。三语五主题由测试循环验证，以下保存普通主题英文画面；它们属于 Skia 离屏图证，不是前台人工操作验收。

- [全息构建 420 DIP](screens/hologram-construction-420.png)、[820 DIP](screens/hologram-construction-820.png)：标签和级次输入成组换行；未绑定提示随语言变化，用户镜头名保留。
- [UDOC 420 DIP](screens/udoc-programs-420.png)、[820 DIP](screens/udoc-programs-820.png)：本机编号、路径和绑定状态，路径正常换行。

## 失败和修复记录

原失败文件保留，不把后续通过覆盖成从未失败：

- `native-udoc-initial.trx`：DLS 测试未给全本地参数槽；修正完整行后真实进程优化通过。
- `extended-merit-persistence.trx`：测试 JSON 序列化器未允许快照中的命名无穷值；改用正式协议选项。
- `native-udoc-ui.trx`：错误地要求异世界主题跟随中文；该主题按既有产品规则固定英文，修正断言。
- `ficl-initial.trx`：矩形网格的圆周边界误差，以及 LINQ 将可选第二参数绑定为索引的测试问题。Core 改用共享 N² 圆形求积；修正选择器后解析和实际复场回归通过。
- `oscd-zpl-commands.trx`：一条表格负气隙处方未能物理传播；明确作为失败域控制，使用同表可物理传播处方检查数值。
- `merit-extensions-before-lptd-expectation.trx`：早期测试仍要求 LPTD 的 OCOD 编译失败；接通后改为 OGSS 保留项，并增加真实 LPTD 宏查询。
- `merit-extensions-before-import-guard.trx`：发现 OSCD 原导入行重开会错误解除只读。五项统一保留未验证原行，增加全部五项的往返保护。
- `merit-extensions-before-ui-fixture.trx`：离屏处方使用默认曲面，未实际建立可用平面；明确设平面后再检查窗口。
- `merit-extensions-before-unbound-translation.trx`：未绑定提示被误当用户数据保留。拆分固定提示和用户镜头名控件，修复真实语言切换问题。
- `test-build-before-pickup-fixture-fix.log`：测试使用了不存在的拾取方法名；改为正式 LinkRadius。
- `test-output-lock-29216.log`：其他聊天的后台验证占用默认测试 DLL。等待进程自然完成后重建，没有关闭用户或其他任务进程；锁定尝试不计为测试结果。

`merit-extensions-before-malformed-macro-guard.trx`、`merit-extensions-before-command-not-fix.trx` 是补充边界检查前已通过的检查点，不另计入最终 318 项。新增保护覆盖旧/新 schema 的坏宏表，以及 PRINT/单行 IF 首表达式的逻辑非不被误吞为注释。

## 物理/协议来源

CMFV、FICL、GRIN 约束、ZPL 和外部返回生命周期的来源链接保留在[功能说明](../../../../docs/MERIT_EXTENSIONS_2026-12-01.md)、[宏说明](../../../../docs/ZPL_MERIT_MACROS.md)和[SDK 说明](../../../../docs/USER_OPERAND_API.md)。OSCD 的独立处方取公开 MIL-HDBK-141 表 11.9，受打印曲率与折射率位数限制；下载摘要见[source-research.json](source-research.json)，研究 PDF/临时渲染放在忽略的 tmp 中，不作为发布附件。

没有新增商业环境捕获、原生像素认证或完整 95 示例精度矩阵。原历史失败和原认证口径保留。
