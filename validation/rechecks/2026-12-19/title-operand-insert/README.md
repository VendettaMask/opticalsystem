# 操作数右键插入与 ZMX 标题验证

2026-12-19，在 Windows 的默认 Release 输出中使用 Avalonia Headless 和 Skia 验证，51 项定向测试全部通过。鼠标事件发给离屏窗口，未操作用户桌面。见[测试明细](title-insert.trx)和[右键第三行的截图](insert-menu.png)。

## 交互

- 在评价函数中先选中其他行，再分别从行号、类型下拉框、参数和目标格右键打开菜单。左键点击“上插入”或“下插入”后检查首行、中间和末行的位置、选中行、连续行号、撤销，以及 `DIFF`、`OSUM`、`ABSO` 的行号引用。核对 `CTVA` 表面号不随行号移动。
- 在目标格中键入 42 后直接右键上插，原操作数保留 42。表头和数据行下方的空白位置不显示此菜单。
- 在公差表中验证上下插入后的行号、选中行、原行对象和未保存状态。多配置表中验证只读 `APER` 行、插入位置和已有配置变量的归属。
- 用两份临时顺序 ZMX 分别覆盖无内部标题和有内部标题的情况。核对窗口标题、实际标题栏文字、文件名大小写、中文、未保存标记、项目内部名称及切换回 STAROPT 的行为。

## 构建与复查

统一启动脚本的 `Prepare` 完成 Release 构建，0 个警告、0 个错误。`Verify` 通过。核对测试目录与启动目录中的 `OpticalSystemDesign.App.dll`，两份文件的 SHA-256 一致。未启动桌面程序或替换用户的安装版本。

在仓库根目录执行以下命令。测试仅覆盖相关桌面交互和文档打开流程。

```powershell
$env:OSD_INSERT_CAPTURE = Join-Path $PWD 'validation/rechecks/2026-12-19/title-operand-insert/insert-menu.png'
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false --filter "FullyQualifiedName~DocumentOpenModeTests|FullyQualifiedName~MainWindowTitleBarTests|FullyQualifiedName~OperandInsertionMenuTests|FullyQualifiedName~MultiConfigurationPanelTests|FullyQualifiedName~MultiConfigurationMatrixTests|FullyQualifiedName~MultiConfigurationSystemPanelTests|FullyQualifiedName~TolerancingPanelRevisionTests|FullyQualifiedName~MeritOperandRowThemeTests|FullyQualifiedName~ContextMenuLocalizationTests" --logger "trx;LogFileName=title-insert.trx" --results-directory validation/rechecks/2026-12-19/title-operand-insert
```
