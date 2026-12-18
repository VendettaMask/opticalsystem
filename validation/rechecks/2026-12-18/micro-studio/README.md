# 微纳光学设计工作区复查

2026-12-18，Windows，Release。使用 Avalonia 离屏绘制原生窗口。沿用主窗口标题栏、功能区、主题图标与系统属性分组，在 1586 × 992 和 1280 × 800 检查布局。运行中切换主题并检查视图和光谱重绘。

[深色](studio-Dark-zh-CN.png) · [Lumen](studio-Lumen-zh-CN.png) · [Pixel](studio-Pixel-zh-CN.png) · [Isekai](studio-Isekai-zh-CN.png)

[中文默认窗口](studio-zh-CN.png) · [1280 × 800 编辑后](edited-zh-CN.png) · [英文](studio-en-US.png) · [日文](studio-ja-JP.png) · [光栅级次](grating-zh-CN.png) · [槽深扫描](depth-zh-CN.png)

## 复查步骤

1. 分别从[顺序](Sequential-zh-CN.png)和[非序列](NonSequential-en-US.png)工作台的实验室打开微纳光学设计。重复点击只打开一个从属窗口。关闭后，主工程快照不变。
2. 在默认 7 × 7 阵列尝试把半径改成 200 nm，检查相邻单元重叠时拒绝应用。再把半径改为 80 nm、X 数量改为 5，应用、撤销和重做。检查四视图、基底厚度、窗口缩小后的应用按钮和中文参数扫描入口。
3. 打开数据表检查 301 个示例点。光谱、数据表和场景设置仅用于设计预览。FDTD、RCWA 和场分布未接入。场景文件不含光谱数据。
4. 进入分析页打开光栅设计与仿真，反算周期、切换反射和透射、修改扫描采样数。周期无效时清空旧结果并禁止导出。分别保存再读回[结构工程](array.micro.json)与[光栅工程](splitter.grating.json)，检验不完整文件和跨类型文件会被拒绝。另见[光栅 CSV](splitter.csv)。

## 数值与界面测试范围

- `NanoSceneTests`、`LaboratoryRibbonTests` 覆盖阵列坐标、输入校验、文件往返及上述窗口操作。未自动操作系统文件选择器。
- `GratingDesignTests` 的 G01–G05 检查周期反算、正负级次、斜入射、传播与截止等状态。波长 500 nm、正入射、空气中一级偏转 30° 对应周期 1 μm。
- S01–S04 对照 32768 点独立复数积分和逐点槽深计算。理想等占空比 π 相位屏的正负一级各为 40.528473%。U01–U03 检查文件与导出、非法参数、传播方向与两种追迹模式的 Y、Z 分量。
- 一并复查本地化、紧凑工具栏、实验室窗口复用和相关非序列追迹。范围限于上述实现和标量模型，未进行全波求解或实物效率验收。
