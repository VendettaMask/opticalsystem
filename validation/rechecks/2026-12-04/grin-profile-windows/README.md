# GRIN Profile 原保存窗口接通 — 2026-12-04

**正式交付完成：98 项通过，0 失败／跳过；18 项读取检查通过。** 正常 Release 通过统一 Prepare／Verify／Start，产品与测试 Core／Application／App 及工作区资源 SHA256 一致。完整回执见 [build-summary.json](build-summary.json)，正式结果见 [grin-profile-delivery.trx](grin-profile-delivery.trx)。

## 实现与来源

共享 Core 的 `GrinProfileAnalysis` 使用入口局部毫米坐标及原波长编号查询真实材料的折射率，解析分布复用材料 API，网格分布复用既有 GGD 位置查询。没有追迹、材料、优化及格式版本改动。统一分析提供曲线、完整 XYZ/n 表、文本、PNG／报告、真实采样进度与取消。

[source-settings.json](source-settings.json) 记录原文件及侧车哈希、类型 473／版本 2000、8 个稳定 GUID、原设置及原报告中的具名固定坐标。源记录确认固定坐标按 X→Y/Z、Y→Z/X、Z→X/Y 保存，Grid GRIN 的 Y 截面实际为 X=.25、Z=0。资源变更反向恢复检查保留全部其他 JSON 数据；总计 95 个示例、464 个窗口、345 个原 GUID 不变。

原生没有保存采样点数，201 是本软件可编辑默认。最小／最大折射率为零时分别自动取纵轴边界；固定轴上不定义或不为有限正数时明确不可用。原数据和全局数值显示精度保持，部分纯径向互连材料的轴向截面真实为常数，不能为获得曲线而增加轴向变化。

定义参考：[官方 GRIN Profile 文档](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Grin_Profile.html)。既有独立 GGD 数值参考继续使用 `Fixtures/grid-gradient-phase-native-v1.json` 的 13 条完整曲线（1,313 点），没有重新调用外部软件或生成逐点拟合公式。

## 已完成检查

- [grin-material-regression.trx](grin-material-regression.trx)：63 项通过，覆盖新分析、解析多项式、X/Y/Z 及固定坐标、完整表、实际毫米单位、色散、自动／显式范围、无定义域与无 GRIN 拒绝、取消／实际采样进度、既有网格材料和运输回归、独立直接折射率曲线。
- 参数读取器 18 项通过，包含循环固定坐标、毫米转换、独立表面／波长／结构、自动纵轴、未知版本／字段／尾部／非法范围拒绝。
- `preliminary-pictures/` 是初步 8 窗 × 两外观 × 宽／窄／导出的 48 张图。已经目视检查代表曲线与水平轴向截面；新嵌入式译文尚未编入默认 App，**这些初图不算最终英文标签验收**。
- 首轮 `grin-core-initial.trx` 的测试夹具缺少视场，修正后新分析 8 项全通过（`grin-core-fixed.trx`）。原例首轮误要求所有 Z 截面非常数，实际材料为纯径向分布；该测试假设已纠正，保留早期失败，不改变材料或计算以迎合测试。

## 默认输出交付

原默认 App（进程 14272）占用输出时，遵循 `scripts/local-desktop.ps1` 的显式 guard 等待用户保存并关闭；没有终止用户程序，也没有创建替代产品输出。此前预检使用正常测试输出中的新 Core／Application 与更新后的工作区资源，预检记录不充当当时已更新默认 App 的证据。

用户确认关闭后已完成：统一 `Prepare` 编译包含内嵌译文的正常 Release，零警告／错误；正式运行新分析、8 窗口、材料／运输、内嵌译文目录及相邻表面防遗漏检查，共 98 项通过。`pictures/` 的 48 张正式图覆盖实际浅色中文／深色英文、宽／窄窗口及 PNG，实际中英日标签另行验证；目视检查 Grid GRIN 的方向与固定坐标、径向曲线、常数轴向截面和完整导出。产品／测试三程序集与工作区资源 SHA256 相同，`Verify` 和 `Start` 均完成。不执行全产品精度矩阵，不改变历史参考的阈值或验收结论。
