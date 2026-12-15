# 非序列原始评价函数的只读窗口

非序列对象编辑器只在原件含评价记录时显示“原始评价函数”，与导出原件并排。打开窗口后，应用服务在工作区锁内取得场景和材料快照，后台求值，保留原行号、源行、顺序、单位、目标和权重。窗口使用原生只读表格，窄窗可水平滚动。选中行的说明可单独选择、复制。无数值的行保持空白，BLNK 用户注释不翻译。计算沿用公共进度卡，可中止，关闭窗口会取消。场景修订号改变后清空上次结果。

## 复核入口

终版正式 Release 应用和常规测试目录的 App、Application、Core 三份程序集 SHA-256 分别一致。下列窗口和应用服务测试 5 项、目录完整性测试 1 项共 6 项通过。截图已逐张核对。初版说明列自动分配剩余宽度，在 470 DIP 的窗口中会把中间数值列压缩至不可见。现改用随全局字号缩放的说明列宽度和原生水平滚动，保留当前行的完整可选说明，测试同时检查实际列宽。

- [应用服务及窗口回归](../../../../../tests/OpticalSystemDesign.Tests/NonSequentialMeritWindowTests.cs)用已归档评价记录的单光源控制，检查任务启动后修改探测器的位置不会污染本次快照，重新求值按当前场景从 2 W 变成 0 W。撤销、重做及保存重开仍使用原始评价记录。用可控的等待任务分别检查中止按钮和关闭窗口的令牌传播。
- Lightning Trace Optimization Demonstration.ZMX 保留全 7 行。NSLT 显示未支持，依赖它的 NSDD、OPGT、NSDD 三行显示已阻断，不把普通追迹结果填入。通过对象编辑器的实际按钮打开，核对 [浅色中文](zh-CN.png)、[窄窗深色英文](en-US.png)、[浅色日文](ja-JP.png)，检查动态行引用、用户注释、工作区修订变化和输入不回写。
- [自由曲面实际求值](freeform-en-US.png)打开 Freeform optimization.zmx 的 17 行记录，按原件光源 2 完整发射 100000 条分析光线。第 7 行角度 RMS 半径 48.6174°，第 9 行总光通量 0.990610 lm，第 10 行倒数 1.00948 lm⁻¹。三项 FREZ 同时保留约束前的量、模式、目标和 mm 结果。此项核对读数经应用服务准确显示，未作外部原生数值认证。
- [Core 求值回归](../../../../../tests/OpticalSystemDesign.Tests/ZemaxNscMeritTests.cs)独立覆盖原件行语义、选择光源、清空、范围和几何极值。窗口只显示已实现的求值范围，未提供原生优化、LightningTrace 或原文件写回。

在仓库根目录使用正式 Release 的测试程序集。TEMP 和 TMP 指向 D 盘现有临时目录。可将 NSC_MERIT_CAPTURE_DIR 指向新的截图目录，保留已有证据。

```powershell
dotnet vstest tests/OpticalSystemDesign.Tests/bin/Release/net10.0/OpticalSystemDesign.Tests.dll '/TestCaseFilter:FullyQualifiedName~NonSequentialMeritWindowTests|FullyQualifiedName~LocalUiCatalogTests.BundledCatalogHasCompleteLanguagesAndPreservesSlotsNumbersUnitsLinksAndFormulas'
```
