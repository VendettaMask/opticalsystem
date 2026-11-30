# 非序列示例逐面理想膜与散射开关

2026-11-30，本地 Windows Release，验证使用本仓库正常构建输出。

## 新增可执行文件

| 菜单分类 | 原始文件 | 原设置源光线数 |
| --- | --- | ---: |
| 光线分裂 | Ray splitting/Twyman-Green.ZMX | 1,000,000 |
| 相干、干涉与衍射 | Coherence Interference and Diffraction/Interference Example 1- A Simple Interferometer.ZMX | 300,000 |

106 个输入的逐文件导入审计现有 16 个纯非序列场景可生成完整原生模型。源文件字节及身份保留。64 个纯非序列文件中仍有 48 个存在完整传播或模型缺项。42 个混合模式文件沿用此前的整机路径验证记录。

## 共享逻辑

- 纯非序列折射 POB 的 `NSCS 1` 可将 `I.transmission` 映射为逐面无损理想膜。原面号 n 对应实际网格面号 n+1，逐面透射率参与非偏振及 Jones 分光，全内反射界面的功率保持为 1，体吸收继续沿光段单独累积。
- 散射模型与执行开关分别保存。`NSCD` 关闭散射时保留已支持的 Lambertian 模型，追迹按原镜面或折射几何执行。场景设置可修改“表面散射”，设置应用、对象编辑、撤销和保存共用工作区模型。
- 三面记录均相同的矩形 Lambertian 设置映射至现有双侧 BSDF。其他散射定义继续保留其实际阻断项。
- 资源预算使用探测器实际共用的波长数据槽。原文件中的重复波长行和发射权重继续保留，既有总资源上限继续生效。
- STAROPT 按需版本 37 保留逐面膜参数和关闭散射的设置，拒绝低版本夹带。JSON 元数据解析后挂接网格，再核对真实面号及逐三角形交互。逐面膜仅在纯非序列传播中执行，混合端口仍显式拒绝该交互。

理想膜固定透射率及全内反射定义依据官方文档。反射相位遵循入射和基底折射率关系，反射 p 基矢方向由既有 Jones 传输处理。[简单理想膜定义](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Defining_Simple_Ideal_Coatings.html)、[理想膜相位约定](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/The_IDEAL_Data_Section.html)

## 验证范围

125 个不同的定向用例全部通过，最终面号校验整理后另复核其中 7 项边界与保存用例。正常 Release 主程序编译零警告、零错误。[机器汇总](summary.json)、[125 项回归](verified-final.trx)、[最后 7 项复核](final-boundaries.trx)、[106 文件完整审计](import-audit.json.gz)

新增回归通过真实菜单文件、普通文件打开服务和工作区执行，验证对象编辑、布局会话、128 条源光线的数据库分析、完整原设置源光线数的 Core 汇总追迹及 STAROPT 保存重开。汇总追迹保留全部源光线及探测器采样，只取消保存逐分支列表。

独立控制覆盖 20%、50%、80% 的逐面透射率、非偏振及相干场功率、全内反射与体吸收、移除外部 POB 后的工程重放、无效面号和未知膜诊断、只读集合、版本降级拒绝、散射开关往返、重复波长资源计数及真实超预算拒绝。

本轮属于功能和内部物理回归验证，新增两例的独立逐像素精度验收仍待完成。此前 IES 投影仪与光管的数值边界继续见[上一轮报告](../../2026-11-29/nsc-followup/README.md)。
