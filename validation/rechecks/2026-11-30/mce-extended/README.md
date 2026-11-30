# 多重结构系统与显示行扩展

2026-11-30。在项目默认 Release 输出内验证，未启动或控制用户的程序，未运行完整光学精度矩阵。此记录验证本地功能与物理模型连接，不构成新增商业软件数值认证。

## 实现范围

| 行 | 真实绑定 | 优化及拾取 |
| --- | --- | --- |
| FVDX／FVDY／FVCX／FVCY | 一基视场号，光瞳偏心／压缩 | 连续变量、合法仿射拾取 |
| PRWV／STPS | 全局目标 0，值为主波长号／光阑面号 | 固定值、合法整数拾取 |
| FLTP／AFOC／TELE | 全局视场类型／无焦／远心状态 | 固定值、合法整数拾取 |
| APDT／APDF | 实际系统光瞳变迹类型／因子 | 类型离散，因子可作连续变量 |
| SATP | 全局系统孔径类型 0／1／2／3／5 | 固定值、合法整数拾取 |
| SDRW／SRTS | 真实表面号，包含物面 0 | 固定值、合法布尔拾取；只影响绘图 |

参数定义依据 [Ansys 多重结构操作数表](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Multi_Configuration_Operands.html)。APER 保持只读摘要。离散行不冒充连续 DLS 变量；导入的离散变量求解保留固定状态并给出诊断。未核实的源文件拾取列不自动作为本地仿射拾取执行。

实现入口：[真实绑定](../../../../src/OpticalSystemDesign.Core/Multiconfig/MultiConfigurationOperand.cs)、[源文件导入](../../../../src/OpticalSystemDesign.Core/FileIO/ZemaxZmxReader.cs)、[桌面编辑](../../../../src/OpticalSystemDesign.App/Panels/MultiConfigurationPanel.Operands.cs)、[普通编辑保护](../../../../src/OpticalSystemDesign.Application/Runtime/WorkbenchRuntime.Prescription.cs)、[原生格式门槛](../../../../src/OpticalSystemDesign.Core/Serialization/StarOptProjectStore.cs)。

## 定向验证

- [最终回归](extended-final-and-regressions.trx)：218 项全部通过，0 失败、0 跳过。包含新增系统行、旧表面行、拾取、颜色、光瞳发射、渐晕、变迹导入和变迹编辑。
- [系统行、变量及绘图回归](extended-system-rows.trx)：128 项全部通过。其中 33 项系统操作数、35 项变量和 9 项表面绘图共 77 项与最终回归不重复。其余重复项以最终结果为准；原一组扩展编辑测试已扩为五主题参数化用例，不重复累加。
- [新增核心及应用检查](../../../../tests/OpticalSystemDesign.Tests/MultiConfigurationExtendedSystemTests.cs)：验证非法目标／枚举／单位、真实瞳发射位置、变迹强度、浮动孔径、显示前后完整逐面追迹相等、表面插入身份、全部 14 类行逐项撤销重做／保存重开、变量和拾取保存及伪造旧版本拒绝。
- [正式联合优化](../../../../tests/OpticalSystemDesign.Tests/MultiConfigurationSystemOperandTests.cs)：四种渐晕和 APDF 使用实际多结构 DLS 路径，评价副本与工程隔离，提交可撤销。
- [修复前的失败控制](ordinary-edit-before.trx)：三种表面属性写入和一种远心引起的孔径切换均可绕过拾取保护，4 项失败。补齐保护后，这 4 项均进入最终通过结果；拒绝编辑保持原状态与修订号。
- [编辑器五主题／三语检查](../../../../tests/OpticalSystemDesign.Tests/MultiConfigurationSystemPanelTests.cs)：实际控件完成新增、目标编号、数值输入和变量可用状态；显示行使用物面 0，全局行显示“—”。见 [Light](images/extended-operands-Light-zh-CN-1080.png)、[Dark](images/extended-operands-Dark-en-US-680.png)、[Pixel](images/extended-operands-Pixel-ja-JP-1080.png)、[Lumen](images/extended-operands-Lumen-en-US-1080.png)、[Isekai](images/extended-operands-Isekai-en-US-680.png)。

[正常构建及回执](prepare.log)零警告、零错误；[原 CMD 入口只读校验](launcher-check.log)通过，核对 95 个示例、464 个窗口记录，没有另建程序输出目录。本地化检查为 4758 条译文、4245 处界面文本，0 缺失、0 错误；补全了同一工作区已有源文本的缺失译文。[验证身份](verification.json)保存本轮产物和实现文件哈希。

## 仍开放的范围

SATP 4 需要独立的工作 F 数孔径模型，FLTP 4 和 TEMP／PRES 的完整物理链路仍未接通。MFE 目录保持 341 项受限执行和 42 项保留，不把本次 14 类 MCE 行计入。扩展光源／参考图分析所需的保存上下文、高斯斜光束、鬼像、光纤、POP 及外部执行接口继续按[分批计划](../../../../docs/OPERAND_COMPATIBILITY_PLAN.md)推进；当前记录不宣称全部操作数兼容完成。
