# 非序列逐面部分朗伯散射

本批修复公共运输与原生字段读取，不更改原始示例字节。既有整面纯朗伯反射 BSDF 路径保持原实现；新路径支持实际界面反射／透射后的部分散射、多条散射分支及布尔体父面继承。

## 语义和边界

- 先计算界面反射、透射，再按比例分配镜向与漫射。完整分裂中每通道产生 `(1-f)` 镜向功率和 N 条各 `f/N` 的朗伯分支；每面 N≤300。
- 不分裂与随机 Fresnel 选支模式按 Bernoulli 比例选择散射方向，N 不增加路径数量；N=0 完全停用散射。完整分裂、请求覆盖、最小功率和活动分支上限均有明确验证和截断功率账本。
- 朗伯方向使用物理命中法线和 cosθ/π 密度。反射与透射分别留在对应半球，透射继承实际下一介质；真实材料吸收仍计入账本。
- 模板可停用；布尔体的贡献父面提供散射设置，结果实体提供材料、进出和被减面法线。多个重合贡献面不能确定光学来源时明确拒绝。
- 偏振、相干、PSF 散射相位、同面光栅和其他尚未承接的散射叠加仍阻断，不构造虚假 Jones 向量或相位。
- 原始 None 模型的休眠比例不影响运行；未知有效标志仍保留阻断。仅转换已核实对象的物理面号；未知面号不能当作“全部面”。
- 旧项目没有 `PhysicalFaceNumbers` 时按 false 读取，继续只保存原面号；false 不额外写入旧 JSON。新模型使用 STAROPT 57，包含停用对象；降级夹带拒绝。STARRDB 使用严格的新协议 `FaceLambertian/1`，可与既有 BSDF 协议明确组合。容器版本与旧 BSDF 模型原义不变。

实现依据是官方的[散射比例、分裂数量及 N=0 规则](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Fraction_to_Scatter_and_Number_of_Scatter_Rays.html)、[朗伯模型定义](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Available_Scatter_Models.html)和[部分反射与部分散射的先后关系](https://optics.ansys.com/hc/en-us/articles/42661724902163-How-to-model-a-partially-reflective-and-partially-scattering-surface)。这些定义不证明私有文件标志或偏振传输的含义。

## 验证

新定向用例覆盖镜面与折射的分配、双向入射、材料吸收、全反射、实体内部 OPL、布尔继承／歧义、随机比例与余弦分布、N=0、队列与能量阈值、字段阻断、工程往返／降级拒绝、数据库回放／变更失效及实际桌面离屏绘图。工作区用三波长的真实路径完成读取、编辑、撤销、保存和重开。图像只证明产品实际绘图路径，不构成厂商数值对比。

**正常 Release 已交付并通过 66 项定向回归，0 失败、0 跳过。** 包括本批 28 项新用例，以及布尔光学、原件离屏布局、原目录读取、数据库和高斯散射回归。构建与验证保留原启动入口和指纹／收据保护；源码在该次验证前后保持一致。Core、Application、App、CameraImaging.Engine 四个正常交付 DLL 与测试副本的 SHA-256 全部一致。正常构建收据为北京时间 2026-12-04 12:19:52，仍含 95 个顺序示例和 464 个原保存窗口；没有启动或关闭用户窗口。

较早的独立 Release 快照另通过 **257 项范围回归**，包含四个原件的 **2,350,000 条源光线、51,238,541 段**，最大账本闭合差为 **2.552×10⁻¹¹ W**，使用原保存的射线数和阈值。但期间有并行的顺序分析源码更新，整体源码指纹变化，因此该次记录单列为较早快照，不作为最新全部源码的冻结验证。正常输出随后重新准备，并用上述 66 项与实际交付程序集一致的用例完成最终验证。这些控制不构成新的厂商数值认证。

本目录保留 [summary.json](summary.json)、[正常输出验证](release-verify.json)、[程序集身份](binary-identities.json)、[原件审计](import-audit.json.gz)、两次压缩测试记录和一张真实产品离屏图 [partial-scattering-native-layout.png](partial-scattering-native-layout.png)。详细原件全光线数及每项能量账本在 summary 和较早快照 TRX 中；正常 TRX 明确对应最终交付程序集。

## 原件状态

原目录仍为 106 份文件，其中 64 份纯非序列；完整可追迹 **31/64**、映射对象 **499**。本批减少若干原件的字段阻断，但未把剩余复合功能视为已经完整支持。LED 示例的偏振和极坐标探测器、组合示例的未知有效标志等仍是完整原件阻断条件。
