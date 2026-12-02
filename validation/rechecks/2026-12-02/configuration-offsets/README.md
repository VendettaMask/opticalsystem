# 每窗口结构选择、显示偏移与恢复

用户确认按三维窗口自身的结构选择与 X/Y/Z 偏移控制叠加或错开，取代本日早一阶段的统一默认分行。分行左对齐仍可显式选择。相位修正保持原合同，本轮不改变其他分析。

## 原件与窗口参数

从用户现有 `Samples/Sequential` 的原始 ZDA 读取版本 2000、窗口类型 303 的记录。95 份 ZDA 的 SHA-256 全部匹配当前工作区的源身份；其中 41 个三维窗口恢复自己的设置。`native-settings.json` 保留窗口稳定 ID、原件 SHA-256、结构选择和偏移，未改写原件，也未增加产品对本机目录的运行依赖。

- Scanning mirror：All，X/Y/Z 为 0/0/0，镜头单位 mm。
- Mirror zoom：All，X/Y/Z 为 0/25/0，镜头单位 cm；绘制层换算成 Y=250 mm。
- Birefringent cube 的三个三维窗口分别为结构 1、结构 2、All；不再遗漏独立选择。
- Beam splitter：All，Y=50 mm；其余值按原记录逐窗口保存。

读取工具扩展了原有 `layout_3d_settings`：偏移位于 112/120/128 字节的 double，选择从 1356 字节起按 ushort 的 All、Current、单结构标志解析。无法表达的多选组合或无效标志明确拒绝，不替换成 All/Current。保留原先支持域，不声称任意版本 ZDA 的完整导入。独立控制验证 All/Current/单项、负偏移、无效数和不支持组合。

官方三维说明将这些值定义为镜头单位下的结构间绘图偏移，并说明零偏移使用共同全局参考：[3D Viewer](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/3D_Viewer.html)。本轮实际值来自原文件字段；未从截图或镜头名称推断，没有新的原生数值捕获。

## 实现与验证边界

“按结构偏移”为新窗口默认。共同坐标上按 `(结构号−1)×偏移` 添加显示位移，再使用一个相机投影及包含全部位移后几何／完整光路的拟合比例。源 SceneDto、原面／光线对象、有向线段和文档版本保持；不把位移写入处方或追迹。输入单位跟随镜头，保存单位身份，换算在共享单位合同下执行。单结构和手动分行时禁用偏移输入并保留数值；二维、实体模型及非序列模式不应用此顺序布局偏移。

每窗口参数写入原工作区会话，按稳定窗口 ID 与所属文件恢复。版本标记避免旧的遗漏字段覆盖新原件参数；示例仍保留各自原有窗口集与停靠树，不自动混入上个文件的额外页面。参数变更时冻结所属路径和快照，快速切换前写入原文件的会话，失败／取消保留待保存快照。布局槽成功恢复后以新状态替换待保存快照。

实际五主题、中英日代表界面、1000×850／500×700 窗口及 PNG 位于 `screens/`；`manual-rows/` 是手动分行选项，`existing/` 与 `geometry/` 覆盖原选择、相机、机械边缘和实体模型回归。异世界保持既定英文、字体与装饰透明角。离屏画面不替代原生 DPI 或全量光学精度认证。

## 执行记录

`offsets-initial.trx` 50/55 通过，五个失败来自新测试对未附着窗口的可视树访问和异世界透明角误用普通图框全不透明断言。实际窗口附着后检查、保留主题透明合同，未调整光学公式或图框设计。`offsets-focused.trx` 六个新增窗口用例通过。显式“当前”入口补齐前的 `offsets-final.trx` 98/98 通过；最新结果以 `offsets-current-final.trx` 和 `verification.json` 为准，重复用例不累计。

最终 `offsets-current-final.trx` **98/98 通过，0 失败／跳过**；含显式 Current 返回跟随、负 X/Y/Z 位移、cm/mm 与 inch/mm 换算、独立窗口及布局槽、快速文件切换、95 个示例的窗口集和共享三维绘制。`reader-tests.log` 的四项读取控制通过；`localization-check.log` 为 5114 条词条、4388 个出现位置，零缺失／错误。`source-integrity.json` 确认原件最终仍为 95/95 匹配。

正常 Release 沿用原目录、95 个示例与 464 个窗口，构建及最终只读复核见 `release-prepare-current.log`、`release-verify.json`。程序集身份与本次源文件哈希见 `verification.json`。未运行完整精度矩阵，未改动用户运行中的程序。
