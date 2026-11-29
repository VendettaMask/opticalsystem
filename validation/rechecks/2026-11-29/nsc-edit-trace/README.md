# 非序列示例编辑、三维模型与追迹对照

2026-11-29，Windows Release，独立 Ansys Zemax OpticStudio 26.1.0。原先只能浏览的 102 个文件均已实测修改一个自由位置、保存、关闭工程并重开。其中 5 个新增原生追迹，另外 97 个仍有完整传播或对象模型缺项。另 4 个原先已能追迹的文件作为回归对照。

## 编辑与几何

对 106 个设计共 522 个源对象，分别在 C# 工作区文档和独立的 Zemax 临时工程中，把第一个可编辑的位置增加 0.125 个原文件长度单位。两端均保存并重开，106 个改动的最大绝对差为 0。原文件的 3,128 个自由位姿数据与 ZOS-API 对照的最大绝对差为 0。每个文件测了一个位置编辑，数值参数和拾取保护另有回归用例。

当前共 351 个映射对象可进入三维场景。对这些对象逐个比较组内坐标原点和三根局部单位轴，修改前和重开后的原点最大分量差均为 1.09e-11 mm，旋转矩阵最大分量差均为 1.11e-15。计数包含空参考对象和光源符号。坐标对照只核验位姿，表中的数量也不代表 Zemax 三维曲面逐顶点验收。

97 个待补齐文件中，27 个已有全部 NSC 对象的几何表示，52 个显示部分对象，18 个尚无可显示的对象。42 个设计还需要处理顺序系统与非序列组之间的端口。

[逐文件 C# 编辑与重开记录](catalog.json) · [原始 Zemax 位姿和矩阵](zemax-objects.json) · [独立修改并重开的 Zemax 矩阵](zemax-edited-poses.json) · [原文件 SHA-256、对象号与逐行阻断诊断](import-audit.json.gz)

POB 棱镜现在按三角形记录每次相交应执行的反射、吸收或材料交互，保留原始面号。遇到非闭合或拓扑检查失败的体，预览仍显示文件给出的三角形，并标出体传播限制。此项使三维场景又能显示 17 个原文件对象。单射线回归覆盖相同面号的两条光线分别被反射和吸收，以及移除原资源后从 STAROPT 重开再追迹。

从原始 30°–60°–90° 棱镜系统复制第一个 NSC 对象，保留物体位姿、玻璃、波长和逐面交互，两端分别从相同的三个位置发射单射线。每条射线的五个交点依次为透射、反射、全内反射、反射和透射。15 个交点的位置欧氏距离最大差 2.71e-15 mm，入射单位方向向量的欧氏距离最大差 4.97e-16，面号全部一致。STAROPT 重开后交点逐项一致。本项只验证组内棱镜，未计入整机追迹数量。[Zemax 逐段回执](zemax-prism-facets.json) · [本程序重开前后逐段对照](prism-facets-comparison.json)

## 五个新增追迹文件

几何求交、光源发射和探测器累积均在本地 C# 内核运行。下表比较原设计的全部探测器像素。两端使用原始发射数量和探测器尺寸。功率按各自系统的总发射量归一化，表中 Δ 为本程序减 Zemax。两个蒙特卡洛求解器分别采样，表内数值为本次实测差异，未设光学等价验收阈值。

| 文件 | 源光线数 | 探测器 | 网格 | 本程序命中 | Zemax 命中 | 接收通量占比 Δ（百分点） | 最大单像素通量差／总发射量 |
| --- | ---: | ---: | --- | ---: | ---: | ---: | ---: |
| [simple LXHL-BD01 LED model.ZMX](led-comparison.json) | 1,000,000 | 2 | 100 × 100 | 993,001 | 993,540 | -0.053900 | 8.1e-05 |
| [User aperture sample.zmx](uda-comparison.json) | 1,000,000 | 4 | 100 × 100 | 32,564 | 32,835 | -0.027100 | 2.2e-05 |
| [User aperture sample.zmx](uda-comparison.json) | 1,000,000 | 5 | 100 × 100 | 554,132 | 553,743 | +0.038900 | 7.2e-05 |
| [Integrating Sphere.zmx](sphere-comparison.json) | 1,000,000 | 5 | 101 × 101 | 445,792 | 446,492 | -0.070000 | 4.94572e-05 |
| [Integrating Sphere.zmx](sphere-comparison.json) | 1,000,000 | 6 | 101 × 101 | 447,200 | 446,352 | +0.084800 | 4.18652e-05 |
| [Cones.zmx](cones-comparison.json) | 52,000 | 16 | 100 × 100 | 46,465 | 46,321 | -0.622667 | 0.00378 |
| [Cones.zmx](cones-comparison.json) | 52,000 | 17 | 100 × 100 | 459 | 458 | +0.229333 | 0.000993333 |
| [Polygonal lightpipes.ZMX](pipes-comparison.json) | 5,000,000 | 14 | 100 × 100 | 999,999 | 1,000,000 | -0.000020 | 1.46191e-05 |
| [Polygonal lightpipes.ZMX](pipes-comparison.json) | 5,000,000 | 15 | 100 × 100 | 999,996 | 1,000,000 | -0.000080 | 7.03719e-06 |
| [Polygonal lightpipes.ZMX](pipes-comparison.json) | 5,000,000 | 16 | 100 × 100 | 1,000,000 | 999,998 | +0.000040 | 7.11386e-06 |
| [Polygonal lightpipes.ZMX](pipes-comparison.json) | 5,000,000 | 17 | 100 × 100 | 999,998 | 999,998 | -0.000000 | 6.5169e-06 |
| [Polygonal lightpipes.ZMX](pipes-comparison.json) | 5,000,000 | 18 | 100 × 100 | 1,000,000 | 999,999 | +0.000020 | 4.67889e-05 |

五个设计合计 12 个探测器、120,402 个像素。相同随机种子下，STAROPT 重开前后每个探测器的全部通道和能量收支完全一致。Zemax 实测使用原文件的散射、偏振和分裂设置，遇到个别射线错误继续追迹，完整发射量记录在下列原始回执中。

[径向 LED](zemax-led.json) · [用户口径](zemax-uda.json) · [积分球](zemax-sphere-complete.json) · [圆锥阵列](zemax-cones.json) · [多边形光管](zemax-pipes.json)

圆锥和光管的共用侧壁求交覆盖圆锥、圆柱与共面圆环，保留中空开口。光管对照暴露了负虚源距离发射方向错误，修复后 5 个探测器的命中数与 Zemax 分别相差 1、4、2、0、1 条。相同网格的多个实例复用一份几何，各自保留位姿和材料。[Ansys 锥面定义](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Cone.html) · [Ansys 光管定义](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Cylinder_Pipe.html) · [Ansys 光源距离与方向](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Source_Ellipse.html)

## 原先受限的 102 个文件

每行均已对照 Zemax 核验编辑及重开。几何列记为已表示的 NSC 对象数／原始 NSC 对象数。混合设计的顺序镜组另计。“待补齐”列列出主要原因，完整诊断及记录行号见上方回执。

| 分类／文件 | NSC 几何 | 完整原生追迹 | 待补齐 |
| --- | ---: | --- | --- |
| Birefringence/Extraordinary dispersion.ZMX | 4/4 | 未接通 | 双折射路径 |
| Birefringence/Imaging through Birefringent Cube.ZMX | 4/5 | 未接通 | Slide、全局记录、活动对象属性、双折射路径 |
| Birefringence/Wollaston prism using non-sequential ray-tracing.zmx | 4/4 | 未接通 | 活动对象属性、双折射路径 |
| Coherence Interference and Diffraction/Interference Example 1- A Simple Interferometer.ZMX | 7/7 | 未接通 | 全局记录、活动对象属性 |
| Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX | 7/9 | 未接通 | OddAsphereLens、活动对象属性 |
| Coherence Interference and Diffraction/Interference Example 3- Coherence Length Reduces Fringe Visibility.ZMX | 5/5 | 未接通 | 活动对象属性 |
| Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX | 5/6 | 未接通 | 对象参数或材料、探测模式 |
| Colorimetry/Example 2 Black Body and Grating.ZMX | 2/4 | 未接通 | DiffractionGrating、活动对象属性 |
| Colorimetry/Example 3 Grating Splits up Color.ZMX | 2/3 | 未接通 | DiffractionGrating、活动对象属性 |
| Colorimetry/Example 4 An Array of White LEDs Illuminates a Wineglass.ZMX | 3/5 | 未接通 | FreeformZ、活动对象属性 |
| Diffractives/Binary 2.zmx | 0/1 | 未接通 | Binary2、组变换、全局记录、混合端口、活动对象属性 |
| Diffractives/Diffraction grating fringes.zmx | 2/3 | 未接通 | DiffractionGrating、全局记录、活动对象属性 |
| Diffractives/Diffraction grating lens with hole.zmx | 1/2 | 未接通 | DiffractionGrating、组变换、混合端口、活动对象属性 |
| Diffractives/Diffraction grating multiple orders MC model.zmx | 0/2 | 未接通 | DiffractionGrating、组变换、全局记录、多配置或设计定义、混合端口、活动对象属性、对象参数或材料 |
| Diffractives/Diffraction grating multiple orders.zmx | 3/4 | 未接通 | DiffractionGrating、全局记录、活动对象属性 |
| Diffractives/Diffraction Grating.zmx | 0/1 | 未接通 | DiffractionGrating、组变换、全局记录、混合端口、活动对象属性 |
| Fibers/Beam delivery system.zmx | 1/1 | 未接通 | 全局记录、组变换、混合端口、活动对象属性 |
| Fibers/Core clad fiber.zmx | 2/2 | 未接通 | 全局记录、组变换、多配置或设计定义、混合端口、活动对象属性 |
| Fibers/Fiber with tilted face.ZMX | 2/5 | 未接通 | SourceDiode、Cylinder2Volume |
| Fibers/Glass rods.zmx | 5/5 | 未接通 | 全局记录、组变换、混合端口、活动对象属性 |
| Fibers/grating-grin-fiber.ZMX | 11/13 | 未接通 | DiffractionGrating、活动对象属性 |
| Fibers/Light pipe.ZMX | 3/5 | 未接通 | TorusVolume |
| Fibers/Polygonal lightpipes.ZMX | 20/20 | 已运行 | — |
| Fresnel Lenses/A complex Fresnel lens with individually controllable rings.zmx | 1/6 | 未接通 | AnnularAsphericLens、活动对象属性、对象参数或材料 |
| Fresnel Lenses/Fresnel lens cylinder structure.zmx | 0/1 | 未接通 | Fresnel1、组变换、全局记录、混合端口、活动对象属性 |
| Fresnel Lenses/Fresnel lens from table.zmx | 0/1 | 未接通 | TabulatedFrenselRadial、组变换、全局记录、混合端口、活动对象属性 |
| Fresnel Lenses/Fresnel lens ideal.zmx | 0/1 | 未接通 | Fresnel2、组变换、全局记录、混合端口 |
| Fresnel Lenses/Fresnel lens radial structure.zmx | 0/1 | 未接通 | Fresnel1、组变换、全局记录、混合端口、活动对象属性 |
| Fresnel Lenses/Fresnel lens unfaceted table.ZMX | 0/1 | 未接通 | TabulatedFactedRadial、组变换、混合端口、活动对象属性 |
| Geometry Creation/Array Example 1-  a three-dimensional array of lenses.ZMX | 2/3 | 未接通 | Array |
| Geometry Creation/Array Example 2-  an array of GRIN lenses.ZMX | 4/7 | 未接通 | Array、活动对象属性 |
| Geometry Creation/Array Example 3-  an array of Boolean objects.ZMX | 2/5 | 未接通 | Extruded、Boolean、Array、活动对象属性 |
| Geometry Creation/Boolean Example 1-  basic operations.ZMX | 3/4 | 未接通 | BooleanNative、全局记录、多配置或设计定义、活动对象属性 |
| Geometry Creation/Boolean Example 2-  a lens with a hexagonal edge.ZMX | 2/4 | 未接通 | Extruded、BooleanNative、活动对象属性 |
| Geometry Creation/Boolean Example 3-  a diffractive scattering Boolean object.ZMX | 4/7 | 未接通 | DiffractionGrating、Extruded、BooleanNative、活动对象属性 |
| Geometry Creation/Boolean Example 4-  a lens mount.ZMX | 4/6 | 未接通 | BooleanNative、活动对象属性 |
| Geometry Creation/Boolean Example 5-  a complex light pipe.ZMX | 2/8 | 未接通 | TorusVolume、BooleanNative、活动对象属性 |
| Geometry Creation/Ring Array Example 1- Fly's Eye Array.ZMX | 1/5 | 未接通 | ArrayRing、活动对象属性 |
| Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX | 1/4 | 未接通 | ArrayRing、活动对象属性 |
| Geometry Creation/Ring Array Example 3- Hexapolar Array.ZMX | 1/5 | 未接通 | ArrayRing、活动对象属性 |
| Geometry Creation/Swept Object Example 1-  a ring lens.ZMX | 2/3 | 未接通 | Swept、活动对象属性 |
| GRINs/Gradium NSC.ZMX | 3/3 | 未接通 | 活动对象属性 |
| GRINs/GRIN prism.ZMX | 4/4 | 未接通 | 活动对象属性、多边形体边界 |
| LightningTrace/Lightning Trace Demonstration 1.ZMX | 0/3 | 未接通 | SourceIESNAFile、活动对象属性 |
| LightningTrace/Lightning Trace Demonstration 2.ZMX | 3/13 | 未接通 | Slide、环境、全局记录、活动对象属性、对象参数或材料 |
| LightningTrace/Lightning Trace Optimization Demonstration.ZMX | 0/3 | 未接通 | SourceIESNAFile、全局记录、活动对象属性 |
| Miscellaneous/Cones.zmx | 17/17 | 已运行 | — |
| Miscellaneous/Cylinder lens.zmx | 0/1 | 未接通 | ToroidalLens、组变换、全局记录、混合端口 |
| Miscellaneous/Demo 1.zmx | 6/7 | 未接通 | 全局记录、组变换、混合端口、活动对象属性 |
| Miscellaneous/Demo 2.zmx | 10/11 | 未接通 | RectangularPipe、全局记录、组变换、混合端口、活动对象属性 |
| Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx | 3/8 | 未接通 | SourceVolumeElliptical、AsphericSurface、LensletArray2、活动对象属性、探测模式 |
| Miscellaneous/Embedded objects.zmx | 2/13 | 未接通 | RectangularPipe、全局记录、组变换、混合端口、活动对象属性 |
| Miscellaneous/Freeform optimization.zmx | 2/5 | 未接通 | CADPartSTEPIGESSAT、SourceFile、FreeformZ、全局记录、活动对象属性 |
| Miscellaneous/Integrating Sphere.zmx | 6/6 | 已运行 | — |
| Miscellaneous/Lens in lens.zmx | 2/2 | 未接通 | 组变换、全局记录、混合端口 |
| Miscellaneous/Lens with hole straddled.zmx | 3/3 | 未接通 | 组变换、混合端口 |
| Miscellaneous/Lens with hole.zmx | 2/2 | 未接通 | 组变换、混合端口 |
| Miscellaneous/MEMS device.zmx | 7/8 | 未接通 | MEMS、全局记录、活动对象属性 |
| Miscellaneous/Mirror with hole.zmx | 2/2 | 未接通 | 全局记录、组变换、混合端口 |
| Miscellaneous/Multiple mirror telescope.zmx | 56/56 | 未接通 | 全局记录、组变换、混合端口、单位 |
| Miscellaneous/Toroid lens.zmx | 0/1 | 未接通 | ToroidalLens、组变换、全局记录、混合端口 |
| Miscellaneous/Torus pipe.zmx | 1/3 | 未接通 | TorusSurface、组变换、混合端口 |
| Miscellaneous/User aperture sample.zmx | 5/5 | 已运行 | — |
| Miscellaneous/Voxel detector for flash lamp pumping.ZMX | 1/6 | 未接通 | SourceTube、ToroidalSurface、DetectorVolume |
| Phosphors and Fluorescence/Fluorescence Example using Waveshift.ZMX | 3/5 | 未接通 | 活动对象属性 |
| Phosphors and Fluorescence/White LED Phosphor.zmx | 0/5 | 未接通 | SourceFile、CADPartSTEPIGESSAT、活动对象属性、对象参数或材料 |
| Prisms/30 60 90 prism.zmx | 1/1 | 未接通 | 组变换、全局记录、混合端口、活动对象属性 |
| Prisms/45 degree apex pair.zmx | 2/2 | 未接通 | 组变换、混合端口、活动对象属性 |
| Prisms/Abbe reversion.zmx | 1/1 | 未接通 | 组变换、混合端口、活动对象属性、多边形体边界 |
| Prisms/Abbe roof.ZMX | 1/1 | 未接通 | 组变换、混合端口、活动对象属性、多边形体边界 |
| Prisms/Amici roof with penta prism.zmx | 2/2 | 未接通 | 组变换、混合端口、活动对象属性 |
| Prisms/Bauernfeind prism.zmx | 2/2 | 未接通 | 组变换、混合端口、活动对象属性 |
| Prisms/Corner Cube using POB.ZMX | 2/2 | 未接通 | 组变换、全局记录、混合端口 |
| Prisms/Double dove prism.zmx | 1/1 | 未接通 | 组变换、混合端口、活动对象属性、多边形体边界 |
| Prisms/Half penta prisms and amici roof.zmx | 3/3 | 未接通 | 组变换、混合端口、活动对象属性 |
| Prisms/Leman roof.zmx | 1/1 | 未接通 | 组变换、混合端口、活动对象属性、多边形体边界 |
| Prisms/Pechan prism.zmx | 1/1 | 未接通 | 组变换、混合端口、活动对象属性、多边形体边界 |
| Prisms/Penta prisms.ZMX | 2/4 | 未接通 | 组变换、混合端口、活动对象属性 |
| Ray splitting/A simple brightness enhancement filter.ZMX | 2/4 | 未接通 | SourceTube、ToroidalSurface、多边形体边界 |
| Ray splitting/Beam splitter.ZMX | 7/7 | 未接通 | 活动对象属性 |
| Ray splitting/Ronchi test.zmx | 4/5 | 未接通 | DiffractionGrating、活动对象属性 |
| Ray splitting/Twyman-Green.ZMX | 4/6 | 未接通 | 活动对象属性 |
| Reflectors/3 helical lamps with reflectors.ZMX | 6/12 | 未接通 | TabulatedFactedRadial、SourceFilament、活动对象属性 |
| Reflectors/Cylinder faceted reflector.zmx | 0/1 | 未接通 | TabulatedFactedToroid、全局记录、组变换、混合端口、活动对象属性 |
| Reflectors/Lamp reflector faceted bell.ZMX | 1/2 | 未接通 | TabulatedFactedRadial、全局记录、组变换、混合端口、活动对象属性 |
| Reflectors/Lamp reflector faceted cone.ZMX | 1/2 | 未接通 | TabulatedFactedRadial、全局记录、组变换、混合端口、活动对象属性 |
| Reflectors/Lamp reflector hyperhemisphere.ZMX | 0/1 | 未接通 | 全局记录、组变换、混合端口、活动对象属性、对象参数或材料 |
| Reflectors/Radial faceted reflector.ZMX | 0/1 | 未接通 | TabulatedFactedRadial、全局记录、组变换、混合端口、活动对象属性 |
| Reflectors/Toroidal faceted reflector.ZMX | 0/1 | 未接通 | TabulatedFactedToroid、全局记录、组变换、混合端口、活动对象属性 |
| Scattering/ABg scattering surface.ZMX | 3/4 | 未接通 | 活动对象属性 |
| Scattering/Bubbles in lens.ZMX | 8/8 | 未接通 | 全局记录、组变换、混合端口 |
| Scattering/Bulk scatter.ZMX | 2/3 | 未接通 | 活动对象属性 |
| Scattering/Importance Sampling Demonstration.ZMX | 0/8 | 未接通 | SourceIESNAFile、活动对象属性 |
| Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX | 2/4 | 未接通 | 活动对象属性 |
| Scattering/Tabular BSDF scattering surface with Importance Sampling.ZMX | 4/6 | 未接通 | 活动对象属性、探测模式 |
| Scattering/Tabular BSDF scattering surface.ZMX | 1/3 | 未接通 | 活动对象属性 |
| Sources/Array of diodes.ZMX | 1/2 | 未接通 | SourceDiode、探测模式 |
| Sources/Diode sample.ZMX | 1/2 | 未接通 | SourceDiode、全局记录、活动对象属性 |
| Sources/led_model.ZMX | 1/11 | 未接通 | SourceVolumeRectangular、DetectorPolar、TorusVolume、活动对象属性、对象参数或材料 |
| Sources/Projector Modeled Using an IES Data File.ZMX | 2/3 | 未接通 | SourceIESNAFile、探测模式 |
| Sources/simple LXHL-BD01 LED model.ZMX | 2/2 | 已运行 | — |
| Sources/Slide sample.ZMX | 1/4 | 未接通 | Slide、全局记录、活动对象属性 |

## 复核入口

[逐文件编辑和探测器验证工具](../../../../tools/OpticalSystemDesign.NscValidation/NscWorkspaceCheck.cs) · [Zemax 位姿采集](../../../../tools/zemax_parity/nsc_object_reference.py) · [Zemax 探测器采集](../../../../tools/zemax_parity/nsc_detector_reference.py) · [非序列回归回执](nonsequential-verified.trx)
