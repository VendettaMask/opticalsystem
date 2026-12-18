# 图签字号随内容和图幅调整

2026-12-18 在默认 Debug 输出中完成 Avalonia 离屏验证。以用户截图中的波长、视场、峰谷值、RMS、表面和出瞳直径作为显示数据，通过真实的波前图签构造函数排版。示例文件名用于验证右侧布局。图签高度保持 160 DIP，绘图区保持 740 DIP。

| 主题 | 渲染倍率 | 标题 DIP | 日期及结构 DIP | 正文 DIP |
| --- | ---: | ---: | ---: | ---: |
| [明亮](wavefront-Light.png) | 100% | 18.59 | 13.95 | 15.27 |
| [暗夜](wavefront-Dark.png) | 125% | 18.59 | 13.95 | 15.27 |
| [像素](wavefront-Pixel.png) | 150% | 21.00 | 15.75 | 17.25 |
| [光域](wavefront-Lumen.png) | 200% | 18.59 | 13.95 | 15.27 |
| [异世界](wavefront-Isekai.png) | 100% | 20.13 | 15.09 | 16.53 |

明亮主题的基础字号分别为 14、10.5 和 11.5 DIP，截图对应的六行内容实际提升约 33%。该尺寸来自字体度量与排版。各主题沿用原字形和配色。倍率是离屏位图的渲染倍率，未切换用户的显示器设置。

在可调整宽度的独立图签中添加一行 64 个汉字后，正文从 15.09 DIP 变为宽版的 12.94 DIP、窄版的 11.86 DIP。恢复宽度和原文后回到初始字号。另核对单行省略、全局字号变更、光瞳像差独立图签、场曲双列、组合图例、非序列查看器和多种绘图布局。二维与三维 PNG 对照保留全部边框、标志和文件信息。

## 定向回归

最终三组测试共 75 项通过，无失败或跳过。最初的场曲用例把装饰层当作了双栏内容，已改为进入实际摘要网格并保留全部原断言。长文本用例也已用确实跨越换行边界的文本复核。

- 18 项自适应字号与场曲图签测试。使用 `AdaptiveCaptionTests`、`FieldCurvatureFooterTests`，设置 `OPTICAL_SYSTEM_DESIGN_CAPTION_CAPTURE_DIR` 可保存上表图片。
- 47 项布局、光线扇、全视场点列、干涉图、探测器与分析界面测试。测试过滤器为 `FullyQualifiedName~AnalysisResponsivePlotTests.EveryPlotFamilyKeepsItsSourceCaption|FullyQualifiedName~AnalysisResponsivePlotTests.PlotAndFooterStayInside|FullyQualifiedName~AnalysisResponsivePlotTests.FitHostPreserves|FullyQualifiedName~AnalysisResponsivePlotTests.ActualSizeMode|FullyQualifiedName~AnalysisResponsivePlotTests.FittedPlotsRetainInteractive|FullyQualifiedName~RayFanFooterTests|FullyQualifiedName~FullFieldSpotFooterTests|FullyQualifiedName~InterferogramFooterTests|FullyQualifiedName~ViewerImageExportTests.NonSequentialLayoutCaption|FullyQualifiedName~NonSequentialDetectorViewerLayoutTests|FullyQualifiedName~AnalysisGuiContractTests.AnalysisFooterUsesOneSharedHeight|FullyQualifiedName~AnalysisGuiContractTests.AngleVsImageHeightFooter`。
- 10 项二维与三维屏幕和 PNG 对照。设置 `OPTICAL_SYSTEM_DESIGN_VIEWER_EXPORT_CAPTURE_DIR` 后独立运行 `ViewerImageExportTests.LayoutCaptionKeepsFixedSourceMetrics` 与 `ViewerImageExportTests.LongDocumentCaption` 对应的测试。

测试入口为 `dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Debug --no-restore -m:1 -nr:false --filter <筛选条件>`。未操作运行中的桌面窗口。
