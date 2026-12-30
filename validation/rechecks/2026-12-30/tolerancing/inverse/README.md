# 反向灵敏度

使用原制造示例、用户定义视场、RMS 光点半径、采样 3、1 次 DLS。原生 [采集程序](Capture.cs) 按组名分别执行 InverseLimit 和 InverseIncrement。ZTD 的 Min 和 Max 保存的是原始公差，重算后的公差值取原生报告的两个端点栏，保留报告打印精度。评价值使用 ZTD 的名义值加变化量，单位 cm。

| 模式 | 收紧端点 / 端点总数 | 长度最大差 mm | 角度最大差 ° | 光点最大差 µm |
| --- | ---: | ---: | ---: | ---: |
| [上限 17 µm](InverseLimit.csv) | 23 / 96 | 1.099 × 10⁻⁷ | 1.638 × 10⁻⁶ | 9.038 × 10⁻⁶ |
| [增量 2 µm](InverseIncrement.csv) | 33 / 96 | 4.224 × 10⁻⁷ | 9.859 × 10⁻⁷ | 9.038 × 10⁻⁶ |

两个模式的无量纲公差最大差为 1.01 × 10⁻⁹ 以内。误差为本程序减原生结果。每项两个端点独立判断。运行 [Recheck.ps1](Recheck.ps1) 会从公开服务入口重新分析原处方，使用 [极限](InverseLimit-native.csv) 和 [增量](InverseIncrement-native.csv) 表做比较。
