# 内置非序列 ZMX 打开验证

2026-11-29，Windows Release。16 类、106 个文件，合计 522 个源对象。通用打开服务和非序列工作区入口逐文件验证成功。修复前完整导入 4 个，另 102 个被界面拒绝。

本轮有 4 个文件进入原生对象编辑器并在保存重开后成功计算布局光线。另 102 个打开完整的只读源文件对象表，逐一保存为 STAROPT 并重开，核对原始 ZMX 字节和追迹限制。后者有 41 个具有可预览的组内几何。完整追迹继续受对象、物理属性、混合端口或资源支持范围限制。

离屏回归共 68 项通过，覆盖真实文件选择器、默认顺序模式自动识别、三主题示例菜单、对象表显示、撤销、取消及无效文件保护。[测试回执](final-open.trx)。本轮验证文件、场景与布局功能，未开展 Zemax 探测器数值对照。

| 文件 | ZMX 模式 | 非序列工作区 | 原生或可预览对象数 / 源对象数 |
| --- | --- | --- | --- |
| Birefringence/Color Fringes.ZMX | NSC | 原生场景 | 5/5 |
| Birefringence/Extraordinary dispersion.ZMX | NSC | 只读对象表 | 3/4 |
| Birefringence/Imaging through Birefringent Cube.ZMX | NSC | 只读对象表 | 0/5 |
| Birefringence/Wollaston prism using non-sequential ray-tracing.zmx | NSC | 只读对象表 | 0/4 |
| Coherence Interference and Diffraction/Interference Example 1- A Simple Interferometer.ZMX | NSC | 只读对象表 | 0/7 |
| Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX | NSC | 只读对象表 | 3/9 |
| Coherence Interference and Diffraction/Interference Example 3- Coherence Length Reduces Fringe Visibility.ZMX | NSC | 只读对象表 | 0/5 |
| Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX | NSC | 只读对象表 | 4/6 |
| Colorimetry/Example 1  Two-color mixing gives white.ZMX | NSC | 原生场景 | 5/5 |
| Colorimetry/Example 2 Black Body and Grating.ZMX | NSC | 只读对象表 | 0/4 |
| Colorimetry/Example 3 Grating Splits up Color.ZMX | NSC | 只读对象表 | 2/3 |
| Colorimetry/Example 4 An Array of White LEDs Illuminates a Wineglass.ZMX | NSC | 只读对象表 | 1/5 |
| Diffractives/Binary 2.zmx | SEQ | 只读对象表 | 0/1 |
| Diffractives/Diffraction grating fringes.zmx | NSC | 只读对象表 | 0/3 |
| Diffractives/Diffraction grating lens with hole.zmx | SEQ | 只读对象表 | 0/2 |
| Diffractives/Diffraction grating multiple orders MC model.zmx | SEQ | 只读对象表 | 0/2 |
| Diffractives/Diffraction grating multiple orders.zmx | NSC | 只读对象表 | 1/4 |
| Diffractives/Diffraction Grating.zmx | SEQ | 只读对象表 | 0/1 |
| Fibers/Beam delivery system.zmx | SEQ | 只读对象表 | 0/1 |
| Fibers/Core clad fiber.zmx | SEQ | 只读对象表 | 0/2 |
| Fibers/Fiber with tilted face.ZMX | NSC | 只读对象表 | 2/5 |
| Fibers/Glass rods.zmx | SEQ | 只读对象表 | 0/5 |
| Fibers/grating-grin-fiber.ZMX | NSC | 只读对象表 | 3/13 |
| Fibers/Light pipe.ZMX | NSC | 只读对象表 | 2/5 |
| Fibers/Polygonal lightpipes.ZMX | NSC | 只读对象表 | 15/20 |
| Fresnel Lenses/A complex Fresnel lens with individually controllable rings.zmx | NSC | 只读对象表 | 1/6 |
| Fresnel Lenses/Fresnel lens cylinder structure.zmx | SEQ | 只读对象表 | 0/1 |
| Fresnel Lenses/Fresnel lens from table.zmx | SEQ | 只读对象表 | 0/1 |
| Fresnel Lenses/Fresnel lens ideal.zmx | SEQ | 只读对象表 | 0/1 |
| Fresnel Lenses/Fresnel lens radial structure.zmx | SEQ | 只读对象表 | 0/1 |
| Fresnel Lenses/Fresnel lens unfaceted table.ZMX | SEQ | 只读对象表 | 0/1 |
| Geometry Creation/Array Example 1-  a three-dimensional array of lenses.ZMX | NSC | 只读对象表 | 2/3 |
| Geometry Creation/Array Example 2-  an array of GRIN lenses.ZMX | NSC | 只读对象表 | 0/7 |
| Geometry Creation/Array Example 3-  an array of Boolean objects.ZMX | NSC | 只读对象表 | 2/5 |
| Geometry Creation/Boolean Example 1-  basic operations.ZMX | NSC | 只读对象表 | 1/4 |
| Geometry Creation/Boolean Example 2-  a lens with a hexagonal edge.ZMX | NSC | 只读对象表 | 2/4 |
| Geometry Creation/Boolean Example 3-  a diffractive scattering Boolean object.ZMX | NSC | 只读对象表 | 4/7 |
| Geometry Creation/Boolean Example 4-  a lens mount.ZMX | NSC | 只读对象表 | 1/6 |
| Geometry Creation/Boolean Example 5-  a complex light pipe.ZMX | NSC | 只读对象表 | 1/8 |
| Geometry Creation/Ring Array Example 1- Fly's Eye Array.ZMX | NSC | 只读对象表 | 1/5 |
| Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX | NSC | 只读对象表 | 1/4 |
| Geometry Creation/Ring Array Example 3- Hexapolar Array.ZMX | NSC | 只读对象表 | 1/5 |
| Geometry Creation/Swept Object Example 1-  a ring lens.ZMX | NSC | 只读对象表 | 2/3 |
| GRINs/Gradium NSC.ZMX | NSC | 只读对象表 | 2/3 |
| GRINs/GRIN prism.ZMX | NSC | 只读对象表 | 0/4 |
| LightningTrace/Lightning Trace Demonstration 1.ZMX | NSC | 只读对象表 | 0/3 |
| LightningTrace/Lightning Trace Demonstration 2.ZMX | NSC | 只读对象表 | 0/13 |
| LightningTrace/Lightning Trace Optimization Demonstration.ZMX | NSC | 只读对象表 | 0/3 |
| Miscellaneous/Cones.zmx | NSC | 只读对象表 | 5/17 |
| Miscellaneous/Cylinder lens.zmx | SEQ | 只读对象表 | 0/1 |
| Miscellaneous/Demo 1.zmx | SEQ | 只读对象表 | 0/7 |
| Miscellaneous/Demo 2.zmx | SEQ | 只读对象表 | 10/11 |
| Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx | NSC | 只读对象表 | 1/8 |
| Miscellaneous/Embedded objects.zmx | SEQ | 只读对象表 | 0/13 |
| Miscellaneous/Even asphere.zmx | NSC | 原生场景 | 5/5 |
| Miscellaneous/Freeform optimization.zmx | NSC | 只读对象表 | 1/5 |
| Miscellaneous/Integrating Sphere.zmx | NSC | 只读对象表 | 0/6 |
| Miscellaneous/Lens in lens.zmx | SEQ | 只读对象表 | 2/2 |
| Miscellaneous/Lens with hole straddled.zmx | SEQ | 只读对象表 | 1/3 |
| Miscellaneous/Lens with hole.zmx | SEQ | 只读对象表 | 2/2 |
| Miscellaneous/MEMS device.zmx | NSC | 只读对象表 | 0/8 |
| Miscellaneous/Mirror with hole.zmx | SEQ | 只读对象表 | 0/2 |
| Miscellaneous/Multiple mirror telescope.zmx | SEQ | 只读对象表 | 0/56 |
| Miscellaneous/Toroid lens.zmx | SEQ | 只读对象表 | 0/1 |
| Miscellaneous/Torus pipe.zmx | SEQ | 只读对象表 | 0/3 |
| Miscellaneous/User aperture sample.zmx | NSC | 只读对象表 | 3/5 |
| Miscellaneous/Voxel detector for flash lamp pumping.ZMX | NSC | 只读对象表 | 0/6 |
| Phosphors and Fluorescence/Fluorescence Example using Waveshift.ZMX | NSC | 只读对象表 | 2/5 |
| Phosphors and Fluorescence/White LED Phosphor.zmx | NSC | 只读对象表 | 0/5 |
| Prisms/30 60 90 prism.zmx | SEQ | 只读对象表 | 0/1 |
| Prisms/45 degree apex pair.zmx | SEQ | 只读对象表 | 0/2 |
| Prisms/Abbe reversion.zmx | SEQ | 只读对象表 | 0/1 |
| Prisms/Abbe roof.ZMX | SEQ | 只读对象表 | 0/1 |
| Prisms/Amici roof with penta prism.zmx | SEQ | 只读对象表 | 0/2 |
| Prisms/Bauernfeind prism.zmx | SEQ | 只读对象表 | 0/2 |
| Prisms/Corner Cube using POB.ZMX | SEQ | 只读对象表 | 2/2 |
| Prisms/Double dove prism.zmx | SEQ | 只读对象表 | 0/1 |
| Prisms/Half penta prisms and amici roof.zmx | SEQ | 只读对象表 | 0/3 |
| Prisms/Leman roof.zmx | SEQ | 只读对象表 | 0/1 |
| Prisms/Pechan prism.zmx | SEQ | 只读对象表 | 0/1 |
| Prisms/Penta prisms.ZMX | SEQ | 只读对象表 | 0/4 |
| Ray splitting/A simple brightness enhancement filter.ZMX | NSC | 只读对象表 | 1/4 |
| Ray splitting/Beam splitter.ZMX | NSC | 只读对象表 | 0/7 |
| Ray splitting/Ronchi test.zmx | NSC | 只读对象表 | 1/5 |
| Ray splitting/Twyman-Green.ZMX | NSC | 只读对象表 | 2/6 |
| Reflectors/3 helical lamps with reflectors.ZMX | NSC | 只读对象表 | 3/12 |
| Reflectors/Cylinder faceted reflector.zmx | SEQ | 只读对象表 | 0/1 |
| Reflectors/Lamp reflector faceted bell.ZMX | SEQ | 只读对象表 | 0/2 |
| Reflectors/Lamp reflector faceted cone.ZMX | SEQ | 只读对象表 | 0/2 |
| Reflectors/Lamp reflector hyperhemisphere.ZMX | SEQ | 只读对象表 | 0/1 |
| Reflectors/Radial faceted reflector.ZMX | SEQ | 只读对象表 | 0/1 |
| Reflectors/Toroidal faceted reflector.ZMX | SEQ | 只读对象表 | 0/1 |
| Scattering/ABg scattering surface.ZMX | NSC | 只读对象表 | 3/4 |
| Scattering/Bubbles in lens.ZMX | SEQ | 只读对象表 | 8/8 |
| Scattering/Bulk scatter.ZMX | NSC | 只读对象表 | 0/3 |
| Scattering/Importance Sampling Demonstration.ZMX | NSC | 只读对象表 | 0/8 |
| Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX | NSC | 只读对象表 | 0/4 |
| Scattering/Tabular BSDF scattering surface with Importance Sampling.ZMX | NSC | 只读对象表 | 0/6 |
| Scattering/Tabular BSDF scattering surface.ZMX | NSC | 只读对象表 | 0/3 |
| Sources/Array of diodes.ZMX | NSC | 只读对象表 | 0/2 |
| Sources/Diode sample.ZMX | NSC | 只读对象表 | 0/2 |
| Sources/led_model.ZMX | NSC | 只读对象表 | 0/11 |
| Sources/Projector Modeled Using an IES Data File.ZMX | NSC | 只读对象表 | 1/3 |
| Sources/simple LXHL-BD01 LED model.ZMX | NSC | 只读对象表 | 1/2 |
| Sources/Slide sample.ZMX | NSC | 只读对象表 | 0/4 |
| Sources/sobol sampling.ZMX | NSC | 原生场景 | 4/4 |
