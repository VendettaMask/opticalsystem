# 95 份示例的分析与固定光线复查

分析列是本轮中途冻结的程序与 OpticStudio 2026 R1 历史采集的对照，未复核参考收敛性。固定光线列使用最终 Release 程序的 Core。两轮都重新导入全部示例并校验输入哈希。各列计数按请求或光线组统计，不能当作整份镜头通过。

[分析批次身份](interim-identity.json) · [比较器与结果哈希](comparator-sha256.json) · [每项判定与耗时](requests.csv) · [原始汇总](summary.json) · [最终光线批次身份](final-identity.json) · [逐组实测](final-ray-results.json)

分析共 3024 项，Incomparable 427，Pass 2528，Close 20，Difference 41，Error 8。固定光线有 165 组通过、86 组不可比。仅 Pass 计入通过。

95 份均已导入。历史分析表只有 93 份有行，90 份有可执行请求。第 28、35 份没有分析行。第 2、19、76 份只有不可执行的历史行。固定光线记录覆盖 92 份，第 2、28、35 份无记录。表中 0 / 0 表示没有记录。扩束镜的图像模拟有独立的全幅对照，不填入本表。

8 个 Error 均为 64×64 FFT MTF 采样的相邻有效点相位步长超过 0.5 波，软件返回不可用。保留本次请求的指定采样和不可用诊断，不以别的采样结果抵消。

[各项最大误差、单位、覆盖率及误差位置](metrics.csv)按请求编号关联，每个物理量单列。未得到有效指标的项目见请求表的原因及进程退出码。

2,904 项有可执行请求。Grid GRIN 的第 499、502 项因超时未得到有效结果，详见[第 499 项处置](../timeout-0499.json)与[后续运行](../95-resumed.log)。即使原生读取本身有问题，这两项执行也不计为成功。比较工具补登记了 19 种分析的原生身份，未给缺少适配器的分析增加通过判定。旧版和新版使用相同的原始数据、计算库和比较配置。

## 按分析统计

|分析|Incomparable|Pass|Close|Difference|Error|
|---|---:|---:|---:|---:|---:|
|Diffraction Encircled Energy|58|46|7|1|0|
|Encircled Energy|5|106|0|1|0|
|FFT PSF Cross Section|25|78|1|8|0|
|Field Curvature and Distortion|8|103|0|1|0|
|First Order|7|102|1|3|0|
|Huygens MTF|5|104|2|1|0|
|Huygens PSF|5|104|0|3|0|
|Huygens PSF Cross Section|5|103|0|4|0|
|Huygens Through Focus MTF|5|101|2|4|0|
|MTF|18|86|0|0|8|
|Optical Path Difference|76|275|4|8|0|
|PSF|69|41|1|1|0|
|RMS vs Field|6|105|1|0|0|
|Ray Fan|77|287|0|0|0|
|Relative Illumination|9|102|1|0|0|
|Single Ray Trace|25|334|0|5|0|
|Spot Diagram|17|347|0|0|0|
|Wavefront|7|104|0|1|0|

## 按文件统计

|序号|文件|Incomparable|Pass|Close|Difference|Error|固定光线通过 / 不可比|
|---:|---|---:|---:|---:|---:|---:|---:|
|1|Afocal/Afocal Riflescope.ZMX|29|1|0|0|0|3 / 0|
|2|Afocal/Beam Expander.ZMX|4|0|0|0|0|0 / 0|
|3|Afocal/Binocular_System.ZMX|58|2|0|0|0|0 / 6|
|4|Birefringent prisms/Birefringent cube.zmx|0|58|1|1|0|0 / 6|
|5|Birefringent prisms/Rochon prism.zmx|2|58|0|0|0|0 / 6|
|6|Birefringent prisms/Senarmont prism.zmx|2|42|0|0|0|0 / 2|
|7|Birefringent prisms/Wollaston prism.zmx|2|42|0|0|0|0 / 2|
|8|Diffractive components/Achromatic singlet.zmx|2|27|0|1|0|0 / 3|
|9|Diffractive components/Dual Zone CD-DVD lens.ZMX|0|41|2|1|0|0 / 2|
|10|Diffractive components/Grating.zmx|0|38|0|0|0|0 / 5|
|11|Diffractive components/Reflection hologram.zmx|0|22|0|0|0|0 / 1|
|12|Diffractive components/Sample Spectrometer.ZMX|12|14|0|4|0|0 / 3|
|13|Diffractive components/Transmission hologram.zmx|0|22|0|0|0|0 / 1|
|14|GRINs/Grid GRIN.ZMX|4|9|2|15|0|0 / 3|
|15|GRINs/Selfoc lens.zmx|5|25|0|0|0|0 / 3|
|16|Image Simulation/Example 1, A singlet eyepiece.ZMX|2|27|0|1|0|3 / 0|
|17|Image Simulation/Example 2, Double Gauss Experimental Arrangement.ZMX|1|26|2|1|0|0 / 3|
|18|Image Simulation/Example 3, A blue notch filter.ZMX|0|38|0|0|0|0 / 5|
|19|Image Simulation/Example 4, a diffraction limited system.ZMX|22|0|0|0|0|1 / 0|
|20|Image Simulation/Example 5, spatially varying resolution.ZMX|1|26|2|1|0|0 / 3|
|21|Image Simulation/Example 6, tilted image plane.ZMX|0|58|2|0|0|0 / 6|
|22|Interconnects/2 Ball lens interconnect.ZMX|0|22|0|0|0|1 / 0|
|23|Interconnects/Ball coupling.ZMX|2|18|0|1|1|1 / 0|
|24|Interconnects/Conic interconnect.ZMX|0|22|0|0|0|1 / 0|
|25|Interconnects/GRIN interconnect.ZMX|3|17|2|0|0|0 / 1|
|26|Interconnects/Optical interconnect.ZMX|2|18|1|1|0|0 / 1|
|27|Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx|2|68|0|0|0|13 / 0|
|28|Miscellaneous/Apochromat_prism.zmx|0|0|0|0|0|0 / 0|
|29|Miscellaneous/Axicon model.zmx|4|15|2|1|0|1 / 0|
|30|Miscellaneous/Beam splitter.zmx|6|35|0|1|2|0 / 2|
|31|Miscellaneous/Bi-ocular lens.ZMX|2|58|0|0|0|6 / 0|
|32|Miscellaneous/Cylinder.zmx|5|17|0|0|0|1 / 0|
|33|Miscellaneous/Diode source simulation.zmx|4|18|0|0|0|0 / 1|
|34|Miscellaneous/Doubly telecentric system.zmx|1|19|0|2|0|1 / 0|
|35|Miscellaneous/Elliptical reflector 320 degree light cone .zmx|0|0|0|0|0|0 / 0|
|36|Miscellaneous/Grid Sag Example.zmx|8|36|0|0|0|0 / 2|
|37|Miscellaneous/Grid sag surface.zmx|1|21|0|0|0|0 / 1|
|38|Miscellaneous/Irregular surface.ZMX|4|18|0|0|0|0 / 1|
|39|Miscellaneous/Mangin mirror.zmx|0|22|0|0|0|1 / 0|
|40|Miscellaneous/MEMS DLL Sample.ZMX|6|16|0|0|0|0 / 1|
|41|Miscellaneous/Optimization demo 1.zmx|4|18|0|0|0|1 / 0|
|42|Miscellaneous/Optimization demo 2.zmx|3|27|0|0|0|3 / 0|
|43|Miscellaneous/Parabolas at 90 degrees.zmx|0|22|0|0|0|1 / 0|
|44|Miscellaneous/Telecentric system.zmx|0|22|0|0|0|0 / 1|
|45|Miscellaneous/Toroid.zmx|4|18|0|0|0|1 / 0|
|46|Miscellaneous/vacuum cell.zmx|1|21|0|0|0|1 / 0|
|47|Objectives/Apochromat.zmx|1|49|0|0|0|8 / 0|
|48|Objectives/Apochromat2.zmx|1|37|0|0|0|5 / 0|
|49|Objectives/Apochromat3.zmx|1|29|0|0|0|3 / 0|
|50|Objectives/Apochromat4.zmx|27|43|0|0|0|13 / 0|
|51|Objectives/Cooke 40 degree field.zmx|0|30|0|0|0|3 / 0|
|52|Objectives/Double Gauss 28 degree field.zmx|1|29|0|0|0|3 / 0|
|53|Objectives/Double Gauss 5 degree field.zmx|3|35|0|0|0|5 / 0|
|54|Objectives/Doublet using MIL number glasses.zmx|1|37|0|0|0|5 / 0|
|55|Objectives/Doublet.zmx|0|30|0|0|0|3 / 0|
|56|Objectives/Even Asphere.zmx|2|19|0|1|0|1 / 0|
|57|Objectives/Gaussian Quadrature over Annular Pupils.zmx|1|21|0|0|0|1 / 0|
|58|Objectives/Gaussian Quadrature Over Wavelength.ZMX|1|29|0|0|0|3 / 0|
|59|Objectives/Inverse telephoto lens.zmx|0|30|0|0|0|3 / 0|
|60|Objectives/Petzval.zmx|1|29|0|0|0|3 / 0|
|61|Objectives/Relay lens.zmx|1|29|0|0|0|3 / 0|
|62|Objectives/Tessar lens using vignetting factors.zmx|2|28|0|0|0|3 / 0|
|63|Objectives/Wide angle lens 100 degree field.zmx|1|29|0|0|0|3 / 0|
|64|Objectives/Wide angle lens 200 degree field.zmx|3|26|0|0|1|3 / 0|
|65|Objectives/Wide angle lens 210 degree field.zmx|3|27|0|0|0|3 / 0|
|66|Optical testing/Double-pass null test.zmx|1|21|0|0|0|1 / 0|
|67|Optical testing/Mach Zender Interferometer.zmx|1|43|0|0|0|0 / 2|
|68|Optical testing/Offner reflecting compensator.zmx|5|17|0|0|0|1 / 0|
|69|Optical testing/Offner refracting compensator.zmx|0|21|1|0|0|1 / 0|
|70|Optical testing/Twyman Green Interferometer.zmx|5|35|1|3|0|0 / 2|
|71|Polarization/Etalon.ZMX|5|19|0|2|0|2 / 0|
|72|Polarization/Fabry-Perot.ZMX|3|18|0|0|1|0 / 1|
|73|Telescopes/Cassegrain-type Ritchey Chretien.zmx|5|17|0|0|0|1 / 0|
|74|Telescopes/Flat-field Schmidt.zmx|8|21|0|1|0|3 / 0|
|75|Telescopes/Houghton.zmx|11|23|0|0|0|4 / 0|
|76|Telescopes/Hubble.zmx|22|0|0|0|0|1 / 0|
|77|Telescopes/Maksutov offset secondary.zmx|6|16|0|0|0|1 / 0|
|78|Telescopes/Maksutov.zmx|6|16|0|0|0|1 / 0|
|79|Telescopes/Schalcktelescope 10.ZMX|1|29|0|0|0|3 / 0|
|80|Telescopes/Schmidt-Cassegrain spider obscuration.zmx|14|24|0|0|0|5 / 0|
|81|Telescopes/Schmidt-Cassegrain.zmx|9|21|0|0|0|3 / 0|
|82|Telescopes/Unobscured Gregorian.zmx|1|21|0|0|0|1 / 0|
|83|Telescopes/Yolo.zmx|5|17|0|0|0|1 / 0|
|84|Tilted systems & prisms/Beamsplitter cube.zmx|4|18|0|0|0|0 / 1|
|85|Tilted systems & prisms/Lens pivoted about a point.zmx|2|26|0|1|1|3 / 0|
|86|Tilted systems & prisms/OAP using Chebyshev Polynomial surface.zmx|6|16|0|0|0|0 / 1|
|87|Tilted systems & prisms/Offner relay.zmx|0|22|0|0|0|1 / 0|
|88|Tilted systems & prisms/Prism using tilted surface.zmx|1|37|0|0|0|0 / 5|
|89|Tilted systems & prisms/Prism using total internal reflection.zmx|3|18|0|0|1|1 / 0|
|90|Tilted systems & prisms/Prisms using coordinate breaks.ZMX|0|22|0|0|0|0 / 1|
|91|Tilted systems & prisms/Tilted mirror.zmx|1|21|0|0|0|0 / 1|
|92|Tilted systems & prisms/Tilted object.zmx|0|21|1|0|0|0 / 1|
|93|Zoom systems/Mirror zoom.zmx|29|78|1|2|0|5 / 0|
|94|Zoom systems/Scanning mirror.zmx|11|54|0|0|1|3 / 0|
|95|Zoom systems/Zoom lens.zmx|4|86|0|0|0|9 / 0|
