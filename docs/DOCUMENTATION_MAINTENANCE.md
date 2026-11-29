# 文档生命周期与检查

现行索引是 [docs/README](README.md)。使用说明描述当前可操作行为；日期报告保留该阶段的输入、结果和失败，当前问题和最新运行分别由[问题清单](OPEN_ISSUES_2026-10-08.md)及[状态页](CURRENT_STATUS.md)串联。原始材料、实际用户文件和第三方通知不作普通产品指南改写。

## 更新与退役

1. 从当前源码、参数契约和已有验证记录核对指南正文。更新已实现项、默认值、格式/算法身份、操作入口和明确边界；不能只在过时内容前追加一条“历史”提示而继续给出错误的当前指令。
2. 计划按实际状态分类：未完成的任务保留在现行区；已交付的阶段记录进入历史索引，当前操作由稳定指南维护。带日期不自动表示历史；日期较早也不自动表示无效。
3. 删除前检查代码、脚本、其他文档和回归输入的消费者。若没有独有证据、已被完整替代且无需继续消费，可删除旧文件并修复来链；记录替代项与原因。仍有独有失败、用户原始要求或当前测试输入的材料按实际关系保留。
4. 冻结、baseline 或 before/after 标签不是永久豁免。若要退役重复的资料或容器，先按完整文件/归档条目哈希核对替代物，保留一份权威载荷。收据只保存身份、差异和关系，不重复复制整套数据或运行时。
5. 不因文档整理重新认证光学结果、合并不同阶段通过数、扩大商业软件等价结论或修改原参考/容差。

[生命周期清单](documentation-lifecycle.json)列出日期规则的显式例外和已删除文档的替代关系。新增活动计划、历史化或删除后同步该清单。检查器拒绝失踪的活动计划、冲突身份、重新出现的废弃文件和丢失的替代文档。

## 本地检查

```powershell
pwsh -NoProfile -File scripts/verify-documentation.ps1 -Strict -OutputPath artifacts/documentation.json
pwsh -NoProfile -File scripts/tests/verify-documentation.tests.ps1 -OutputPath artifacts/documentation-tests.json
```

检查包含版本化和未忽略文档清单/哈希、现行及历史指南的 Markdown 链接/锚点、HTML href/src/srcset、代码围栏、现行正文重复及生命周期。生成报告归为证据；PDF/Word/ODT 只登记指纹，不将二进制当 Markdown。远端网址不在此脚本中联网核验；原生参考、证据及第三方内容需要另按其消费者和归档关系评估，不能把静态检查等同于全部内容正确。

自动脚本不能判定一句功能说明是否已过时。此前的 [2026-11-02 维护记录](../validation/rechecks/2026-11-02/documentation-maintenance/README.md)保留逐份去向、修改/删除原因、覆盖范围和仍需人工判断的边界；本轮记录见下节。

## 三语应用内帮助与 PDF 同源维护

`UserGuidePanel.cs` 维护操作帮助，`UserGuidePanel.Computation*.cs` 维护计算章节，`UserGuidePanel.CalculationCoverage.cs` 将规范分析键映射到章节。每次编辑同时维护中文、英文和日文；UI 与 `UserGuidePdfExporter` 直接使用同一份章节对象，不另写一套 PDF 正文。截图是明确日期的实际界面，旧截图不自动代表当前 UI。

公式源是 `Assets/UserGuideMath/formulas.json`，离线 SVG 和公式清单由 `tools/user-guide/build-formulas.cjs` 生成。仅改正文时不重做公式资源；公式变化必须同步轮廓、清单和数学附录。字体遵循[统一字体策略](TYPOGRAPHY.md)。

覆盖表从当前目录及 switch 映射生成，不依赖某一历史审计：

```powershell
node tools/user-guide/write-coverage.cjs
# 有本次真实运行审计时，可附加交叉核验：
node tools/user-guide/write-coverage.cjs <本次审计目录>/coverage.json
```

运行 `UserGuidePanelTests`、`UserGuideMathematicsTests` 检查搜索/导航、当前命令和分析入口、章节、公式资源及取消保护。环境变量 `OPTICAL_SYSTEM_DESIGN_GUIDE_PDF_DIR` 指定三语计算 PDF 输出目录，`OPTICAL_SYSTEM_DESIGN_GUIDE_PDF_AUDIT_DIR` 指定本次覆盖审计目录。将已完成的实际 PDF 交给检查工具：

```powershell
python tools/user-guide/inspect-pdf.py --input-dir <本次PDF目录> --output-dir <本次渲染核对目录>
# 同时核对完整指南时，用另一输出目录：
python tools/user-guide/inspect-pdf.py --kind complete --input-dir <本次PDF目录> --output-dir <完整指南核对目录> --command-audit <实际注册命令与导出审计.json>
```

PDF 核验是开发工具，需独立 Python 环境中的 `pypdf`、`pypdfium2` 和 `Pillow`，不进入产品运行依赖。检查器核对章节文字并渲染三语页面，输出缩略总览及改动章节的大图。必须复核页面断行、字体、公式和图文边界；文本可抽取不等于排版正确。新运行使用独立目录，保留日志和结果，不覆盖历史导出或冒称数值精度通过。2026-11-21 的文档同步范围与实际检查见[本轮记录](../validation/rechecks/2026-11-21/documentation-system-sync/README.md)。

完整指南的命令参考来自实际注册的 `ActionManager`，导出时必须传入该动作集合；空集合仅适合计算章节等独立检查，不能作为完整产品命令参考。文档捕获使用隔离工作区，不显示或控制用户的原生窗口。
