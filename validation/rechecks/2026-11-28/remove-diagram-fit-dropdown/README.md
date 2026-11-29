# 取消图纸显示比例下拉按钮，2026-11-28

用户要求取消仍显示的“适应窗口”下拉按钮。分析页仅在构造时隐藏按钮，结果绑定到绘图宿主时又恢复可见；二维/三维布局及实体模型也仍创建同一按钮。

删除共享按钮类、两处创建入口及查看器专用占位顶行。保留 `ResponsiveAnalysisPlotHost` 默认自动等比适应、原生视角操作叠层、图纸排版、数值数据和导出几何；帮助截图大图的独立查看方式不变。当前说明同步到用户指南、UI 规范、主题契约和普通 CI 指南；历史适配报告加注当前行为。

4 项定向离屏检查通过，0 失败、0 跳过：[TRX](results/viewport-controls.trx)、[日志](tests.log)。分析页在四种窗口大小及结果刷新后不出现该入口，源图仍为 1200×900，导出仍为 1920×1080 且像素哈希相同。二维/三维布局各核对四种尺寸、完整等比居中、原生工具按钮字号、同一场景、相机状态及导出像素。剩余线宽与示例多级菜单保留中英日往返检查。

保留 13 张[实际离屏页面](captures)，人工检查分析刷新页及三维页面确认按钮消失。实体模型与布局复用同一已删除入口，本轮没有单独运行实体模型或全部主题/DPI矩阵。沿用既有视口测试的示例仅作 UI/导出回归，不是新增数值精度对比；没有运行 95 镜头矩阵，也未操作或重启用户应用。

复验命令使用 [定向工程](focused/ViewportControls.csproj)，独立的 `ArtifactsPath`、`OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY` 和 `OPTICAL_SYSTEM_DESIGN_DIAGRAM_FIT_CAPTURE_DIR`。测试筛选为 `FullyQualifiedName~DiagramViewportFitTests|FullyQualifiedName~PlotMenusAndNestedSampleMenusRoundTripWithoutChangingSelectionsOrCommands`，使用 Release、单进程构建、关闭编译共享。NuGet 审计仅在本次构建参数中关闭，未修改产品设置，未进行漏洞审计。

默认构建、文档检查、源文件身份与临时输出清理结果见 [最终收据](verification.json)。本轮未提交、推送或发布安装包。

独立 Release 构建通过；[默认输出构建](default-release-build.log)因已有程序集被其他进程占用而未完成（MSB3026/3027/3021），没有强制终止进程。默认目录中的 EXE 未确认完成更新。文档严格检查覆盖 2242 份文档，损坏链接、指南损坏链接、围栏问题、本地专用链接均为 0，14 组既有重复段落保留。
