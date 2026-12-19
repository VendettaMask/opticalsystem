# 操作数行右键菜单验证

2026-12-19，使用 Windows 默认 Release 输出、Avalonia Headless 和 Skia。向离屏窗口发送右键和左键事件，未控制用户的桌面程序。

![已复制操作数后在另一行右键](operand-menu.png)

## 检查内容

- [首次菜单测试](operand-menu.trx)覆盖 8 个用例。复制前粘贴不可用，复制不改变工程版本。在评价函数中将第三行粘贴到第一行下方，核对参数和引用，删除副本后检查行号，尝试删除被引用的行并检查撤销。公差表核对复制时的独立数据、插入位置和删除目标。多配置表核对变量归属、目标绑定、撤销和删除。
- [扩展回归测试](operand-regression.trx)共 111 项，全部通过。多配置表的粘贴按目标行已有绑定写入各配置值，原有变量仍属于该目标行。材料行第二列输入无效玻璃时，第一列也没有被修改。检查还覆盖拾取保护、过期版本和整行撤销。
- 对三种语言的本地目录执行 `dotnet run --project tools/OpticalSystemDesign.Localization -c Release --no-restore -- check .`，没有缺失或错误。
- [菜单专项复查](operand-release.trx)的 9 个用例全部通过，与上面的回归范围有重合。复查过程中语言目录再次同步，随后统一启动脚本完成 Release 构建和 `Verify` 校验，0 个警告、0 个错误。离屏复查使用同步前的程序副本，未启动安装版。

## 复查命令

在仓库根目录运行。

```powershell
$env:OSD_OPERAND_MENU_CAPTURE = Join-Path $PWD 'validation/rechecks/2026-12-19/operand-row-menu/operand-menu.png'
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --nologo -m:1 -nr:false -p:UseSharedCompilation=false --filter "FullyQualifiedName~OperandInsertionMenuTests|FullyQualifiedName~MultiConfigurationOperandTests|FullyQualifiedName~MultiConfigurationPickupTests|FullyQualifiedName~TolerancingPanelRevisionTests|FullyQualifiedName~ContextMenuLocalizationTests.MenuBindingLabelsRemainVisibleToTheLocalizationExtractor" --logger "console;verbosity=normal" --logger "trx;LogFileName=operand-regression.trx" --results-directory validation/rechecks/2026-12-19/operand-row-menu
```
