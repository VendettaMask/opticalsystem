# 混合模式整机追迹对照

42 个 ZMX 文件。修改前有 6 个生成整机结果。当前有 42 个生成结果，其中 35 个通过原文件及编辑重开的全部探测光线对照。

基准来自独立 OpticStudio 2026 R1 实例。原文件 372 条，编辑后 370 条。各配置、各波长都取轴上视场，多视场文件另取归一化视场 (0, 0.65)。每组取五个规定瞳点，全部被挡时再搜索可达像面的瞳点。每次编辑第一个可改的位置单元格，加 0.125 原文件长度单位，在 Zemax 保存重开，重新采集参考。

位置为像面局部 XYZ 的欧氏距离，方向为本机物理单位向量与 SingleRayNormUnpol 原始 LMN 的欧氏距离，光程取绝对差。OPTH 从组前一面到像面，含衍射相位；无穷远物点且首面为组入口时以通过入口顶点的入射波前为起点。表中为每项最大值。验收阈值分别为 1×10⁻⁷ mm、1×10⁻⁹、1×10⁻⁷ mm，同时要求命中状态逐条一致，至少有一条双方命中，每条光线保存重开后完全相同。

本机从对象编辑入口重建整机，并保存源对象表、外部资源和顺序模型到 STAROPT。重开后从顺序快照和内嵌源各重追一次，比较命中、交点、方向和光程，并逐个比较所有配置在顺序快照、内嵌源重建前后的三维几何顶点。三维顶点检查衡量本机往返一致性，未测量与 Zemax 显示网格的逐顶点距离。

| 文件 | 原/改探测数 | 原/改命中状态差 | 原文件最大误差 XYZ mm / LMN / 光程 mm | 编辑重开最大误差 XYZ mm / LMN / 光程 mm | 结论或阻断原因 |
|---|---:|---:|---|---|---|
| Diffractives/Binary 2.zmx | 30/30 | 0/0 | 2.29e-15 / 3.33e-16 / 2.84e-14 | 5.06e-15 / 4.45e-16 / 4.26e-14 | 通过 |
| Diffractives/Diffraction grating lens with hole.zmx | 15/15 | 0/0 | 7.27e-15 / 4.46e-16 / 4.26e-14 | 7.11e-15 / 2.24e-16 / 2.84e-14 | 通过 |
| Diffractives/Diffraction grating multiple orders MC model.zmx | 75/75 | 0/0 | 3.56e-14 / 4.97e-16 / 4.26e-14 | 1.42e-14 / 3.43e-16 / 4.26e-14 | 通过 |
| Diffractives/Diffraction Grating.zmx | 15/15 | 0/0 | 3.55e-15 / 1.14e-16 / 8.53e-14 | 3.55e-15 / 1.14e-16 / 8.53e-14 | 通过 |
| Fibers/Beam delivery system.zmx | 5/5 | 0/0 | 0.000114 / 6.23e-07 / 1.74e-05 | 0.000114 / 6.23e-07 / 1.74e-05 | 超差 |
| Fibers/Core clad fiber.zmx | 15/15 | 0/0 | 5.62e-15 / 3.91e-16 / 2.84e-14 | 5.62e-15 / 3.91e-16 / 2.84e-14 | 通过 |
| Fibers/Glass rods.zmx | 10/10 | 0/0 | 1.62e-14 / 1.57e-15 / 0 | 1.62e-14 / 1.57e-15 / 0 | 通过 |
| Fresnel Lenses/Fresnel lens cylinder structure.zmx | 5/5 | 0/0 | 2.96e-05 / 2.86e-07 / 2.75e-05 | 2.96e-05 / 2.86e-07 / 2.75e-05 | 超差 |
| Fresnel Lenses/Fresnel lens from table.zmx | 5/5 | 0/0 | 4.19e-15 / 2.23e-16 / 2.84e-14 | 7.27e-15 / 3.33e-16 / 1.14e-13 | 通过 |
| Fresnel Lenses/Fresnel lens ideal.zmx | 5/5 | 0/0 | 7.16e-15 / 2.26e-16 / 2.84e-14 | 1.83e-15 / 3.39e-16 / 4.26e-14 | 通过 |
| Fresnel Lenses/Fresnel lens radial structure.zmx | 5/5 | 0/0 | 7.23e-15 / 1.12e-16 / 1.42e-14 | 1.25e-14 / 1.39e-16 / 1.42e-14 | 通过 |
| Fresnel Lenses/Fresnel lens unfaceted table.ZMX | 5/5 | 0/0 | 1.11e-14 / 7.66e-16 / 2.13e-14 | 2.61e-14 / 1.75e-15 / 7.11e-15 | 通过 |
| Miscellaneous/Cylinder lens.zmx | 5/5 | 0/0 | 1.13e-06 / 2.81e-15 / 4.26e-06 | 1.13e-06 / 2.81e-15 / 4.26e-06 | 超差 |
| Miscellaneous/Demo 1.zmx | 7/5 | 0/0 | 1.98e-14 / 2.04e-16 / 5.68e-14 | 2.43e-09 / 2.68e-11 / 1.61e-09 | 通过 |
| Miscellaneous/Demo 2.zmx | 5/5 | 0/0 | 2.86e-14 / 2.48e-16 / 2.84e-14 | 2.86e-14 / 2.48e-16 / 2.84e-14 | 通过 |
| Miscellaneous/Embedded objects.zmx | 5/5 | 0/0 | 8.67e-12 / 4.04e-14 / 4.72e-12 | 8.67e-12 / 4.04e-14 / 4.72e-12 | 通过 |
| Miscellaneous/Lens in lens.zmx | 5/5 | 0/0 | 4.47e-15 / 2.24e-16 / 5.68e-14 | 4.33e-15 / 2.24e-16 / 5.68e-14 | 通过 |
| Miscellaneous/Lens with hole straddled.zmx | 5/5 | 0/0 | 3.66e-15 / 3.35e-16 / 2.84e-14 | 3.66e-15 / 3.35e-16 / 2.84e-14 | 通过 |
| Miscellaneous/Lens with hole.zmx | 5/5 | 0/0 | 3.66e-15 / 3.35e-16 / 2.84e-14 | 7.14e-15 / 8.36e-17 / 2.84e-14 | 通过 |
| Miscellaneous/Mirror with hole.zmx | 5/5 | 0/0 | 7.65e-15 / 7.45e-16 / 8.53e-14 | 1.43e-14 / 4.58e-16 / 2.84e-14 | 通过 |
| Miscellaneous/Multiple mirror telescope.zmx | 30/30 | 0/0 | 8.08e-11 / 2.4e-14 / 6.33e-10 | 1.12e-10 / 3.85e-14 / 9.31e-10 | 通过 |
| Miscellaneous/Toroid lens.zmx | 10/10 | 0/0 | 1.75e-09 / 3.93e-14 / 3.06e-08 | 1.75e-09 / 1.27e-14 / 3.06e-08 | 通过 |
| Miscellaneous/Torus pipe.zmx | 5/5 | 0/0 | 2.08e-11 / 6.12e-13 / 2.07e-12 | 1.44e-11 / 6.3e-13 / 8.53e-13 | 通过 |
| Prisms/30 60 90 prism.zmx | 5/5 | 0/0 | 2.69e-15 / 7.92e-16 / 7.11e-15 | 2.69e-15 / 7.92e-16 / 7.11e-15 | 通过 |
| Prisms/45 degree apex pair.zmx | 5/5 | 0/0 | 4.67e-15 / 1.05e-15 / 7.11e-15 | 4.67e-15 / 1.05e-15 / 7.11e-15 | 通过 |
| Prisms/Abbe reversion.zmx | 5/5 | 0/0 | 4.46e-16 / 2.22e-16 / 1.78e-15 | 4.46e-16 / 2.22e-16 / 1.78e-15 | 通过 |
| Prisms/Abbe roof.ZMX | 5/5 | 0/0 | 7.19e-15 / 1.11e-16 / 2.84e-14 | 2.13e-14 / 1.11e-16 / 2.84e-14 | 通过 |
| Prisms/Amici roof with penta prism.zmx | 5/5 | 0/0 | 6.72e-15 / 2.6e-15 / 1.42e-14 | 7.61e-15 / 2.6e-15 / 1.42e-14 | 通过 |
| Prisms/Bauernfeind prism.zmx | 5/5 | 0/0 | 6.33e-15 / 8.95e-16 / 3.55e-15 | 5e-15 / 8.95e-16 / 3.55e-15 | 通过 |
| Prisms/Corner Cube using POB.ZMX | 5/5 | 0/0 | 4.63e-14 / 2 / 4e-06 | 4.73e-14 / 2 / 4e-06 | 超差 |
| Prisms/Double dove prism.zmx | 5/5 | 0/0 | 3.89e-16 / 2.48e-16 / 3.55e-15 | 3.89e-16 / 2.48e-16 / 3.55e-15 | 通过 |
| Prisms/Half penta prisms and amici roof.zmx | 5/5 | 0/0 | 4.33e-15 / 1.2e-15 / 7.11e-15 | 4.33e-15 / 1.2e-15 / 7.11e-15 | 通过 |
| Prisms/Leman roof.zmx | 5/5 | 0/0 | 5e-16 / 0 / 7.11e-15 | 1.4e-15 / 0 / 3.55e-15 | 通过 |
| Prisms/Pechan prism.zmx | 5/5 | 0/0 | 6.51e-15 / 1.7e-15 / 7.11e-15 | 6.51e-15 / 1.7e-15 / 7.11e-15 | 通过 |
| Prisms/Penta prisms.ZMX | 5/5 | 0/0 | 1.63e-14 / 3.26e-15 / 2.49e-14 | 1.63e-14 / 3.26e-15 / 2.49e-14 | 通过 |
| Reflectors/Cylinder faceted reflector.zmx | 5/5 | 0/0 | 3.92e-14 / 2 / 4e-06 | 3.92e-14 / 2 / 4e-06 | 超差 |
| Reflectors/Lamp reflector faceted bell.ZMX | 5/5 | 0/0 | 9.51e-13 / 6.73e-15 / 1.71e-13 | 9.55e-13 / 8.88e-15 / 1.14e-13 | 通过 |
| Reflectors/Lamp reflector faceted cone.ZMX | 5/5 | 0/0 | 3.7e-13 / 4.73e-15 / 9.95e-14 | 3.63e-13 / 4.73e-15 / 8.53e-14 | 通过 |
| Reflectors/Lamp reflector hyperhemisphere.ZMX | 5/5 | 0/0 | 3.55e-14 / 5.47e-15 / 2.56e-13 | 3.78e-14 / 4.94e-15 / 2.27e-13 | 通过 |
| Reflectors/Radial faceted reflector.ZMX | 5/5 | 0/0 | 1.69e-13 / 2 / 4e-06 | 1.67e-13 / 2 / 4e-06 | 超差 |
| Reflectors/Toroidal faceted reflector.ZMX | 5/5 | 0/0 | 1.8e-12 / 2 / 4e-06 | 1.8e-12 / 2 / 4e-06 | 超差 |
| Scattering/Bubbles in lens.ZMX | 5/5 | 0/0 | 8.09e-15 / 2.31e-16 / 2.84e-14 | 5.42e-15 / 4.45e-16 / 5.68e-14 | 通过 |

## 反向出射的方向核对

记录同时保留 Zemax 原始 LMN 和由末段两次独立真实光线截点、各面的 LDE 全局矩阵算出的实际传播方向。以下为可取得非零长度末段的光线，与本机物理方向相比的最大距离。原始 LMN 的误差仍保留在上表。

| 文件 | 原文件 | 编辑后 |
|---|---:|---:|
| Prisms/Corner Cube using POB.ZMX | 3.69e-16 | 3.56e-16 |
| Reflectors/Cylinder faceted reflector.zmx | 2.7e-16 | 2.7e-16 |
| Reflectors/Radial faceted reflector.ZMX | 7.46e-16 | 7.58e-16 |
| Reflectors/Toroidal faceted reflector.ZMX | 8.63e-15 | 8.65e-15 |

[Zemax 原文件逐光线基准](zemax.json) · [独立编辑重开基准](zemax-edited.json) · [修复前](before.json) · [当前原文件逐光线误差](after.json) · [当前编辑重开逐光线误差](edited.json)

入口、出口尺寸及反向出射的定义见 [Ansys 混合模式端口说明](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/NSC_ray_tracing_in_mixed_mode_with_entry_and_exit_ports.html)。

## 三维模型的逐对象核对

在独立 OpticStudio 实例中，通过 Shaded Model 导出每个配置的网格，保留网格顶点的顺序面号和非序列对象号。两边各自用像面的变换将顶点映射到像面坐标，以毫米计算每个组内对象的 X/Y/Z 最小及最大值。本表记录六个边界值中的最大绝对差。编辑后的参考也在 Zemax 保存重开后独立导出。边界一致性衡量对象的位置和外形尺寸，曲面三角剖分的逐点距离未测量。

| 文件 | 配置数 | 跨配置组内对象数 | 原文件最大边界差 mm | 编辑重开最大边界差 mm |
|---|---:|---:|---:|---:|
| Diffractives/Binary 2.zmx | 1 | 1 | 0 | 0 |
| Diffractives/Diffraction grating lens with hole.zmx | 1 | 2 | 0 | 0 |
| Diffractives/Diffraction grating multiple orders MC model.zmx | 5 | 10 | 0 | 3.81e-06 |
| Diffractives/Diffraction Grating.zmx | 1 | 1 | 0 | 0 |
| Fibers/Beam delivery system.zmx | 1 | 1 | 1.91e-06 | 1.91e-06 |
| Fibers/Core clad fiber.zmx | 3 | 6 | 0 | 0 |
| Fibers/Glass rods.zmx | 1 | 3 | 1.22e-05 | 1.22e-05 |
| Fresnel Lenses/Fresnel lens cylinder structure.zmx | 1 | 1 | 1.75e-05 | 1.75e-05 |
| Fresnel Lenses/Fresnel lens from table.zmx | 1 | 1 | 3.34e-06 | 1.06e-06 |
| Fresnel Lenses/Fresnel lens ideal.zmx | 1 | 1 | 1.91e-06 | 1.43e-06 |
| Fresnel Lenses/Fresnel lens radial structure.zmx | 1 | 1 | 1.58e-06 | 1.58e-06 |
| Fresnel Lenses/Fresnel lens unfaceted table.ZMX | 1 | 1 | 5.49e-07 | 5.49e-07 |
| Miscellaneous/Cylinder lens.zmx | 1 | 1 | 0.000993 | 0.000993 |
| Miscellaneous/Demo 1.zmx | 1 | 7 | 7.22e-06 | 7.22e-06 |
| Miscellaneous/Demo 2.zmx | 1 | 11 | 0 | 0 |
| Miscellaneous/Embedded objects.zmx | 1 | 13 | 0.000539 | 0.000539 |
| Miscellaneous/Lens in lens.zmx | 1 | 2 | 1.03e-06 | 1.91e-06 |
| Miscellaneous/Lens with hole straddled.zmx | 1 | 2 | 0 | 0 |
| Miscellaneous/Lens with hole.zmx | 1 | 2 | 0 | 9.54e-07 |
| Miscellaneous/Mirror with hole.zmx | 1 | 2 | 1.91e-06 | 1.91e-06 |
| Miscellaneous/Multiple mirror telescope.zmx | 1 | 20 | 0.000482 | 0.000482 |
| Miscellaneous/Toroid lens.zmx | 1 | 1 | 9.84e-07 | 3.05e-08 |
| Miscellaneous/Torus pipe.zmx | 1 | 3 | 6.08e-06 | 6.08e-06 |
| Prisms/30 60 90 prism.zmx | 1 | 1 | 2.7e-07 | 2.7e-07 |
| Prisms/45 degree apex pair.zmx | 1 | 2 | 1.35e-07 | 1.35e-07 |
| Prisms/Abbe reversion.zmx | 1 | 1 | 8.24e-08 | 8.24e-08 |
| Prisms/Abbe roof.ZMX | 1 | 1 | 2.32e-06 | 2.32e-06 |
| Prisms/Amici roof with penta prism.zmx | 1 | 2 | 3.31e-07 | 3.41e-07 |
| Prisms/Bauernfeind prism.zmx | 1 | 2 | 1.53e-07 | 1.53e-07 |
| Prisms/Corner Cube using POB.ZMX | 1 | 2 | 1.64e-06 | 1.07e-06 |
| Prisms/Double dove prism.zmx | 1 | 1 | 1.14e-07 | 1.14e-07 |
| Prisms/Half penta prisms and amici roof.zmx | 1 | 3 | 2.38e-07 | 1.91e-07 |
| Prisms/Leman roof.zmx | 1 | 1 | 1.76e-07 | 1.76e-07 |
| Prisms/Pechan prism.zmx | 1 | 1 | 1.71e-07 | 1.71e-07 |
| Prisms/Penta prisms.ZMX | 1 | 4 | 9.74e-08 | 3.79e-07 |
| Reflectors/Cylinder faceted reflector.zmx | 1 | 1 | 0 | 0 |
| Reflectors/Lamp reflector faceted bell.ZMX | 1 | 2 | 9.54e-07 | 9.54e-07 |
| Reflectors/Lamp reflector faceted cone.ZMX | 1 | 2 | 2.99e-07 | 2.99e-07 |
| Reflectors/Lamp reflector hyperhemisphere.ZMX | 1 | 1 | 1.91e-06 | 1.91e-06 |
| Reflectors/Radial faceted reflector.ZMX | 1 | 1 | 0 | 0 |
| Reflectors/Toroidal faceted reflector.ZMX | 1 | 1 | 1.13e-06 | 1.13e-06 |
| Scattering/Bubbles in lens.ZMX | 1 | 8 | 0.0122 | 0.0122 |

合计 48 个配置、130 个配置内可见对象记录，原文件和编辑重开基准均与本机逐一对应。最大边界差为 0.01222849 mm，出现在 Bubbles in lens 的第 2 面、第 1 个对象。

[Zemax 原文件三维边界](zemax-models.json) · [Zemax 编辑重开三维边界](zemax-edited-models.json)

## 超差项复核

四个反向出射文件的 Zemax 原始 LMN 与实际末段传播方向符号相反。以物理传播方向比较时，四个文件的最大方向向量差为 8.65×10⁻¹⁵。上表仍按原始 LMN 统计。另在 Corner Cube using POB 和 Cylinder faceted reflector 中，将 Zemax 非序列胶合距离由 10⁻⁶ mm 改为 10⁻⁴ mm，同一条光线的 OPTH 增加 0.000396 mm，截点与方向不变。单独改变最小相对光强设置时，上述三个读数均相同。

Beam delivery system 的最大像面位置差为 0.114232 µm。对其中一个瞳点，将 Zemax 的 GRIN 步长由 0.1 改为 0.025，像面位置移动 4.18×10⁻⁹ mm，尚不能用该步长解释上述偏差。柱面菲涅耳透镜和柱面透镜的最大位置差分别为 0.0296002 µm 和 0.00113410 µm。三者的剩余误差均保留在逐光线结果中。

[独立 Zemax 参数敏感性数据](zemax-sensitivity.json)

## 工作台验证

逐个打开 42 个文件，在对象表编辑位置，通过整机三维入口生成跨表面的光线，保存为 STAROPT 后重开，并在顺序与非序列工作区复查。原文件探测光线中 347 条到达像面、25 条被挡或未达；编辑重开后 347 条到达像面、23 条被挡或未达。742 条命中判定与 Zemax 一致，保存重开前后的交点、方向和光程逐条相同。

[工作台与追迹回归记录](mixed-regression.trx)
