# 表面分析

“分析 → 表面”包含 11 项：矢高表；矢高图、曲率图、表面斜率；矢高、曲率、斜率截面；相位、相位斜率；相位、相位斜率截面。入口接入正式 Core、Application 和统一分析窗口。

选择实际表面和 33／65／129／257 采样。二维面数据可切换伪彩色、灰度、等高线与可交互三维曲面。图、数据、文本及 PNG／报告使用同一结果；绘图缩放仍由全局设置决定。矢高表默认打开数据页，沿局部 +Y 从顶点向孔径正侧列出矢高；其他截面为穿过原点的完整弦，角度从局部 +X 起算，90° 沿 +Y。

数值使用共享 `SurfaceProfileMetrics`／`SurfaceDifferentialMetrics`／`SurfacePhaseMetrics`。矢高为 mm，斜率为无量纲，法曲率为 mm⁻¹，相位为 waves（2π rad），相位斜率为 waves/mm。斜率／曲率提供子午、弧矢、X、Y；斜率另有梯度模值。相位随所选波长评估，普通折射／反射界面没有额外相位轮廓时显示零，不把几何光程或镀膜相位当作面相位。

按实际圆形、环形、偏心径向、矩形或椭圆孔径取样，孔外与内孔保留空白；未提供物理孔径时使用净半口径。离轴坐标将绘图／截面原点移至孔径中心，数据表 X/Y 继续采用表面顶点坐标。坐标参考面、无有效孔径、超出实数定义域及不支持的面型给出不可用原因。共享批量相位评估保留累计工作预算、取消及实际计算进度。

当前可减去基准球面，或相位在顶点的常数；后者明确命名“顶点相位”，与 Zernike 拟合活塞有区别。最佳拟合球面、复合轮廓、Zernike 倾斜／光焦度移除、曲率模值及自定义等高线间隔尚未接通，因此不提供无效选择。解析导数限共享服务已支持的平面、标准圆锥、偶／奇非球面、分区及 XY 多项式；其他面形的矢高可以单独可用，导数并不自动可用。

偏振光瞳另增加左下方输入 Jones 示意、透过率彩图及椭圆方位彩图。示意取自当前窗口实际系统／独立输入：该光瞳分析使用指定相干 Jones 输入。方位为输出局部 Ex/Ey 投影的长轴角，圆偏振、零横向场及无效光线保留未定义。输出功率仍包括 Ez。三种显示保留相同定义的原始追迹表，不更改光学采样或计算约定。

功能定义核对了官方的[表面矢高说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Sag.html)、[曲率说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Curvature.html)、[斜率说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Slope.html)和[面相位说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Phase.html)。这是功能参考，未进行新原生数值捕获或完整选项兼容认证。当前验证范围见 [状态](CURRENT_STATUS.md)。
