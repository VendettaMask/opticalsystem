# 非序列、双筒与扩束镜续修（2026-12-08，部分完成）

**没有完成剩余原件的全部数值验收，双筒／扩束镜最大差仍为 183／92。** 本轮增加真实极坐标探测器、偏振朗伯运输，修正原生执行开关及零 Jones 源；没有文件名分支、采样缩减、裁边或门槛放宽。当前纯非序列原件 **40/64 可执行、24 份阻断**；106 份原始文件字节保持。[逐件阻断台账](remaining-ledger.md)／[原始结构化诊断](remaining-ledger.json)。

## 通用计算修复

- `NSC_DETP` 使用真实分面球冠，不以理想球面或平面替代；独立控制确认物理分面 24×48 与角域像素独立。实际求交、完整三维、径向最近格、方位插值与周期、极点功率分配及半宽端格固体角共用 Core。只提供真实角域数据，没有伪造相干／Stokes 极坐标图。
- 偏振朗伯分支继承已计算的界面 Jones 场，向实际散射方向的横向平面投影，以两种互不相干模态的总功率归一。原界面损耗、发射数、散射分布和能量账本保留；相干／PSF 散射等未接通组合继续拒绝。
- [独立保存标志控制](native-nsc-flags/native-nsc-flags.json)确认 NSCD 零基索引 7＝分裂、8＝散射、9＝偏振；6 是忽略错误，不能当分裂。产品没有新增“忽略错误取得通过”的行为。
- [六组零 Jones／显式 Y 对照](native-zero-jones-oblique/native-zero-jones.json)核实正常／斜入射及不同相位下两者的实际电场。显式 `ZeroJonesDefaultsToY` 保留源 Jx/Jy 的原始零值及相位，只在发射时执行原生输入语义。自建零 Jones 及 CODA 的原校验保留。

极坐标不可变实例缓存完整网格和 BVH，未减少真实分面或角域像素。按需 STAROPT **v65** 保存新极坐标／零 Jones 语义，偏振朗伯同样要求 v65；低版本夹带拒绝。场景身份包含相应物理标记，数据库继续校验原 `FaceLambertian/1`，未绕过事件或结果身份。

## 为什么总数仍有 24

[纠正开关前的审计](current-images/nsc-import-audit.json)一度为 41/64；[纠正后的审计](latest-images/nsc-import-audit.json)为 39/64，因为此前未启用实际偏振的两件暴露出真实限制。零 Jones 映射恢复螺旋阵列后，[最终审计](final-images/nsc-import-audit.json)为 40/64。

新增的完整 LED 功能不能抵消错误统计：数字投影仪的原件开启偏振，探测器又开启 XY 镜像，该组合尚未承接完整偏振数据对称性，现明确阻断。没有恢复旧错误字段来维持较好看的数量。旧 24 件清单与当前 24 件不是同一集合，逐件诊断全部保留；这些数字也不表示 40 件已逐项通过原生精度认证。

## 编辑、三维、完整追迹及重开

LED 的原 11 对象完整保留，真实对象编辑器验证半径、最大极角、径向像素编辑、撤销／重做和重开。[最终离屏三维](core-final-no-reduction/led-edited-complete-3d.png)含所有物理对象、原布局光线和完整球冠；布局的 200 条源光线未代替完整分析。角域窗口、截面／统计和 CSV 统一使用极角／方位节点，普通位置探测器保持原坐标。

最终整机控制在原始／编辑／重开各使用原 **1,000,000 条分析源光线**；LED 保持原 **181×180 角域格点**，仅编辑物理半径 **10→11 mm**。螺旋阵列保持原百万光线、全部 20 实例与原探测器，仅编辑半径 **2→2.1 mm**。原始／编辑／重开各阶段由实际工作计数核查，不用声明源数量代替实际发射数。[LED 完整格点及能量](core-final-no-reduction/core-led-full.json)／[摘要](led-full-summary.json)，[螺旋完整数据](core-final-no-reduction/core-spiral-full.json)／[摘要](spiral-full-summary.json)。

两件最终控制共实际发射 **6,000,000 条源光线**，全部完成。各自编辑／重开的全部已记录探测器字段、波长数组、命中数据与能量账本完全一致，最大重开像素差为 **0**。这证明本产品的完整执行与往返一致性，不代替下述尚未通过的原生数值认证。

早期仅用径向 91 格进行的编辑诊断仍保留于 `core-recheck` 及旧原生控制，**不作为保持原采样的最终验收**。最终控制保留原分辨率，原记录没有覆盖或删除。

## 独立同入射误差，原门槛保持

| 控制 | 当前最大差 | 原门槛 | 结果 |
| --- | ---: | ---: | --- |
| 两种球冠、20 组交点 | `8.951076313741272e-15 mm` | `1e-10 mm` | 通过 |
| 同上光程 | `8.881784197001252e-15 mm` | `1e-10 mm` | 通过 |
| 同上全部角域像素 | `7.105427357601002e-15 W` | `1e-12 W` | 通过 |
| 镜面／玻璃 22 个散射复场相干矩阵 | `3.5821094699185227e-16` | `1e-10` | 通过 |
| LED 五组整机交点 | `5.043883840194739e-15 mm` | `1e-10 mm` | 通过 |
| LED 出射方向 | `6.004449063730082e-16` | `1e-12` | 通过 |
| LED 累计光程 | `1.7763568394002505e-15 mm` | `1e-10 mm` | 通过 |
| LED 功率 | **`2.1727064591914313e-12 W`** | **`1e-12 W`** | **未通过** |

[球冠原生完整控制](native-polar-controls-corrected/native-polar.json)／[90° 球冠](native-polar-cap90/native-polar.json)与[当前逐组误差](core-final-no-reduction/native-polar-controls-corrected-errors.json)，[散射实际电场](native-lambertian-polarization/native-lambertian-polarization.json)／[误差](core-final-no-reduction/polarized-lambertian-errors.json)保留。散射场比较只消除无可观测的整体相位，不删除偏振分量；不能外推为所有随机源已经逐射线认证。

[LED 五组独立原生分段](native-led-paired/native-led-paired.json)保留全部实际 11 对象，只在明确隔离控制中使用同一单发方向和 Jones 源，关闭散射／分裂；不冒充原百万随机源。各段比较其真实入射飞行功率，出射方向对照后续原生段。[全部五组当前误差](core-final-no-reduction/led-paired-errors.json)，[原严格失败](final-led-power.trx)。[原生实时探测器复核](native-led-live-power/native-led-live-power.json)与 ZRD 相符，不能把功率超差简单归咎为 ZRD 导出。未加拟合常数或放宽门槛。

## 整件原生参考仍未通过

[LED 原网格严格捕获](native-led-radius-strict/native-led-full.json)在关闭忽略错误时仍报告非零 `DeadRayErrors`，虽然 `Succeeded=true/Progress=100`，其功率图明显只是部分结果，不能作为完成百万发射的证明。另保留[原文件实际保存的忽略错误设置控制](native-led-radius-saved-settings/native-led-full.json)，错误仍非零，**同样不计作认证通过**。

[螺旋原始／编辑／重开捕获](native-spiral-full/native-spiral-full.json)也如实保留：原始捕获出现非零错误；编辑与重开虽无报告错误，但原生完成发射数没有独立计数证据，随机入射也不相同。不能用两次随机图的差冒充同入射误差。

[LED 全探测器逐像素比较](led-full-pixel-comparison.json)与[螺旋全部像素比较](spiral-full-pixel-comparison.json)保留每阶段最大差、均差、W 单位、真实原生状态及未认证原因。没有删掉失败参考、仅比较命中像素或给随机控制放宽原门槛。

## 双筒、扩束镜 640×480 全图

使用原 11-29 的两个 `photo-on.png`，摘要不变；完整 **307,200 像素／921,600 RGB 通道**全部比较，原 32×32 光瞳、32×32 PSF、3×3、RGB、照度和固定孔径保持。扩束镜外部位图实际是 640×480，保存的未启用内置源尺寸不代表计算降采样。

| 文件 | 本轮前最大差 | 本轮后最大差 | MAE | 首个最大差像素（零基） |
| --- | ---: | ---: | ---: | --- |
| Binocular_System | 183 | **183** | `2.324516059027778` | `(638,245,B)`：183 对 0 |
| Beam Expander | 92 | **92** | `0.6190212673611111` | `(639,204,G)`：92 对 0 |

本轮前后照片逐像素相同。[全图及峰值统计](image-before-current.json)、[实际设置和原参考 SHA](final-images/image-comparison.json)、[完整前后图](full-frame-before-current.png)、[前后边缘差值图](edge-before-current.png)。边缘图仅用于放大观察，统计始终包含全图。前批独立编码源已经复现原生边界的首末列混入，但尚不足以解释并修复两件全部偏差；本轮没有用裁边、坐标偏移或未经证明的边界规则制造一致。

本轮新增[完整交替列／列号编码源控制](native-raster-resampling/native-raster.json)，保存六张实际 640×480 输出及执行脚本。交替列中部仍为 0／254，而右末列随 `.998／1／1.002` 步长出现首列编码或黑值；列号源独立复现。该数据区分了普通离散采样与边界支持问题，尚未证明两件真实系统的全部根因，没有改用低精度插值来拟合参考。

## 验证记录与限制

最终普通 Release 构建 **0 警告／0 错误**，见 `final-tests-build.log`。`final-focused.trx` **57 通过**、`final-regression.trx` **91 通过**，合计 **148 个不同用例通过**；`final-led-power.trx` 另有 **1 项严格功率对照失败**，无跳过。[独立运行汇总](delivery-verification.json)。功率严格失败单独列出，没有与通过项合并成“全部通过”。95 个示例／464 窗口的离屏工作区恢复不代表完整 95 镜头数值认证。正常入口 Prepare 已更新回执且未启动应用，最终只读 Verify、四程序集身份与文档链接核验见 `delivery-*`。

早期编译／测试失败完整保留：175° 半格角度转换、第一次投影运算符、源参数构造、旧开关测试输入、RDB 读取及 v65 期望修正各有日志。`polar-integrated.trx` 在测试构建失败后误用了旧测试程序集，**不计作验收**。`led-full-first.trx` 完成两次百万追迹后因测试版本期望错误失败，未冒充三次通过。最后修正均使用正常 Release 输出，入口 Prepare／Verify 和程序集身份另见 `delivery-*`。

本轮没有启动或控制用户窗口；独立 Zemax 会话隐藏运行并只关闭自身。没有推送远端或改写原件。
