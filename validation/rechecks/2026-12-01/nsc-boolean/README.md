# 组合实体与直线多边形拉伸（2026-12-01）

**298 项定向回归通过，0 失败、0 跳过；其中新增功能 20 项。** 正常 Release 准备通过，冻结验证期间源码身份保持一致，Core／Application／App 的正式及测试程序集逐字节一致；95 个顺序示例、464 个窗口保持。额外修复封闭圆环内部光源的初始介质识别，并核对其实际折射率光程。

本批把纯非序列原件的完整映射从 **26／64 增至 29／64**，仍有 35 份受限。106 份 ZMX 的原字节和 SHA-256 全部保留；未减少采样、关闭原有效光学属性或按文件名选择算法。

| 新增原件（Geometry Creation） | 原保存源光线 | 命中的独立边界查询 | 独立完整传播射线 | 实际贡献边界的父实体 |
| --- | ---: | ---: | ---: | ---: |
| Boolean Example 2-  a lens with a hexagonal edge.ZMX | 0 | 404 | 34 | 2／2 |
| Boolean Example 4-  a lens mount.ZMX | 0 | 468 | 39 | 4／4 |
| Boolean Example 5-  a complex light pipe.ZMX | 0 | 2942 | 246 | 6／6 |

这三份都是无光源的几何设计。新增计数表示整个场景可进入原生求交及传播；没有把原件“0 条源光线”称为完成非零原始照明计算。所有组合对象原保存的材料均为空白／空气，即使导光管的父对象材料为 BK7，结果仍使用其自身空气材料。玻璃折射、空腔内部发射和光程另用独立球壳控制验证，没有改写原示例。

共享实现使用活父对象引用、首字母对象坐标和从左到右的 `+ - & ^ $` 运算。每个父体复用正式解析或精确平面网格求交，排序合并进入／离开事件，仅组合占用状态变化产生真实边界；切除面翻转法线。自身材料、介质栈、能量、光程和数据库仍走原正式链路。父几何、位姿及参考链编辑后，包围盒按当前文档重新建立；删除被引用父对象和非法重排整次回滚。

直线凸多边形拉伸支持相同的前后 X/Y 缩放、长度和背端偏心。UDA 的原点顶点及重复闭合点有定向控制，封闭前／后／侧面使用精确平面网格，不把曲面显示细分当作物理几何。组合实体的显示裁剪是独立细分近似，物理求交不使用显示三角片。

按需 STAROPT **51** 保存表达式、不可变父 ID、自身材料和交互；原枚举值、容器 2、顺序快照 schema 15 和按功能选择的数据库版本保留。网格元数据先恢复，验证并附加实际几何后再检查逐面交互。三份原件均经正式 STAROPT 保存／重开，再执行求交；实际三语编辑器验证非法草稿、应用、撤销／重做、v51 降级拒绝和三维场景材料。中文、英文和日文属性画面随本记录保存。

支持边界：父体限球体、封闭圆柱、矩形体、普通旋转透镜、封闭圆环体及有效闭合双面网格。父面散射、膜层和相位继承、嵌套布尔、曲线／凹形或不同前后缩放的拉伸、NURBS／CAD 布尔继续阻断。CAD 绘图设置只识别 Native Boolean 中已核对的固定记录形式；其余记录仍按原保护拒绝。每父每射线 256 次边界上限，沿用普通追迹 1e-7 mm 的原点分离约定，显示单对象 200000 面上限；不承诺该分离尺度以下的实体。没有商业软件逐光线精度认证，也没有运行完整精度矩阵。

初轮检查修正了测试中从左到右表达式的期望值和挖孔边界的射线取点；正式重开检查发现并修复了新逻辑提前访问未附加网格数据的问题。原数值容差、能量保护、光源数和正式几何规则没有放宽。最终执行信息与逐项结果由 `summary.json`、压缩 TRX／构建日志及 `import-audit.json.gz` 记录。

核对规则的官方资料：[Boolean Native](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Boolean_Native.html)、[Boolean／Compound Lens 教程](https://optics.ansys.com/hc/en-us/articles/42661826465043-How-to-use-the-Boolean-CAD-Boolean-Native-and-Compound-Lens-objects-and-the-Combine-Objects-tool)、[Extruded](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Extruded.html)、[CAD 绘图设置](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/CAD.html)。只核实几何、运算、材料及绘图设置的公开规则，没有使用供应商引擎或本机安装。
