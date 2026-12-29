# 功能区左边界核对

2026-12-29 在 Avalonia 离屏窗口中复用主窗口功能区、视图按钮及实际分析菜单。在同一个窗口内切换页签，记录首个命令和首个图标在窗口内的横坐标。未操作用户桌面。

## 复现与修正

[原来的分析页](Light-analysis-before.png)在最左端仍为隐藏的箭头保留 28 DIP。对照[视图页](Light-view.png)，Light 主题在 175% 缩放下两个图标控件的左边界相差 48 个屏幕像素。

[修正后的分析页](Light-analysis.png)与视图页的首个命令起点相同。图标按原有 18 和 22 DIP 尺寸居中，分别取整后左边界相差不超过一个屏幕像素。单击、长按、滚轮和拖动继续使用原有命令顺序。滚动后左箭头覆盖在渐隐区域，点击其边缘空隙不会触发被遮挡的命令。

| 主题 | 窗宽（DIP） | 缩放 | 同窗切换 | 横拖后的优化页 |
| --- | ---: | ---: | --- | --- |
| Light | 1462 | 175% | [视图](Light-view.png) · [分析](Light-analysis.png) | [100%](Light.png) |
| Dark | 840 | 150% | [视图](Dark-view.png) · [分析](Dark-analysis.png) | [150%](Dark.png) |
| Pixel | 665 | 200% | [视图](Pixel-view.png) · [分析](Pixel-analysis.png) | [200%](Pixel.png) |
| Lumen | 840 | 100% | [视图](Lumen-view.png) · [分析](Lumen-analysis.png) | [150%](Lumen.png) |
| Isekai | 665 | 100% | [视图](Isekai-view.png) · [分析](Isekai-analysis.png) | [100%](Isekai.png) |

优化页横拖截图来自独立的 665 DIP 窗口。位移为 37 DIP，松手后保持位置，未执行命令。

## 复测

Release 定向测试共 50 项，全部通过。覆盖功能区布局、单击和拖动、滚轮、箭头步进与长按、页签切换、分析菜单及主题装饰。

在仓库根目录运行以下 PowerShell 命令，生成当前版本的截图。历史图 `Light-analysis-before.png` 只用于对照。

```powershell
$env:OPTICAL_RIBBON_PAN_CAPTURE=(New-Item -ItemType Directory -Path 'validation/rechecks/2026-12-29/ribbon-left-edge' -Force).FullName
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore -v:q --filter "FullyQualifiedName~CompactRibbonTests|FullyQualifiedName~AnalysisToolbarArtworkTests|FullyQualifiedName~SettingsRibbonTests|FullyQualifiedName~IsekaiRibbonDetailsTests"
```
