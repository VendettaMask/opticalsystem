# 逐波长 FDTD 与分层模态 RCWA

[本次 RCWA 数据](modal.csv) · [本次原始时域数据](bloch.csv) · [本机复算脚本](replay.ps1)

本次运行的是产品 C# 求解器。外部参照使用此前运行的 [S4](../micro-fdtd-resonance/s4.csv)、[Meep 10 nm](../micro-fdtd-narrow/meep.csv) 和 [Meep 20 nm](../micro-fdtd-tilt/meep.csv) 存档。未重新调用外部程序。产品计算不读这些表，也不依赖外部可执行文件。

## 逐波长 FDTD

在“仿真 → 仿真区域”勾选“逐波长 Bloch FDTD”。旧工程和默认光谱仍用宽带脉冲。两者采用不同的斜入射和时间窗处理，不能把此前的宽带精度结论直接用于逐波长模式。

- [交错格与材料更新](../../../../labs/MicroOptics/NanoFdtd.BlochYee.cs)按波长重建复数横向周期相位，依次推进 H、D 和 E。Z 方向的吸收层在电场和磁场各自的位置取样。电场边使用对角项，公共顶点计算圆柱侧壁引起的非对角项。三种材料交界时回到中心采样。参照 Meep 1.25.0 的[场更新顺序](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L60-L113)、[周期边界](https://github.com/NanoComp/meep/blob/v1.25.0/src/boundaries.cpp#L88-L111)、[材料判定与平均](https://github.com/NanoComp/meep/blob/v1.25.0/src/meepgeom.cpp#L919-L1170)、[张量采样位置](https://github.com/NanoComp/meep/blob/v1.25.0/src/anisotropic_averaging.cpp#L220-L253)、[交错分量耦合](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_generic.cpp#L380-L412)及 libctl 的[实体边界](https://github.com/NanoComp/libctl/blob/master/utils/geom.c#L351-L386)和[法向计算](https://github.com/NanoComp/libctl/blob/master/utils/geom.c#L494-L536)。
- [激励和监视器](../../../../labs/MicroOptics/NanoFdtd.Bloch.cs)对每个波长和偏振分别计算空场与样品。零级反射先减入射复场，再取通量。各传播级次包含电磁场的时间半步和空间半格偏移。对照[脉冲源](https://github.com/NanoComp/meep/blob/v1.25.0/src/sources.cpp#L98-L106)及[频域累积](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L244-L288)。以原有振子拟合值在目标频率设置实介电常数和 D 电导率。该近似只对应单一频率，损耗沿用体积分数计算。求解器使用本项目的几何积分、监视面和网格规划，未实现 Meep 的通用几何或完整材料系统。
- 原始数据的 `resolved` 要求每个偏振在前 75% 和完整时窗间的功率差上限不超过 0.01，功率非负至数值容差，T + R 不超过 1.01，空场两端通量之比与 1 相差小于 0.02。该标记不代表网格已收敛。双网格和衍射截止核验另行判断。脚本用 `OriginalSample()` 读取未经核验替换的数值。

### 算例与限制

半径列为 0 表示裸石英平板。厚度 300 nm，入射角 30°，方位角 37°，10 nm 网格。599–601 nm 两个偏振与法布里–珀罗平板解析透射率的绝对差都小于 0.002。对 400 nm 周期、200 nm 线宽、80 nm 高的氮化硅光栅，550 nm 时负一级与零级透射率分别为 0.066785 和 0.867403，十五阶 RCWA 为 0.066479 和 0.866928。600 nm 在截止处，程序另行显示频域复核值。

其余行是周期 300 nm、高 600 nm 的二氧化钛柱，石英基底厚 300 nm。入射角 30°，方位角 90°，亚网格边界打开，固定间距。20 nm 网格、半径 95 nm、568 nm 的 p、s 透射率为 0.71318 和 0.69532。对照 Meep 的 `smooth20` 在 340 µm 时为 0.63632 和 0.63782，后者的 s 偏振仍未通过连续时间窗检查。两边总时长和离散位置存在差异，不能据此判定准确度。600 nm、480 fs 的本机样本也未通过时窗检查。

### 10 nm 网格下的斜入射窄共振

本机采样 527.03 fs，连同传播余量，记录长度约为 ct = 170 µm。表中 Meep 一列采用运行 50499061773 的 170 µm 记录。最后一列列出同一次 Meep 运行延至 1020 µm 的 s 偏振，可用于判断短记录是否充分。各列都是原始功率比。

| 半径 nm | 波长 nm | 本机 p T | Meep p T | 本机 s T | Meep s T | Meep 长时 s T |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 90 | 573 | 0.872257 | 0.875922 | 0.094701 | 0.074323 | 0.062120 |
| 90 | 574 | 0.893969 | 0.896485 | 0.896532 | 1.037278 | 0.995942 |
| 95 | 568 | 0.612583 | 0.586527 | 0.098709 | 0.041290 | 0.082226 |

三个本机样本均未通过时域检查。表中 s 偏振 T + R 依次约为 0.732、0.928 和 0.952。Meep 同一时刻的 s 偏振也未通过功率检查。573 和 574 nm 的脉冲宽度均为 3.2 µm，568 nm 的 Meep 脉冲宽度为 1.6 µm，本机为 3.2 µm。监视面、几何离散及吸收层设置也未完全相同。不能由这批短记录推断窄谷最终深度，或将两种偏振的误差相抵后作为精度结论。

本机还检查了柱底交界的采样规则。较早的半开边界试算在 573、574 和 568 nm 分别给出 p 透射率 0.875139、0.895951 和 0.592831，与存档 Meep 的差距更小，但三个点仍未收敛。当前版本采用 libctl 的闭合实体判定和几何法向。未根据特定波长的误差切换规则。574 和 568 nm 在多项验证并行时分别用时约 61 和 57 分钟，573 nm 在其他任务陆续结束后用时约 9 分钟。这些耗时包含不同程度的资源竞争。

## 分层模态 RCWA

[NanoRcwa](../../../../labs/MicroOptics/NanoRcwa.cs)按矩形谐波截断构造介电卷积矩阵。非均匀层在横向磁场基底求解 QP 本征问题，以出射分支传播后匹配两侧散射端口。均匀层在纵向波矢趋零时使用解析极限。复数非厄米矩阵采用[托管 QR 求解](../../../../labs/MicroOptics/RcwaMatrix.Modes.cs)。参照 S4 提交 `7fd00a23` 的[解析傅里叶系数](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/fmm/fmm_closed.cpp#L75-L146)、[本征模](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/rcwa.cpp#L771-L867)与[散射矩阵](https://github.com/victorliu/S4/blob/7fd00a231610bff51f5c7de5f723e3956eab7453/S4/rcwa.cpp#L890-L1150)。本机使用单位导纳端口、镜面对称降维和自有线性代数实现。

对照使用相同材料表、波长、结构和每轴 ±3 或 ±5 阶截断。每行的误差为 p、s 各自透射率和反射率四个绝对差中的最大值。

| 样品 | 每个阶数的波长数 | ±3 最大差 | ±5 最大差 |
| --- | ---: | ---: | ---: |
| 半径 95 nm 圆柱，正入射 | 56 | 2.83×10⁻¹³ | 1.47×10⁻¹² |
| 边长 160 nm 方柱，30° | 18 | 2.03×10⁻⁸ | 2.03×10⁻⁸ |
| 半径 95 nm 圆柱，30° | 28 | 1.14×10⁻⁸ | 1.29×10⁻⁸ |

204 组中最大差出现在方柱 480 nm 衍射截止处。除方柱 480 nm 和斜入射圆柱 450 nm 两个截止条件，其余点最大差小于 4.6×10⁻¹²。相同截断的一致性不能代替升阶检查。尤其是半径 95 nm、568 nm 的窄共振，较高阶次的谷深仍在变化，见[此前的高阶比较](../micro-fdtd-narrow/README.md)。

## 复算

最终 Release 构建运行 `FullyQualifiedName~Nano|FullyQualifiedName~MicroOptics` 筛选的 108 项自动测试，全部通过，无跳过。测试包含原有宽带 568 和 574 nm 回归。上表细网格逐波长复算单独运行，未计入自动测试。

在本目录用 PowerShell 7 和 .NET 10 运行 `./replay.ps1`，默认复算 204 组 RCWA 和 600 nm 平板。使用 `./replay.ps1 -IncludePillars` 会增加耗时较长的逐波长纳米柱计算。输出写入独立的 artifacts 子目录。回归入口为 [Bloch 测试](../../../../tests/OpticalSystemDesign.Tests/NanoBlochTests.cs)、[模态测试](../../../../tests/OpticalSystemDesign.Tests/NanoModalTests.cs)和[属性面板测试](../../../../tests/OpticalSystemDesign.Tests/LaboratoryRibbonTests.cs)。
