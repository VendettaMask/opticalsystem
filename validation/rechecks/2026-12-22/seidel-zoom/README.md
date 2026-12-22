# 赛德尔图缩放、平移和复位

使用 Windows Release 版本的 Avalonia 离屏窗口，通过分析结果页向赛德尔图发送滚轮、左键拖动和双击事件。截图使用 37 组构造数据，包含光阑、像面和总和，波长为 0.266 µm，全图范围为 ±4.417 mm，网格设置为 0.01 mm。此项检查针对交互和绘制，不代表实际物镜的计算结果。

- [局部查看](seidel-zoom.png) 在横向 55%、纵向 50% 的位置按住 Shift 向上滚动 8 格，随后按住 Ctrl 向上滚动 25 格。可查看第 17 至 24 组的小像差，左侧给出当前纵向范围。
- [微小系数](seidel-small.png) 继续沿零线纵向放大，检查表格保留六位小数后显示为零的 0.0000001 mm 垂轴色差。
- [双击复位](seidel-reset.png) 先拖动并缩小窗口，再在绘图区双击。恢复全部 37 组、初始量程和固定图例。

定向用例位于 [AnalysisResponsivePlotTests.cs](../../../../tests/OpticalSystemDesign.Tests/AnalysisResponsivePlotTests.cs) 和 [AccessibilityAndResponsiveLayoutTests.cs](../../../../tests/OpticalSystemDesign.Tests/AccessibilityAndResponsiveLayoutTests.cs)。另用 18、33、44、96、192 组数据验证 4∶3 和 16∶9 图框及 PNG 边界。用环境变量 `OPTICAL_SYSTEM_DESIGN_ANALYSIS_FIT_CAPTURE_DIR` 指定离屏截图目录。

默认离屏和 Skia 离屏各通过 11 项，包括 6 项赛德尔图用例、1 项通用图表缩放用例、2 项辅助功能用例及 2 项界面本地化用例。PNG 边界检查在启用 Skia 截图时执行。
