# S4 与 Meep 独立验证输入

本目录保存原远端分支 `validation/s4-meep-20261218-01a22251` 的 30 个独立验证提交所对应的最终输入。分支末端提交为 `3d605cde2`。合并时仅将 `inputs/`、`run-reference.sh` 和原工作流归入此目录，未修改其计算参数。Git 合并保留了完整提交历史。

`inputs/` 包含斜入射周期结构的 Meep 控制文件、S4 Lua 输入及几何检查脚本。`run-reference.sh` 在临时 Ubuntu 环境中按固定的 S4 源码提交和 SHA-256 下载参考程序，再运行指定输入组。`wave-check.yml` 是原分支的工作流快照，保留供审计，不在主线自动执行。主线的结果摘要与其他复核资料位于相邻的 `micro-interfaces/`、`micro-yee/` 等目录。

复现时从本目录运行 `bash run-reference.sh s4-low`，并先安装脚本头部列出的系统依赖。运行会创建 `results/` 和临时工作目录。本次分支合并仅检查源文件和脚本位置，没有重新运行 Meep 或 S4，因此这里不新增数值一致性结论。
