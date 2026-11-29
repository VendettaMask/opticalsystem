# 非序列对象属性排版

用户截图中的光源属性存在下拉框宽度不一、长标签折行、偏振／角度参数堆叠以及底部操作区与内容边界不清的问题。沿用产品主题、原生控件和字体角色，调整对象编辑器的属性区域；不改变光学计算或参数语义。

## 修改范围

- 身份及参考关系使用统一的标签／输入列，下拉框填满输入列。
- 位置与倾斜以 X／Y／Z 为行，位置 mm、倾斜 ° 为列，保留数值字体。
- 光源常用参数、光源几何、角度分布、偏振与相干分别分组。后两组默认折叠；当前面板记住展开状态，应用、撤销和显示设置刷新后保留。
- 波长编号 0 的光谱权重抽样含义单独显示，长标签／标题自然换行。底部“应用”使用简短标签，并保留完整提示和无障碍名称。
- 滚动条预留实际宽度，内容裁剪在独立视口中，不能覆盖输入框右边缘或穿过固定应用区。

实现位于 `NonSequentialObjectEditorPanel.cs` 与 `.Workspace.cs`，词条使用中央本地化词库；无新增依赖、私有字体或计算路径。

## 定向验证

新增 `NonSequentialInspectorLayoutTests`：五主题、三语、240／280／320／360 DIP 属性区、13／15／18 DIP 字号，按 100%／150%／175%／200% 合成离屏 PNG。检查真实编辑器范围、滚动条避让、完整滚动到最后参数、固定应用区、原始场景身份、光谱／偏振保留、整次应用／撤销、无效草稿及语言切换。另选择既有非序列工作区、布局光线和组织／批量编辑检查。

首轮 7 项通过后，目检发现亮主题滚动条覆盖右边缘，以及大字号日文标题／按钮截断。增加对真实滚动条边界的检查，修正占位、标题换行和按钮文案。中间的 `viewport-check.trx` 六项失败来自诊断 JSON 直接写入无限裁剪边界，修正诊断格式后 `viewport-diagnostic.trx` 六项通过；该中间诊断不计入最终产品验证结果。

最终独立输出的 [24 项定向检查通过](inspector-final.trx)。程序自然退出后，补上窄栏类型名称换行，通过 `D:/Projects/Build-OpticalSystemDesign.ps1` 完成正常 Release 构建，零警告／错误；[正常输出复验 24 项全部通过](normal-inspector.trx)，无跳过。[构建日志](normal-release-build.log) · [正常测试日志](normal-inspector.log)

`Start-OpticalSystemDesign.ps1 -VerifyOnly` 与 Windows PowerShell 5.1 的 `Run-OpticalSystemDesign.cmd --check` 均核对到同一正常输出、95 份示例及 464 个窗口，未启动界面。[正常入口](normal-verify.json) · [CMD 入口](cmd-check.log) · [冻结成功回执](normal-build-receipt.json)

已目检[中文默认属性](Light-zh-CN-320-13-default.png)、[滚动到底部](Light-zh-CN-320-13-scrolled.png)、[240 DIP 大字号日文](Light-ja-JP-240-18-default.png)及其他主题画面。标题、类型与长标签换行，编辑器边框完整，最后参数保持在应用区上方。源码与最终程序集身份分别记录于 `source-hashes.json`、`tested-binaries.json`，中央词库检查为 4675 条翻译、4162 处提取，0 缺失／错误。独立临时运行包已删除，移除记录在 `temporary-output-removed.json`。

离屏结果不代表原生多屏 DPI 验收，也不是新的光学数值对照。用户程序未被本轮关闭或重启，未发布或安装其他版本。
