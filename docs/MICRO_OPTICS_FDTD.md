# 微纳光学工作区 · FDTD 运行与核验

2026-12-30 · 周期单元、运行控制与场监视器　[用户操作](USER_GUIDE.md#微纳光学设计) · [运行控制](../src/OpticalSystemDesign.App/Laboratories/MicroOpticsWindow.Spectrum.cs) · [界面测试](../tests/OpticalSystemDesign.Tests/LaboratoryRibbonTests.cs)

## 运行约定

- 进入工作区只显示模型和设置。选择 FDTD 或 RCWA 时应用当前属性，两者共用“运行”和“停止”。独立的一维标量光栅工具仍按原方式更新。
- 新建、打开、载入参考模型、撤销、重做、应用或按回车均不启动仿真。更改计算条件后清空光谱、角度和结果表。已有结果时只改接收锥或读数波长，可复用已有级次。
- 点击“运行”先检查输入和 FDTD 网格。后台任务运行时可浏览模型、查看进度和调整视角。属性、结构操作、文件载入、撤销重做、求解器切换和重复启动均锁定。切换页面后仍可从状态栏停止。
- 停止请求发出后继续锁定，直至计算任务退出。取消不发布不完整光谱。正常结束、停止或报错均恢复编辑。旧进度和迟到的打开文件回调不能覆盖新任务。
- 工程保存模型和设置，包括场监视器和自定义吸收层。光谱、参数扫描与场数据尚未接入工程保存。有限阵列、新几何和布尔运算仍待开发。

## 场监视器

可直接打开[石英光栅示例工程](../validation/rechecks/2026-12-30/micro-meep/silica-field.micro.json)，从第 3 步开始。[运行预览与文件复算](../validation/rechecks/2026-12-30/micro-meep/README.md#石英光栅工程与导出)。

1. 选“仿真 → 参考模型 → 石英浮雕光栅 · 800 nm”，在仿真区域指定 Bloch 波段 600 至 600 nm，选择 FDTD。
2. 打开“监视器 → 场监视器”，勾选“记录电磁场”。选 YZ、位置 0 nm、Hy、p 偏振、600 nm，点击“应用”。模型仍可编辑。
3. 点击“运行”。上方场分布页显示瞬时场。“暂停显示”让当前帧保持不动，后台仿真与场采集继续。任务结束后直接显示所选波长的复数场。可切换场幅值、相位、实部、虚部，或勾选“等比例”按物理尺寸显示。悬停查看采样点的坐标和数值。切换视图不重新运行。
4. 在数据表检查同一波长的时间和网格判定。未通过时场图标记“原始场”，主功率曲线仍留空。通过的是功率和端口检查，未单独判定每个像素的收敛性。

每次可记录一个截面、一个场分量、一个入射偏振和一个采样波长。XZ、YZ、XY 截面的位置分别是 Y、X、Z，单位 nm。横向原点是周期单元中心，基底上表面为 Z = 0。纵向有效区从 −基底厚度 − 边距到光源高度 + 边距。截面横向覆盖单元，采样间距来自细网格。位置超界、波长不在原扫描的取样点中或截面超出资源上限时给出提示。

瞬时图为样品运行时各个采样时刻的场值。宽带实场的瞬时图包含整个脉冲，所选频率只用于频域积分。逐波长计算只在指定波长和偏振的样品推进时更新。每一步都参与积分，界面只排队等待最新一帧，抽帧不会改变频域结果。双网格只保留细网格截面。正入射 p、s 分别激励 Ex、Ey，若结构对称使功率只需计算 p，选择记录 s 仍会独立推进 s 的场。频域数值为 Meep 单位的总场，按源幅值保留，未扣空场或转换成功率，零幅处的相位未定义。相位图把幅值小于或等于本帧峰值百万分之一的点显示为灰色，读数为“—”。这条显示规则不改写复数数据，也不参与收敛判定。切换到 RCWA、取消、失败或修改仿真条件会清除旧场图。

[31 个原版 Scheme 输入和结果](../validation/rechecks/2026-12-30/micro-meep/native/README.md)对照了平板五处 180 个瞬时复数读数，差的模最大 1.40×10⁻¹⁴。另核对斜入射石英板及正入射栅条的 8 个频域复数值，最大差分别为 1.01×10⁻¹⁴、1.25×10⁻¹⁵。这里核对了指定位置，尚未逐像素核对所有截面。

### 单点时域探针

勾选“记录时域探针”后指定 X、Y、Z 和衰减窗口。原点为周期单元中心在基底上表面的投影。探针沿用场监视器的分量、偏振和对应的仿真任务。可与截面分开定位。两者在同一平面且探针落在图内时，截面上显示圆圈。上例可在 (0, 0, 120) nm 取 Hy，窗口 10 fs。

运行结束后在下方“时域探针”页切换场幅值、实部、虚部和衰减窗口。悬停查看原始复数，方向键逐步移动，Home、End 跳到首末步。保留从第 0 步开始的全部样品场。采样时刻遵循 Yee 交错，H 比 E 早半步，所以磁场波形的初始零点在 −Δt/2。仅绘图时按列保留极大值、极小值。

“衰减窗口”显示 Meep 的整数步时间和该窗内的 |F|² 峰值。衰减比为本窗峰值除以截至本窗的历史峰值，历史峰值为零时留空。按原版单精度时间比较，严格超过指定时长时结束一个窗口。末尾不足一窗仍保留逐步记录。单点衰减不能替代端口、网格或截止检查，也不会触发提前停止。工程 v9 保存探针配置，v8 只保存截面配置，两者都不嵌入运行数据。[原版逐步抽查及 52 个窗口](../validation/rechecks/2026-12-30/micro-meep/native/trace-comparison.csv)。

### 网格折射率

在场分布页选择“折射率 n”。同一截面显示所选波长处 Meep 网格上的有效折射率实部，使用各个电场分量的实际材料采样。界面位置先分别插值三个逆介电张量对角元，再由它们的和计算有效介电常数，最后取平方根。该图不使用场幅值或功率。

宽带与固定角度洛伦兹脉冲可悬停查看消光系数 k。逐波长介电张量模式的损耗由 D 电导处理。Meep 1.25.0 的 E 张量查询不包含这部分电导，图上标明“未计入电导损耗”，此时不能从网格折射率图推断材料是否吸收。原有电导仍参与求解。[石英、硅与亚网格的 16 个测点](../validation/rechecks/2026-12-30/micro-meep/native/material-comparison.csv)。

## 高斯脉冲

在模型树“光源 → 平面波”勾选“自定义 FDTD 脉冲”，以 fs 输入高斯源的时间宽度 σ。截止系数沿用工程的 6，脉冲从零开始，峰值时刻为 6σ，约在 12σ 结束。仿真区域的时长改为从源结束时开始计算，适用于空场和样品。网格页显示实际脉冲宽度。使用自定义宽度的工程保存为 v10。取消勾选后恢复存档中的自动脉冲与时长约定。

σ 越大频带越窄，正入射宽带运行可能在波段边缘缺少入射参考功率。脉冲宽度须至少覆盖一个时间步。过长的脉冲可能使步数超过资源上限。正入射时按 Meep 默认实数源推进，非零横向波矢使用复数源。正入射逐波长模式也适用这一规则。此前该模式误用了复数电流，造成示例场幅接近两倍。见[光源对照](../validation/rechecks/2026-12-30/micro-meep/native/README.md#高斯脉冲与源结束时间)。

## Z 向吸收层

在“仿真 → 仿真区域”勾选“自定义 Z 向 PML”。厚度为每端的物理厚度，单位 nm。渐近反射系数默认 10⁻¹⁵，须大于 0 且小于 1。平均拉伸默认 1，不能小于 1。上下两端共用这些设置。自定义时双网格保留同一厚度，按 Meep 的半格规则离散边界。取消勾选后恢复该求解模式的默认厚度。可在“网格”预览实际采用的 PML 厚度。

## 导出 FDTD CSV

仿真结束后进入“文件 → 导出 FDTD CSV”。修改模型后需重新运行。未记录截面或探针时，对应菜单项不可用。导出只读取已完成的结果，采用 UTF-8、英文列名和小数点。长度单位为 nm，时间为 fs，角度为度。所有功率按比例输出，1 表示 100%。

| 表 | 读取方法 |
| --- | --- |
| 光谱与探测功率 | 每波长一行。包含 T、R、1 − T − R、p 和 s 的功率及当前接收锥读数。正入射宽带利用 XY 对称性共用一次功率计算时，shared_by_symmetry 为 True。局部矢量场始终从选定偏振的实测场读取 |
| 衍射级次与角度 | 逐传播级给出 m、n、方向角、功率及是否落在接收锥中。正轴方向的方位角未定义，留空 |
| 原始功率与诊断 | 每档网格独立列出原始值、时域检查和网格功率变化。逐波长模式中可查看两个偏振的失败原因、复场变化、空场偏差和时间步数 |
| 原始复数场与折射率 | 每个采样位置给出 X、Y、Z、频域场实部与虚部及网格折射率。用电导处理损耗时 k 留空 |
| 时域探针与衰减 | 每步一个原始复数。完整窗口的末行另给出窗口结束时刻、峰值、历史峰值和衰减比。磁场的采样时间与窗口时钟相差半步 |

power_check 标记功率检查结果。passed 表示通过已启用的检查，mesh_checked 表明是否进行了双网格核验。cutoff、time_failed、mesh_failed 分别表示截止区、时域未通过和网格未通过。前三个标识列之后，光谱和衍射级次对未通过点全部留空。其余三类表为诊断原值。未采集的量均留空。

## 如何读结果

宽带、逐波长 Bloch 和局部精度核验均只输出 FDTD。移除频域有限差分和 RCWA 补点路径。[截止判定](../labs/MicroOptics/NanoFdtd.Cutoff.cs)沿用原有截止区宽度，同样用于正入射一维周期结构。场推进和边界改为下述 Meep 移植路径。未放宽收敛阈值。

| 现象 | 主曲线和角度探测 | 如何排查 |
| --- | --- | --- |
| 时域检查未通过 | 留空 | 查看时域 T、R 和偏振时窗，延长采样时间 |
| 截止未核验 | 留空，即使时间或网格差异较小 | 检查掠射级与吸收边界，保留原始时域读数 |
| 双网格差异超限 | 留空 | 检查粗细网格和各偏振功率差，减小间距复算 |
| 仅运行一档网格 | 通过时域检查且远离截止的点可显示 | 状态栏注明尚未核验网格收敛。单看功率平衡无法确认精度 |

逐波长数据表的“p 空场差”和“s 空场差”是前后空场通量之比相对 1 的绝对偏差。失败点还会显示“时域未通过原因”，分偏振列出未满足的条件。双网格分别列出粗、细网格的原因。通过条件沿用原值，包括空场差小于 2%，复场相对变化不超过 0.5%，级次功率变化不超过 1 个百分点，单级功率不小于 −10⁻¹⁰，总功率不超过 1.01。自动延长时窗后需要连续两个稳定窗口。通过时间检查仍须另看截止和网格判定。

程序读取时，先检查 `NanoSpectrumSample.Resolved`。未核验点保留原值，`OriginalSample()` 返回截止和网格判定前的时域样本。原始级次不参与未通过点的角度表。旧 `NanoCutoffReview` 中描述外部替代值的字段已删除。独立 RCWA 的阶数、分解和功率检查不变。

## 复算案例

**石英浮雕光栅**　Y 周期 800 nm，宽 400 nm，高 320 nm。选宽带 FDTD，θ = 30°，φ = 90°，记录 250 fs，网格上限 20 nm，勾选双网格。表内 T 是零级透射功率占入射功率的比例，差值上限还检查各偏振、各级次与反射功率。

| 波长 | 20 nm 网格零级 T | 10 nm 网格零级 T | 功率差上限 | 两档时域检查 | 结论 |
| --- | ---: | ---: | ---: | --- | --- |
| 600 nm | 0.709679 | 0.719637 | 1.5697 个百分点 | 均未通过 | (0, −2) 级掠射，同时网格差异超限 |
| 640 nm | 0.363898 | 0.357833 | 6.8449 个百分点 | 均未通过 | 网格差异超限 |

[正负方向复算](../validation/rechecks/2026-12-30/micro-meep/grating.csv)显示，软件居中光栅在 ±30° 的镜像一级透射率之差小于 10⁻¹⁴。两点都保留原始值。与历史[光栅回归](../tests/OpticalSystemDesign.Tests/NanoObliqueFdtdTests.cs)预期的时域稳定和 600 nm 网格差不超过 1 个百分点不符。

**固定角度斜入射**　每个波长分别重建横向波矢，按两种偏振推进复数 E、H、D 和洛伦兹极化，记录最终空场后扣除入射场。取消延迟时间 RK4、模态线性预测和自定义高阶差分。按可用内存与处理器数量并行分配全谱工作，停止请求会中止空场与样品计算，不发布不完整波段。

[原版 24 组输入的逐偏振复算](../validation/rechecks/2026-12-30/micro-meep/oblique.csv)覆盖 168 个参数和波长组合、336 条偏振记录，含 10、20 nm 两档网格和 200、1200 fs 时窗。相同坐标和参数下整面 T、R 的最大绝对差分别为 7.50×10⁻¹⁴ 和 1.69×10⁻⁸。两种偏振均通过时域检查的有 113 组。原版输入保留其横向微小偏移，与上表的居中模型分开核验。

同一光栅用逐波长 Bloch 复测，640 nm 两个入射方向的镜像一级 T 均为 0.16752917，R 均为 0.19193769。20 → 10 nm 的最大功率差在 600 nm 为 1.1561 个百分点，在 640 nm 为 37.5818 个百分点。前者还触发截止检查，两个波长的双网格结果均留空。

**纳米柱的同网格对照**　使用[原版 p 输入](../validation/rechecks/2026-12-20/s4-meep-source/inputs/meep-r95-w568-d50-p.ctl)和[原版 s 输入](../validation/rechecks/2026-12-20/s4-meep-source/inputs/meep-r95-w568-d50-s.ctl)。周期 300 nm，石英基底厚 300 nm，二氧化钛柱半径 95 nm、高 600 nm。568 nm，θ = 30°，φ = 90°，20 nm 网格，Courant 数 0.4。专用[验证入口与网格位置](../validation/rechecks/2026-12-30/micro-meep/README.md)固定仿真盒、源、两监视面和终止时刻，逐窗对比[原版输出](../validation/rechecks/2026-12-20/micro-bloch-grid/meep.csv)。手动建模时软件仍按工程设置规划仿真盒。

| 偏振 | 末窗步数 | 本机整面 T | 原版整面 T | 本机整面 R | 原版整面 R |
| --- | ---: | ---: | ---: | ---: | ---: |
| p | 42,500 | 0.705900018575 | 0.705900018575 | 0.294071566821 | 0.294071566574 |
| s | 127,500 | 0.649550391810 | 0.649550391810 | 0.350130510685 | 0.350130511882 |

[全部 8 个时窗](../validation/rechecks/2026-12-30/micro-meep/comparison.csv)的空场通量最大绝对差 1.53×10⁻¹⁵，整面 T 及 R 的最大绝对差分别为 1.24×10⁻¹⁴ 和 1.20×10⁻⁹。原版以单精度文件存取空场，软件在内存中扣除双精度复场。该复算不涵盖所有时刻的六分量场和空间收敛。

逐波长结果表另列 p、s 整面 T 和 R。整面通量来自完整监视面，主曲线与接收锥继续使用传播级次。短时窗下，整面和级次求和可有差异。检查时应同时关注时窗、网格和截止标记。

**正入射宽带**　将源高设为 1075 nm、监视面高设为 845 nm，以对齐原版输入。纳米柱的未平均宽带脉冲沿用[旧版 Scheme 输入中的边界偏移](../third_party/meep/README.md#各组上游输入)，工程中保存的半径和中心不变。[10 nm 网格的七波长复算](../validation/rechecks/2026-12-30/micro-meep/normal.csv)在 450–750 nm 每隔 50 nm 比较一次，T、R 最大绝对差分别为 5.65×10⁻⁸ 和 1.27×10⁻⁴。500 nm 的 T 为 0.24316826，参考为 0.24316832。该表将软件的传播级次功率与原版整面通量比较。[同场的原版整面读取](../validation/rechecks/2026-12-30/micro-meep/normal-plane.csv)最大绝对差降至 1.76×10⁻¹⁴ 和 1.48×10⁻⁸。监视面恰好在 E 面时，原版对不等长的 E、H 序列使用同一扁平索引。产品保留同一横向坐标的相邻半格 H 平均，详见[端口核验](../validation/rechecks/2026-12-30/micro-meep/README.md#正入射宽带脉冲)。

**材料、平板和薄膜**　用 [Meep 张量存档](../validation/rechecks/2026-12-20/micro-yee/README.md)和[跨周期存档](../validation/rechecks/2026-12-20/micro-interfaces/README.md)校验文件指纹并复算。单柱 55,035 条电场边、跨周期双柱和长方体 22,140 条，最大对角项绝对差 5.89×10⁻¹⁵ 以内，最大 xy 项绝对差 1.92×10⁻¹⁵ 以内。这是静态逆介电张量对照。另以 [599–601 nm 石英平板](../tests/OpticalSystemDesign.Tests/NanoBlochTests.cs)检查两偏振 Airy 解，按[本次均匀膜记录](../validation/rechecks/2026-12-30/micro-meep/films.csv)复算 100 nm 薄膜，覆盖硅、二氧化钛、石英和氮化硅四种材料及 460、550、660、740 nm 共 16 组。460 nm 硅膜在固定 10 → 5 nm 网格时未通过，自动细化到 2.5 nm 时通过。薄膜尚缺同网格、同一时刻的原版逐场对照。石英板已对照上述指定位置。

## 上游源码和部署边界

核对上游 Meep v1.25.0 和 libctl v4.5.1。[版本指纹、许可和逐函数迁移清单](../third_party/meep/README.md)记录吸收层、周期边界、高斯源、材料与监视器的实现范围。归档验证环境为 Debian 12 的 Meep 1.25.0-2 与 libctl 4.5.1-2，[版本和输入说明](../validation/rechecks/2026-12-27/micro-refinement/README.md)。本次在 Windows Release 重跑 C#，外部基准取原版存档。未安装 WSL，也没有将原版二进制、Python 或基准表引入桌面运行路径。

| 核对项 | 上游函数 | C# 对应位置与边界 |
| --- | --- | --- |
| 推进与边界顺序 | [fields::step](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L35)、[fields_chunk::step_db](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_db.cpp#L44)、[fields_chunk::update_eh](https://github.com/NanoComp/meep/blob/v1.25.0/src/update_eh.cpp#L66) | [BlochYee.Run](../labs/MicroOptics/NanoFdtd.Bloch.cs) 组织 H、D、E 推进。正入射实场与斜入射复场共享洛伦兹极点和 PML 递推 |
| 旋度和本构 | [step_curl、step_update_EDHB](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_generic.cpp#L66) | [Curl、AdvanceD、Electric](../labs/MicroOptics/NanoFdtd.BlochYee.cs)，只覆盖现有材料和边界组合 |
| 介质界面 | [structure::set_chi1inv](https://github.com/NanoComp/meep/blob/v1.25.0/src/structure.cpp#L389)、[get_front_object、eff_chi1inv_matrix](https://github.com/NanoComp/meep/blob/v1.25.0/src/meepgeom.cpp#L918) | [TryGetInterface、Average](../labs/MicroOptics/NanoYeeGeometry.cs)，限竖直圆柱、轴对齐长方体和基底 |
| 法向与体积分数 | [normal_to_object、box_overlap_with_object](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L399)、[rule75genzmalik_evalError、ruleadapt_integrate](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c#L333) | [Average、CylinderArea](../labs/MicroOptics/NanoYeeGeometry.cs) 与上述原版张量核对 |
| 时域探针 | [run-until、stop-when-fields-decayed](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L1268-L1329) | [PointRecorder](../labs/MicroOptics/NanoFdtd.TimeProbe.cs) 每步采集，分窗报告峰值和衰减比 |
| 折射率 | [get_eps、get_chi1inv_at_pt](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L202) | [DielectricMonitor](../labs/MicroOptics/NanoFdtd.Dielectric.cs) 读取洛伦兹极点或实际介电张量 |
| 实时场与频域截面 | [get_field](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L127)、[interpolate](https://github.com/NanoComp/meep/blob/v1.25.0/src/vec.cpp#L558) | [ProbeStencil 与 FieldRecorder](../labs/MicroOptics/NanoFdtd.Fields.cs)，选择一个截面、分量、偏振和采样波长 |
| 频域监视与通量 | [fields::update_dfts、dft_chunk::update_dft、dft_flux::flux](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L244) | [Accumulate、Solve](../labs/MicroOptics/NanoFdtd.Bloch.cs) 与[宽带参考及功率读取](../labs/MicroOptics/NanoFdtd.Spectrum.cs)。仍需逐项核对相位和归一化 |

许可应逐文件区分。Meep 的 [dft.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L1-L17) 与 libctl 的 [integrator.c](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c#L1-L26) 声明 GPL-2.0-or-later。libctl 的 [geom.c](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L1-L19) 声明 LGPL-2.0-or-later。该对应表仅记录源码核查范围。完整迁移一致性及发布许可仍待核查。

## 回归状态

[本轮定向回归](../validation/rechecks/2026-12-30/micro-meep/tests.csv)去重后 124 项，123 项通过、1 项失败。默认输出被占用，回归使用独立的 Release 测试目录。其中 3 项是保留的历史公式单测，只在测试程序集执行。薄膜和居中光栅的独立数值检查另计。没有执行完整的三维长窗测试套件。

## 仍需迁移和验证

- 80°、方位 145°、时窗 100 fs 的 10 nm 石英平板，301 个波长均未通过复数场和功率检查。45° 和 −30° 两组通过。历史归档仅覆盖到 60°。[80° 同坐标复算](../validation/rechecks/2026-12-30/micro-meep/native/grazing-comparison.csv)在 850 nm 前监视面、450、600、750 nm 两个偏振上与原版 T、R 的最大差为 1.47×10⁻¹⁴、2.20×10⁻¹⁴。六组均未通过时域检查。[空场延时及吸收层厚度对照](../validation/rechecks/2026-12-30/micro-meep/glancing.csv)仍有未通过点。[四种脉冲宽度](../validation/rechecks/2026-12-30/micro-meep/bandwidth.csv)都未让三个抽查波长的两个偏振同时通过。其余波长的原版逐场核验仍待进行。
- [另一组 80° 吸收层和脉冲设置](../validation/rechecks/2026-12-30/micro-meep/README.md#80-不同吸收系数下的网格和功率检查)在 450、600、750 nm 通过时域与双网格检查。工程使用 100 fs 高斯宽度、源结束后 100 fs、每端 1000 nm PML、渐近反射系数 1e-60、平均拉伸 1。打开[80° 石英平板工程](../validation/rechecks/2026-12-30/micro-meep/plate-80.micro.json)，保持默认的全波段选择，点击运行。此工程的 [10 nm 单网格全谱](../validation/rechecks/2026-12-30/micro-meep/glancing-spectrum.csv) 301 点全部通过时域检查。与解析值相比，透射率最大绝对差为 0.0024122，能量平衡误差最大为 0.00003242。原版 Meep 在这组设置下只复核了 600 nm。该组参数用于此石英平板的复核，原始配置未改变。
- 亚网格统一走逐波长介电张量和电导率。移除之前的宽带亚网格混合，保留原有材料拟合。纳米柱正入射未平均脉冲目前核验七个功率频点，尚未对照柱内逐时刻场和复相位。
- 已完成的 568 nm 复算针对竖直纳米柱、周期 XY 和两端空气 PML。其他方向吸收层、有限器件、自由几何、其他光源和任意方向的截面仍未接入。

## 复核命令

在仓库根目录以 PowerShell 7 执行。张量命令校验压缩包中的原版输出。薄膜和纳米柱命令通过独立临时项目调用本地求解器。

```powershell
./validation/rechecks/2026-12-20/micro-yee/replay.ps1
./validation/rechecks/2026-12-20/micro-yee/replay.ps1 -Periodic
./validation/rechecks/2026-12-30/micro-meep/replay.ps1
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Normal
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -NormalFlux
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Oblique all
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Grating
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Trace
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Material
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Pulse
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Width
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Bandwidth
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Combined
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -Attenuation
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -LongPulse
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -GlancingMesh
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -GlancingSpectrum
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -FieldDemo
./validation/rechecks/2026-12-27/micro-precision/replay.ps1 -Case films
```
