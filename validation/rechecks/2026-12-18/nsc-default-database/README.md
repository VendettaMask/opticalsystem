# 非序列光线数据库默认目录

2026-12-18 · Windows · .NET 10 · Debug · Avalonia 离屏验证

[追迹控制](trace.png) · [自动打开匹配的数据库](viewer.png)

45 项定向测试通过，0 失败，0 跳过。词库检查通过。桌面程序占用 Release 文件，Release 测试未完成。未关闭或重启桌面程序。

- 追迹控制勾选保存时，留空可生成独立文件名。核对指定位置、自动命名、追加、取消后的临时文件清理和清空会话后保留文件。测试使用独立目录，避免写入实际用户库。
- 保存并重新打开工程，跳过较新的损坏文件和其他场景的文件，找到最近修改的匹配数据库。检查过程不会直接切换当前会话。当前有效数据库优先，仅探测器结果也保留。
- 空目录直接显示追迹入口和默认位置。数据库查看和路径分析无需先通过系统选框。检查了文件夹位置条目、探测器布局和数据库完整性。未实际操作系统的文件选择对话框。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Debug --no-restore -m:1 -nr:false -v:q --filter 'FullyQualifiedName~NonSequentialExecutionWindowTests|FullyQualifiedName~NonSequentialExecutionTests|FullyQualifiedName~NonSequentialSceneSettingsTests|FullyQualifiedName~NonSequentialDesignWindowTests|FullyQualifiedName~NonSequentialTemporaryDatabaseTests|FullyQualifiedName~NonSequentialDatabaseIntegrityTests|FullyQualifiedName~NonSequentialBranchPowerWindowTests|FullyQualifiedName~FolderLocationsTests|FullyQualifiedName~NonSequentialDetectorViewerLayoutTests' --logger 'console;verbosity=normal'
dotnet run --project tools/OpticalSystemDesign.Localization -c Debug --no-build -- check
```
