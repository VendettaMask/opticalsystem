# 功能区逐页对照

2026-12-29 使用真实的主窗口和微纳光学设计窗口做 Avalonia 离屏验证。每张图按页签顺序从上到下排列同一窗口的功能区，保留原有横坐标。主窗口测试使用独立设置目录和空白工程，未操作用户桌面。

[修复前的窄窗口](Light-Sequential-720-before.png)第二行可见设置页的横向滚动条，它覆盖了部分按钮。[修复后](Light-Sequential-720.png)设置页和其余页签统一使用箭头、滚轮及拖动，底部保持完整。

## 覆盖范围

| 主题与语言 | 顺序模式 11 页 | 非序列模式 10 页 | 微纳光学设计 10 页 |
| --- | --- | --- | --- |
| Light · 中文 | [1600](Light-Sequential-1600.png) · [720](Light-Sequential-720.png) | [1600](Light-NonSequential-1600.png) · [720](Light-NonSequential-720.png) | [1600](Light-MicroOptics-1600.png) · [810](Light-MicroOptics-810.png) |
| Dark · 英文 | [1600](Dark-Sequential-1600.png) · [720](Dark-Sequential-720.png) | [1600](Dark-NonSequential-1600.png) · [720](Dark-NonSequential-720.png) | [1600](Dark-MicroOptics-1600.png) · [810](Dark-MicroOptics-810.png) |
| Pixel · 中文 | [1600](Pixel-Sequential-1600.png) · [720](Pixel-Sequential-720.png) | [1600](Pixel-NonSequential-1600.png) · [720](Pixel-NonSequential-720.png) | [1600](Pixel-MicroOptics-1600.png) · [810](Pixel-MicroOptics-810.png) |
| Lumen · 日文 | [1600](Lumen-Sequential-1600.png) · [720](Lumen-Sequential-720.png) | [1600](Lumen-NonSequential-1600.png) · [720](Lumen-NonSequential-720.png) | [1600](Lumen-MicroOptics-1600.png) · [810](Lumen-MicroOptics-810.png) |
| Isekai · 英文 | [1600](Isekai-Sequential-1600.png) · [720](Isekai-Sequential-720.png) | [1600](Isekai-NonSequential-1600.png) · [720](Isekai-NonSequential-720.png) | [1600](Isekai-MicroOptics-1600.png) · [810](Isekai-MicroOptics-810.png) |

数字为窗口宽度，单位为 DIP。逐页核对首个按钮的左边界，各图标控件的左边界与同一窗口文件页相差不超过 1 DIP。命令超出可见宽度时滚到最右端，检查最后一个命令完整可见，再回到起点复核首个按钮和图标。各类图标的原始绘制尺寸不变。

## 复测

共 55 项 Release 定向测试，全部通过。其中五项逐页检查覆盖 31 个页签、五种主题和两种窗宽，合计 310 个布局。其余测试覆盖模式切换、设置页按钮、箭头、滚轮、横拖、菜单及图标。

在仓库根目录运行以下 PowerShell 命令会刷新对照图，保留修复前的截图。

```powershell
$env:OPTICAL_RIBBON_ALIGNMENT_CAPTURE=(New-Item -ItemType Directory -Path 'validation/rechecks/2026-12-29/ribbon-all-tabs' -Force).FullName
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore -v:q --filter "FullyQualifiedName~RibbonAlignmentTests|FullyQualifiedName~CompactRibbonTests|FullyQualifiedName~AnalysisToolbarArtworkTests|FullyQualifiedName~SettingsRibbonTests|FullyQualifiedName~IsekaiRibbonDetailsTests"
```
