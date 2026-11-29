# 全部非序列对象的属性分组与可见范围

本轮延续光源属性整理，覆盖任务开始时的 19 类对象；并行导入开发随后新增圆锥曲面和锥壳，最终范围扩展为当前全部 21 类非序列对象，以及多选公共属性。保持产品字体、主题资源、原生编辑器和原有物理参数读写。

## 实现

- 几何体与标准透镜分开显示几何参数、材料与交互；探测器分为尺寸、像素采样及探测设置。
- 网格原文件信息单独展开，完整顺序光学组件的各面处方按原始身份和顺序分别展开，坐标参考保留真实作用说明。
- 表面散射、BSDF 文件、光谱／校准、Cornell／Speos 导入选项、材料轴独立分组；导入和清除按钮位于内容列内。
- 下拉选项、复选框、长按钮、说明和参考对象文字按可用宽度换行。材料名称、文件名、参数值和导入协议保留原数据。
- 径向源采样文字可换行查看；多选属性统一标签／输入列，位置与材料分别分组，混合值及只应用修改字段的语义保持。

布局方法集中在 `NonSequentialObjectEditorPanel.Inspector.cs`，其余修改位于原对象编辑器的构建与分组入口。属性任务未修改 Core 光学计算，保留了并行导入开发的 Core 和对象契约改动。

## 验证范围

`NonSequentialObjectInspectorCoverageTests` 通过真实服务创建普通对象、执行顺序组件转换、导入 STL 网格，断言当前对象枚举全部被覆盖。七组界面条件包含 Light／Dark／Isekai／Lumen／Pixel、中文／英文／日文、240–360 DIP 属性栏、13–18 DIP 字号、100%–200% 离屏合成，以及属性区移到底部的短窗口。最初为 19 × 7，共 133 组观察；中途扩展至 20 × 7，协调停止写入后的最终范围为 21 × 7，共 147 组。该观察数与独立测试数分别记录。

检查内容包括所有命名编辑器／按钮边界、滚动条避让、最后参数可见、固定应用区、分组可达、查看期间场景身份与修订不变。非光源对象另验证公共坐标修改保留类型参数、整次撤销及无效输入保留；复用原有光源、多选、场景工作区与散射导入／相机链路检查。

首轮失败包括：测试默认空镜头无法转换组件，以及旧测试未展开新分组即按视觉树查找控件。固定转换输入为明确的 Cooke 镜头，测试按实际操作展开参数；原物理、导入协议及数值断言保留。第二轮 27 项通过、3 项 Speos 窗口检查停在既有相机折叠区查找；按已有相机测试的逻辑树／展开祖先方法同步后复验。两轮失败记录保留为 `all-properties-first.trx` 和 `all-properties-second.trx`。

正常构建、最终测试、源文件和程序集身份，以及各主题／对象截图均保存在本目录。离屏排版验证不代表原生多屏 DPI 或新的光学数值认证。

## 最终结果

- 用户授权协调后，另一对话完成本轮并保持空闲；没有遗留其启动的后台进程，见 [coordination.json](coordination.json)。本轮未触发它继续开发。
- [统一正常 Release 构建](coordinated-normal-build.log)：18:46（北京时间）通过，零警告／错误，构建时核验 95 份示例／464 个窗口。
- [统一正常输出测试](coordinated-properties.trx)：68 项全部通过，0 失败／跳过；[完整命令输出](coordinated-properties.log)。范围包含属性面板、场景工作区、BSDF／相机链路、布局光线预览、导入源文档编辑／重开／资源，以及全部示例的独立窗口恢复。七份 `*-coverage.json` 各记录 21 类对象，共 147 组界面观察。此前 20 类的 30 项结果保留在 `final-normal-properties.trx`，不与本轮重复累计。
- [PowerShell 原入口](coordinated-verify.json)和 [CMD 原入口](coordinated-cmd-check.log)均验证通过；两者对应同一成功构建，核验 95 份示例／464 个窗口，未启动界面。另有 [8 项回执守卫检查](coordinated-receipt-guards.log)全部通过，正确拒绝 7 类无效状态。没有修改或绕过守卫。
- [最新词库检查](coordinated-localization.log)为 4715 条翻译、4197 处提取，0 缺失／错误。[源文件快照](coordinated-source-hashes.json)在本轮回归期间保持不变；[程序集身份](coordinated-tested-binaries.json)确认测试 App 与正常 App 的 SHA256 一致。最终成功回执冻结于 [normal-build-receipt.json](normal-build-receipt.json)，无待构建标记。
- [临时运行包移除记录](temporary-output-removed.json)：移除本轮独立输出，保留源码、正常输出、截图、结果及失败记录。没有关闭或重启用户程序。

已复核的实际画面：[透镜](Light-zh-CN-320-13-StandardLens-default.png) · [探测器](Light-zh-CN-320-13-DetectorRectangle-default.png) · [网格](Light-zh-CN-320-13-Mesh-default.png) · [组件](Light-zh-CN-320-13-OpticalAssembly-default.png) · [散射选项底部](Light-zh-CN-320-13-PlaneRectangle-expanded-bottom.png) · [窄栏大字号日文](Light-ja-JP-240-18-DetectorRectangle-default.png)。汇总见 [summary.json](summary.json)。

## 并行写入记录

首份正常输出在验证后被另一轮构建更新，增加了 3 份位图并更新程序集，差异记录在 `post-test-output-change.json`。随后一轮构建碰到导入代码尚未写完的 `ReadPolygonAperture` 调用，保留失败日志 `combined-normal-build.log`；对应帮助方法完成后，正常构建及当时 20 类检查通过。之后源码再次被并行任务更新，入口报 `Source differs from the successful build`。用户随后授权协调，另一对话结束当前工作并停止后续写入，最终统一构建、68 项回归、21 类布局记录及两条原入口检查均通过。历史失败与当时成功回执保留，不覆盖为新的验收记录。
