# Windows PowerShell 本地构建日志编码

`scripts/local-desktop.ps1` 的实际构建函数在执行原生 `dotnet` 命令期间使用 UTF-8，结束或抛出错误后恢复调用者的控制台编码、管道编码和工作目录。还原／构建退出码、构建中断标记、成功回执以及启动守卫保留。

## 验证

使用 Windows PowerShell 5.1.26100.9818 执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/tests/local-desktop-encoding.tests.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/tests/local-desktop-inputs.tests.ps1
```

- [编码检查](encoding-ps51.json)：17 项通过。临时原生 EXE 向 stdout 写入实际 UTF-8 中文字节；CP936 控制组复现乱码，再执行从生产脚本 AST 提取的同一个构建函数。成功、还原退出 23、构建退出 23 均保持中文、退出码及调用环境；失败保留 pending 且无成功回执。仅示例清单、源码摘要、载荷枚举及 Git 身份使用固定测试替身，不运行产品或写入正常构建目录。
- [源码变化检查](inputs-ps51.json)：14 项通过。包含未变化跳过、源码／引用项目／资源／依赖变化触发，以及失败、中断和并发修改不能继续启动。
- [产物守卫](receipt-guards-ps51.json)：8 项通过，其中 7 类缺失／混用／中断状态拒绝；实际正常回执含 95 个示例、464 个窗口。

用户提供的 `Output workspace profiles differ` 提示表示输出中的示例窗口记录需要更新，不能单凭该提示认定构建失败。修复前只读核验曾确认源／输出窗口记录 SHA256 相同，并成功核对 95 个示例、464 个窗口。后续程序退出后，已通过统一入口完成正常 Release 构建和回执校验；Windows PowerShell 5.1 的实际 CMD `--check` 入口通过，未打开界面。详见[最终正常输出记录](../nsc-inspector-polish/README.md)。
