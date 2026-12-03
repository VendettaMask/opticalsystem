# 非序列体光源与矩形微透镜阵列读取

本轮是通用读取和几何实现，**没有新增通过完整导入门槛的原始示例**。106 个文件的原始字节及 SHA-256 保持；64 个纯非序列文件中，31 个可完整映射并允许原生追迹，33 个仍受限制。已有 31 个未回退。映射对象总数由 490 增至 497，新增 7 处对象读取；参见 [目录对比](catalog-summary.json) 和 [完整审计](audit-final.json.gz)。

| 原文件 | 原映射数 | 当前映射数 | 仍有的阻断 |
| --- | ---: | ---: | --- |
| `Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx` | 4/8 | 8/8 | 对象 4 的未核实属性；探测器镜像与偏振分量组合 |
| `Sources/led_model.ZMX` | 7/11 | 10/11 | 有效逐面朗伯散射；极坐标探测器 `NSC_DETP` |

这些文件的原记录始终保留。匀光器的源文件检查视图显示 7 个已核验几何对象，未知属性的探测器不冒充已支持对象；原文件不能直接完整追迹。

## 改动

- 接通 `NSC_VSRR`、`NSC_VSRE`、`NSC_VSRC` 到既有矩形体／椭球体／圆柱体光源。转换实际 X/Y/Z 半宽和文件单位，保留功率、波长、布局／分析射线数，使用体内均匀位置与完整立体角分布；拒绝未知参数、非整数编号、未映射颜色编号和非空材料。
- `NSC_ASUR` 零多项式项映射到真实圆锥薄壳，保留最大／最小径向口径。参数 5/6 是原格式未使用项，保留于原记录；有效高阶项仍拒绝。
- `NSC_LET2` 使用原生 `RectangularLensletArrayParameters`。解析矩形单元的两张圆锥曲面及其顶点分支；前后曲面和外侧壁形成共享均匀介质，内部单元分界不凭空增加介质界面。角点使用外接圆域及曲面厚度检查，允许真实矩形角部，不用圆形透镜或显示网格替代。逐面理想膜参与真实多次反射功率。
- 先按实际场景包围盒的射线区间确定可能触达的单元，再做原精确求交。单元筛选依赖几何与射线，没有文件名、编号或示例名单条件。
- 不同前后半径的反射／吸收圆柱体使用既有精确锥形侧壁透镜边界，原点仍在前端；不再因材料为 `MIRROR`／`ABSORB` 拒绝这类已支持几何。
- 全部对象已映射时，即使存在另一条未支持记录，也继续执行独立场景校验；候选文档有任何阻断即不对外暴露为可应用文档。这样不会在修好一个阻断之后才逐个露出后续错误。
- 新阵列经原对象编辑器修改、无效草稿保留、应用／撤销／重做、真实场景显示及原生保存重开。新类型要求 STAROPT 55；旧容器、快照、数据库和 v54 几何图像门槛保持。

## 验证

最终 **134/134** 定向检查通过，无跳过，见 [TRX](import-final.trx.gz)、[日志](import-final.log.gz) 和 [筛选范围](final-filter.txt)。覆盖三类体光源空间／方向分布与英寸转换、独立圆锥面计算、矩形角部、完整单元搜索对照、跨单元介质传播、实际折射、理想膜功率、拒绝条件、低版本夹带、原始文件阻断、全部 106 文件保存重开及现有非序列回归。没有运行全量精度矩阵。

百万射线检查使用**明确修改后的几何对照场景**：把对象 4 的未知属性设为既有支持值，并把末端探测器的偏振分量明确设为总强度。两个改动仅在测试临时副本发生；既不写回原示例，也不计作原文件追迹通过。其他几何、数量、源功率、波长和保存的 1,000,000 条射线保持。见 [对照记录](projector-control.json)：

- 实际发射 1,000,000 条射线，5,504,636 个分支、30,898,808 个线段。
- 源功率 14.715600745431544 W，能量账 14.715600745577401 W，闭合差约 1.46×10⁻¹⁰ W。
- 两个探测器均得到正功率；前置非吸收探测器记录 11.42558974009405 W，末端吸收探测器记录 10.353764624376339 W。前置记录不重复加入能量账。
- 原文件 SHA-256 `709EF069A8A05ACE44904C780D3FCD6A275306367C4723152E72CE5934EE0C64`，对照源身份单独记录，不混用。

采用正常 Release 准备流程，95 个顺序示例／464 个窗口通过资源校验。验证持有正常构建锁和产物只读句柄，Core／Application／App 的产品与测试 DLL 完全一致，审计工具的 Core 也相同；测试期间产品输入指纹未变。见 [二进制身份](binary-identities.json) 和 [最终回执](release-verify-final.json)。没有打开、关闭或控制用户窗口。

实际编辑器在离屏窗口中验证了中文浅色与英文深色两种状态，并检查完整属性区；这不是整个软件的 DPI 或主题认证：

![中文编辑器](Light-zh-CN-lenslets.png)
![英文编辑器](Dark-en-US-lenslets.png)

## 参数依据与限制

依据原格式官方参数定义：[体矩形光源](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Source_Volume_Rectangle.html)、[体椭球光源](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Source_Volume_Ellipse.html)、[体圆柱光源](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Source_Volume_Cylinder.html)、[矩形微透镜阵列](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Lenslet_Array_2.html)、[非球面薄壳](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Aspheric_Surface.html)、[探测器参数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Detector_Rectangle_Object.html)。

本轮没有得到私有 NSCS 位的可靠格式说明，也没有已安装外部软件的数值对照。不能把新增几何的自洽、独立计算对照和原生追迹验证描述为原文件与外部软件已数值一致。阵列的双折射、光栅、体／表面散射组合仍明确拒绝。
