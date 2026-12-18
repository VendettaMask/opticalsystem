# 顺序与非序列设置页对照

2026-12-18 · Windows · .NET 10 · Avalonia 离屏渲染

| 主题和语言 | 顺序模式 | 非序列模式 |
|---|---|---|
| 普通 · 中文 | [设置](Light-Sequential.png) | [设置](Light-NonSequential.png) |
| 深色 · 英文 | [设置](Dark-Sequential.png) | [设置](Dark-NonSequential.png) |
| Pixel · 中文 | [设置](Pixel-Sequential.png) | [设置](Pixel-NonSequential.png) |
| Lumen · 日文 | [设置](Lumen-Sequential.png) | [设置](Lumen-NonSequential.png) |
| Isekai · 英文 | [设置](Isekai-Sequential.png) | [设置](Isekai-NonSequential.png) |

## 验证结果

独立 Release 输出中 90 项测试通过，失败 0 项，跳过 0 项。覆盖设置页往返切换、命令搜索、场景设置、打开工程、文件夹位置、紧凑功能区、本地化和主题回归。词库检查未发现缺失或错误。

主窗口在 1600 宽度下逐项比较 10 个按钮的位置、尺寸、图标、名称和可用状态。非序列“系统选项”实际打开场景设置。宽度缩至 720 后，横向滚动可见末尾的语言按钮。Isekai 保留固定英语策略。禁用项通过悬停和辅助功能提供原因，已失效的搜索结果无法调用命令。

正式输出由两个运行中的程序实例占用，未覆盖或关闭它们。截图来自独立构建的主窗口，未操作桌面窗口。
