# 多重结构的视场、波长与系统操作数

2026-11-27。第一批接通五类已有真实系统模型的数值行，扩展原有表面行，不另设计算引擎。

| 代码 | 目标编号 | 数值及单位 |
| --- | --- | --- |
| XFIE | 从 1 开始的视场号 | X 坐标；角度视场为 °，物高／像高为内部 mm |
| YFIE | 从 1 开始的视场号 | Y 坐标，单位同上 |
| FLWT | 从 1 开始的视场号 | 非负视场权重 |
| WAVE | 从 1 开始的波长号 | µm；当前模型下限为 0.001 µm，不把非法输入悄悄夹到下限 |
| WLWT | 从 1 开始的波长号 | 非负波长权重 |

名称及目标类别按 [Ansys 多重结构操作数定义](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Multi_Configuration_Operands.html)核对；ZMX 波长单位及非毫米视场转换沿用正式导入器。定义核对和本地验证不等于新增原生数值认证。

## 2026-11-30 系统行扩展

新增 14 类行：FVDX／FVDY／FVCX／FVCY 的视场渐晕值，PRWV 主波长号、STPS 光阑面号、FLTP 视场类型、AFOC 无焦像空间、TELE 物方远心、APDT／APDF 变迹类型／因子、SATP 系统孔径类型、SDRW 隐藏表面和 SRTS 跳过光线绘图节点。定义按 [Ansys 多重结构操作数表](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Multi_Configuration_Operands.html)核对。

渐晕行使用一基视场号，光瞳发射和正式多结构优化读取相同模型。全局行的目标列为 0，界面显示“—”；PRWV、STPS 的值分别为一基波长号和实际表面号。离散值采用固定值或合法仿射拾取，连续优化变量明确拒绝；渐晕和 APDF 可设为联合变量。普通系统编辑同步拾取并保护受控单元格，非法变更回滚。

SDRW／SRTS 使用真实表面号，允许物面 0，插入表面后引用随表面身份移动；被引用的表面不能直接删除。这两项只改变绘图，保留真实追迹的逐面位置、方向、功率和渐晕结果。普通表面属性页、独立绘图设置及系统设置均保护对应拾取目标，远心切换引起的孔径类型变更也使用同一检查。

APDT／APDF 使用现有 Zemax 光瞳变迹模型。SATP 可选择全部六种[系统孔径类型](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Aperture_Type.html)。APER 保留只读摘要，浮动孔径读取实际光阑半口径。导入按每个结构的视场类型转换长度单位，渐晕、变迹和状态值不作长度缩放。

SATP 4 对应 ZMX 的 `FNUM value 1`。系统选项中的“近轴工作 F 数”使用指定共轭处的[近轴边缘光线斜率与像方折射率](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Paraxial_Working_F.html)。改变物距、光阑位置、材料或光焦度时会重新计算入瞳直径。SATP 1 对应 `FNUM value 0`，使用无限共轭像方 F 数。两者均无量纲。倾斜的非共轴光瞳尚未实现近轴多方向平均，遇到该组合会明确拒绝求值。

含近轴工作 F 数的配置要求 STAROPT 载荷 v67 与该配置的顺序快照 schema 17。其他新增系统行仍按需使用 v38。仅含原五类系统行时继续使用 v32。SATP 属于多配置操作数，评价函数的可执行目录单独统计。

## 已接通的链路

- ZMX 固定值及变量行保留原有顺序，FLWT 也写入每个结构的实际视场权重。非法数值、缺失编号明确拒绝。
- 桌面可新增、编辑、重排和删除上述行。编号列用 `F1` 或 `λ1` 区分视场和波长，编辑区显示实际单位。APER 继续保留系统孔径只读摘要。
- 各结构的系统行独立，不使用表面参数的隐式基准链接。显式仿射拾取与表面行共用依赖图，比例／偏移以编辑器单位计算；支持混合行依赖、原子失败回滚、变量／拾取互斥。
- 正式 DLS 和独立评价副本消费相同类型绑定，可联合优化多个结构；MCOV／MCOG／MCOL 读取同一实际行值。候选和主工程隔离，提交可整体撤销／重做。
- 系统选项中的普通视场／波长编辑同步拾取，拒绝直接改写拾取目标。删除会使已有行改变编号时明确拒绝；先移除相关多配置行再删除，不把引用静默移到另一项。
- 插入／删除光学表面不改变视场及波长编号；工程克隆、增加结构和保存重开保留类型、变量及拾取。
- 更新实际波长会使共享光学计算及缓存失效。完整镜头缩放时，长度型视场按长度缩放；波长、角度和权重不随机械缩放改变。

## 保存及验证边界

带五类系统行的工程按需使用 STAROPT 载荷 v32，容器仍为 2、顺序快照仍为 11。沿用 `Kind`／`SurfaceNumber` 绑定字段，后者在这些类型中解释为一基目标编号，不是表面号。值保存在各结构的真实视场／波长快照里；不重复存一份表格数值。旧版本夹带新行类型会拒绝，其他工程继续按自身功能选择较低版本。

本地变量的初始搜索范围沿用产品的局部范围策略：视场坐标至少覆盖初值 ±10，波长／权重至少覆盖初值附近 1；波长及权重有物理下限。这是优化搜索范围，不是外部软件默认值或数值容差。

ZMX 中尚未核实的求解代码仍保留原诊断，不自动当作仿射拾取执行。TEMP／PRES 的完整热光学链路仍需验证。后续见[接通计划](OPERAND_COMPATIBILITY_PLAN.md)。[近轴工作 F 数控制记录](../validation/rechecks/2026-12-12/accuracy/optimization/README.md)与[当前状态](CURRENT_STATUS.md)分别列出专项结果和整体验证范围。
