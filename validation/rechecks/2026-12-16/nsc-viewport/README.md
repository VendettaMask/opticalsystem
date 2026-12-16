# 非序列三维模型导航

2026-12-16 在 Windows 上用常规 Release 输出运行 Avalonia Headless 与 Skia 离屏验证。[25 项定向结果](results.json)全部通过，包括 5 项工具栏与手势测试、7 项非序列布局预览测试及 13 项查看器交互测试。

使用标准透镜与单光线光源，在实际非序列对象编辑器上执行左键旋转、滚轮缩放、工具栏平移、移出视野、重置、右键和中键拖动、Shift 加左键拖动及点选。复位后投影边界与初始值一致，等轴测方向恢复，对象选择、场景引用、处方修订号和布局会话均保持。示例见[普通主题画面](Light.png)。

检查的组合为 Light 中文 100%、Pixel 中文 100%、Dark 日文 150%、Lumen 英文 100% 和 Isekai 英文 200%。验证覆盖宽窗和窄窗的按钮范围。这批检查未操作用户正在运行的窗口，未验证前台设备驱动。三项新译文已逐条核对内置目录和源表。整库本地化同步在其他界面的 84 个缺失词条处停止。

## 高倍缩放

新增[92 项查看器和布局测试记录](zoom-results.json)。使用独立 Release 目录运行交互、非序列导航与布局预览、图纸适应、实体模型比例和三维几何测试。两组按需启用的像面和坐标轴像素检查在指定截图目录后展开为 8 项，均已纳入结果。检查包含 10,000 倍的指针锚点与缩回、三维滚轮超过 12 倍后点选并继续键盘放大、重置和二维图纸上限。

另在本地 33 对象工程中对准同一集光镜，记录投影宽度与初始宽度之比。滚轮累计 18、30、45 格，修改前均为 12 倍，修改后分别为 12.375、66.212 和 538.769 倍。反向滚动 45 格后恢复为 1 倍。该本地工程未随测试记录分发。

## 复查

在仓库根目录执行下列命令。可用环境变量 `OPTICAL_NSC_NAV_CAPTURE` 指定截图输出目录。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter '(AcceptanceScope!=RetiredReference)&(FullyQualifiedName~NonSequentialViewportNavigationTests|FullyQualifiedName~NonSequentialLayoutPreviewTests|FullyQualifiedName~ViewerInteractionTests)'
```
