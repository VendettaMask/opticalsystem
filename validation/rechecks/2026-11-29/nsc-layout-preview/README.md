# 非序列对象编辑器的布局光线

用户提供的 Color Fringes 场景中，嵌入三维模型仅有几何，没有显示光线。原编辑器将 `ShowRays` 设为 false，也没有准备布局会话；独立三维查看器已经提供该能力。

## 修改

- 三维模型及视图设置默认显示光线，使用已有的 `PrepareLayoutSessionAsync` 和实际场景渲染器。追迹沿用光源的布局射线数，复用未过期的布局会话，不改变源参数、工程身份或修订。
- 布局会话与完整分析会话分开。显示布局不会执行百万条探测器分析，也不会用示意直线替代计算路径。准备失败仍显示几何和错误信息。
- 对象修改、导入或文件切换取消旧请求，随后准备新场景；退出面板取消未完成请求。表格视图或隐藏光线时不自动追迹，再显示时按需刷新。搜索、选择及隔离保留物理场景和已有结果。
- 自身布局会话通知不取消当前准备任务，也不触发反复追迹。状态显示独立布局分支／线段数量及分析状态，跟随中文、英文和日文切换。

## 验证与输出身份

测试入口为 `tests/OpticalSystemDesign.Tests/NonSequentialLayoutPreviewTests.cs`，并选择已有的非序列场景工作区、组织、独立三维查看器、布局复用和过期隐藏检查。使用正常 C# 服务与 Skia 渲染器，测试窗口均为离屏窗口。

正常输出被用户运行中的 PID 4672 占用。首次普通构建在依赖文件复制阶段失败，没有测试结果；没有结束用户应用。沙箱中的一次 `--no-build` 测试未能与 testhost 建立连接，保留为 [sandbox-host-aborted.trx](sandbox-host-aborted.trx)，不计为通过或产品功能失败。随后允许本机 testhost 通信，使用 `.tmp/nsc-layout-preview/tests/` 独立输出完成定向验证；共享源码更新中的一次临时编译错误保留在 [concurrent-source-build-failed.log](concurrent-source-build-failed.log)，对应源文件修复后重试通过。

最终独立 Release 构建无警告／错误，[23 项定向检查全部通过](focused-final.trx)，其中新增 7 项覆盖原始场景、截图中的 250 条布局光线、普通点源、对象修改／重新导入期间取消与替换、面板关闭、表格返回及显示开关。显示状态完成中文／英文／日文往返；五主题既有复杂工作区检查也通过。[最终命令输出](focused-final.log)

[Color Fringes 回执](color-fringes-preview.json)记录 250 个分支、1000 段及 250 条实际显示路径，源中百万条分析设置保留且未创建分析会话。已检查[显示光线的实际 PNG](color-fringes-with-rays.png)及[隐藏光线的对照 PNG](color-fringes-without-rays.png)。[词库检查](localization-check.txt)为 4663 条翻译、4143 处提取，0 缺失／错误。源码检查前后哈希一致，记录在 [final-source-hashes.json](final-source-hashes.json)，实测程序集身份在 [tested-binaries.json](tested-binaries.json)。独立临时运行输出在验证完成后删除，只保留结果、身份和截图。

此处是布局功能与交互验证，不新增光学数值对照。最初正常输出被用户程序占用；后续程序退出后，已随属性栏优化通过统一入口完成正常 Release 构建，并在正常输出的 24 项定向检查中复验布局功能。95 份示例／464 个窗口的两条启动入口校验通过，见[最终正常输出记录](../nsc-inspector-polish/README.md)。未关闭或重启用户程序。

命令中的筛选范围：

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --disable-build-servers -m:1 -p:OutDir=D:/Projects/opticalsystem/.tmp/nsc-layout-preview/tests/ --filter '<上述定向用例>' --logger 'trx;LogFileName=focused-final.trx' --results-directory validation/rechecks/2026-11-29/nsc-layout-preview
```

设置 `OPTICAL_NSC_LAYOUT_PREVIEW_EVIDENCE` 为本目录，保存实际 Color Fringes 模型在显示／隐藏光线时的 PNG、布局数量与程序集路径。另有[构建日志编码检查](../local-build-encoding/README.md)。
