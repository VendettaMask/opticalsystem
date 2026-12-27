# 制造示例的原生灵敏度参考

2026-12-27 在有许可的 OpticStudio 26.1.0 中以独立实例读取打包示例 `Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx` 原始副本。两个文件直接来自 ZOS-API 的 ZTD 数据查看器。原文件的 F/8 和 MAZH 求解都保留，未强制光线瞄准，采用用户视场、多色 RMS 光点半径、采样 3、线性差分、全部重算。

- `zos-3-0.csv` 忽略补偿器。
- `zos-3-1.csv` 启用第 5 面厚度补偿器并执行一次 DLS 迭代。

position 从 0 开始，对应公差编辑器的行号为 position + 3。前两行 COMP 和 TWAV 是控制行。min、max 按各操作数的原始单位记录。nominal、delta_min、delta_max 的单位均为厘米，最后两列是有符号的变化量。更新参考时，应使用外部原生工具重新采集，核实处方哈希、参数和行序，避免把待测应用输出当作参考。

[逐项对照及采集记录](../../../../validation/rechecks/2026-12-27/manufacturing-sensitivity-fixed/README.md)
