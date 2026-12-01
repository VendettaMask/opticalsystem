# 非序列探测器镜像与彩色探测器参数修复

日期：2026-12-01。本批是功能和解析控制验证，没有新增商业软件像素精度认证，没有运行完整光学精度矩阵或操作用户正在运行的软件。

## 结果与原件边界

全部 106 份原始 ZMX 的 SHA-256 保持不变。64 份纯非序列中仍有 **20 份可完整进入原生追迹、44 份待补**；42 份混合／顺序文件的分类不变。`Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx` 消除两条 `DetectorModes` 限制，仍有 4 条对象类型和 7 条未映射对象记录限制；没有删除这些活动设置，也没有把隔离控制计作新增可用原件。

## 实际计算与导入

矩形及彩色探测器的参数 17 映射为共享 Core 的 `NonSequentialDetectorMirroring`，七个模式如下。1 W、局部命中 (1.2, 0.8) mm 的解析控制同时验证未旋转和 Y 轴旋转 27° 的探测器。

| 原值 | 镜像轴 | 数据总功率 | 副本数量 | 质心 X/Y（mm） | RMS X/Y（mm） |
| --- | --- | --- | --- | --- | --- |
| 0 | 无 | 1 W | 1 | 1.2 / 0.8 | 0 / 0 |
| 1 | X | 1 W | 2 | 0 / 0.8 | 1.2 / 0 |
| 2 | Y | 1 W | 2 | 1.2 / 0 | 0 / 0.8 |
| 3 | XY | 1 W | 4 | 0 / 0 | 1.2 / 0.8 |
| 4 | X | 2 W | 2 | 0 / 0.8 | 1.2 / 0 |
| 5 | Y | 2 W | 2 | 1.2 / 0 | 0 / 0.8 |
| 6 | XY | 4 W | 4 | 0 / 0 | 1.2 / 0.8 |

位置和方向在同一探测器局部坐标作相同镜像，角域限制独立筛选副本，颜色按各实际波段累积。对称轴上的重合副本仍保留各自份额和命中计数。镜像只增加探测器样本，不生成额外分支；非吸收镜像探测器之后的探测器仍收到原来的 1 W，真实传播账本保持 1 W。4–6 模式的显示总功率因此可超过真实接收功率，查看器和 CSV 明确记录镜像模式。

彩色探测器的第 11 参数按官方定义未使用，不再继承普通矩形探测器的 PSF 含义。隔离输入使用非零值 123，验证不启用 PSF，并核对原始字节仍保留该值。普通矩形探测器的 PSF 设置和独立标量光程通道保持原行为。

依据：[Detector Rectangle 官方参数说明](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Detector_Rectangle_Object.html)、[Detector Color 官方参数说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Detector_Color_Object.html)。镜像限制为非偏振、非相干、无 PSF 且偏振分量为 0；活动复场、偏振及 PSF 镜像尚未实现，不推测 Jones 奇偶性或相位。

## 工程与原生界面

原生属性的检测设置提供七种类型选项，应用、撤销、重做及 STAROPT 保存重开保留值。非零镜像要求载荷 v47，低版本夹带新值拒绝；其他并发功能的 v48 门槛保留。镜像场景的普通射线仍可写 STARRDB v1，再由同一累加器重建，无须引入伪造射线或数据库格式。

Light 中文、Dark 英文和 Light 日文的真实离屏属性栏和查看器通过检查，镜像名称区分总功率不变／复制功率，长文字换行且滚动到底部后完整可读，应用按钮始终可达。查看器统计标明镜像模式，CSV 增加 `#DetectorMirroring`；普通未镜像 CSV 保持原表头。补齐“全部波长”的共享词库。

截图：中文[属性](Light-zh-CN-inspector.png)／[功率](Light-zh-CN-power.png)，英文[属性](Dark-en-US-inspector.png)／[功率](Dark-en-US-power.png)，日文[属性](Light-ja-JP-inspector.png)／[功率](Light-ja-JP-power.png)。

## 验证与失败记录

最终正常 Release 产物的 **142 项定向检查**全部通过，覆盖镜像解析位置／角度／连续矩、倾斜与对称轴、单像素、波段／颜色、角域截断、非吸收传播、非法枚举及未支持组合、工程版本／撤销／重开、数据库回放、三语原生窗口，以及旧探测器、PSF、复场、导入和全部示例身份。不同运行不相加计数，以 [mirror-current-build.trx](mirror-current-build.trx) 为准。

初轮 21 项中 7 项失败是控制夹具未显式请求可选的连续矩统计，增加 `collectMoments:true` 后 24 项集成检查通过；原 [mirror-focused.trx](mirror-focused.trx) 保留。中间编译曾遇到并发新增外部程序服务调用不存在的 `SurfaceGroup.RebuildCoordinateSystems`，改用现有 `Renumber` 后编译和后续回归通过。界面首轮截图中镜像选项位于滚动视口底边，补充滚动到底部及真实选中文案检查后复验。

正常输出的 Prepare／Verify 回执与 App／Application／Core 产品和测试副本哈希见 [summary.json](summary.json)。95 份顺序示例／464 个默认窗口保留；原件逐文件状态和 SHA-256 见 [import-audit.json.gz](import-audit.json.gz)，各次测试详见 [test-results.json](test-results.json)。
