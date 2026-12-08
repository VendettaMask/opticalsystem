# 原 29 份非序列原件与完整图像续修

本轮没有全部完成。原 29 份中新增 3 份可执行原件，纯非序列 **35/64 → 38/64**，仍有 **26** 份阻断。106 份源文件的原字节均保持，当前映射 507 个对象；42 份混合文件属于另一个范围，没有重复计为本轮新增。逐件记录见 [可读台账](remaining-29-ledger.md)、[机器台账](remaining-29-ledger.json)、[最新导入审计](final-images/nsc-import-audit.json) 和 [汇总](summary.json)。读取、编辑与重开功能通过不代表与原生数值完全一致。

## 新增可执行原件

| 文件 | 原保存源光线数 | 编辑、完整几何、完整追迹、重开 |
| --- | ---: | --- |
| Interference Example 2- A Mach-Zehnder Interferometer.ZMX | 150,000 | 通过；探测器各通道及能量账本重开一致 |
| Mixed Lambertian Gaussian Specular Scattering.ZMX | 1,000,000 | 通过；探测器各通道及能量账本重开一致 |
| Ring Array Example 2- Spiral of Archimedes.ZMX | 1,000,000 | 通过；全部 20 个实际模板实例、编辑及重开一致 |

每份均运行原件、几何编辑后及重开后的完整保存数量。这三份合计 6,450,000 条源射线；另外复验上一批三个原件的完整数量。三语离屏原编辑器覆盖半径、显示局部轴、复折射率、撤销／重做和保存重开。未操作用户的应用窗口。

## 通用修复与原生控制

- 精确零源方向遵循局部 +Z 默认，非零向量不按容差替换；始终忽略对象、局部轴显示及全局 XYZ 顺序分别映射。
- 环形、球面、弧、螺旋和每周半径阶跃按真实刚体放置复用现有解析透镜交点。原生非零起始角控制核实连续半径项包含该起始角。旋转包围盒通过圆柱投影给出充分分离证明，原 `1e-7 mm` 间隙条件不变。其他两份原始环形设计仍因未认证相交实例而阻断；原生完整追迹也各报告非零死光线，保留原始结果，没有忽略错误后当作通过。
- 未偏振路径以前未补回避让距离，确定光线的光程少算约 `2.5185e-7 mm`。统一修复反射、折射、散射及子分支。四组原生未压缩双精度控制的修复后最大交点／方向／累计光程差为 `5.64e-14 mm / 7.41e-16 / 7.11e-14 mm`，保留 `1e-10 mm / 1e-12 / 1e-10 mm` 门槛。[修复前失败](ring-native-third.trx) · [修复后](path-repair-first.trx) · [原生路径](ring-ray-controls-double/native-ring-rays.json)
- 导入的无镀膜 MIRROR 以前使用理想全反射，现使用明确的厚基底 `n=0.7, k=7`，接入共享 s/p 复振幅运输。该常数来自[原生无镀膜镜面定义](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Properties_of_Uncoated_Surfaces.html)，没有按原件拟合。旧自建理想镜面保留其定义。入射功率级次表已含界面损耗，不重复扣除。
- 源相位保留原输入数值及正时间约定，计算边界转换到 Core 的负时间／n+ik 约定。15 组原生角度及 X、Y、圆偏振控制核对功率、方向和完整偏振相干矩阵，分别保留 `1e-10 W / 1e-12 / 1e-10` 门槛；公共整体相位不作为偏振矩阵差。保存重开各像素与账本完全一致。[原生控制](mirror-controls/native-mirror-rays.json) · [测试记录](mirror-first.trx)
- 原保存非偏振几何追迹模式不计玻璃体吸收，现由独立 `ApplyBulkAbsorption=false` 承接。自建及旧工程缺省 true；Fresnel、散射和体吸收开关独立，场景设置可编辑／撤销／保存。没有更改源数量、种子、几何采样或能量截断门槛。
- STAROPT 按实际字段使用 v60–62，停用对象也检查门槛。体吸收关闭状态显式序列化，旧结果通过完整参数／执行设置及 `complete-offset-path/1` 身份失效。没有修改 BSDF 协议。

## 原件逐像素结果与未通过项

以下为原完整数量的全部探测器像素直接绝对差，单位 W，未归一、未裁边。各求解器的源／散射采样序列尚未逐条配对，不能把这些数值当作确定性同入射验收，也没有据此放宽门槛。

| 原件 | 本轮中间实现最大像素差 | 当前最大像素差 | 当前总功率绝对差 |
| --- | ---: | ---: | ---: |
| Mach-Zehnder | 5.2610939565e-6 | 4.7443558895e-6 | 4.2128902589e-9 |
| Mixed scattering | 5.7750000000e-5 | 5.7750000000e-5 | 8.3499999992e-5 |
| Spiral array | 5.3967779998e-5 | 5.3903888023e-5 | 2.6645352591e-15 |

螺旋阵列原总功率差约 `6.7544e-6 W`，由不应在该原保存执行模式中扣除的体吸收造成，现降到 `2.66e-15 W`。干涉仪确定主光线的总功率误差由理想镜面行为的 `0.0330318885 W` 降到 `4.3380650e-9 W`，仍未达到 `1e-10 W` 的严格绝对门槛。没有把此残差改写为全数值通过。[中间完整原件](three-originals-comparison.json) · [最新完整原件](three-originals-final-comparison.json) · [理想镜面等价控制](mz-chief-control/ideal-mirror-control.json) · [原生同入射](mz-chief-control/native-chief.json) · [当前同入射](mz-chief-control/current-chief.json)

## 双筒与扩束镜 640×480

两份最新正常 Release 输出保留完整 307,200 像素／921,600 通道，原 32×32 光瞳、32×32 PSF、3×3 场点、RGB、孔径与照度不变。

| 文件 | 全图最大单通道误差，前 → 当前 | 当前全图 MAE | 当前最右 16 列 MAE |
| --- | ---: | ---: | ---: |
| Binocular_System | 184 → 184 | 2.4277886285 | 2.3556857639 |
| Beam Expander | 92 → 92 | 0.7707052951 | 2.8262586806 |

![同一色标的边缘差值图](edge-before-current.png)

独立原生自动画幅复算与旧参考的全部 RGB 完全一致；固定 640×480 与显式像元间距也保留峰值。增加保护带会改变实际源范围，产生不同图像，不能用作替代参考。将 PSF 分量由 3 增至 4 的诊断分别使 MAE 降至 2.3942632378／0.6866124132，但峰值仍为 184／92；没有将该设置改写到产品或示例。9 分量诊断触及原资源预算并被拒绝，未提高预算。现有扩大探测器覆盖范围的控制表明边缘单通道结果依赖原生画幅，但这不是本产品与原始参考全图通过的证据，两个峰值仍待解决。

[完整当前统计及峰值坐标](final-images/image-comparison.json) · [全图双筒差值](final-images/Binocular_System-difference.png) · [全图扩束镜差值](final-images/Beam%20Expander-difference.png) · [原生画幅控制](image-controls/native-image-controls.json) · [保护带诊断](image-controls/variant-comparison.json) · [4 分量诊断](image-rank4/image-comparison.json)

## 验证和交付记录

各阶段失败均保留；[最新逐用例状态](latest-test-results.json) 合并最新同名用例，合计 **158 个不同用例的最新结果通过**，不能冒称一次 158 项运行。88 项吸收／镜面／源／设置定向回归通过；最终 13 项原件复验通过，六份原件的原件／编辑／重开实际发射 **66,450,003** 条源光线。[88 项记录](bulk-first.trx) · [最终 13 项](originals-final.trx) · [逐件光线数](original-full-ray-counts.json) · [最新汇总](summary.json)

所有源码仅写入 `D:\Projects\opticalsystem`；未提交、推送或重启用户应用。正常 Release 0 警告／0 错误，唯一启动路径的 Prepare／Verify 通过，95 份示例／464 窗口保持，Core／Application／Modules／App 与测试副本 SHA-256 一致。最终检查没有遗留测试、Python 或原生光学应用进程。[准备回执](receipt-prepare.log) · [只读校验](receipt-verify.log) · [程序集一致性](assembly-parity.json)
