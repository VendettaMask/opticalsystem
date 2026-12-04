# 布尔模板阵列与原件重建

本批连接三维阵列的均匀折射布尔模板，修复验证期间读取旧对象查找表、包围盒过于保守而拒绝已分离密排实例，以及工作区材质和显示入口只接受普通透镜的问题。运行路径不按示例文件名分支，不更改原始输入字节。

## 实现边界

- 阵列模板可为普通透镜或此前定义的均匀折射布尔实体。保留原父坐标和参考关系、元素倾斜、非正交轴及非线性间距；实际材质属于布尔模板，光线记录仍指向模板编号并保持合成面号。
- 布尔模板及其父面的膜层、光栅、散射和波片组合仍拒绝。一般 CAD、导入 NURBS 和需要拟合的非球面不由本功能替代。
- 对球、圆柱、长方体、显式平面网格及球面／平面透镜构成的 CAD 布尔输入，可按原表达式重建精确的原生布尔模型，给出非阻断诊断并保存 `AnalyticCadReconstruction`。原拟合／加速设置只保留在原始输入和导入记录；本软件工程保存实际原生父几何及来源标记，不提供供应方 NURBS 的编辑或数值认证。
- 包围盒不相交直接通过；包围盒相交时，仅使用表达式已证明包含整个结果的网格父包络。所有顶点在某个方向的投影区间若严格分离，即证明对应实体分离。该投影不参与物理面求交，也不填充凹形或负空间。无法证明分离时仍阻断。
- 布尔阵列的编译包围盒绑定已验证对象图身份；编辑模板、父对象或参考坐标后不会复用旧几何。失败编辑恢复原对象图。普通透镜阵列保留原有编译路径。
- 显示只构建一次共享模板。超过 64 个元素的布尔阵列降低显示细分，保留全部实例和实际刚体位置，最多一百万个显示面；物理求交仍使用原父几何。
- STAROPT v58 明确保存新来源标志和布尔模板阵列语义，停用对象也需新门槛，降级夹带拒绝。旧布尔／透镜阵列保持原最低版本，容器、顺序快照和 STARRDB 容器规则不变。

参数和关系依据官方 [Array 对象](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Array_non_sequential_geometry_objects.html)、[Boolean CAD](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Boolean_CAD.html)及 [Boolean Native](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Boolean_Native.html)。独立实现使用受支持的原生父几何，不调用供应方程序或 CAD 内核。

## 原件和验证

读取审计由 **31/64 → 32/64**，映射对象由 **499 → 501**；106 份原件字节摘要保持不变。新增原件为 `Geometry Creation/Array Example 3-  an array of Boolean objects.ZMX`，30×30 共 900 个布尔透镜实例全部保存、显示和重开。它原保存没有光源，验证不向原件添加虚构光线；真实求交使用独立的定向射线控制，并单独标识。

定向验证包括首端、边缘、中间、末端实例，实际前后面和合成面号，偏振／光程与独立实体对照，父几何变动后的包围盒和数据库失效，密排分离、相交阻断、编辑回滚、工程 v58 往返／降级拒绝及实际工作区画面。

**正常 Release 已更新，最终 134 项范围回归通过，0 失败、0 跳过。** 正常交付的 Core、Application、App、CameraImaging.Engine 四个 DLL 与测试副本 SHA-256 全部一致；正常构建收据为北京时间 2026-12-04 14:17:33，最终验证期间源码指纹保持不变。保留原一键入口、95 个顺序示例和 464 个保存窗口。用户关闭软件后才更新正常输出，没有代为关闭或启动用户窗口。

此前独立输出另通过 180 项范围回归，含 106 份原件／混合文件的保存往返。较早正常快照也通过 180 项，但期间同一目录有并行源码更新，整体指纹变化，因此单独记录快照边界。正常输出重新准备后完成上述 134 项最终冻结验证，没有把较早快照当作最新源码的验证。

本目录保存 [summary.json](summary.json)、[正常构建验证](release-verify.json)、[程序集身份](binary-identities.json)、[原件审计](import-audit.json.gz)、压缩 TRX／日志、[实际工作区记录](original-workspace.json)及[900 实例原件画面](original-900-instance-array.png)。原件的零光源画面与额外定向射线控制分别记录，不混作原保存光线。
