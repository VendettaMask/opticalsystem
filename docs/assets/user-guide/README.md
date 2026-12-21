# 用户指南真实截图

采集于 2026-12-21。18 种界面 × 简体中文、English、日本語，共 54 张 PNG，由当前产品控件的 Avalonia Headless + Skia 在 96 DPI 离屏渲染。未启动原生桌面窗口、抢焦点或注入桌面输入。截图使用隔离工程与临时设置目录，不保存用户工程或修改用户设置。

覆盖工作台、文件入口、二维图、实体模型、点列、傅里叶 MTF、波前、优化、公差表、公差设置、镜头库、工程图、相机、镀膜、初始结构、装调、非序列对象与探测器结果。分析图运行实际计算；相机使用显式“理想光学对照”。顺序教程用内置演示处方展示操作，不作为独立镜头精度认证或新增数值基线。非序列示例为点光源及矩形探测器。

应用构建将三个语言目录的 PNG 嵌入指南资源，不依赖运行时磁盘图片。每个语言的 `capture.json` 记录捕获范围；哈希清单记录实际图片字节。重新生成后必须再构建一次，才能将新图片嵌入程序集。

[本次采集与导出记录](../../../validation/rechecks/2026-12-21/documentation/README.md)覆盖三种语言。工作台展示“设置”页，文件入口展示“文件”页。二维布局与实体模型分别等到可见的目标视图取得对应场景后再取图。更新[图片指纹](manifest.json)时同步核对每个语言目录的 `capture.json` 与 `UserGuideScreenshots.cs` 中的显示日期。

此前 `drawing-capture.json` 属于 10 月的制图专项，记录老国标切换过程。专项的标注和像素核对仍见[老国标复核](../../LEGACY_GB1991_OPTICAL_PARTS_REVIEW.md)。当前指南使用上述整批采集的图像。

## 后台重新捕获

在仓库根目录的 PowerShell 中执行：

```powershell
$env:OPTICAL_SYSTEM_DESIGN_GUIDE_CAPTURE_DIR = Join-Path $PWD 'docs/assets/user-guide'
$env:DOTNET_PROCESSOR_COUNT = '2'
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --filter FullyQualifiedName~UserGuideCaptureTests /m:1 /nr:false
```

普通测试不设置此变量时，三项批量捕获跳过。阅读布局和图片加载回归始终运行；可设置 `OPTICAL_SYSTEM_DESIGN_GUIDE_READER_CAPTURE_DIR` 另存指南自身的宽屏、窄屏、深色和三语检查图。界面截图不作为光学精度证据。

只刷新受制图入口影响的镜头库、工程图及老国标切换证据时，再设置 `$env:OPTICAL_SYSTEM_DESIGN_GUIDE_CAPTURE_SCOPE = 'drawing'`。清除此变量后恢复完整捕获。
