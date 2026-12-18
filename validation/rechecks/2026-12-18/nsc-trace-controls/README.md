# 非序列追迹控制

2026-12-18 · Windows · .NET 10 · Avalonia 离屏渲染

[默认界面](Light-idle.png) · [路径筛选](Light-filter.png) · [暂停](Light-paused.png) · [仅探测器](Light-detector.png) · [日文深色](Dark-filter.png) · [英文 Isekai](Isekai-idle.png)

## 验证范围

Debug 下 23 项测试全部通过。使用同一工作区的正常 Debug 输出。两个桌面窗口占用 Release 文件，本轮未关闭这些窗口、未重建 Release，也未进行桌面鼠标或键盘测试。

- 追迹窗口使用中文浅色、日文深色和英文 Isekai，分别以 96、144、192 DPI 离屏绘制。检查默认状态、展开的路径筛选、暂停、仅探测器结果和宽度缩至 360 DIP 时的按钮边界。中文初始客户区为 480 × 351 DIP，展开后为 480 × 400 DIP。
- 将光源的布局射线数设为 3、分析射线数设为 50。仅探测器和完整数据库两种追迹均得到 50 个分支。折叠高级设置后筛选 Q1 仍生效。追加一轮后数据库有 100 个分支。清空会话后另存的文件仍在。
- 在场景设置指定随机种子 73、每条最大段数 77，读回新数据库头部核对两项数值。暂停后取消，原会话保留。覆盖临时数据库保护、恢复追迹、对象设置和内置帮助。
- 三语词库检查无缺失或错误。测试验证的是界面与既有追迹服务之间的连接，没有更改光学算法或重新判定样例功率基准。

## 复查命令

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Debug --no-restore -m:1 -nr:false -v:q --filter 'FullyQualifiedName~NonSequentialExecutionWindowTests|FullyQualifiedName~NonSequentialExecutionTests|FullyQualifiedName~NonSequentialSceneSettingsTests|FullyQualifiedName~NonSequentialDesignWindowTests|FullyQualifiedName~NonSequentialTemporaryDatabaseTests|FullyQualifiedName~UserGuidePanelTests.GuideIsSearchableLocalizedAndCoversEveryRegisteredCommand' --logger 'console;verbosity=normal'
dotnet run --project tools/OpticalSystemDesign.Localization -c Debug --no-build -- check
```
