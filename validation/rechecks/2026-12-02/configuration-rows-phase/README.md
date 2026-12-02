# 三维结构分行、左对齐与表面镀膜相位

用户限定先完成结构分开展示，再修正相位曲线，其他截图差异不在本次范围。随后确认各行应按光学内容左对齐。实际输入沿用内置 `Zoom systems/Mirror zoom.zmx` 的五个结构和保存的分析设置。

## 结构显示

三维布局选择所有结构时默认分行，设置中的“结构排列”可切回叠加。以 typed 结构编号拆出同一冻结场景中的原始表面、镜片和有向光线；共享观察方向、物理拟合中心与比例，再在投影后加入行偏移和左对齐的水平偏移。左边界来自每行保留几何和完整光路的投影，不改处方、全局点、活动结构或光线方向。单结构、二维布局和实体模型维持原排列行为。分行沿用当前视场／波长／结构颜色，编号和共同尺度参与 PNG。

最终分行画面及 PNG 在 `rows-left/`；`rows/` 为左对齐纠正前的初轮画面。`existing/` 和 `geometry/` 是原结构选择、相机、镜片边缘及共享绘制回归。每组包含现有五主题与中英日代表设置；异世界仍使用其既定英文和字体。没有把离屏截图当作新的原生 DPI 认证。

## 相位定义

正式薄膜引擎采用 `n+ik, exp(-iωt)`，反射幅度采用 `p=s×direction` 的正交光线基底。原分析直接取该振幅的辐角，混用了追迹和图表定义。现在表面镀膜相位图表／数据表采用 `exp(+iωt)` 的切向电场：

- 反射 S：`arg(conj(r_s))`。
- 反射 P：`arg(conj(-r_p))`，包含反射后 p 方向反转。
- 透射：`-TransmissionPhaseRadians`。

主值取 `(-180°,180°]`；零反射幅度仍留空，跨分支仍断线，90° 仍保留开放端点。相位约定随结果元数据提供。求解器、真实 Jones 传输及 R/T/A 没有改变，不增加膜厚的 ray-equivalent 换算。

实际 `MIRROR.coating.json` 保存的是空气到 `n=0.7, k=7` 的无有限层铝基底；550 nm、表面 3 的 S/P 正入射相位均约 163.895°。S 随入射角趋向 180°，P 趋向 0°。`phase/` 保存实际分析窗口与 PNG。解析对照直接使用负虚部材料的 Fresnel 边界方程，并覆盖其他金属、裸玻璃、独立吸收层 Airy 解、膜厚／波长／角度变化、Brewster 零点及绕相断线；不从截图拟合数值，也不按示例名称选择算法。

官方定义说明采用负传播相位及吸收材料负虚部，并区分反射的 S/P 相位基底：[Definition of Polarization Terms](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Definition_of_Polarization_Terms.html)。该分析按反射面计算反射相位，其他面计算透射相位：[Phase vs. Angle](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Phase_vs_Angle_coatings_polarization_and_surface_physics.html)。从本程序基底到图表基底的转换由上述定义和本地求解器合同推得，并以独立解析式验证；用户提供的原生截图仅作视觉对照，没有新的原生数值捕获或全量精度矩阵认证。

## 过程记录

`rows-initial.trx` 保留最初 28/30 的结果；两个失败是窄窗工具栏旧断言未允许原生视图菜单后的正常换行。调整断言后 `rows-verified.trx` 30/30 通过，未修改该工具栏。

相位早期 TRX 保留了测试参考方程遗漏 P 入射导纳、绕相控制膜厚未跨越半周期及十进制中点舍入断言的失败。修正测试定义后采用绝对误差：未格式化相位 ≤1e-10°，G12 表格 ≤1e-9°。这些修正未改变正式求解器或为本例拟合曲线。一次最终编译因另一任务的只读验证锁占用测试程序集而退出，等待其正常完成后继续；未关闭任何用户或并行任务进程。

最终 `rows-left-phase-final.trx` **125/125 通过，0 失败／跳过**：结构选择及左对齐 30、镀膜相位及既有相干传输 52、共享三维绘制 43。对应日志及 `verification.json` 记录最终身份，重复执行不累计。正常 Release 使用既有目录与统一启动入口，Prepare 0 警告／错误，保留 95 示例／464 窗口；构建回执见 `release-prepare.log`，只读复核见 `release-verify.json`。三语检查 5105 条、4380 个 UI 出现位置，零缺失／错误，见 `localization-check.log`。
