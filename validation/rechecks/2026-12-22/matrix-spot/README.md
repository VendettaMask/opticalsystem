# 矩阵点列图自适应排布

使用软件自带的 `Objectives/Double Gauss 28 degree field.zmx`，以主光线为参考，光线密度设为 9。以下 PNG 由实际分析面板离屏导出。示例用于检查排布，采样参数可能与反馈截图不同。

- [16∶9 矩阵点列图](matrix-3cols-1600.png)有三个视场、三个波长。图例独占右上方，三列在剩余宽度内均分。
- [4∶3 矩阵点列图](matrix-3cols-1200.png)保留原行列和坐标范围，收窄列间距。
- [4∶3 结构矩阵点列图](matrix-1cols-1200.png)仅有一个结构，三个波长在每个视场内叠加。行标靠近相应子图。

[示例回归](../../../../tests/OpticalSystemDesign.Tests/SpotTitleLayoutTests.cs)往返切换宽屏与常规比例，检查图框大小、行列对齐、图例选择、坐标范围和导出。[图例回归](../../../../tests/OpticalSystemDesign.Tests/AnalysisLegendLayoutTests.cs)另用单行和九行的测试数据核对边界及重叠。
