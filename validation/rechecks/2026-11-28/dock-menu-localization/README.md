# 停靠右键菜单与子菜单本地化

日期：2026-11-28。

用户要求补齐文档标签页右键菜单及子菜单，并跟随软件语言切换。`UiLocalization.InstallDockResources` 在 App 初始化时为 33 个 Dock 动态文字资源注册共享 `BindLanguage`，使用生成的本地词库；新增 20 条中英日译文，关闭/显示复用现有词条。覆盖浮动、关闭其他/全部/左侧/右侧/上方/下方标签页、新建水平/垂直文档停靠组、标签页左/上/右位置、标签页/多文档布局，以及工具标签、工具标题栏和自动隐藏工具的菜单。

菜单仍使用 Dock 原生 ContextMenu/MenuFlyout、命令和参数。语言变化更新资源，包含保持打开的菜单/子菜单、关闭后重开以及之后新建文档的菜单；异世界主题仍按既有策略锁定英文。

## 验证

所有运行使用默认项目 `bin/Release/net10.0` 输出和后台离屏会话。

- `dotnet run --project tools/OpticalSystemDesign.Localization -c Release --no-restore -- sync .`：4372 条译文、3952 处提取、0 缺失、0 错误。
- `dotnet run --project tools/OpticalSystemDesign.Localization -c Release --no-build -- check .`：同样 0 缺失、0 错误。
- 共享语言/词库回归：`UiLocalizationTests` 和 `LocalUiCatalogTests` 的 18 个用例通过，包含实际主窗口语言菜单、用户文字/数值保护、译文生成与词库完整性，见 [首轮 TRX](dock-menu-localization.trx)。该轮新增菜单测试因测试宿主未按原生弹出类型获取菜单而失败，未把整轮计为通过。
- 菜单回归：`DockMenuLocalizationTests` 最终 2/2 通过，见 [最终 TRX](dock-menu-final.trx)。逐项断言文档菜单全部 18 个主/子项的三语文字，检查子菜单保持展开时更新、菜单重开、新建材料库文档、异世界/普通主题往返；验证语言切换前后命令/参数、原有文档标识和计算修订。另直接加载并打开三个工具原生菜单，验证中英日往返。
- 最终默认 Release 测试构建未报编译警告或错误。20 个不同定向用例的最终结果通过；未跑完整测试工程或 95 镜头精度矩阵。

最终菜单命令：

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~DockMenuLocalizationTests --logger 'trx;LogFileName=dock-menu-final.trx' --results-directory validation/rechecks/2026-11-28/dock-menu-localization --logger 'console;verbosity=normal'
```

早期失败记录保留在首轮 TRX 和 [宿主附着修正前的 TRX](dock-menu-focused.trx)：测试先假设菜单统一附在标签页自身，随后又误将已附着于模板内部控件的 ContextMenu 打开到标签页上；最终按原生资源类型和已附着宿主打开菜单。最终结果在上述 `dock-menu-final.trx`，没有删除失败证据或更改产品断言来放行。

文件与程序集身份见 [验证身份](source-identities.json)。此轮未启动或操作用户的前台程序，运行中的旧程序需使用新构建重新启动后才能加载代码改动。
