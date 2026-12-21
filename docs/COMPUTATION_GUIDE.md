# 软件如何计算

计算章节与入口于 2026-12-21 核对。本文维护计算定义、输入和支持边界，具体运行结果由[状态页](CURRENT_STATUS.md)及对应专项记录维护。

入口为 **帮助 → 用户指南 → 计算原理**。当前按使用流程组织为 28 章、39 组排版公式，覆盖产品分析目录中的 106 个条目。界面与 PDF 共用同一份离线矢量公式资源；对应关系完整不代表所有算法、面型和参数均已通过外部数值认证。

系统偏振章节包含逐面复电场、光瞳椭圆、积分透过率、同分量主光线参考相位和透射光瞳曲线；设置与计算约定见[系统偏振分析](POLARIZATION_ANALYSES.md)。

逐项对应见[分析入口核对表](COMPUTATION_COVERAGE.md)。新增入口必须在定向检查中找到实际计算章节，不能只凭一段通用“打开后运行”说明计为覆盖。

共享追迹按消费的物理量执行：几何点列、图像几何PSF和照度请求可以显式省略附加表面相位，仍使用同一交点、折射/反射、功率和孔径计算。默认完整追迹、波前及衍射请求保留近轴面的光束OPD积分；没有相位的请求不能用于OPD归一化或表面数据记录，也不能与完整相位缓存混用。模型支持能力检查在单次追迹、瞄准求解或只读积分入口完成，直接表面接口继续自行检查；瞄准试射仍执行原始表面计算、浮点恢复顺序及接受误差。

无焦单位按物理量区分：最终像方的横向像质以 mrad、频率以 cycles/mrad、纵向焦移以 D 表示；物理交点、足迹、瞳孔和基面仍使用长度，Seidel 距离系数保留镜头单位。离焦点列沿用既有步长数值契约：无焦最终像方输入 mD（50 = 0.05 D），其他物理评价面输入 µm。惠更斯 PSF 图签读取带单位的结果摘要，不解析格式化数据行。五个扩展图像入口尚无角域像素映射，当前明确返回不适用；不能把角域 PSF 与有限像面的毫米像素合用，也不能靠关闭相对照度绕过限制。本轮核对范围与证据见[无焦分析审计](../validation/rechecks/2026-11-21/afocal-analysis-audit/README.md)。

## 选择对照方法

| 任务 | 保持相同的输入 | 单独改变并检查 |
| --- | --- | --- |
| FFT PSF 和 MTF | 处方、视场、瞄准、光阑、光谱权重、偏振和采样 | 比较 CPU 和自动模式。设备列表列出通过自检的设备，结果状态说明实际使用情况。Apple 芯片上的追迹和 FFT 可分开调度，见[调度与回退](RAY_TRACING_PERFORMANCE.md) |
| 局部优化 | 起始处方、变量边界、评价函数和预算 | 分别记录迭代、函数评价次数、停止原因及复核采样。DLS 的导数复用只在候选实际求值后决定是否接受。随机扰动每次运行记录当次种子，见[算法](OPTIMIZATION_ALGORITHMS.md) |
| 周期结构 | 几何、材料色散、偏振、入射角和目标波长 | RCWA 逐级提高傅里叶阶数。逐波长 Bloch FDTD 分别改变实际网格间距和记录时长，检查 p、s 结果。未收敛的空点不参与零功率判断，见[设置](USER_GUIDE.md#微纳光学设计) |
| 杂散光 | 发射功率、入射方向、探测器面积、路径筛选和截断阈值 | 在峰值附近加密角度并增加光线数。用[非序列 PST](USER_GUIDE.md#非序列-pst-扫描与溯源)核对探测器读数，用[光机剖面](USER_GUIDE.md#扫描杂散光与定位来源)核对分组来源。代表光线只用于定位 |

## 数学排版与 PDF

右上角 **⋯（更多操作）** 中提供当前章节、全部计算原理、完整指南三种 PDF 范围。导出采用点击时的语言和章节，正文使用嵌入字体，公式保持矢量，保留相关实际截图。生成中可取消；失败和取消均保留原目标文件。不依赖在线服务、浏览器或外部 TeX 安装。

全部公式以数学形式集中在[公式附录](COMPUTATION_FORMULAS.md)，不再用代码字符串代替分式、积分、矩阵或上下标。源定义在 `Assets/UserGuideMath/formulas.json`，维护工具只在开发时生成轮廓，不参与光学求解；产品绘制与导出均为 C#。

## 非序列圆锥柱面与管状发射（2026-12-02）

矩形柱面沿 X 不变，在局部 YZ 平面满足 `c y² + (1+k)c z² - 2z = 0`（c=1/R；R=0 为平面）。物理解取顶点分支，法线正比于 `(0,-cy,1-(1+k)cz)`，以真实 X／Y 半宽裁切；反射继续使用向量反射公式。二次式 `At²+Bt+C=0` 通过 `q/A`、`C/q` 两根保留近平面精度，远端圆锥分支不作为有效面。椭圆管侧面 `(a cosθ,b sinθ,z)` 的面积元正比于 `sqrt(a²sin²θ+b²cos²θ) dθ dz`；圆管退化为均匀角度和轴向采样。发射方向的均匀立体角独立于表面法线，前端原点仅平移轴向坐标。见[控制及来源](../validation/rechecks/2026-12-02/nsc-surface/README.md)。

## 光源光谱与非序列功率

源黑体模型采用波长形式的普朗克辐亮度，离散均匀波长节点按相对功率归一。流明输入以同一实际离散光谱和 CIE 1931 的 ȳ 响应换算；约定 Kₘ=683 lm/W。源颜色模型选定后覆盖系统波长编号。定义与使用见[非序列导入](NONSEQUENTIAL_IMPORT.md)。

$$
B_\lambda(T)\propto\frac{\lambda^{-5}}{\exp[hc/(\lambda k_B T)]-1},\qquad
w_i=\frac{B_{\lambda_i}(T)}{\sum_j B_{\lambda_j}(T)},\qquad
\Phi_e=\frac{\Phi_v}{683\sum_i w_i\bar y(\lambda_i)}.
$$

## 非序列点源透过率与路径贡献

对[非序列 PST 扫描](USER_GUIDE.md#非序列-pst-扫描与溯源)，设光束法向辐照度为 E₀，入射方向与全局 +Z 的夹角为 θ，吸收式平面矩形探测器的实际面积为 A，筛选后的到达功率为 P。使用一致的面积单位时有

- 入口平面辐照度 Eᵢₙ = E₀ cos θ。
- 探测器平均辐照度 Eₒᵤₜ = P / A。
- PST = Eₒᵤₜ / Eᵢₙ，无量纲。分母必须为正。空筛选会计入直接光和正常成像光。

对采样峰值方向的路径分组，在 P > 0 时以各组功率除以 P 计算贡献比例。分母为零时没有可解释的占比。代表路径只用于定位对象和面，不能用这一条路径的功率替代整组功率。

## 薄膜相位的显示约定

共享薄膜求解器使用 `n+ik`、`exp(-iωt)` 及正交光线基底 `p=s×direction`。表面镀膜“相位随入射角”图表和数据表使用切向电场、`exp(+iωt)`：反射 S 为 `arg(conj(r_s))`，反射 P 为 `arg(conj(-r_p))`；透射为 `-TransmissionPhaseRadians`。显示主值区间为 `(-180°,180°]`，零反射幅度不定义相位，跨越 180° 分支跳变时断线。此转换不改变正式追迹、Jones 传输、功率或递推公式；图表提供薄膜场相位，不新增膜厚到 ray-equivalent 的相位换算。定义与独立解析控制见[本次专项记录](../validation/rechecks/2026-12-02/configuration-rows-phase/README.md)。

## FFT 策略、物理范围与误差

普通 FFT MTF 按选定的 N×N 光瞳计算一次。64×64 使用 64×64 光瞳和 128×128 零填充，零填充不增加追迹节点。若检测到欠采样，面板报告相邻有效光瞳节点的最大相位差，提示提高采样。旧设置恢复时沿用所选采样。

FFT PSF、截面与衍射圈入能量的普通入口默认按需加密：原档通过相位检查时直接返回，欠采样时在预算内加密，并比较已解析结果。固定采样保留原档及诊断；验证原采样核对原结果；自适应返回已收敛的较细结果。局部 0.5 波相位保护与结果级收敛是不同检查，均保持原定义；默认相对 RMS 目标 0.001 为 0.1%，不是逐点最大误差限，也不是独立软件认证。

验证开始时固定原物理区间和节点，不能随加密缩小范围。多视场、多波长分别使用实际光学状态与谱权重合成强度；不同波长不叠加复振幅。高采样径向/方形能量以完整傅里叶周期的总能量和全局质心为基准，不以局部裁切窗口重新归一化。未收敛、超预算及不支持的条件继续返回不可用。请求、返回采样和误差由类型化摘要显示，具体使用见[采样操作](USER_GUIDE.md#fft采样验证)，独立高档核对见[双高斯专项](../validation/rechecks/2026-11-21/fft-energy-recovery/README.md)。

## 尺寸和玻璃模型

镜头倍率缩放按各参数量纲变化，且在全部配置中保持拾取关系；长度单位切换只改变表格显示和输入，内部几何保持 mm。波长、膜层厚度和其他明确标注单位的编辑器不随表格单位切换。支持的量纲和拒绝范围见[镜头缩放](USER_GUIDE.md#镜头缩放与长度单位)。

玻璃公式名称选择实际色散求值器，系数按该模型解释；表格材料在覆盖范围内求值。Nd/Vd 计算使用同一模型未舍入的 F/d/C 折射率，与目录参考分开记录。有效范围不足、未知模型、无效数据及零色散不应显示为成功值；额外原始 CD 字段保留并标注是否参与公式。材料解析与工程快照不因浏览器重算按钮而改写，详见[材料库](USER_GUIDE.md#材料库目录与参数)。

## 计算链与定义

图像模拟的「源位图」仅做输入预处理；「无像差」仿真以冲激 PSF 保留几何映射、横向色差及启用的功率权重。照度积分只需要单条光线的方向、孔径与功率：近轴面给同一 Jones 向量施加的公共相位不改变其模平方。因此专用功率追迹省去近轴相位积分，仍用共享表面追迹、真实孔径、镀膜、吸收及偏振功率。该路径的样本不能用于 OPD；默认追迹、波前和衍射继续计算完整相位。具体方式核对、性能与回归范围见[专项记录](../validation/rechecks/2026-11-26/image-simulation-performance/README.md)。

| 主题 | 定义及适用边界 | 实现或详细说明 |
| --- | --- | --- |
| 工程快照 | 处方、结构、孔径、视场、波长、材料和设置一起进入分析。提交时同步复制调用方参数字典，后台计算和请求指纹不受之后编辑影响。编辑后重算；显示网格和颜色不改变光学模型。 | [分析服务](../src/OpticalSystemDesign.Application/Services/AnalysisService.cs) |
| 非序列彩色波片 | 波片模式沿普通光线路径保留Jones相位差，使用实际晶轴、倾斜实体和局部检偏方向；逐波长功率经CIE观察者转换为真彩色。XYZ拟合光谱具有非唯一性，方法及权重随工程保存。 | [操作、模型和支持边界](NSC_COLOR_FRINGES.md) |
| 单位、坐标、材料 | 几何通常用 mm，材料查询用 nm；换算见公式附录。角度与高度视场、局部与全局坐标不同，材料按真实模型求折射率和消光。 | [材料](../src/OpticalSystemDesign.Core/Materials) |
| 实光线、面型、GRIN | 按实际面型相交、检验口径、折反射、累计光程。圆锥/偶次非球面与其他自由曲面分别处理；GRIN 沿梯度积分并检查步长和边界。 | [几何](../src/OpticalSystemDesign.Core/Geometries)、[追迹](../src/OpticalSystemDesign.Core/Raytrace) |
| 光瞳采样与瞄准 | 节点、面积权重、真实光阑瞄准、渐晕和无效样本共同定义积分。常规采样、主光线参考和派生分析继承工程的瞄准状态；离焦扫描保持输入节点与权重，逐位置检查相交与有效性。显式单光线选项、专用光阑积分及几何参考探针遵循各自定义。不能通过只重归一化幸存光线隐藏失光。 | [采样支持](../src/OpticalSystemDesign.Core/Analysis/Shared/AnalysisTrace.cs)、[结果对照](USER_GUIDE.md#光线瞄准与结果对照) |
| 一阶、基面、Y-Ybar | 使用高度与几何斜率矩阵；空气到空气焦距关系有前提。Y-Ybar 对主光线像高有明确缩放。近轴焦点不等于实光线最佳焦点。 | [近轴矩阵](../src/OpticalSystemDesign.Core/Services/Paraxial.TransferMatrix.cs)、[Y-Ybar](../src/OpticalSystemDesign.Core/Analysis/Fields/YYbarAnalysis.cs) |
| 点列、Seidel、场曲与色差 | 质心/主光线参考、权重、失败样本和单位需一致。Seidel 三阶基底、实光线畸变、色焦移、横向和轴向像差不能混用。色焦移在有焦像方用 µm 表示焦点距离差；无焦像方先将每波长出射状态转为有符号屈光度，再减主波长近轴屈光度，以 D 表示。非零光瞳区域先分别转换正负有效真实光线再平均，不能对焦距差取倒数。 | [点列](../src/OpticalSystemDesign.Core/Analysis/Rays)、[Seidel](../src/OpticalSystemDesign.Core/Analysis/Reports/SeidelCoefficientsAnalysis.cs)、[色焦移](../src/OpticalSystemDesign.Core/Analysis/Fields/ColorFocusShiftAnalysis.cs) |
| OPD、参考球、PSF | OPD 为参考减实际光程，当前 FFT 瞳相位与变换符号配套。主光线、质心和最佳拟合球不同。FFT/Huygens 保留各自映射、权重、物理采样和归一化。多色通常叠加强度。 | [波前](../src/OpticalSystemDesign.Core/Analysis/WavefrontEngine.cs)、[衍射](../src/OpticalSystemDesign.Core/Analysis/DiffractionEngine.cs) |
| MTF、采样与局部损失 | 几何像点 OTF、衍射 OTF 和 Fringe 波前剪切的采样 MTF 是不同算法。Moore–Elliott 损失图在瞳面评价光线对，不是全视场 MTF。 | [采样 MTF](../src/OpticalSystemDesign.Core/Analysis/SampledMtfEngine.cs)、[局部损失](../src/OpticalSystemDesign.Core/Services/ContrastMetrics.cs) |
| 能量、LSF、ESF | 几何能量累加加权射线；衍射能量积分 PSF。LSF 是投影积分，不能用中心截线代替；ESF 再累计。扩展源还需源分布。 | [能量与辐射](../src/OpticalSystemDesign.Core/Analysis/Radiometry) |
| Zernike | 系数使用有效节点上的未加权 QR 最小二乘；强度加权波前统计是另一计算。Fringe、Standard、Annular 的编号、归一化及遮挡比不互换。 | [拟合](../src/OpticalSystemDesign.Core/Analysis/ZernikeFitEngine.cs) |
| 干涉图 | 等强、归一化瞳完全重合的两束波前差，加入可选主光程项；倍率后加入瞳倾斜，再求条纹强度。 | [干涉定义](INTERFEROGRAM_2026-10-26.md) |
| 傅科与角谱 | 默认焦面刀口后理想瞳再成像；空间/矢量角谱使用实际距离。总功率、中央显示功率和刀口透过率分开，不宣称任意介质矢量 POP。 | [傅科](../src/OpticalSystemDesign.Core/Analysis/Wavefront/FoucaultEngine.cs) |
| 照度与辐射量 | 相对照度除以本次扫描的最大投影余弦面积。绝对辐照度和辐射强度分别按面积与立体角定义；归一化后不再是绝对功率。 | [相对照度](../src/OpticalSystemDesign.Core/Analysis/RelativeIlluminationAnalysis.cs) |
| 扩展和部分相干图像 | 强度叠加、电场叠加、互强度传播不同。当前均匀相干模型由对角项及秩一相干项构成，保留空间采样、相位和资源约束。文件查看器不新做光学计算。 | [图像](../src/OpticalSystemDesign.Core/Analysis/ImageSimulationEngine.cs)、[互强度](../src/OpticalSystemDesign.Core/Analysis/MutualIntensityEngine.cs) |
| Jones 与薄膜 | 矩阵元素为复电场，不是四个功率透过率。Jones 瞳有独立的 Fresnel/吸收开关，明确拒绝未接入的物理多层膜。正式薄膜求解用复相位稳定递推和边界能流归一化。 | [Jones](../src/OpticalSystemDesign.Core/Analysis/JonesPupilEngine.cs)、[薄膜](../src/OpticalSystemDesign.Core/Coatings/CoherentThinFilmSolver.cs) |
| 扫描和结构 | RMS 视场扫描取密度加一个节点，其他扫描有各自设置。离焦使用计算副本。结构曲线叠加不自动成为电场相干合成。 | [扫描](../src/OpticalSystemDesign.Core/Analysis/RmsScanAnalyses.cs)、[结构](../src/OpticalSystemDesign.Application/Services/AnalysisConfigurationSelection.cs) |
| 优化和导数 | 正权重目标、负权重约束、零权重监视分开；总绝对权重参与归一化。DLS 使用阻尼和约束步进，Nelder–Mead 使用单纯形。差分和可微追迹检查实际边界及有效分支。 | [框架](../src/OpticalSystemDesign.Core/Optimization/OptimizationFramework.cs)、[优化器](../src/OpticalSystemDesign.Core/Optimization/NumericalOptimizers.cs) |
| 公差 | 灵敏度扰动单项，Monte Carlo 同时抽样，补偿器不作为制造误差。种子按试验编号派生，失败不能删去提高良率；估计值不是生产实测。 | [公差](TOLERANCING.md) |
| 非序列 | 最近前向交互、初始介质、分支与截断形成能量账目。像素功率与面积换算为辐照度。清空与累加不同，数据库须匹配场景、材料及探测器几何。 | [非序列](NON_SEQUENTIAL_TRACING.md) |
| 相机 | 光学像按像元面积、曝光、波长和绝对 QE 转为光电子，再经噪声、满阱、ADC 与 ISP。RGB 不是实测光谱，连续模式积分输入光谱。 | [相机](CAMERA_IMAGING_LAB.md) |
| 初始结构 | 托管 AutoLens 的 Adam/专用训练损失与通用 RMS 分开；自主拓扑、检索迁移、SPC/胶合调度采用各自协议并共享 Core。候选仍须原规格独立验收，实际设备、回退和预算单列。 | [当前范围](INITIAL_STRUCTURE_LAB_PLAN.md)、[设备](AUTOLENS_GPU.md) |
| 斜边 SFR | 在线性像元图上拟合/投影单 ROI，区分有限 PSF、独立完整瞳孔及含像元 MTF；多波长按实际镜头权重合成强度和复 OTF，不平均各波长 MTF 幅值。此局部校验不等于物方场景/ROM 工作流。 | [SFR 契约](MONOCHROME_SLANTED_EDGE_SFR.md) |
| 装调 | 共享实光线残差的微扰导数与外推给出近轴共轭；叉丝像是有限孔径的几何回程预览，亮度归一化，不含正式镀膜/杂散光功率，不是通用装调矩阵求逆。 | [共轭与预览](../labs/OpticalAssembly/src/OpticalSystemDesign.OpticalAssembly.Engine/AssemblyConjugates.cs) |

## 判断结果是否可靠

统一工程版本、结构、材料、孔径、波长、视场、参考、采样、物理窗口与归一化，再比较数值。增加采样或扩大窗口检查收敛，保留失光、失败、截断和回退。显示光线数不能替代衍射采样，训练损失不能替代正式验收。

主要外部数值依据是保存的 Zemax OpticStudio 2026 R1 指定捕获，只覆盖相应文件和设置。截图和 PDF 用于说明与阅读，不扩大数值验证范围。最新证据见[当前状态](CURRENT_STATUS.md)。

无焦惠更斯积分使用主光线法向参考平面上的实际出瞳坐标及有限瞳孔采样单元，屈光度离焦相位也在该平面计算；不能将归一化入瞳半径乘一个标量直径代替折返或非圆对称的实际出瞳。能量分析的参考主光线与样本使用相同的 Ray Aiming 设置。原生程序的参考选择还须通过独立控制确认：本次五配置原生无焦几何能量曲线没有随质心/主光线切换而变化，而独立逐光线角质心积分通过。原图表差异保留，不能改用主光线结果冒充质心通过。范围与证据见[参考中心及离焦修复](AFOCAL_REFERENCE_FOCUS_REPAIR_2026-10-27.md)。

非同轴、非混合 NSC 的无焦衍射角尺度使用共享追迹器的小瞳孔笔形光束求切向出瞳直径，避免轴对称近轴标量遗漏棱镜投影。出瞳尺度阶段见[原核查](AFOCAL_PUPIL_SAMPLING_REPAIR_2026-10-27.md)；该阶段遗留的六项自动网格已在[后续修复](AFOCAL_AUTOMATIC_GRID_REPAIR_2026-10-30.md)范围内通过，不能继续列为未实现。任意复杂出瞳和未核对分析仍需各自依据；原生 FFT 栅格接纳与普通逐光线接纳不可混用。

自动标量 FFT 兼容网格按实际出瞳长宽比调整两个瞳孔坐标间隔，负间距“不拉伸”和准备输入保持原契约。无焦累计衍射能量直接形成角域傅里叶间隔；原三项截面/能量 Close 与后续六项自动网格按各自原门槛核对，见[FFT/能量阶段](AFOCAL_FFT_ENERGY_REPAIR_2026-10-27.md)及[自动网格阶段](AFOCAL_AUTOMATIC_GRID_REPAIR_2026-10-30.md)。验收针对适用的用户结果、物理轴、单位和参考/归一化，内部节点或遍历不同本身不构成精度阻断；最新未关闭范围见[示例交接](EXAMPLE_ACCURACY_HANDOFF_2026-11-01.md)。
