# 非序列 PST 扫描、峰值溯源与采样稳定性

入口：非序列模式 → 分析 → 杂散光 → PST 扫描与溯源。[操作说明](../../../../docs/USER_GUIDE.md#非序列-pst-扫描与溯源)。

计算通过共享 `NonSequentialDocumentTracer` 在当前非序列场景的独立副本中运行。原光源仅在副本中停用，保留其参考坐标关系。使用实际对象编号选择吸收式平面矩形探测器；入口是用户指定的全局 XY 圆面。空路径筛选包含直接光及正常成像光。只对采样峰值方向保留来源贡献与每组最强的代表路径，未自动判定鬼像或机械杂散光。

## 定向核验

- `NonSequentialPstTests`：裸探测器的独立面积比、入射 cos θ 功率及辐照度缩放；停用光源的参考框架和原场景保持；实际反射路径与共享筛选；弱散射在降低截止值后的恢复；固定随机种子复现；N/2N/降低截止值的实际协议；角度端点、轴上去重和方位跨零加密；无效预算/探测器/相干模式；开始前及首方向后的取消。
- `NonSequentialPstPanelTests`：真实 Application 结果进入生产分析页；Light、Dark、Isekai、Pixel、Lumen 五种主题及中英日三种语言；1200×850 与 620×480 窗口；四个原生数据表切换；一倍与两倍图像导出。截图为独立离屏窗口，没有操作或重启用户程序。
- 相关回归：`AnalysisCsvFormatterTests`、`NonSequentialStrayLightTests`、`AnalysisProgressTests`、`UserGuideMathematicsTests.EveryActualAnalysisHasAnExistingCalculationChapterAndEveryFormulaHasOutlines`、`AnalysisDocumentTitleTests`。最后一项遍历真实分析命令并检查独立文档页。

裸探测器控制使用半径 1 mm 的入口和 100×100 mm 探测器，独立预期 PST 为 π/10000；θ=0° 与 30°、输入辐照度 1 与 7 W/m² 均满足该控制。另一反射率为 0.0005 的 Lambertian 控制在截止值 0.001 下没有到达，降至 0.0001 后恢复非零贡献。它用于检验截止值敏感性，没有据此定义通用收敛门槛。

## 运行记录

- [初始 10 项](nsc-pst.trx)：通过。
- [相关回归 73 项](nsc-pst-regression.trx)：通过。
- [加入实际分析文档入口后的 88 项](nsc-pst-final.trx)：通过。
- [最终显示标签复核 11 项](nsc-pst-display.trx)：通过。

不将不同批次相加作为测试总数。CSV 以长表保留所有原始单元格；界面遵循全局数值显示精度。文本报告包含原场景追迹身份、完整扫描选项、追迹设置、波长权重和归一化约定。

离屏预览：[明亮主题曲线](light-zh-plot.png) · [暗色主题采样稳定性](dark-en-stability.png) · [像素主题日文窄窗](pixel-ja-narrow.png)。

三语本地化检查为 0 缺失、0 错误。全库文档严格检查未通过：`docs/assets/icons/图标风格规范.html` 仍指向缺失的外部归档 `../归档/图标素材/redesigned-icons-20261103/index.html`；现行指南另有一段重复的场景设置说明，位于 `docs/NONSEQUENTIAL_WORKSPACE.md:75` 与 `docs/UI_DESIGN_SPEC.md:49`。两者不在本次改动内。本次新增 PST 文档链接无失效项；完整审计保存在本地 `artifacts/nsc-pst-documentation.json`。

正常 Release 输出通过 `scripts/local-desktop.ps1 -Action Prepare` 和随后的 `Verify`：0 警告、0 错误，构建时间为 2026-12-18 14:36:08 UTC，95 个示例与 464 个已记录窗口均通过启动流程的完整性检查；没有启动程序。这不是示例光学数值验收。

全库证据登记检查在既有规范载荷处中止：`validation/rechecks/2026-11-21/afocal-riflescope-remaining/geometry/rms-vs-field-data.json` 当前为 40,218 字节、SHA-256 `cd818bda29e07e3a1c2dcb4983f4d33247c6cd2d276d3f68ba9dcc52145e4b29`，登记值为 41,627 字节、`57c5cb065970c4e8fa580c405263b659ddb1f1ca0638f1cbb96b9f41f71cb24a`。该文件与当前 HEAD 无工作区差异；本次没有改写历史载荷或登记哈希，不能把此全库检查报告为通过。

上述全库文档与证据登记阻断已在后续发布准备中修复，原失败记录保留其当时身份；恢复来源、保留哈希及新检查结果见[修复记录](../release-repair/README.md)。

本次是功能与独立物理控制验证，没有运行 95 镜头精度矩阵，也未据此声明与商业软件的数值等价。PST 采样稳定性没有统计置信度或自动通过判据；零命中不证明无杂散光，局部加密不证明全局极值。
