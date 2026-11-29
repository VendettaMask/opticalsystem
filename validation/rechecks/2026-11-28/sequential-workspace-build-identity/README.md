# 95个示例的窗口恢复：运行构建身份排查

2026-11-28，用户指出全部95个镜头应各自恢复原保存的分析窗口和排列。本轮只排查工作区与实际运行构建，没有修改光学算法、窗口模板或用户数据。

只读进程检查发现，用户运行的是旧工作区 `D:/Projects/opticalsystem/src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.App.exe`。程序启动于21:44，程序集产品版本为`1.0.4+fad8288ebe49a871d04921a6cedcc376420b8c27`；其App程序集没有`SequentialExampleWorkspace`类型，旁边也没有`Examples/Sequential/workspaces.json`。因此该构建没有95份镜头的窗口恢复能力。早期诊断读了这份旧工作区，随后根据实际功能与进程身份改到现有新版工作区核对，未在旧目录重复实现功能。

已有新版工作区为`D:/Projects/opticalsystem-ci-repair-20261121`，提交身份`061bac2d1182ce850c305a9ccadb785b74ae0bed`，另有其他任务的未提交改动，未在本轮暂存或改动。新版包含95份模板、464个窗口，支持各镜头独立的分析组合、实例、编辑器、停靠分组及已记录设置。未支持的窗口保留既有明确提示，不凭显示标题选择算法。

在新版的默认App输出目录执行普通Release构建：0警告、0错误。再运行现有两个定向用例：`AllPackagedPrescriptionsOpenTheirOwnSavedWindows`实际遍历95个文件，核对464个文档、实例和类型；`TiltedImagePlaneRestoresDistinctImageWindowsAndTheRecordedDockGroups`核对多个图像窗口的独立显示设置、分组及显式布局槽往返。最终2/2通过，无失败或跳过。[原始测试日志](tests.log)、[TRX](results/sample-workspaces.trx)、[运行与新版文件身份](build-identity.json)。这不是95镜头的数值精度矩阵，也没有声称所有原始分析参数已全面等价。

正确的已验证启动程序：`D:/Projects/opticalsystem-ci-repair-20261121/src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.App.exe`。当前运行的旧程序未关闭、未重启、未覆盖；没有创建前台测试窗口或改快捷方式。用户切换到正确程序后，从文件→示例打开镜头即可使用该版本已有的逐镜头窗口记录。
