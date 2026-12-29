# 快速调整 · 2026-12-29

在 Windows 上以 Release 配置运行定向回归和 Avalonia 离屏窗口。测试基于 437be6204 及工作区改动。测试时未控制桌面或编辑用户工程。

## 结果

快速调整 15 项全部通过。最终定向回归共 52 项，51 项通过。分项如下。

| 测试 | 通过 / 执行 | 验证内容 |
| --- | --- | --- |
| QuickAdjustTests | 9 / 9 | 正负像距、边界、镜头保存与读回、出射角、曲率过平面、半径、拾取、视场和光谱权重、失效结果、取消、无改善 |
| QuickAdjustWindowTests | 6 / 6 | 真实功能区、单实例、移除旧命令、五主题试算与应用、撤销、切换工程及模式 |
| QuickFocusSignedDistanceTests | 5 / 5 | 原快速聚焦的带符号间距 |
| OptimizationRouteTests | 23 / 23 | 原有优化路径与失败处理 |
| CompactRibbonTests | 5 / 5 | 五主题下溢出功能区的拖动与点击 |
| LocalUiCatalogTests、UserGuidePanelTests | 2 / 2 | 资源完整性及内置帮助手册覆盖命令 |
| LayeringArchitectureTests | 1 / 2 | 界面字号令牌通过。ShellUiSourcesDoNotReferenceCore 失败，已有文件直接引用 Core，例如 LinearRoiImageView.cs 和 CoatingLibraryPanel.cs。基线提交中也存在这两处引用，快速调整窗口未引入该引用 |

## 离屏画面

[优化功能区](ribbon.png)的“执行优化”后直接接评价函数工具。测试依次从按钮打开快速调整、再次点击并确认复用原窗口，同时检查命令搜索中无旧命令。

[光斑试算](Light.png)使用 Cooke 三片式测试镜头，将第 6 面的像方间距人为增加 2 mm，得到 44.20778 mm。以第 7 面为评价面，试算间距约 42.21866 mm，光斑 RMS 从 152.14643 µm 降至 12.75457 µm。此结果仅说明该测试条件下的调整。另见[中间面出射角与边界提示](angle.png)、[深色](Dark.png)、[Lumen](Lumen.png)、[Pixel](Pixel.png)和[Isekai](Isekai.png)。

## 构建核对

最终测试已编译 Release 输出。检测到默认程序运行，单独的强制重建被启动器阻止，未结束任何进程。默认目录的 `scripts/local-desktop.ps1 -Action Verify` 通过，构建记录时间为 2026-12-29 03:17:50 UTC。默认目录与测试目录以下文件的 SHA-256 分别相同。

- OpticalSystemDesign.App.dll `C2969C0E29EBCD313BF6971C2E87C9183E7DD90F6BA22B1F9B95AB456669DBE1`
- OpticalSystemDesign.Application.dll `B54BD7B474FCF7A3C8132A6F1F87397DD10746AEEA8561A9587E165EE87A5512`
- OpticalSystemDesign.Core.dll `267BB238D8906C855785284A8A343F4200C24A71244448C16BBBDE621D102711`

未执行完整测试套件、外部软件数值对比或前台手动交互验收。
