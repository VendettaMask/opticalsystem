# 单片可加工性分析界面走查

使用 Windows Release 版 Avalonia 控件和内置 Cooke 示例，打开“加工与图纸 → 可制造性评估”。第一片的 20 mm 成品外径为临时测试输入，使用精密玻璃模板和 1 mm 直径总余量。图中等级仅用于示范初筛。

- [缺少外径时的中文初始页](dfm-open-Light-zh-CN-1440.png)显示共同净口径内的剖面和厚度，等待补充成品外径。
- [中文联动定位，150% 渲染](dfm-linked-Light-zh-CN-1440.png)选中成品边厚行，剖面和曲线同时标记半径 10 mm 处的 0.742 mm 边厚。加工余量区延伸至 10.5 mm，边厚为 0.467 mm。
- [英文深色](dfm-Dark-en-US-1280.png)检查工艺模板、数值颜色、区域底纹和长说明换行。
- [日文窄窗](dfm-Light-ja-JP-680.png)及[滚动后的结果表](dfm-rows-Light-ja-JP-680.png)使用 680 × 760 窗口、18 号字体，顶部下拉选片，指标分两行，两张图上下排列。

[面板用例](../../../../tests/OpticalSystemDesign.Tests/ManufacturabilityPanelLayoutTests.cs)在默认离屏模式及 Skia 截图模式下均通过 7 项。设置环境变量 `OPTICAL_SYSTEM_DESIGN_MANUFACTURING_CAPTURE_DIR` 指向截图目录，按 `FullyQualifiedName~ManufacturabilityPanelLayoutTests` 筛选可复现。原生文件保存对话框未做手工走查。
