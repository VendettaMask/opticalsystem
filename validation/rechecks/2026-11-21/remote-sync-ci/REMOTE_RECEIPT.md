# 远端同步回执

检查时间：2026-11-21 19:37（Asia/Shanghai）。这是当时状态，运行后续结果以 GitHub Actions 为准。

- `main` 已正常推送至 `fad8288ebe49a871d04921a6cedcc376420b8c27`；新测试标签 `v1.0.4-test.20261121` 指向同一提交。未强推、未覆盖旧测试标签和附件。
- [远端打包 44899481135](https://github.com/VendettaMask/opticalsystem/actions/runs/44899481135)：准备步骤 `plan` 成功，Windows x64、Windows ARM64、macOS ARM64 三个打包任务排队等待 runner。尚未完成打包，尚无新安装包发布结论。
- [main CI 44899424337](https://github.com/VendettaMask/opticalsystem/actions/runs/44899424337)：仍在运行。主工程构建、三系统文档、macOS/Linux 翻译目录、漏洞审计、性能冒烟、STEP 示例生成已通过；Windows 翻译及主测试、模块测试、格式等仍在执行或排队。
- 新 CI 的三个 `Frozen evidence` 任务均失败，实际失败步骤为 `Verify consolidated evidence and test alias guards`。Windows 作业 ID 为 `136832008188`、macOS 为 `136832008264`、Linux 为 `136832008302`。原日志在冻结检查测试 28/28 和 Git 冻结检查测试 22/22 通过后，由 `EvidenceAliases.ps1:128` 报出 `Unmapped duplicate evidence`，退出码 1。不能将其解释为冻结参考损坏或网络问题。
- 重复文件示例：`all-output-visual-comparison/representative-six/zoom-lens/zemax/capture-attempt-01.zpl` 与 `capture.zpl`；`afocal-lateral-color/independent-directions.json` 与 `independent.json`；此前未登记的 `2026-11-07/menu-folded-grin/remaining-fixed-rays.csv` 与 `menu-remaining-eight/remaining-fixed-rays.csv` 仍在报告中。
- 此次核查没有删除证据、关闭门禁或放宽数值阈值。旧 CI 的数值、模块、格式问题见同目录 README；旧结果不能当作本次新运行最终结果。
- 本次提交后，其他并行任务继续修改工作区；这些后续修改保留在本地。暂存区为空，不将并行任务后续改动混入此提交。

最初拟替换旧测试发布附件的操作被自动审批拒绝，原因为没有明确授权覆盖已有附件。已改用新的日期测试标签；旧附件保留。
