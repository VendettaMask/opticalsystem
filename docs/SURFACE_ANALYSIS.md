# 表面分析

“分析 → 表面”包含 11 项：矢高表；矢高图、曲率图、表面斜率；矢高、曲率、斜率截面；相位、相位斜率；相位、相位斜率截面。入口接入正式 Core、Application 和统一分析窗口。

选择实际表面和 33／65／129／257 采样，相位及其斜率／截面另支持 513，保留原保存的高密度相位窗口。二维面数据可切换伪彩色、灰度、反相灰度、等高线与可交互三维曲面；反相灰度只翻转亮度，不改数值或色标范围。图、数据、文本及 PNG／报告使用同一结果；绘图缩放仍由全局设置决定。矢高表默认打开数据页，沿局部 +Y 从顶点向孔径正侧列出矢高；其他截面为穿过原点的完整弦，角度从局部 +X 起算，90° 沿 +Y。

示例转换器接通原 ZDA 类型 381 的表面相位窗口，按实际记录恢复表面编号、波长、网格及显示方式。消色差单透镜及反射全息使用 65² 网格，透射全息保留 513²；原窗口 GUID、分栏、顺序、文件及源记录哈希不变。未识别的去项、Modulo 或等高线格式不能静默获取缺省值；本读取子集要求原记录相应字段为零。尤其不会将 Zernike 拟合活塞移除替换为顶点常数。只读原参数与实际窗口验证见[本轮记录](../validation/rechecks/2026-12-04/surface-phase-windows/README.md)。

原类型 380（矢高）及 384（曲率）也接入同一工作区转换流程，覆盖五个矢高窗口与一个曲率窗口。恢复各自的分析面、结构选择、65²／129²／257² 网格、三维／伪彩色／反相灰度及曲率方向，保留同一示例的重复窗口、原后缀和独立 GUID。Grid Sag Example 的两张图分别选择原结构 2／1，不跟随当前结构错误地读取被忽略的面。反射全息面本身为平面，矢高显示零；相位由其独立的相位窗口显示。网格面使用真实已保存的 GARR 数据，矩形有效网格外保留空白，不换成基准球面或平面。[面形窗口与检查](../validation/rechecks/2026-12-04/surface-shape-windows/README.md)

没有显式孔径且所选结构尚无正的光线计算半口径时，网格面按自身有限数据范围绘图；普通几何没有有效半口径则明确不可用。不会将零半口径交给孔径构造器后悄悄变成 0.001 mm，也不会放大真实的小孔径。此范围只用于本地表面分析，不修改镜头半口径、结构选择或追迹约定。

数值使用共享 `SurfaceProfileMetrics`／`SurfaceDifferentialMetrics`／`SurfacePhaseMetrics`。矢高为 mm，斜率为无量纲，法曲率为 mm⁻¹，相位为 waves（2π rad），相位斜率为 waves/mm。斜率／曲率提供子午、弧矢、X、Y；斜率另有梯度模值。相位随所选波长评估，普通折射／反射界面没有额外相位轮廓时显示零，不把几何光程或镀膜相位当作面相位。

按实际圆形、环形、偏心径向、矩形或椭圆孔径取样，孔外与内孔保留空白；未提供物理孔径时使用净半口径。离轴坐标将绘图／截面原点移至孔径中心，数据表 X/Y 继续采用表面顶点坐标。坐标参考面、无有效孔径、超出实数定义域及不支持的面型给出不可用原因。共享批量相位评估保留累计工作预算、取消及实际计算进度。

当前可减去基准球面，或相位在顶点的常数；后者明确命名“顶点相位”，与 Zernike 拟合活塞有区别。最佳拟合球面、复合轮廓、Zernike 倾斜／光焦度移除、曲率模值及自定义等高线间隔尚未接通，因此不提供无效选择。解析导数限共享服务已支持的平面、标准圆锥、偶／奇非球面、分区、XY 多项式及不规则面。不规则面在实际偏心／倾斜临时坐标中解析评估圆锥及球差／像散／彗差，再由隐式曲面变换求局部矢高图的梯度和 Hessian，不用数值差分代替产品导数；图在该点垂直或定义域无效时明确不可用。其他面形的矢高可以单独可用，导数并不自动可用。

偏振光瞳另增加左下方输入 Jones 示意、透过率彩图及椭圆方位彩图。示意取自当前窗口实际系统／独立输入：该光瞳分析使用指定相干 Jones 输入。方位为输出局部 Ex/Ey 投影的长轴角，圆偏振、零横向场及无效光线保留未定义。输出功率仍包括 Ez。三种显示保留相同定义的原始追迹表，不更改光学采样或计算约定。

功能定义核对了官方的[表面矢高说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Sag.html)、[曲率说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Curvature.html)、[斜率说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Slope.html)和[面相位说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Phase.html)。这是功能参考，未进行新原生数值捕获或完整选项兼容认证。当前验证范围见 [状态](CURRENT_STATUS.md)。
