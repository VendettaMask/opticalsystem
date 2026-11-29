# 其他右键菜单与子菜单三语复查

日期：2026-11-28。

按用户要求，检查 App 与四个内置实验室的菜单创建、ContextRequested/右键处理，以及当前 Avalonia/Dock 依赖提供的原生菜单。先在真实控件上复现，再补齐译文和语言绑定；没有修改光学算法、用户数据或菜单操作身份。

## 发现与修复

[修复前 TRX](before.trx) 的 7 个用例全部复现失败：原生文本菜单保留 Cut/Copy/Paste，滚动条保留英文且可能把 Page Down 误配为“第Down页”，帮助 PDF 菜单切换英文时出现“Export 当前章节”，镀膜编辑器的 Delete 在中文往返后未恢复。

- `UiLocalization.ContextMenuResources.cs` 为原生文本编辑和滚动条覆盖 16 个动态文字资源，新增 14 条三语词条。覆盖普通/横向文本菜单、可选文本的复制、横/纵滚动条；沿用原生命令。
- `BindMenuItem` 保存固定标签的原始来源，并通过共享语言信号更新，避免依赖有歧义的英文反向匹配。镜头表、镀膜编辑器及其示例/设计/优化/窗口/线宽/结果菜单、共享曲线线宽、主窗口普通命令和示例类别均使用该边界。未加载、已关闭的菜单项也更新。
- 帮助 PDF 的三个导出选项直接绑定其已有三语文本；图纸比例菜单订阅共享语言，保留实际比例选择。
- 提取器识别 `UiLocalization.BindMenuItem` 的标签参数，仅匹配这个共享接口，不把其他对象的同名方法参数当作界面文字。

## 检查范围

| 菜单族 | 实测范围 |
| --- | --- |
| 文本编辑与可选文字 | 普通、横向、仅复制三类原生菜单；中英日往返、重开和异世界英文锁定；保留用户文字及选择 |
| 滚动条 | 横、纵原生菜单的全部 13 条文字资源；保留滚动值 |
| 镜头表右键 | 下插入、上插入、删除的三语往返；原有右键目标、端点保护、旧修订拒绝等功能回归 |
| 镀膜表格与下拉菜单 | 17 个编辑命令、至少五类实际下拉菜单；在英文创建后切回中/日文，包含关闭时更新、原始 Tag、结果 CSV/TSV/复制全部；不执行编辑 |
| 帮助导出 | 三个选项分别在中/英/日文创建，保持打开时逐语切换；保留禁用条件 |
| 绘图线宽与比例 | 全部线宽/比例选项，中英日往返；保持单选与适应状态 |
| 嵌套示例菜单 | 枚举全部序列示例类别及叶子，在各语言实际展开；沿用目录译文和示例原身份，不触发打开命令 |
| Dock 文档与工具菜单 | 重跑上一轮的两项原生菜单/子菜单回归，含后建文档与主题往返 |

静态检查覆盖所有 App 的 ContextMenu、ContextFlyout、MenuFlyout、MenuItem 创建点，以及四个实验室；其他编辑器的内嵌文本框和滚动条共用上述原生资源。语言选择菜单继续显示语言原名，CSV/TSV、材料/文件标识和用户数据遵循原有保留规则。没有枚举所有计算结果或重跑数值精度矩阵。

## 验证结果

- 词库同步和检查：4386 条译文、3955 处提取、0 缺失、0 错误。
- [首轮修复后 TRX](context-menus-final.trx)：默认 Release 输出正常构建后 33/33 通过，包含本轮 8 项、Dock 2 项、镜头右键 5 项和共享语言/词库 18 项。
- [扩展菜单 TRX](extended-menus.trx)：2/2 通过，新增绘图/嵌套示例检查，并扩展重跑镀膜菜单；与前轮去重后共 **34 个不同用例，最终全部通过**，见[去重结果](latest-results.json)。
- 扩展测试使用默认测试输出目录重新编译，`dotnet build ... --no-dependencies` 为 0 警告、0 错误，再使用 `dotnet test ... --no-build` 运行。该阶段菜单产品源码未再变化，复用已成功构建的产品程序集。

完整构建过程中曾遇到共享 Core 的 `TraceGeometricImageSample` 定义暂缺；该定义随后已存在。接着默认目录完整重建受运行中的 Optical System Design 文件占用影响，失败原文保留在 [锁定日志](final-build-lock.log)。最终单节点重建仍因相同占用失败，见 [重建日志](rebuild-single-node.log)，**当前工作区最新完整重建未完成**。没有终止占用进程或把独立测试编译当作完整重建通过。

菜单验证期间的程序集身份见[验证运行时](verified-runtime.json)，结束时相关源文件与默认输出身份见[最终身份](final-identities.json)。全部测试采用后台离屏会话，没有关闭用户程序或注入用户桌面的鼠标键盘操作。

## 主要复验命令

```powershell
dotnet run --project tools/OpticalSystemDesign.Localization -c Release --no-build -- check .
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~ContextMenuLocalizationTests|FullyQualifiedName~DockMenuLocalizationTests|FullyQualifiedName~LensSurfaceContextMenuTests|FullyQualifiedName~UiLocalizationTests|FullyQualifiedName~LocalUiCatalogTests'
```
