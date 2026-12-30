# 微纳光学工作区 · FDTD 运行与核验

2026-12-30 · 周期单元、有限器件、运行控制与场监视器　[用户操作](USER_GUIDE.md#微纳光学设计) · [运行控制](../src/OpticalSystemDesign.App/Laboratories/MicroOpticsWindow.Spectrum.cs) · [界面测试](../tests/OpticalSystemDesign.Tests/LaboratoryRibbonTests.cs)

## 运行约定

- 进入工作区只显示模型和设置。选择 FDTD 或 RCWA 时应用当前属性，两者共用“运行”和“停止”。独立的一维标量光栅工具仍按原方式更新。
- 新建、打开、载入参考模型、撤销、重做、应用或按回车均不启动仿真。更改计算条件后清空光谱、角度和结果表。已有结果时只改接收锥或读数波长，可复用已有级次。
- 点击“运行”先检查输入和 FDTD 网格。后台任务运行时可浏览模型、查看进度和调整视角。属性、结构操作、文件载入、撤销重做、求解器切换和重复启动均锁定。切换页面后仍可从状态栏停止。
- 停止请求发出后继续锁定，直至计算任务退出。取消不发布不完整光谱。正常结束、停止或报错均恢复编辑。旧进度和迟到的打开文件回调不能覆盖新任务。
- 周期单元使用平面波。有限器件可同时使用电流源和磁流源，输出总场和时域探针。两个模式都支持多截面采集。

## 保存和恢复结果

在微纳结构工作区点击“文件 → 保存”，工程包含上次已完成的光谱、级次、未通过点的原始诊断、场图和时域探针。若使用过一维二元光栅工具，返回微纳结构工作区后保存也会记录它的设计、级次和参数扫描表。光栅工具本身的“保存”仍写入独立光栅设计。先应用属性再保存。重新打开微纳工程无需启动求解器，点击“运行”仍会独立复算。

“文件 → 仅保存模型”不带结果。圆台、扇形柱、有限器件亚网格、非线性、积分面、模式源、稳态求解或共振分析使用 v15。多源、多监视器或体素模型最低为 v14。较早功能沿用所需的最低模型版本。带结果的文件使用 `micro-optics-project-v1`，包含模型版本及模型指纹。使用自定义介质、采样源、分面边界、能量积分、居中通量或本征迭代时使用 v16。旧版模型上限 256 KiB，v16 模型和含结果文件上限 256 MiB。模型与记录不匹配时拒绝打开。运行中的瞬时预览不写入文件。

可直接查看[双源双截面的已计算工程](../validation/rechecks/2026-12-30/meep-functions/mixed-results.micro.json)，或者打开[仅模型版本](../validation/rechecks/2026-12-30/meep-functions/mixed.micro.json)自行复算。

## 有限器件与偶极子

1. 选择“仿真 → 参考模型 → 有限石英阵列 · 3 × 3”，或打开[电偶极子工程](../validation/rechecks/2026-12-30/meep-sources/finite-Ey.micro.json)、[磁偶极子工程](../validation/rechecks/2026-12-30/meep-sources/finite-Hy.micro.json)。
2. 在“光源 → 源分布”中选择方向。Ex、Ey、Ez 激励电偶极子，Hx、Hy、Hz 激励磁偶极子。修改坐标、中心波长和高斯脉冲宽度后点“应用”。源分量与监视器分量独立。
3. 在“仿真区域”检查盒子大小和六面 PML。尺寸包含两端吸收层，计算时沿各轴向上取整到偶数格。原点为盒中心，基底上表面 Z = 0。结构及可选的有限基底不得伸进 PML。点源与 PML 内缘须相隔至少一格。手动网格上限为 80 万格，更新总数上限为 120 亿次。
4. 启用场监视器，选定截面、分量和采样波长，按需添加一个时域探针。点击“运行”。[示例读数](../validation/rechecks/2026-12-30/meep-sources/finite-Hy.png)在 600 nm 查看 Hy，探针位于 (40, 40, 20) nm。有限阵列不做周期复制，不进行空场平面波归一化。CSV 仅导出总场与探针，`dipole_axis` 保存源分量。该模式没有 T、R 或衍射级次，复场双网格判定单独显示。

基本点源的电偶极子沿用 v11，磁偶极子写为 v12。读入时核对版本和源类型，避免旧工程把磁源误读为电源。更改源分量会清除上一次的场和导出状态。

## 有限器件的模式、远场和稳态

从“仿真 → 参考模型”载入下列工程。选择“运行”开始计算。打开带结果的工程可以直接查阅已有数据。

| 参考模型 | 操作及输出 |
| --- | --- |
| [石英圆台 · 近远场与光学力](../validation/rechecks/2026-12-30/meep-advanced/radiation.micro.json) | 在“场监视器”中勾选“记录积分面”，输入 XY、XZ 或 YZ 面的位置、尺寸、波长和远场目标。运行结束后在状态栏查看通量、三轴力和 LDOS，用“近远场、通量与光学力”导出全部复场。 |
| [真空模式源 · 前后向分解](../validation/rechecks/2026-12-30/meep-advanced/modes.micro.json) | 在“光源”选 Ex 或 Ey，指定 XY 面源并勾选“真空零级模式源 (+Z)”。在 XY 积分面开启“真空零级模式分解”，关闭 LDOS。导出表包含两种偏振的前后向复振幅和群速度。 |
| [介质块 · 连续波稳态](../validation/rechecks/2026-12-30/meep-advanced/cw.micro.json) | 在“网格”开启“连续波稳态求解”，为全部实体明确指定同一个无色散相对介电常数，设置残差上限、最大迭代数和 L。查看六个场分量。场表记录迭代数、残差及直接求得的稳态复场。 |

**积分面的物理意义。** 所有坐标和尺寸以 nm 输入，通量和场量采用 Meep 单位。法线分别为 +Z、+Y、+X。积分面及插值采样点须在真空中。远场与力为该面贡献，不能将单个开口面的结果当作封闭曲面的总辐射或总力。积分面若恰与磁场采样层重合，非居中通量的 E、H 序列长度不兼容，需要调整法向位置。LDOS 要求各源使用相同时间波形。

**共振。** 在“场监视器”开启时域探针，再勾选“共振频率与 Q 值”。分析起点按物理时间输入，磁场计入半步偏移。设置波长上下界，在脉冲结束后至少保留 6 个样本。Harminv 按原版默认条件筛选，最多返回 10 个模式。CSV 输出频率实部及虚部（1/µm）、波长、Q、复振幅及估计误差。无符合条件的模式时仅输出表头。

**稳态与时域。** 稳态要求各连续源和截面波长相同。关闭时域探针、积分面、非线性和亚网格。在这种模式下，模型材料名称不参与介电常数计算。求解器拒绝零电流、超出工作区上限和迭代未收敛的结果。关闭稳态选项后，定时关断的连续源仍按时域推进。

**单机线程。** 在有限器件的“网格 → 计算线程数”指定上限。默认 1，实际不超过可用处理器和 Z 层数。小网格和系统繁忙时增加线程可能更慢。设置大于 1 时使用 v15 保存。

## 有限器件的材料、边界和本征频率

- 在“仿真 → 参考模型”打开“旋磁介质 · 聚焦高斯光束”。在材料和光源页编辑对应参数，可从[已核验的模型文件](../validation/rechecks/2026-12-30/meep-materials/README.md)查看张量、色散、材料网格、多能级、复振幅和自定义电流输入。半步采样的时间间隔须与网格匹配。
- 在仿真区域按六个面设置 PML、PEC 或周期边界。同轴周期边界须成对，有限器件只支持 k = 0。自定义边界不与噪声极点或连续波稳态组合。非 PML 面仍需保留边缘空隙。
- 在场监视器的积分面设置中可选居中通量和能量积分体。导出表中的 Ue、Um、U 分别为电场能量、磁场能量和总能量。
- 在“网格 → 连续波稳态求解”下勾选“求本征频率”，设置相对容差和迭代上限，关闭双网格。频率单位为 µm⁻¹。达到上限仍未收敛时保留最后一次估计，界面和 CSV 单独标记本征频率是否收敛。线性方程残差达到要求不能证明频率已经收敛。

## 自定义有限器件

### 圆台、扇形柱与非线性

在“有限器件 → 建模”添加沿 +Z 的圆台或扇形柱。圆台可将其中一个半径设为 0。扇形柱起始方向为 +X，绕 +Z 旋转，负扇角表示反向扫过。有限器件的亚网格选项仅对瞬时介电张量生效。现有洛伦兹材料瞬时介电常数均为 1，各色散极点仍在交错网格点取样。

在“材料”中为一种材料设置电、磁二阶和三阶非线性系数，使用 Meep 单位。[四项同时开启的工程](../validation/rechecks/2026-12-30/meep-advanced/nonlinear.micro.json)使用 XZ 积分面。改动任一项后重新运行。

在“仿真 → 参考模型”选择“石英棱柱 · 斜截面与双网格”，也可以打开[同一工程](../validation/rechecks/2026-12-30/meep-extended/device.micro.json)。模型包含凹多边形棱柱、圆柱孔和椭球。盒子边长 240 nm，六面 PML 各 40 nm。点击“运行”后可在运行日志查看双网格结论。

### 分层三维体素

选择“建模 → 三维体素”。每一层为等大的 XY 二进制矩阵，按 Z 从低到高输入，层间空一行。每行从左向右对应 X 增大，第一行在 Y 正侧。1 表示填入所选材料的长方体，0 表示此位置不添加材料。尺寸和位置针对整个包围盒。可做并集、差集和交集，每个阵列的全部实体视为一个操作数。实体格计入 4096 个预览实体上限。

在“仿真 → 参考模型”选择“体素石英 · 双源与双截面”。示例宽 81 nm、长和高各 54 nm，包含六个边长 27 nm 的石英块。

```text
110
010

010
011
```

### 自由轮廓和布尔运算

在有限器件的“建模”页添加长方体、圆柱、多边形棱柱或椭球。棱柱的局部顶点用 nm 表示，每个顶点写成 `X,Y`，点之间用空格或换行分隔。例中的轮廓如下。

```text
-53,-37
51,-37
51,43
11,5
-53,43
```

按顺序输入 3 至 256 个顶点，末点自动连回首点。轮廓相对于对象 X、Y 平移，沿 Z 轴从中心高度减半高处挤出。椭球的宽、长、高为三条完整轴长。三个方向的尺寸和位置均使用 nm。可编辑周期和数量，把一个结构复制成有限阵列。

点击“布尔运算”或在属性页选择运算。按结构树从上到下，先处理可选的有限基底，同一阵列的全部副本算一个操作数。用“上移”“下移”修改顺序，也可删除操作数，支持撤销和重做。

| 操作 | 对已有材料的影响 |
| --- | --- |
| 并集 | 加入当前结构。重叠区域采用后加入的材料 |
| 差集 | 当前结构覆盖的区域变为空气 |
| 交集 | 只保留当前结构内的已有材料 |

建模视图同时显示可编辑的操作数，差集和交集以半透明形状区分。查看实际求解材料时，运行后在场分布中选择“网格折射率”。棱柱、椭球与差集、交集用于有限器件。切换周期单元前请先移除这些对象或运算。

### 线源、面源、体源和连续波

在“光源 → 源分布”选择激励分量和波形。X、Y、Z 表示源中心。三个尺寸都为零时使用点源，一个非零为线源，两个为面源，三个为体源。尺寸须非负，整个源与 PML 至少相隔一个网格。振幅为统一的实数。Meep 对零宽方向按分辨率缩放，改变源维度后不应假设总激励保持不变。

“复制并添加”使用当前设置复制一个源，在列表中可单独调整各源或删除选中项。有限器件可设置 1 到 16 个源，支持不同波形、波长、方向、位置、尺寸和正负实振幅。电、磁源分别在对应的更新时间注入，关源后时窗从最后一个源结束时开始。复制后若未更改，两个重合的源将同时激励。

高斯脉冲使用“脉冲宽度”。连续波从 0 fs 启动，在指定的结束时间关断。过渡宽度控制开关平滑程度，设为 0 可直接开关。“采样时长”仍是关源后的时间。可打开[连续波线源](../validation/rechecks/2026-12-30/meep-extended/continuous-line.micro.json)和[脉冲体源](../validation/rechecks/2026-12-30/meep-extended/volume.micro.json)复算。

### 斜截面

周期单元和有限器件都可在“场监视器 → 截面”选择“斜截面”。输入中心 X、中心 Y，把“截面位置”设为中心 Z。U、V 分别为图像的横向和纵向坐标。初始 UV 平面与 XY 重合，先绕 Y 轴按法线倾角旋转，再绕 Z 轴按方位角旋转。法线倾角范围为 −180° 至 180°，方位角范围为 −360° 至 360°。截面四角都须位于可采样区域内。每个像素在原始三维 Yee 场中取值，CSV 写入对应的世界坐标 X、Y、Z。

### 复场双网格

在有限器件的“网格”勾选“双网格收敛核验”。输入的间距用于第一档，第二档将三个方向的间距减半。计算前检查两档的内存和步数上限。取整后的盒子、PML 物理厚度、光源、监视器位置和采样坐标保持一致。探针与最终场图来自细网格。取消任一档都不发布最终结果。

核验对象为所选频点、分量和截面的复场。按 Meep 测试工具的 `assertClose`，两图逐点差的最大模不超过两图最大模的 1% 即通过。两图全零时绝对差为零，相对差显示为“—”。[示例的 20 → 10 nm 结果](../validation/rechecks/2026-12-30/meep-extended/device-field.csv)相对差 16.73%，未通过。将同一器件细化为 10 → 5 nm 后，[穿过器件的斜截面](../validation/rechecks/2026-12-30/meep-extended/prism-inside.micro.json)相对差为 2.39%，[下方斜截面](../validation/rechecks/2026-12-30/meep-extended/prism-below.micro.json)为 2.99%，仍未通过。该检查不评价其他频点、时域衰减或透反射功率。

斜截面、棱柱、椭球、布尔运算、分布源、连续波或有限器件双网格设置使用最低模型版本 v13。未使用新功能的工程沿用原版本。场 CSV 在启用扩展源时附加尺寸、振幅、波形和时间参数，在启用双网格时附加粗场实虚部、两档间距、最大绝对差、相对差和判定。

## 场监视器

可直接打开[石英光栅示例工程](../validation/rechecks/2026-12-30/micro-meep/silica-field.micro.json)，从第 3 步开始。[运行预览与文件复算](../validation/rechecks/2026-12-30/micro-meep/README.md#石英光栅工程与导出)。

1. 选“仿真 → 参考模型 → 石英浮雕光栅 · 800 nm”，在仿真区域指定 Bloch 波段 600 至 600 nm，选择 FDTD。
2. 打开“监视器 → 场监视器”，勾选“记录电磁场”。选 YZ、位置 0 nm、Hy、p 偏振、600 nm，点击“应用”。模型仍可编辑。
3. 点击“运行”。上方场分布页显示瞬时场。“暂停显示”让当前帧保持不动，后台仿真与场采集继续。任务结束后直接显示所选波长的复数场。可切换场幅值、相位、实部、虚部，或勾选“等比例”按物理尺寸显示。悬停查看采样点的坐标和数值。切换视图不重新运行。
4. 在数据表检查同一波长的时间和网格判定。未通过时场图标记“原始场”，主功率曲线仍留空。通过的是功率和端口检查，未单独判定每个像素的收敛性。

周期和有限模式最多启用 16 个场监视器。第一次启用后点击“应用”，再用“复制并添加”创建其他监视器。每项独立指定一个截面、分量、波长和可选探针，周期模式还可指定入射偏振。合计采样上限 80 万个像素。同一场推进中的所有监视器同时记录，运行时只预览第一个。结束后在“场分布”上方的列表切换，探针和网格判定跟随所选截面。有限器件双网格按粗网格的采样坐标进行两档比较。

XZ、YZ、XY 截面的位置分别是 Y、X、Z，单位 nm。横向原点是周期单元中心，基底上表面为 Z = 0。纵向有效区从 −基底厚度 − 边距到光源高度 + 边距。截面横向覆盖单元，采样间距来自细网格。位置超界、波长不在原扫描的取样点中或截面超出资源上限时给出提示。

瞬时图为样品运行时各个采样时刻的场值。宽带实场的瞬时图包含整个脉冲，所选频率只用于频域积分。逐波长计算只在指定波长和偏振的样品推进时更新。每一步都参与积分，界面只排队等待最新一帧，抽帧不会改变频域结果。周期单元的双网格只保留细网格截面。正入射 p、s 分别激励 Ex、Ey，若结构对称使功率只需计算 p，选择记录 s 仍会独立推进 s 的场。频域数值为 Meep 单位的总场，按源幅值保留，未扣空场或转换成功率，零幅处的相位未定义。相位图把幅值小于或等于本帧峰值百万分之一的点显示为灰色，读数为“—”。这条显示规则不改写复数数据，也不参与收敛判定。切换到 RCWA、取消、失败或修改仿真条件会清除旧场图。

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

仿真结束后进入“文件 → 导出 FDTD CSV”。修改模型后需重新运行。未记录截面或探针时，对应菜单项不可用。导出只读取已完成的结果，采用 UTF-8、英文列名和小数点。长度单位为 nm，时间为 fs，角度为度。周期单元的功率按比例输出，1 表示 100%。有限器件的积分面通量保留 Meep 单位。

多监视器工程的场图和探针 CSV 包含从 1 开始的 `monitor_id`，一次导出全部已记录监视器。多源工程用 `multi` 标明总场，`sources` 按列表顺序用竖线分隔各源。每个源使用冒号分隔分量、X、Y、Z、三个尺寸、振幅、波长、高斯宽度、连续波结束时间和过渡宽度。未指定的时间留空，时间单位为 fs。

| 表 | 读取方法 |
| --- | --- |
| 光谱与探测功率 | 每波长一行。包含 T、R、1 − T − R、p 和 s 的功率及当前接收锥读数。正入射宽带利用 XY 对称性共用一次功率计算时，shared_by_symmetry 为 True。局部矢量场始终从选定偏振的实测场读取 |
| 衍射级次与角度 | 逐传播级给出 m、n、方向角、功率及是否落在接收锥中。正轴方向的方位角未定义，留空 |
| 原始功率与诊断 | 每档网格独立列出原始值、时域检查和网格功率变化。逐波长模式中可查看两个偏振的失败原因、复场变化、空场偏差和时间步数 |
| 近远场、通量与光学力 | 有限器件启用积分面后可用。位置和尺寸之后按顺序列出通量、三个力分量、LDOS、远场六分量及 LDOS 源重叠和电流。开启模式分解后追加 Ex 和 Ey 的前后向复振幅及群速度 |
| 共振频率与 Q 值 | 每个合格模式一行。包含探针编号、分量、分析起点、波长范围、复频率、共振波长、Q、复振幅和估计误差 |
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

核对上游 Meep v1.25.0 和 libctl v4.5.1。[版本指纹、许可和逐函数迁移清单](../third_party/meep/README.md)记录吸收层、周期边界、高斯源、材料与监视器的实现范围。早期核验使用[原版存档](../validation/rechecks/2026-12-27/micro-refinement/README.md)。[点源与初步复核](../validation/rechecks/2026-12-30/meep-sources/README.md)与[扩展复核](../validation/rechecks/2026-12-30/meep-extended/README.md)在临时 WSL 内单独运行 Debian 12 的 Meep 1.25.0-2 和 libctl 4.5.1，再用 Windows Release 重跑产品代码。桌面程序运行时不加载原版二进制、Python 或基准表。

| 核对项 | 上游函数 | C# 对应位置与边界 |
| --- | --- | --- |
| 三轴电、磁点源与六面 PML | `grid_volume::iyee_shift`、`add_volume_source`、`fields::step`、`step_source` | [FiniteYee](../labs/MicroOptics/NanoFdtd.Finite.cs) 的 VolumeSource、Inject、Advance 和 UpdateFields。原版同坐标复场、时刻和界面检查见[核验记录](../validation/rechecks/2026-12-30/meep-sources/README.md) |
| 多边形棱柱、椭球、布尔运算 | libctl 的 `point_in_fixed_pobjectp`、`point_in_or_on_prism`，Meep 的 `material-function` | [NanoPrism](../labs/MicroOptics/NanoPrism.cs) 与 [MaterialAt](../labs/MicroOptics/NanoYeeGeometry.cs) 逐点处理有限器件和整组阵列 |
| 分层体素、多源与多截面 | libctl 的 `BLOCK_SELF` 与 `COMPOUND_GEOMETRIC_OBJECT`，Meep 的 `step_source`、`last_source_time` 和 `update_dfts` | [体素转长方体组](../labs/MicroOptics/NanoScene.cs)、[同时注入电流和磁流](../labs/MicroOptics/NanoFdtd.Finite.cs)、[各截面独立积分](../labs/MicroOptics/NanoFdtd.Fields.cs)。[原版双源与双截面对照](../validation/rechecks/2026-12-30/meep-functions/README.md) |
| 分布源与连续波 | `compute_boundary_weights`、`src_vol_chunkloop`、`continuous_src_time::dipole` | [NanoSourceProfile](../labs/MicroOptics/NanoFiniteExtensions.cs) 和 [NanoMeepGaussian](../labs/MicroOptics/NanoMeepTime.cs) 处理尺寸、实振幅与启停 |
| 斜截面和复场双网格 | `Vector3.rotate`、`get_field`、`ApproxComparisonTestCase.assertClose` | [NanoSection](../labs/MicroOptics/NanoFdtd.Fields.cs) 生成采样坐标，[NanoFieldMeshReview](../labs/MicroOptics/NanoFiniteExtensions.cs) 检查同坐标的复场 |
| 推进与边界顺序 | [fields::step](https://github.com/NanoComp/meep/blob/v1.25.0/src/step.cpp#L35)、[fields_chunk::step_db](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_db.cpp#L44)、[fields_chunk::update_eh](https://github.com/NanoComp/meep/blob/v1.25.0/src/update_eh.cpp#L66) | [BlochYee.Run](../labs/MicroOptics/NanoFdtd.Bloch.cs) 组织 H、D、E 推进。正入射实场与斜入射复场共享洛伦兹极点和 PML 递推 |
| 旋度和本构 | [step_curl、step_update_EDHB](https://github.com/NanoComp/meep/blob/v1.25.0/src/step_generic.cpp#L66) | [Curl、AdvanceD、Electric](../labs/MicroOptics/NanoFdtd.BlochYee.cs)，只覆盖现有材料和边界组合 |
| 介质界面 | [structure::set_chi1inv](https://github.com/NanoComp/meep/blob/v1.25.0/src/structure.cpp#L389)、[get_front_object、eff_chi1inv_matrix](https://github.com/NanoComp/meep/blob/v1.25.0/src/meepgeom.cpp#L918) | [TryGetInterface、Average](../labs/MicroOptics/NanoYeeGeometry.cs)，限竖直圆柱、轴对齐长方体和基底 |
| 法向与体积分数 | [normal_to_object、box_overlap_with_object](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L399)、[rule75genzmalik_evalError、ruleadapt_integrate](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c#L333) | [Average、CylinderArea](../labs/MicroOptics/NanoYeeGeometry.cs) 与上述原版张量核对 |
| 时域探针 | [run-until、stop-when-fields-decayed](https://github.com/NanoComp/meep/blob/v1.25.0/scheme/meep.scm.in#L1268-L1329) | [PointRecorder](../labs/MicroOptics/NanoFdtd.TimeProbe.cs) 每步采集，分窗报告峰值和衰减比 |
| 折射率 | [get_eps、get_chi1inv_at_pt](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L202) | [DielectricMonitor](../labs/MicroOptics/NanoFdtd.Dielectric.cs) 读取洛伦兹极点或实际介电张量 |
| 实时场与频域截面 | [get_field](https://github.com/NanoComp/meep/blob/v1.25.0/src/monitor.cpp#L127)、[interpolate](https://github.com/NanoComp/meep/blob/v1.25.0/src/vec.cpp#L558) | [ProbeStencil 与 FieldRecorder](../labs/MicroOptics/NanoFdtd.Fields.cs)，按监视器指定截面、分量、偏振和采样波长 |
| 频域监视与通量 | [fields::update_dfts、dft_chunk::update_dft、dft_flux::flux](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L244) | [Accumulate、Solve](../labs/MicroOptics/NanoFdtd.Bloch.cs) 与[宽带参考及功率读取](../labs/MicroOptics/NanoFdtd.Spectrum.cs)。仍需逐项核对相位和归一化 |

许可应逐文件区分。Meep 的 [dft.cpp](https://github.com/NanoComp/meep/blob/v1.25.0/src/dft.cpp#L1-L17) 与 libctl 的 [integrator.c](https://github.com/NanoComp/libctl/blob/v4.5.1/src/integrator.c#L1-L26) 声明 GPL-2.0-or-later。libctl 的 [geom.c](https://github.com/NanoComp/libctl/blob/v4.5.1/utils/geom.c#L1-L19) 声明 LGPL-2.0-or-later。该对应表仅记录源码核查范围。完整迁移一致性及发布许可仍待核查。

## 回归状态

[材料、光源、边界与本征频率](../validation/rechecks/2026-12-30/meep-materials/README.md)共 15 组原版对照，14 组逐项通过，饱和旋磁强阻尼算例有 27 个标量超限。3 步本征频率对照只检查迭代值。另有 163 项 Release 定向测试通过。

[有限器件高级功能的原版对照](../validation/rechecks/2026-12-30/meep-advanced/README.md)记录了 5 组输入和 119 个标量的逐项结果。覆盖圆台、扇形柱、两种积分面、非线性、稳态复场、真空零级模式与双共振。共享内存分片可由 `NanoFiniteSolver.Calculate` 的 `threadCount` 指定。MPI 分布式计算、通用 MPB 波导本征模、任意介质张量平均和周期近远场复制仍未完成。上述算例没有改变周期结构的功率、时域或网格收敛判定。

加入模式和线程设置后，[146 项 Release 定向测试](../validation/rechecks/2026-12-30/meep-advanced/tests.csv)全部通过。较早的[153 项测试](../validation/rechecks/2026-12-30/meep-advanced/tests-before-modes.csv)还覆盖了多语言工作区与网格复核。

[此前 147 项 Release 定向测试](../validation/rechecks/2026-12-30/meep-functions/tests.csv)全部通过，未跳过。覆盖双源双截面、宽带与 Bloch 多监视器、结果与扫描表恢复、双网格诊断保存、模型版本拒绝、CSV、三种界面语言和产品依赖。另有[原版复算、16 源和 16 个监视器的容量检查、12 份工程的读写检查](../validation/rechecks/2026-12-30/meep-functions/README.md)。各轮测试有重叠，不累计计数。

[此前 111 项 Release 定向测试](../validation/rechecks/2026-12-30/meep-extended/tests.csv)全部通过。覆盖周期单元与有限器件的斜截面、源权重、布尔材料、工程版本、双网格进度和取消、CSV、离屏编辑及依赖检查。全谱原版对照使用独立脚本，未计入这 111 项。

此前在默认 Release 目录完成 [68 项定向测试](../validation/rechecks/2026-12-30/meep-sources/tests.csv)，全部通过。覆盖电磁偶极子六个方向、长脉冲工程三个波长的 p 与 s 偏振、时域探针、PML、工程版本、取消、CSV 与离屏交互。没有把下方历史失败的 80° 功率回归计入此批。

[前一轮定向回归](../validation/rechecks/2026-12-30/micro-meep/tests.csv)去重后 124 项，123 项通过、1 项失败。默认输出被占用，回归使用独立的 Release 测试目录。其中 3 项是保留的历史公式单测，只在测试程序集执行。薄膜和居中光栅的独立数值检查另计。没有执行完整的三维长窗测试套件。

## 验证范围与收敛限制

- 80°、方位 145°、时窗 100 fs、网格 10 nm 的石英平板仍未通过时域检查。45° 和 −30° 两组通过。[原版与产品逐波长对照](../validation/rechecks/2026-12-30/meep-sources/grazing-errors.csv)已覆盖 450–750 nm、步长 1 nm 的两个偏振。透射率和反射率最大绝对差分别为 3.04×10⁻¹⁴ 和 6.31×10⁻¹⁴。两个位置在末步的 7,224 个复场值最大绝对差为 1.39×10⁻¹³。602 组均有场漂移，仍须按未收敛处理。[空场延时与吸收层厚度](../validation/rechecks/2026-12-30/micro-meep/glancing.csv)和[四种脉冲宽度](../validation/rechecks/2026-12-30/micro-meep/bandwidth.csv)的单项调整均有未通过点。
- [另一组 80° 吸收层和脉冲设置](../validation/rechecks/2026-12-30/micro-meep/README.md#80-不同吸收系数下的网格和功率检查)在 450、600、750 nm 通过时域与双网格检查。工程使用 100 fs 高斯宽度、源结束后 100 fs、每端 1000 nm PML、渐近反射系数 1e-60、平均拉伸 1。打开[80° 石英平板工程](../validation/rechecks/2026-12-30/micro-meep/plate-80.micro.json)，保持默认的全波段选择，点击运行。此工程的 [10 nm 单网格全谱](../validation/rechecks/2026-12-30/micro-meep/glancing-spectrum.csv) 301 点全部通过时域检查。与解析值相比，透射率最大绝对差为 0.0024122，能量平衡误差最大为 0.00003242。[原版 Meep 全谱复核](../validation/rechecks/2026-12-30/meep-extended/long-comparison.csv)覆盖这 301 个波长的 p、s 两个偏振。602 组中，透射率与反射率的最大绝对差分别为 2.51×10⁻¹⁴、4.43×10⁻¹⁴。全谱结论限于 10 nm 单网格，双网格仍限上述三个波长。该组参数用于此石英平板的复核，原始配置未改变。
- 亚网格统一走逐波长介电张量和电导率。纳米柱正入射未平均脉冲已对照[柱内一个位置的 Ex、Hy 逐步采样及七频点复相位](../validation/rechecks/2026-12-30/meep-sources/pillar-comparison.csv)。[扩展复核](../validation/rechecks/2026-12-30/meep-extended/probes-comparison.csv)在柱内 4 个位置对照 Ex、Ey、Ez、Hx、Hy、Hz 全部 6 个分量。976,728 个时域值和 168 个复场值的最大绝对差分别为 1.25×10⁻¹⁴ 和 1.08×10⁻¹⁴。
- 有限器件的[自定义轮廓、布尔运算、均匀分布源、连续波、斜截面和双网格核验](#自定义有限器件)已接入。除沿 Z 等截面挤出外还可用分层体素定义三维形状。[混合源与多监视器对照](../validation/rechecks/2026-12-30/meep-functions/README.md)使用两个独立激励和两个斜截面。[四组原版对照](../validation/rechecks/2026-12-30/meep-extended/device-comparison.csv)中 2,400 个瞬时值和 100 个复场值的最大绝对差分别为 3.73×10⁻¹⁴ 和 2.36×10⁻¹⁴。[进一步细化](../validation/rechecks/2026-12-30/meep-extended/dense-comparison.csv)在 10、5 nm 网格上对照 252 个复场值，最大绝对差为 2.12×10⁻¹⁶，两处截面均未通过网格收敛检查。原有周期 XY 的 568 nm 竖直柱仍使用两端 Z 向 PML，原验收条件不变。

## 复核命令

高级功能使用 `./validation/rechecks/2026-12-30/meep-advanced/replay.ps1`，随后运行 `python validation/rechecks/2026-12-30/meep-advanced/check.py`。

[扩展复核的完整命令](../validation/rechecks/2026-12-30/meep-extended/README.md#复现)包括原版 Meep 环境、全波段、柱内六分量、斜截面和两次网格细化。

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
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -LongBand
./validation/rechecks/2026-12-30/meep-finite/replay.ps1
./validation/rechecks/2026-12-30/meep-finite/replay.ps1 -Magnetic
./validation/rechecks/2026-12-30/meep-finite/replay.ps1 -Pillar
./validation/rechecks/2026-12-30/meep-functions/replay.ps1
python validation/rechecks/2026-12-30/meep-functions/check.py
./validation/rechecks/2026-12-30/meep-functions/replay.ps1 -Compatibility
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -GlancingMesh
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -GlancingSpectrum
./validation/rechecks/2026-12-30/micro-meep/replay.ps1 -FieldDemo
./validation/rechecks/2026-12-27/micro-precision/replay.ps1 -Case films
```
