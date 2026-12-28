# 顺序模式视场数据编辑器

2026-12-28 在 Windows 上用 .NET 10 Release 和 Avalonia 离屏窗口验证。默认目录通过 `scripts/local-desktop.ps1 -Action Build` 和 `-Action Verify`。构建无警告、无错误。最终复测的 OpticalSystemDesign.App.dll 与默认程序的 SHA-256 一致，均为 `BA88978E1A22C000301B0BC0A855463D9D7C228C02686DCEADC2933843553995`。

## 检查范围

- 第一轮 31 项通过。覆盖 FieldEditorPanelTests、SettingsRibbonTests 的 SwitchingModeKeepsSettingsInPlaceAndDisablesOnlyInapplicableCommands、SystemPropertiesLocalizationTests、SystemPropertiesPanelSectionThemeTests、WorkspaceSessionTests、ImportedZoomSwitchesThreeRealConfigurationsAndOpensExistingEditor 与 UserGuidePanelTests。
- 调整小数刻度留白并增加回车提交检查后，复测编辑器 5 项、五主题入口 5 项，另验证三语目录资源完整性 1 项，11 项全部通过。两轮有重复。
- 键盘与指针事件在离屏窗口内送入。未操作用户桌面、未做前台手动验收，未运行全量套件或光学精度对比。

## 画面与操作

| 工程和步骤 | 检查内容 |
| --- | --- |
| Cooke Triplet，经设置功能区打开 | [Light](field-editor-Light.png)、[Dark](field-editor-Dark.png)、[Lumen](field-editor-Lumen.png)、[Isekai](field-editor-Isekai.png)、[Pixel](field-editor-Pixel.png)。检查顺序模式入口和非序列模式禁用状态 |
| [双高斯镜头](editor.png) | 逐格修改标注、坐标、权重、VDX、VDY、VCX、VCY、VAN。输入 −4.123456789 并按 Enter，显示三位小数。验证未改列保留精度、无效值按 Esc 还原、撤销重做及临时 .staropt 文件重开 |
| [单个轴上视场](single.png)和[窄窗](narrow.png) | 最后一个视场不可删除。检查图上选点、等比例坐标、收起视场图和 760 DIP 上下布局 |
| [变焦镜头结构 2/3](workspace.png) | Zoom lens.zmx 通过侧栏打开，重复打开复用同一页签。切换结构并对照工程中的视场数据。切换工程后拒绝旧版本的编辑 |
| [150% 深色窗口](dark.png) | 重合点轮选、近轴像高、英语切至日语、用户标注“角度”原样保留 |

要重新生成画面，将 `OPTICAL_FIELD_EDITOR_CAPTURE_DIR` 和 `OPTICAL_SETTINGS_CAPTURE` 指向一个临时输出目录，运行上述编辑器和设置功能区的定向测试。
