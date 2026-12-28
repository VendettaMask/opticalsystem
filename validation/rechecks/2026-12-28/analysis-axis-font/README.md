# 分析图坐标轴字号

2026-12-28，在 Windows 上使用 Release 构建和 Avalonia Headless 离屏渲染。未启动或操作前台应用，未运行整套精度验证。

## 22 DIP 多子图演示

使用同一支 Double Gauss 28 degree field 镜头，界面字号为 13 DIP，坐标轴使用新的默认字号 22 DIP。图片直接来自应用的分析图导出。

| 结果 | 观察重点 |
| --- | --- |
| [场曲与畸变，2 幅](field-curvature-22.png) | 对齐纵轴刻度，横轴分别显示毫米和百分比。图签沿用测试固定日期。 |
| [光线像差，6 幅](ray-fan-22.png) · [常规比例](ray-fan-22-compact.png) | 三个视场各有一对 P_y 和 P_x 图，保留原有的无数字刻度布局。 |
| [矩阵点列图，9 幅](matrix-22.png) · [16 DIP 对照](matrix-3cols-1200.png) | 三行视场、三列波长。每幅子图保留方形绘图区和像高单位。 |

切换默认值后，22 项字号、矩阵、光线像差与场曲检查和 37 项小窗口与矩阵检查均通过，含两项重复的矩阵检查，合计 57 个不同用例。标准 Release 构建及文件校验通过。

## 验证内容

- [字体设置](settings.png)将轴字号与界面字号分开。旧设置缺少该值或恢复默认时使用 22 DIP，已保存的 16 DIP 等自选字号保持不变。测试覆盖 9 至 32 DIP 的边界、预览、保存失败回滚、恢复默认及保存后重新读取。
- 读取双高斯镜头，以 64 × 64 采样计算一次 FFT PSF，在同一控件上对比 [16 DIP](fft-psf-16.png) 和 [22 DIP](fft-psf-22.png)。检查方形绘图区、带单位的轴标题、负数刻度和右侧色标。两次绘制复用同一份数据，图纸像素尺寸相同。22 DIP 下，PNG 和报告插图的图框内像素逐一相同。
- 在 760 × 440 窗口将曲线的轴字号依次改为 9、16、22 和 [32 DIP](curve-32.png)，检查数值范围不变、端点可读、标签互不相交且在视图内。
- 在 1200 和 1600 DIP 宽的图纸上分别导出单列结构矩阵和[三列波长矩阵](matrix-3cols-1200.png)。放大行列坐标后，最初的三行图框不足 165 DIP。缩小单元格留白后，复核图框边长、等比显示、视场顺序和图例开关。导出检查还发现“视场 3”的编号换行后不可见，现已保持在同一行并逐行验证。

## 初次加入独立字号设置时的检查记录

项目脚本 `scripts/local-desktop.ps1 -Action Build` 完成标准 Release 构建和启动文件校验，0 个警告、0 个错误。校验包含 95 个样例和 464 个窗口记录。

标准 Release 定向测试及复测按用例去重后，170 项中 169 项通过。覆盖设置、绘图、导出、布局、主题和实验室界面。其中最终的字体及矩阵复测 13 项全部通过，包括 `AnalysisAxisFontTests`、`MatrixUsesSheetSpaceWithoutReorderingFieldsOrChangingScale`、`CompleteConfigurationMatrixFitsSheet`、`ConfigurationMatrixAnalysisGuiTests` 及两项矩阵标签检查。另用默认离屏绘制重跑两项矩阵布局检查，均通过。早期并行测试曾同时写入同一个 FFT PSF 截图文件，改用独立目录后重新验证了图像导出。

主题检查 `LayeringArchitectureTests.OrdinaryAppUiColorsUseThemeResources` 报告原有的固定颜色，位于 `RibbonNavigation.cs` 的渐变遮罩、`TaskProgressHost.cs` 的进度条和 `LensDfmPlot.cs` 的灰色回退。本次未改动这些颜色或检查规则。
