# 评价函数剩余项：计算接通与功能复验

当前结果：新增 24 项受限可执行，登记为 365／383 项；18 项仍保留（11 项已知功能、2 项定义待核实、5 项 Unused）。完整参数、物理条件、导入限制与未完成机制见[本批契约](../../../../docs/MERIT_ANALYSIS_OPERANDS_2026-11-30.md)。没有新增商业环境或原生捕获，不能将本地解析检查当作全模式商业等价认证。

## 最终检查

- [connected-final.trx](connected-final.trx)：**389 通过，0 失败，0 跳过**。包括全部新增族、真实 DLS、物理傅科／面积光源、快照／项目往返、有损导出保护、正式公差、注册目录、语言切换和类型颜色。[过滤器](test-filter.txt)明确排除下述已有镀膜实验室窗口问题，不把它记为本次通过。
- [presentation-ghost-final.trx](presentation-ghost-final.trx)：36 通过，包含双层四分之一波膜的双反射功率、原生评价函数编辑器和类型行色。鬼像功率独立式为 `(1-Rfront) * Rback * Rfront * (1-Rback)`，前后镀膜不同，四项不可误写成前透过率的平方。
- [glass-image-connected.trx](glass-image-connected.trx)：37 通过；[calibrated-registry.trx](calibrated-registry.trx)：74 通过。均被最终汇总覆盖，不相加冒充独立通过总数。
- 默认 Release 使用正常 `src/OpticalSystemDesign.App/bin/Release/net10.0`，构建零警告、零错误；[准备日志](release-prepare.log)、[入口只读检查](launcher-check.log)及[三个交付／测试程序集身份](checks.json)单独保存。入口核对 95 份示例和 464 个窗口配置。不创建替代程序输出，不启动／关闭用户窗口。
- 本地化最终检查为 4828 条译文、4250 处静态 UI 文本、0 缺失、0 错误。新评价标题和简述及实际编辑器语言切换另有定向断言；静态提取计数不代表全部动态帮助均已认证。
- 工作区随后有一处并发界面资源更新，旧启动回执正确报失效；[389 项之后、界面更新之前的 Prepare 身份](full-regression-build.json)保留。本批计算源码没有后续改动，更新后的 App 另跑[31 项编辑器、参数、行色与分析界面回归](latest-ui-final.trx)全部通过，再刷新正常 Release；最终三个交付程序集与最新测试副本逐个核对一致。此阶段回执不冒充原始 TRX 的程序集哈希采集，31 项与前述用例有重叠，不相加报告独立通过总数。

独立数值包括：有限自由传播有符号像差，椭圆反射器的真实超半球分支，单位倍率面积光源能量与矩，斜入射光程和光束传递，双目同像点角，傅科逐像素 RMS，正式公差未经格式化的三个数值，平行板 Fresnel 鬼像及独立有理近轴矩阵，真实玻璃目录三维距离和 F-θ 连续扇形的解析切线投影。

## 保留的失败与修复过程

这些记录不删除，也不修改旧容差来制造通过。

| 原始记录 | 发现／原因 | 后续状态 |
| --- | --- | --- |
| [biocular-initial.trx](biocular-initial.trx) | 测试快照序列化未允许无限物距 | 修正测试序列化选项；双目及不可变性检查通过 |
| [glass-image-initial.trx](glass-image-initial.trx) | 新导入夹具遗漏 `MODE SEQ` | 补正确源声明，未改导入器校验 |
| [calibrated-registry-initial.trx](calibrated-registry-initial.trx) | 三项测试修改厚度后未按模型契约重建坐标；目录断言仍把 DISC 当保留；已有坐标依赖文本导出保护与旧测试期望不符 | 测试调用正式 Renumber；目录期望按实际接通更新；旧坐标用例验证明确拒绝有损导出及原生往返，不撤销既有保护 |
| [connected-before-presentation-fixes.trx](connected-before-presentation-fixes.trx) | 公差两种类型的散列色阶碰撞；动态分析／报告文本缺译；镀膜实验室切换语言后仍有中文 | 前两项已修复并复验；最后一项按下述范围保留 |
| [presentation-ghost-initial.trx](presentation-ghost-initial.trx)、[coated-ghost-initial.trx](coated-ghost-initial.trx)、[coated-ghost-final.trx](coated-ghost-final.trx) | 鬼像新增独立检查先有膜厚整数除法，随后解析式误将不同前后界面的透过率都作为前界面值；最后一份文件名虽含 final，内容仍是该失败阶段 | 修正的是独立参考夹具／解析式，未改物理追迹；真实双层膜功率在 36 项和 389 项最终记录中通过 |
| [export-initial.trx](export-initial.trx) | 新导出保护的 GAOI 夹具未提供其八槽中的两个扩展槽，被原有快照完整性检查正确拒绝 | 补全夹具六个 Data 槽，不放宽验证；16 个导出保护用例及完整 389 项复验通过 |

`PresentationLocalizationTests.RealLaboratoriesDatabaseAndEditorsBindVisiblePresentationOnly` 仍在镀膜实验室 MainWindow 的语言往返中失败，文字包括“正面镀膜”“忽略另一面”等。此窗口实现未被本批修改，失败保存在上述汇总及中间记录中；追加字典未解决其控件回绑定问题。本轮实际优化编辑器另用 `ConnectedOperandTitlesAndTheRealOptimizationEditorUseTheSelectedLanguage` 验证，未以实验室失败的检查冒充通过。

曾有同一测试输出被后台 testhost 49724 占用导致复制失败，未进入测试执行；释放后在原输出重试，未杀进程、未改输出目录。用户已明确保存并关闭主程序，后续只执行离屏检查和 Prepare。

## 证据边界与来源

不运行无关的完整 95 镜头精度矩阵，不修改提交的基准，不再生外部历史比较，不发布安装包。RGLA 限单模型面；DISC 明确使用本地相对极小极大校准；斜高斯、鬼像、TOLR 等保留各自物理条件和模式限制。未核实外部列保持只读，原禁用状态不擅自开启。

主要定义与原始 URL 见[本批契约的来源](../../../../docs/MERIT_ANALYSIS_OPERANDS_2026-11-30.md#来源与验证)。Gradient 5 斜率同号条件图保存在 [sources/lptd-conditions.png](sources/lptd-conditions.png)，它不能证明尚未公开核实的 LPTD 标量残差定义。
