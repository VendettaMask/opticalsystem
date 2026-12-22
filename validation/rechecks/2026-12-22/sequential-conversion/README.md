# 从顺序模式转换镜头

2026-12-22 在 Windows 常规 Release 目录编译并运行定向测试，81 项通过，无失败或跳过。截图来自 Avalonia Skia 离屏窗口，使用内置 Cooke 三片式镜头和独立的应用设置目录。未操作用户桌面，未运行完整光学精度矩阵。

## 操作与界面

- 从[顺序模式设置页](Light-Sequential.png)点击“转换为非序列”，打开[光学组件和像面探测器](converted-scene.png)。一个组件保留六个光学界面，状态栏提示添加光源。普通切换模式不会转换镜头。
- [替换确认框](replace-scene.png)显示原场景名称和对象数。验证了取消、替换、一次撤销恢复原光源、重做，以及无效镜头转换失败时保留原场景和工作模式。
- [非序列模式设置页](Light-NonSequential.png)保留按钮及禁用提示。检查了五个主题下切换模式的按钮位置、名称、状态及窄窗口横向滚动。另见[英文深色](Dark-Sequential.png)和[日文光域](Lumen-Sequential.png)。

## 验证范围

- [设置页用例](../../../../tests/OpticalSystemDesign.Tests/SettingsRibbonTests.cs)通过控件点击执行转换。将 `OPTICAL_SETTINGS_CAPTURE` 指向已有的输出目录可记录截图。
- [文档用例](../../../../tests/OpticalSystemDesign.Tests/NonSequentialDocumentTests.cs)覆盖确认后发生编辑时的拒绝替换、胶合界面、无自动光源及多结构转换。第二个结构的首片厚度增加 0.25 mm，转换后切回首个结构，再保存、打开 STAROPT，核对光学组件仍使用第二个结构的厚度。
- [光学组件](../../../../tests/OpticalSystemDesign.Tests/OpticalAssemblyTests.cs)和[偏心及非球面](../../../../tests/OpticalSystemDesign.Tests/PosedOpticalAssemblyTests.cs)回归覆盖原面交点、方向、光程、口径、材料、膜系和场景持久化。另运行相关应用服务、属性窗口、文档打开模式、语言和命令帮助测试。
- 沿用[原转换器的支持范围](../../../../docs/NON_SEQUENTIAL_TRACING.md#桌面工作模式)。本次增加工作区入口和替换保护，没有扩展几何类型或创建光源。截图为软件渲染，未使用外部仪器测量。
