# STAROPT 工程格式

## 版本选择

截至 2026-12-21，[工程读写器](../src/OpticalSystemDesign.Core/Serialization/StarOptProjectStore.cs)写入容器 **v2**，支持工程负载 **v1 至 v87**。[顺序快照校验器](../src/OpticalSystemDesign.Core/Serialization/OpticSnapshotValidator.cs)支持 **schema 1 至 17**，默认值为 15。三组版本号各自管理。保存时按工程内容选取最低可用负载，读取时检查声明与内容是否匹配。

| 最低工程负载 | 触发条件 |
| --- | --- |
| v84 | 保存 STEP 显示参数或相应网格资源。仅显示的对象须停用、吸收、材料为 `Air`，仍要检查其他功能的要求 |
| v86 | 带 STEP 显示参数的网格对象已启用、行为不是吸收或材料不是 `Air`。满足任一条件即触发 |
| v87 | 非序列光学组件带平面安装边，按 `HasFlatLands` 判断，包括已停用的组件 |

例如，近轴工作 F 数要求负载 v67 和顺序快照 schema 17。在同一工程中加入带平面安装边的非序列组件后，负载下限提高到 v87，顺序快照的要求不随之提高。

## 2026-12-13　按需版本 79 至 85

保存时按所用功能选取最低兼容版本。读取时也检查内容，拒绝用低版本声明掩盖新增参数。容器版本仍为 2。

|载荷|保存内容|
|---|---|
|79|多面体梯度及带逐面理想膜或高斯散射的梯度圆柱|
|80|旋转自由曲面的轴向控制点、实体标记及材料，椭圆光源六角阵列，超过 1000 万的总发射预算|
|81|体素探测器与沿 X 弯曲的柱面|
|82|DAT 光线文件、阵列和预传播设置|
|83|体散射次数、离散波长转换和光谱分光膜|
|84|仅显示的 STEP 文件、关联数据、缩放和校验过的显示网格|
|85|光致发光的吸收、发射和量子效率数据及探测器光谱分箱|

样条系数由控制点重建。阵列发射数和功率按单元计，保留每个光源的原有上限。追迹临时库与 STAROPT 工程分别存储。

2026-12-13 按需载荷 **v78** 保存非序列 GRADIUM 坯料、轴向偏移和积分步长。**v77** 支持非序列矩形 GRIN1、分面镀膜及参与谱计算的膜层数据。两类设计均使用内置模型，不执行处方指向的动态库。详见[轴向模型](../validation/rechecks/2026-12-13/gradium/README.md)及[径向模型](../validation/rechecks/2026-12-13/fiber/README.md)。

**v76** 保存普通非序列文档中未执行的原生评价或条件膜层记录所依赖的原始设计快照及校验值。快照导出的是原件，工作中的对象和参数单独保存。**v75** 保存等径平端透镜或阵列单元的内置径向梯度参数。**v74** 用于晶体本征模分裂和组合体理想膜，**v73** 用于圆弧扫掠体。读取时拒绝将相应载荷伪装成不支持该特性的早期版本。未启用以上特性时继续按所需最低版本保存。非序列的活动波长与原件中保留的备用记录分开处理。

**v72** 保存纯非序列 NCOM 文本配置的对象绑定、各列文本和当前配置。未使用文本配置的文档保留原版本选择，低版本夹带文本配置拒绝读取。

**v71** 保存反射光栅面上的散射组合，并在低版本伪降级时拒绝读取。**v70** 保存目标球、镜面散射支数和导出三角形等属性。普通表格及 ABg 数据保存在工程中，重开无需依赖原目录。

2026-12-13 按需载荷 **v69** 在对象参数的 `AbgScattering` 中保存 ABg 反射数据。原始目录文件名与 SHA-256 只标识导入来源。实际追迹使用工程内的曲线名、参考波长（μm）、散射线数及逐角度的 A、B、g 系数。修改后按当前参数重建结果身份，重开不依赖外部目录。存在该字段即要求 v69，包括关闭表面散射或对象停用的情况。旧工程省略空字段，容器仍为 v2。修复散射与光栅父分支重复记账及散射后续段光程时，逐面朗伯场景和光栅场景相应更新结果身份。[ABg 追迹和重开验证](../validation/rechecks/2026-12-13/scatter/README.md)。

2026-12-12 按需载荷 **v68** 保存环形阵列的 `RingArrayLayout.SharedLensMedium`。同一均匀双凸球面透镜模板的相交实例共用玻璃介质，逐次记录内部界面交点、相位和光程。在光线离开最后一个实例时才切换回外部介质。只有经严格内部点或圆柱侧壁精确相切关系证明的实例对可启用这一路径。普通阵列和所有无法证明的微小间隙继续使用原 `1e-7 mm` 分离检查。工程含该标志时即使对象停用也要求 v68，低版本夹带会拒绝。未启用的旧阵列省略该字段，保持既有版本。结果身份增加 `ring-shared-lens-medium/1`，容器 v2、顺序快照及 STARRDB 容器不变。[阵列、界面和逐光线复核](../validation/rechecks/2026-12-12/accuracy/arrays/README.md)。

2026-12-12 任一结构采用 `Aperture.Kind = ParaxialWorkingFNumber` 时，工程最低载荷为 **v67**，该结构的快照要求 **schema 17**。数值保持无量纲，读入后用实际共轭重新求入瞳直径。MCE 的 SATP 编码 4、5 分别对应近轴工作 F 数和物方锥半角，沿用既有枚举序号的工程不改变含义。低版本夹带该孔径会在快照迁移、校验和工程加载时拒绝。其余配置按已有功能选择快照版本，容器仍为 v2。

2026-12-12 按需载荷 **v66** 支持非相干偏振探测器镜像。工程开启偏振且有非零镜像参数时要求至少 v66，包括停用的探测器。读取低版本夹带组合会拒绝。普通标量镜像仍从 v47 起支持。场景身份增加 `detector-local-polarized-mirroring/1`，射线数据库保持原容器，真实交点及其入射复场只记录一次。重建按探测器局部轴变换 Stokes 交叉项。相干或 PSF 镜像仍阻断。

2026-12-08 按需载荷 **v65** 保存 `DetectorRectangleParameters.Polar`（真实球冠、半径、最大极角、反射标志）与原径向／方位格点，及导入源的 `Physics.ZeroJonesDefaultsToY`。后者保留 Jx/Jy 的原始零值，仅在显式格式语义下按 Y 偏振生成光线，不更改通用 `SystemPolarization` 或 CODA 的校验。极坐标探测器、该源标志即使停用也要求 v65；活动偏振朗伯运输同样要求 v65。低版本夹带拒绝，无新语义的旧工程保持原门槛。容器 v2、顺序快照及 STARRDB 容器不变；结果身份分别增加 `faceted-polar-detector/1`、`native-zero-jones-y/1`、`polarized-lambertian-projection/1`。朗伯事件仍使用原 `FaceLambertian/1` 校验，未绕过数据库验证。[独立控制、重开及未通过项](../validation/rechecks/2026-12-08/remaining-24/README.md)。

2026-12-08 按需载荷 **v64** 保存 `NonSequentialObjectParameters.Slide` 的原 BMP 字节及文件身份，读取时验证头、编码、像素和预算；工程重开不依赖外部图像路径。原实际物理宽／高和高斯设置继续由共享参数保存。即使停用，只要携带透明片语义就要求 v64，低版本夹带拒绝；无透明片保持原最低版本。容器 v2、顺序快照及 STARRDB 容器不变。位图、场景身份和透射散射数据库运输分别标记 `embedded-slide-transmission/1`、`SlideGaussian/1`，不绕过已支持事件校验。[本批往返、相位与原生控制](../validation/rechecks/2026-12-08/remaining-25-edge/README.md)。

2026-12-06 按需载荷 **v63** 保存 `IdealCoatings.RequiresPolarizedTracing=true`：原生导入的理想膜仅在偏振追迹开启时执行。字段缺省 false 且不写入旧负载，自建理想膜保留原先在标量追迹中执行的定义；不能用全局开关改变旧工程。存在该标志即使对象停用仍要求 v63，读取低版本夹带会拒绝。实际编辑器重建逐面膜表时保留该标志，撤销和保存重开一致。容器 v2、顺序快照及 STARRDB 协议不变。

冻结材料的收集统一覆盖矩形微透镜、布尔实体、阵列实际模板和普通透镜的驱动材料；使用已有 `MaterialSnapshots` 载荷，不增加一套同名覆盖规则。结果身份在非偏振且存在非零探测器分量时增加 `inactive-detector-polarization/1`，保留已保存分量而按实际执行模式积累标量功率。[本批实现、原始失败及验证限制](../validation/rechecks/2026-12-06/continuation/README.md)

2026-12-05 续修：按需载荷 **v60** 保存对象 `DrawLocalAxes`；**v61** 保存 `LensArrayParameters.Ring` 的平面／球面环、螺旋、弧及每周阶跃参数；**v62** 保存显式复折射率 `MirrorSubstrate`、源 `PositiveTimePhaseConvention`，或独立 `ApplyBulkAbsorption=false`。即使对象停用也检查新语义。体吸收缺省 true，false 必须显式写入 JSON，不能用忽略默认 false 的策略丢失关闭状态。老自建理想镜面与旧源时间约定保持缺省定义；低版本夹带新字段明确拒绝。

源相位原数值及编辑、撤销行为保持，在计算时将正时间约定转换为共享 n+ik / 负时间约定；界面层与几何相位采用同一约定。结果身份包含全部参数与执行开关，`complete-offset-path/1` 使少计避让距离的旧光程结果失效。容器版本及独立 BSDF 协议不变。[控制与逐件记录](../validation/rechecks/2026-12-05/nsc-completion/README.md)

2026-12-05 按需载荷 **v59** 保存探测器 `UsePixelInterpolation=true`、光栅 `EfficienciesIncludeInterfaceLoss=true` 以及非序列场景的冻结 `MaterialSnapshots`；停用对象也不能绕过版本门槛，低版本夹带拒绝。两个布尔值缺省 false，保持旧模型的通道相对效率定义。相干归一仍是独立字段。导入的级次表使用入射功率效率，包含衍射面的界面损耗；不得再乘一次菲涅耳系数。材料绑定冻结实际 AGF 数据，编辑、撤销及重开不能按同名材料回落到辅助库。

位置像素内部边界归前一格，插值按中心双线性分配功率；物理命中及角域命中不重复，PSF 保留原积分。受影响数据库通过 `spatial-pixels/2`、`incident-power-grating/1`、`agf-per-mm-transmission/1` 场景身份使旧结果失效；不改动 BSDF 协议，不把像素分箱标记传入相机的表面物理协议。容器及顺序快照版本不变。详见[本批记录](../validation/rechecks/2026-12-05/software-repair/README.md)。

入射效率合计超过一的原始模型仍完整保留；追迹结果和会话单列 `DeclaredPowerGainWatts`，不更改原来的去向总功率 `AccountedPowerWatts` 定义。源功率加明示增益与去向总功率按原门槛核对，额外增益产生实际 Warning；不能把它当作被动传输认证。

2026-12-04 按需载荷 **v58** 保存 `BooleanSolidParameters.AnalyticCadReconstruction=true`，并允许三维阵列引用符合支持边界的布尔实体模板。即使停用，只要存在任一新语义即要求 v58，低版本夹带明确拒绝；缺省 false 不写入旧 JSON，普通布尔体／透镜阵列保持原版本。工程冻结实际父几何、关系及重建来源标志；不把 CAD 拟合／加速参数当作 NURBS 计算模型。容器 v2、顺序快照和 STARRDB 容器规则不变。新场景身份增加 `analytic-boolean-array/1`，父几何变动使旧结果失效。[本批范围与证据](../validation/rechecks/2026-12-04/nsc-boolean-array/README.md)

2026-12-04 按需载荷 **v57** 保存可执行逐面朗伯散射的 `LambertianSettings.PhysicalFaceNumbers=true`；面号已转换为几何引擎的正物理面号，N=0 明确停用散射。新字段即使对象停用仍要求 v57，低版本夹带会拒绝。旧负载缺省为 false，保留仅保存原面号、不能激活的语义；false 不额外写入旧 JSON。布尔体可继承父面的该模型，自身材质和组合面身份不变。容器 v2、顺序快照及 STARRDB 容器选择不变；数据库新增严格的 `FaceLambertian/1` 协议，可接在原 BSDF 协议之后形成 `原协议+FaceLambertian/1`，旧读取器拒绝未知协议。只有新物理面模型的场景身份增加 `face-lambertian-splitting/1`。[运输边界与验证](../validation/rechecks/2026-12-04/nsc-lambertian-splitting/README.md)

2026-12-04 按需载荷 **v56** 承接布尔体父面的理想膜／刻线光栅及普通反射光栅的实际运输。属性继续保存在父对象中，由合成命中面号解析；不添加推测膜层或复制替代材料。即使对象停用，只要包含该功能即要求 v56，低版本夹带明确拒绝；不含该功能的普通布尔体仍用 v51，矩形微透镜阵列仍用 v55。容器 v2、顺序快照及 STARRDB 容器版本不变。仅受影响场景的结果身份增加 `inherited-boolean-and-reflective-grating-optics/1`，旧数据库可读取但不得当作新计算结果。见[本批验证](../validation/rechecks/2026-12-04/nsc-boolean-optics/README.md)。

2026-12-03 按需载荷 **v55** 增加 `rectangular-lenslet-array`，保存矩形单元半宽、中心厚度、前后圆锥曲面、X/Y 单元数、均匀材料及逐面理想膜。即使停用，新类型仍要求 v55；低版本夹带拒绝。共享介质只在整个连续阵列的前后曲面和外侧壁切换，内部单元分界不增加介质边界。旧对象格式、容器 v2、几何图像 v54／schema 16 及其他按需门槛保留。三个体光源类型使用既有参数与版本；读取时明确转换原文件半宽和完整立体角分布。见[定向验证](../validation/rechecks/2026-12-03/nsc-lenslet-import/README.md)。

2026-12-03 几何图像的物理源设置要求按需载荷 **v54／顺序快照 schema 16**。`GeometricImageMeritSettings.TraceSettings` 保存源分布、旋转／翻转、偏振、NA、总功率、参考、像素插值及渐晕等选择；存在该对象即要求新门槛，低版本夹带会在迁移与工程读取中拒绝。旧上下文缺省为空，保留原运输语义；窗口自己的绘图设置仍由工作区保存。没有新物理源对象的工程继续输出原 schema 15 及原最低工程版本，不被一并升级。容器 v2、NSC v53 等门槛及光线数据库不变。[计算与兼容范围](GEOMETRIC_IMAGE_ANALYSIS.md)。

2026-12-02 按需载荷 **v53** 保存 `CylindricalSurfaceParameters`（矩形口径的圆锥柱面薄壳）和圆柱光源的 `SurfaceOnly`／`FrontOrigin`。旧圆柱光源两标志缺省为 false，默认不写入载荷，保留原体积分布和居中原点。即使对象停用，存在新功能仍要求 v53；低版本夹带字段拒绝。细分后的多边形仍使用原精确平面网格载荷和面身份，无需更改容器 2、顺序快照及光线数据库格式。见[验证记录](../validation/rechecks/2026-12-02/nsc-surface/README.md)。

2026-12-02 按需载荷 **v52** 保存普通旋转透镜的 `InnerRadiusMillimeters`、非默认 `Behavior` 及 `MaterialSourceId`。旧参数缺省为零内径、折射交互、独立材料，默认新字段不写入旧载荷；即使对象禁用，存在这些功能仍要求 v52。材料引用只指向此前存在的折射透镜，沿链读取实际材料；保留目标的缓存文本不参与覆盖驱动值。内壁使用本产品面号 6；原外壁／前后面及容器 2、顺序快照 schema 15、STARRDB 的按需版本不变。低版本夹带新字段拒绝。[实现及重开检查](../validation/rechecks/2026-12-02/nsc-annular/README.md)

2026-12-01 按需载荷 **v51** 增加 `boolean-solid`：冻结从左到右的表达式、不可变父对象 ID 列表、自身材料及交互类型。父对象必须是此前存在的受支持封闭实体，不允许悬空引用、递归组合或尚未承接的父表面光学属性。禁用对象也要求 v51；低版本夹带拒绝。元数据反序列化后先附加已校验的内嵌网格字节，再验证逐面交互。容器 v2、顺序快照 schema 15 和 STARRDB 版本规则保持；组合面号为父槽（从零起）×1000000 加父面号，父面号必须小于 1000000。拉伸多边形使用原有精确平面网格资产容器。[本批记录](../validation/rechecks/2026-12-01/nsc-boolean/README.md)

2026-12-01 按需载荷 **v50** 增加 `mems-mirror` 和 `lens-array`。MEMS 冻结有限像素、尺寸、三个倾角、铰轴、寻址模式及十五位三进制状态字；透镜阵列保存稳定模板对象 ID、三向数量／方向、间距、二至四次系数与元素刚体倾斜。模板必须实际存在且为当前支持的均匀普通透镜，删除仍被引用模板会拒绝，编辑模板后求交及包围盒按新参数重新建立。禁用对象也要求 v50，低版本夹带新类型拒绝。容器 v2／顺序快照 schema 15 及 STARRDB 按原功能选择版本的规则不变；阵列的事件报告母对象身份，数据库仍验证完整场景哈希。

2026-12-01 扩展 ZPL、原生 UDOC/FICL/CMFV/OSCD/LPTD 行和 `constructed_hologram` 的两套冻结构建镜头要求按需载荷 **v48／快照 schema 15**。较早只读标量宏仍可使用 v46；禁用的新行也要求新门槛。低版本夹带扩展语法、构建组件或本地新定义拒绝；有损文本导出拒绝。UDOC 程序路径/哈希仅保存于本机设置，不进入工程。容器 v2 不变，NSC v47/v49 等并发功能按实际内容选择最高所需版本。[功能及边界](MERIT_EXTENSIONS_2026-12-01.md) · [程序 API](USER_OPERAND_API.md)

2026-12-01 按需载荷 v49 保存非序列对象的 `Grating`、`BulkScatter`、停用的 `LambertianSettings` 和普通旋转透镜的 `IdealCoatings`。光栅保留频率、主级次和不可变级次表；体散射保留平均自由程与锥半角，非零/存在字段即使对象禁用也要求该版本。网格原有理想膜仍使用其既有版本及 JSON 成员次序；低版本夹带新参数拒绝。容器 v2 与顺序快照 schema 不因本批改变，其他功能的 v48／v47 门槛保留。

STARRDB v5 以 `HasBulkEvents` 明确允许 `VolumeScattered` 体内事件、面号 0；无事件元数据的旧协议不能夹带该类型。几何相位仍独立由 `HasGeometricPhase` 声明，v5 可同时保存 Jones 或标量相位。没有活动体散射的场景继续按需写 v1～v4，光栅刻槽相位进入相位载波，不制造负几何光程。稀疏 Stokes 是内存表示，不改变数据库像素或物理数据。[本批协议与检查](../validation/rechecks/2026-12-01/nsc-common/README.md)

2026-12-01 按需载荷 v47 保存矩形／彩色探测器 `Mirroring`：0 无镜像，1／2／3 为 X／Y／XY 镜像且保持总功率，4／5／6 为对应轴的每份完整功率副本。默认零省略，禁用对象的非零值也要求 v47，低版本夹带该值或非法枚举拒绝。非相干偏振镜像从 v66 起支持，相干复场和 PSF 镜像另由物理验证阻断；非偏振标量模式中停用的分量选择不构成阻断。此字段只影响探测器重建，不改变真实光线或 STARRDB 协议；无复场的场景仍使用 v1。更高版本的并发功能仍按原门槛选择。[本批验证](../validation/rechecks/2026-12-01/nsc-mirroring/README.md)

2026-11-30 按需载荷 v45 保存矩形探测器 `PsfWavelengthNumber`，0 省略并保持原逐像素模式，正数为一基波长编号。禁用对象的数据也保留并要求该版本；低版本夹带 PSF 参数会拒绝。当前传播限定活动光源具有相同选定中心波长、探测器偏振分量为 0，镜像及未知散射相位仍阻断。STARRDB v4 以 `HasGeometricPhase` 明确保存逐段 `GeometricPhase`（初相位与光程合成的相位、相位波长、相干组和入射折射率）；该通道独立于 Jones 模态，不能伪装成较早协议。无 PSF 场景继续按原条件写 v1／v2／v3。标量模式、功率、相位及波元回放见[PSF 验证](../validation/rechecks/2026-11-30/nsc-psf/README.md)。

2026-11-30 按需载荷 v46 保存评价上下文的 `ZplMacros` 编号／源码表，顺序快照 schema 14，容器保持 v2。编号唯一且在 0..99，源码逐份编译验证并受长度／总量限制，读取时冻结列表。低于 v46 或 schema 14 的载荷夹带宏会拒绝。无宏文档继续使用原最低所需版本，包括 NSC 探测 PSF 波长 v45、POP v44、透镜边缘 v43；宏不替换其他分析输入。[语言和调用契约](ZPL_MERIT_MACROS.md)。

2026-11-30 按需载荷 v43 保存旋转标准透镜可空的 `BackMechanicalRadius`（mm）；省略时后机械半径继承原 `SemiDiameterMillimeters`，旧工程语义不变。前后净半径各自受对应机械半径约束，平面环带接在净半径弧高处，侧壁连接前后机械边缘。读取时验证曲面实数域、厚度及侧壁交叉，低版本夹带该字段拒绝。色温模型保存已求出的光谱权重及拟合协议，沿用显式光谱的版本契约，无需额外温度字段。本次几何参数扩展不增加容器、顺序快照或 STARRDB 字段。[实现与证据](../validation/rechecks/2026-11-30/nsc-lens-color/README.md)

2026-11-30 按需载荷 v42 保存非序列 `SourceParameters.Physics.CoherenceLengthMillimeters`。0 为旧单色相位语义，字段为默认零时省略；非零值须有限、非负且使实际发射波段的相位波长带宽保持正值。含非零相干长度的低版本载荷拒绝，普通容器仍为 v2。STARRDB v3 在复场状态保存可空 `PhaseWavelengthNanometers`，保持几何中心波长与相位波长分离，随分支、像素中心换算及数据库重建保留。未启用复场继续写 v1，普通复场继续写 v2；新读写器拒绝 v1／v2 夹带相位波长数据。[实现、边界与证据](../validation/rechecks/2026-11-30/nsc-coherence/README.md)

2026-11-30 按需载荷 v40／光学快照 schema 12 保存可选 `MeritAnalysisContext`：扩展光源面积与冻结像素、傅科传播／刀口及相同采样参考像素、几何图像源与场点／波长／表面／采样，以及编号公差方案的 JSON 和结构号。缺省为空，旧 schema 或低于 v40 的工程夹带该数据拒绝；设置与其他模型一起进入撤销、候选副本和原生往返。容器 v2 不变；其他功能需要更高版本时按其上限保存。普通文本导出拒绝丢失此上下文。[实际计算与保存边界](MERIT_ANALYSIS_OPERANDS_2026-11-30.md)

2026-11-30 按需载荷 v41 保存 `Parameters.GaussianScattering.Faces`（正面号、模型、散射比例、两个投影方向余弦宽度、散射射线数、存活功率比例和三个未使用原参数槽），以及单光线源的非默认布局／分析光线数和超过旧单源 100 万上限的分析数量。逐面记录不可变，面号唯一且实际存在，宽度有限且在 0 到 5 之间；活动追迹组合另按实际能力验证，两个宽度均零时按镜面方向执行，只有一个宽度为零时保留数据但阻断活动传播。缺省单光线源数量仍为 1，较早工程保持原语义；低版本夹带新数据拒绝。总源数量预算仍为 1000 万，容器 v2 不变。较低功能版本仍按需选择。[实现、功能边界及证据](../validation/rechecks/2026-11-30/nsc-gaussian/README.md)

2026-11-30 按需载荷 v39 保存 `SourceFilament` 对象及 `source-filament` 参数。参数为轴向长度和半径（mm）、圈数、功率、波长号及布局／分析光线数，偏振和光谱沿用已有光源物理字段。圈数可为负数或分数，半径非负，全部几何参数须有限。低版本夹带灯丝对象会拒绝，较早对象枚举值及工程容器保留。[实现与验证](../validation/rechecks/2026-11-30/nsc-filament/README.md)

2026-11-30 按需载荷 v38 保存新增渐晕、主波长、光阑、视场类型、无焦、远心、变迹、孔径类型和表面显示的多配置绑定。枚举在原有类型后追加，视场绑定仍使用一基编号，全局绑定使用目标 0，SDRW／SRTS 绑定真实表面号。值保存在每个结构的实际模型中；变量与拾取保留类型身份。低版本夹带新行会拒绝。原五类视场／波长行仍可使用 v32，容器继续为 v2。详见[系统行契约](MULTI_CONFIGURATION_SYSTEM_OPERANDS.md)。

2026-11-30 按需载荷 v37 保存纯非序列网格 `IdealCoatings.Faces` 中的正面号及无损理想膜透射率，并保存 `TraceSettings.TraceSurfaceScattering=false`。逐面记录不可重复，必须指向实际继承材料交互的网格面，透射率为有限的 0 到 1 开区间值。网格几何恢复后再次验证面号。低版本夹带这些设置会拒绝。旧工程缺少散射开关时按原行为启用表面 BSDF，几何容器继续使用 v2。[功能与验证](../validation/rechecks/2026-11-30/nsc-expansion/README.md)

2026-11-29 按需载荷 v36 保存二极管阵列、IES 配光文本与分布、探测器角域、倾斜圆柱端面、封闭圆环体、反向端口约定及未偏振 Fresnel 功率选项。含这些扩展的低版本载荷会被拒绝。验证记录见 [混合模式与非序列后续验证](../validation/rechecks/2026-11-29/nsc-followup/README.md)。

2026-11-29 增加非序列按需载荷 v34，涵盖源对象配套资源、解析曲面、锥形薄壳、显示不透明度、局部 XYZ 复合倾斜、有限径向发光面及独立相交次数上限。v33 源对象工程仍按原记录读取。[非序列导入与验证](NONSEQUENTIAL_IMPORT.md)

2026-11-27：按需载荷 v32 保存 XFIE／YFIE／FLWT／WAVE／WLWT 五类系统多配置行。Kind 在原枚举后追加，绑定字段 `SurfaceNumber` 在这些类型中表示一基视场号或波长号，不能按表面增删重排。原始数值仍位于各配置的视场／波长快照，变量和拾取保存完整类型身份。低版本夹带这些行会拒绝；容器 2 和顺序快照 11 不变。其余文档沿用按需低版本保存。[具体契约](MULTI_CONFIGURATION_SYSTEM_OPERANDS.md)。

2026-11-26：按需载荷 v31 保存 `Material`（GLSS）类型的多配置操作数行，以及值为 0 的半口径。材料名称及反射交互保存在各配置的表面快照内，行表保存有序绑定；材料行使用文本编辑，连续变量与仿射拾取使用数值行。零半口径及浮动孔径绑定随克隆、撤销和工程重开保留，旧工程中的零值也按原值读取。含材料行的载荷要求 v31；其他工程继续采用自身功能所需的版本。

2026-11-26：顺序快照 schema 11 在坐标操作 `Placement.Break.Return` 中记录参考面号与返回模式（方向，或原点及方向）。参考必须位于当前行之前；插入／删除其他行后重映射，正在被引用的行拒绝删除。原点、旋转、偏心、倾斜及可执行参数依赖按原精度保存。低于 schema 11 的快照夹带返回语义拒绝；含返回的工程按需写 v30，低于 v30 的工程载荷夹带返回也拒绝。固定坐标间断同样保存依赖链，不再仅对变量行保存。旧工程缺少原始变换参数时只保留其已知基准，不伪造原文件参数。操作入口见[坐标编辑](SURFACE_PROPERTIES_EDITOR.md#坐标间断的设计与编辑)。

2026-11-24：按需载荷 v29 保存非序列 `Organization.Folders` 与 `Organization.SelectionSets`。文件夹记录稳定 ID、名称、上级文件夹 ID 和对象 ID；选择集记录稳定 ID、名称和对象 ID。名称、成员、上级和无循环关系在发布前验证；数据随工程、恢复副本及撤销快照往返。组织不参与光学场景哈希，不改变对象参考坐标或介质包含。没有组织记录的工程继续按既有语义选择较早版本，容器 v2、顺序快照 v10 和 STARRDB 均保持原版本。见[工作区](NONSEQUENTIAL_WORKSPACE.md)。

非序列设计自有实验包 v1 将完整源场景作为单份 `source.staropt` 内嵌，另存实际引用材料模型/别名、冻结方案、数值结果与条目哈希；它不改变 STAROPT v22 或 STARRDB v2。重放不借用当前项目的材料目录/网格/设置，不自动发布场景，规范与预算见[独立实验说明](NONSEQUENTIAL_PHYSICS_DESIGN_IMPORT_2026-11-04.md#已交付的本机链路)。

2026-11-04：新增按需载荷 v22（容器 v2 不变），保存 NSC `UsePolarization`/`CoherentDetection`、源 `Physics`（Jones、相干组、初相位）、探测器 `NormalizeCoherentPower`，以及源 `WavelengthNumber=0` 按系统权重抽样。新字段省略时保持旧默认并继续选择既有 v7–21；旧版本负载若带这些新语义则拒绝。光线复场使用独立 STARRDB v2，旧标量仍写 v1，详见[新契约与边界](NONSEQUENTIAL_PHYSICS_DESIGN_IMPORT_2026-11-04.md)。

2026-11-01 坐标断点补充：保留的透明参考平面沿用 `plane` 几何组件，可选 `referenceIncidenceNormalX/Y/Z` 记录原入射框架的局部法线，仅用于断点光线表格入射角；交点法线仍为本地Z轴，缺省保持普通平面语义。复用现有 numbers 表和快照版本；曲率/厚度本地拾取继续用现有拾取列表保存。实际ZMX配置依赖、JSON快照和STAROPT保持验证见[光学检测第二批](OPTICAL_TESTING_PROPAGATION_REPAIR_2026-11-01.md)。

2026-11-01 遮挡补充：顺序快照支持孔径组件 `circular_obscuration`，以有限、有序的 `innerRadius/outerRadius` 和有限 `offsetX/offsetY` 保存圆形/环带的补集。沿用现有组件表、容器和工程版本选择，不覆盖旧快照；未知孔径类型按既有校验拒绝。对应 ZMX 为 OBSC/OBDC，保存往返和物理接受验证见[专题](OBSCURED_REFERENCE_REPAIR_2026-11-01.md)。

以下说明早期表面组件和实测散射模型对应的最低版本。带SurfaceGeometry/Frame的旋转非球面或逐面偏心/倾斜组件（包括禁用对象）写v21，旧共轴模型不升级。复合光学组件或像面口径端口（包括禁用对象）写v20；原有无BSDF场景仍写v7。绝对正值XYZ径向基模型（MeasuredBsdfGrid/11，含禁用对象）写v19；显式对数角插值（Grid/10）写v18；显式实测极角支持域（Grid/9）写v17；正值XYZ颜色模型（Grid/8）写v16；有域XYZ校准（Grid/7）写v15；Speos White运行时（Grid/6）写v14；θ线性v11（Grid/5）写v13；原镜面增强/可分光谱/XYZ（Grid/4）写v12；投影数量或Zemax镜面中心表格写v11；商业文本/固定轴写v10，各向同性CSV实测写v9；仅Lambertian写v8，无BSDF仍v7。这些早期负载仍可读取，低版本夹带新模型时拒绝加载；旧Grid/1–11及冻结摘要不升级。当前范围见[全入射角重建与绝对XYZ校准](XYZ_LOG_RECONSTRUCTION_2026-11-01.md)，此前[有限角表](XYZ_MEASURED_ANGULAR_2026-11-01.md)、[已知条件XYZ](XYZ_KNOWN_CONDITIONS_2026-11-01.md)、[White实际功率](WHITE_SPECULAR_RUNTIME_2026-10-31.md)保留原阶段范围。文件入口与交换限制见[文件格式指南](FILE_FORMATS_AND_PLUGINS.md)。

1.0.2 恢复副本使用正式 STAROPT 完整工程序列化，不是镜头表局部导出；原子写入副本后才发布独立 SHA-256 元数据。恢复打开不使用副本位置作为用户保存路径，而是保持未保存并要求另存。新增容器 1 / 载荷版本 1–7 与旧 JSON 版本 1–6 的读取、当前格式另存及原字节保留回归；不承诺未知或任意损坏格式迁移，见[恢复与迁移验收](WINDOWS_INSTALLATION_UPGRADE_2026-10-12.md)。

2026-10-03 行表更新：工程负载升级到 v5，新增有序 OperandRows（Kind、SurfaceNumber）列表。值仍存储在各配置的表面数据中，不另存数值副本。v1–4 缺少列表时按空表读取；v4 或更早版本带非空行表明确拒绝。未知类型、重复绑定、无效/非有限引用会拒绝；半口径断开链接纳入校验。容器 v2、顺序快照 schema 6 不变。旧应用应拒绝 v5；有行表的工程只能保存 STAROPT。 详见[本批记录](MCE_ROW_OPERANDS_2026-10-03.md)。

2026-10-03 多配置更新：本批没有升级格式版本。CONF/ZTHI 复用已有操作数整数/数据槽位，完整配置、活动配置号及断开链接仍由 STAROPT 保留。包含活动跨配置评价函数的多配置文档，保存为仅含活动镜头的 JSON/文本会明确拒绝，现有目标文件不被覆盖；本地 CONF/ZTHI 未核实文本列也禁止导出。 详见[本批记录](MULTI_CONFIGURATION_OPERANDS_2026-10-03.md)。

2026-10-03 膜层约束：coherent_multilayer 的 numbers 新增每层 multiplier/indexOffset/extinctionOffset 和三个 *Variable 标记，变量为 0/1。旧快照省略时使用倍率 1、偏移 0、固定状态。基础材料仍以完整子快照保存，基础厚度不被倍率覆盖；层数、有限数、倍率范围和变量标记严格验证。文本 ZMX/SEQ/LEN/普通处方尚无物理膜层映射，拒绝导出含物理膜层的工程并提示保存 STAROPT。 详见[实现与验证](COATING_LAYER_CONSTRAINTS_2026-10-03.md)。

2026-10-03 CODA：schema 6 增加可选 polarization 对象，保存 unpolarized、jx/jy、xPhaseDegrees/yPhaseDegrees、referenceAxis。旧快照缺省为本地非偏振、Jones=(1,0)、零相位及 X 参考；这不是对原生默认的声明。已出现的非法状态严格拒绝。CODA 六槽可本地编辑保存，原生行不自动升级；尚无原生全局偏振文件映射，带自定义偏振的 ZMX/SEQ/LEN/普通处方文本导出拒绝静默丢失设置。 详见[实现与验证](COATING_DATA_OPERAND_2026-10-03.md)。

2026-10-03 RRET：RRET 本地八槽 Ring/Wave/Hx/Hy/Jx/Jy/X-Phase/Y-Phase 可编辑保存，Phase 的单位为度；原生 ZMX 及旧兼容行保持禁用只读，不自动补齐未核实的尾列，也不自动升级。新增复电场是运行时数据，工程 schema 不变。 详见[实现与验证](POLARIZATION_RETARDANCE_2026-10-03.md)。

2026-10-03 HYLD：HYLD 本地六槽 Surf/Wave/Hx/Hy/Px/Py 可编辑保存；原生导入及旧兼容行保持禁用只读，未验证前不自动升级。新增界面折射率是运行时追迹数据，不改变工程 schema。 详见[计算与验证](HIGH_YIELD_OPERAND_2026-10-03.md)。

`.staropt` 是 Optical System Design 的原生无损工程格式，是版本化二进制容器而不是改名 JSON。

## 目标

- 不依赖扩展名识别工程；
- 构造光学模型前拒绝截断或被修改文件；
- 拒绝校验和正确但语义非法的负载；
- 保存全部顺序配置、活动配置、配置属性继承断开关系和独立非序列文档；
- 容器版本与光学 schema 独立演进；
- 原子写入，失败保存不替换旧文件。

## 容器布局

整数均为小端：

| 偏移 | 大小 | 含义 |
| ---: | ---: | --- |
| 0 | 8 | `STAROPT` 加 `0x1A` 魔数 |
| 8 | 2 | 容器版本，当前为 2 |
| 10 | 2 | 标志，当前 1 表示 Brotli |
| 12 | 4 | 未压缩负载长度 |
| 16 | 4 | 压缩负载长度 |
| 20 | 32 | 未压缩负载 SHA-256 |
| 52 | 负载头声明值 | Brotli 压缩 UTF-8 工程清单 |
| 后续 | 可变 | 容器v2网格资产头和Brotli压缩的 `STARMESH` 数据 |

STARMESH v1 的每个三角形占 16 字节，含三个顶点编号和面号。存在逐三角形交互的网格写 STARMESH v2，每个三角形另加一字节，0 继承对象材料，1 反射，2 吸收。相同面号可包含不同的交互。两种网格均保留原精度坐标，解码时检查长度和交互标记。

工程清单未压缩上限为256 MiB。容器v2的每个网格资产头为64字节：16字节GUID、8字节未压缩长度、8字节压缩长度和32字节SHA-256，随后为压缩资产。网格资产总解压上限512 MiB、数量上限4096。加载器验证长度、版本、解压结果、清单/资产交叉引用和固定时间SHA-256比较。内存中的网格资产保存为不可变内容快照：附加或导入的字节会被复制，公开 API 只提供只读字节视图或显式复制，解码几何不暴露可改写的底层数组。保存先写目标目录中的临时文件，完整刷新后原子替换。

## 工程负载

多配置原有四种行绑定继续使用 `Kind` / `SurfaceNumber`；v24新增 `ShapeCoefficient` / `GradientIndexCoefficient` 时必须同时保存稳定的 `Parameter` 键。原有四种类型禁止夹带该键。变量和拾取引用完整绑定身份；`shape:键` / `grin:键` 的配置断开关系分别维护，重排不改变参数身份。变量诊断及受阻属性随所有配置保存，见[变量导入与重开验证](../validation/rechecks/2026-11-21/zemax-variable-import/variable-audit.md)。

工程负载上限及按需选版见[版本选择](#版本选择)。v32 保存视场及波长类多配置行；v31 保存材料行和零半口径。v30保存持续的坐标返回引用；v29保存非序列组织文件夹和选择集；v28用于非序列波片反射与源Sobol抽样配置的按需保存；v27保存额外表面/相位变量和坐标依赖链，带物/像面变量的新保存也选择v27；读取旧文件中已经存在的物/像面标记仍受支持。v26保存非序列波片、显式源光谱及拟合协议、空物体和颜色检偏设置；旧负载夹带这些语义明确拒绝。v25用于非毫米的工程显示长度单位；v24用于带具体系数身份的多配置参数行、GRIN配置链接、变量导入诊断及受阻变量属性；v23用于形状变量和系数配置链接；v22用于非序列偏振/相干设置。新语义缺失时按已有规则选择较低版本。v21保存复合组件的`SurfaceGeometry`（plane/standard/even_asphere/odd_asphere，最多32系数）和`Frame`（原点及右手正交基）；两者必须成对，禁用对象也需要v21，低版本夹带即拒绝。几何参数与保留曲率/圆锥声明须一致，坐标架与参考顶点一致，重建时验证完整机械域与无交叠证书。旧载荷缺省字段不写入，原v20摘要和数据不升级。支持域见[非球面与逐面坐标](ASPHERIC_POSED_NSC_2026-11-01.md)。v20保存`OpticalAssemblyParameters`的逐面几何、完整介质/镀膜/口径、原面号/标签及绕轴旋转，或探测器可选`IncidentSurface`口径端口；任一载荷包括禁用对象都要求v20，低版本夹带即拒绝。组件采用只读冻结数据，场景哈希绑定实际参数。转换支持域见[胶合与浸没镜组](CEMENTED_IMMERSION_NSC_2026-11-01.md)。v19保存`ZemaxXyz.Calibration.AbsoluteRbfModel`及`FitEvidence.AbsoluteRbfModelSha256`，进入MeasuredBsdfGrid/11摘要；训练绝对XYZ/辐射度、特征方式/尺度、近邻/平滑/响应偏置、强度域和原条件证据绑定，不能任意按光强缩放。v18保存`LogInterpolation`的尺度和方法，进入MeasuredBsdfGrid/10摘要，仅用于普通辐射度网格；和原极角支持域一起保留，不兼容投影/Zemax/Speos特殊分布。低版本夹带新模型拒绝，包括禁用对象。v17保存普通辐射度网格的`AngularSupport=MeasuredPolarRangeZeroOutside`，进入MeasuredBsdfGrid/9摘要；保留实测极角域、选中原入射/波长节点及零域外支持，不声明缺测区域的真实物理散射为零。v16保存`ZemaxXyz.Calibration.PositiveModel`及`FitEvidence.Conditions/PositiveModelSha256`，进入MeasuredBsdfGrid/8摘要，绑定训练颜色/非负光谱比值、近邻数、实际CMF/SPD表摘要和声明观察条件；新TIS由校准后角表积分计算，低版本夹带该模型明确拒绝。v15保存`ZemaxXyz.Calibration.FitEvidence.Gamut`，进入MeasuredBsdfGrid/7摘要，保留来源绑定的凸颜色域和有符号系数；仅在域内非负、独立验证通过且条件核实后可计算。v14 的 `SpeosSpectral.RuntimeWhite=true` 进入 MeasuredBsdfGrid/6 摘要，声明共享入射单元上端参考的 White 运行时功率和条件角密度，并要求 θ 线性及 White 基准。v13 的 `SpeosSpectral.ThetaLinear=true`、RuntimeWhite 缺省/false 继续为协议5，保留原 θ 线性、归档标量和节点 White 分配；旧载荷不隐式升级。v12 保留协议4的原生峰/锥/光谱和校准 XYZ；校准可附带不可变拟合来源、验证策略、每波段留出统计及系数摘要，空证据不改旧序列化/指纹。v11 保存投影数量类型、Zemax 原始镜面中心角表/TIS、测量波长及介质声明。v10 保存商业格式转换后的 BSDF、固定材料坐标/局部轴、来源格式与转换说明；低版本夹带新模型会拒绝。v9 内嵌原各向同性 CSV v1 实测 BSDF 表格、文件名与原文件/规范数据摘要。v8 为非序列对象增加可选 `SurfaceBsdf`，包括模型类型和反射率；普通工程按 v7 保存。v7 新增 `OperandPickups`：目标 `ConfigurationIndex`/`Operand`、源 `SourceConfigurationIndex`/`SourceOperand` 以及 `Scale`/`Offset`。配置索引从 0 开始，源目标绑定均引用已有行；源行及配置号不晚于目标，禁止自身、循环、非有限系数和多重控制。加载时在临时配置图中解析与检查，完整成功后才替换文档。v1–6 缺失拾取表按空表读取；低版本夹带非空拾取表明确拒绝。v6 新增 `OperandVariables`，按配置与参数绑定记录显式变量；v5 新增 `OperandRows`；沿用 v4 的以下字段：

- 应用标识、活动顺序配置索引和全部 `OpticSnapshot`，包括系统孔径、视场定义、像方无焦标志、波长和顺序表面；表面同时保存独立的净半直径与可选机械半直径，快照缺少机械值时使用净半直径加延伸区（旧快照延伸区缺省为 0）；
- 可选的多配置继承断开表；
- 独立 `NonSequentialDocumentSnapshot`，包括非序列波长、追迹设置、类型化对象和网格资产清单。

加载器接受容器 v1、v2。以下为早期工程的迁移规则。负载v1会迁移为空非序列场景，并从当时活动顺序配置复制一次波长；负载v2恢复第一阶段类型化非序列对象；负载v3增加网格资产清单；负载v4增加椭圆面、双角度、径向分布及三类体光源。容器v1不能携带网格资产。保存始终写容器v2；没有 v18 及以上新增语义时，负载按实测极角支持域/正值颜色XYZ/有域约束XYZ/运行时 White/原 θ 线性 Speos/旧增强或原非负校准 XYZ/投影或 Zemax/原商业文本或固定轴/原实测 v1/Lambertian/无 BSDF 选择 v17/v16/v15/v14/v13/v12/v11/v10/v9/v8/v7。

## 光学快照验证

schema 11 / 工程v29的材料组件 `model_glass` 精确保存 `name` / `protocol` 文本及 `nd/vd/dpgf/varyNd/varyVd/varyDPgF` 数值；协议当前为 `conrady-nd-vd-dpgf/1`，变量标志只能为0或1，无子组件。完整材料描述保存到各配置，优化和加载都同步实际后续入射介质。模型玻璃多配置行用 `ModelGlassCoefficient` 加稳定的 `Parameter=nd/vd/dpgf`，配置链接属性为 `model:参数键`，不能降级为名称查表。

坐标操作可附 `ChiefRaySolves`（参数0..3、1起始视场号、波长0表示主波长）和 `Pickups`（目标参数0..4、较早源坐标面、源参数、比例、偏移）。求解随坐标链重新计算；它们不是独立优化变量。校验阻止无效引用、重复控制、非有限系数和低版本夹带新语义。撤销、克隆、独立优化评价和保存重开都把依赖绑定到自己的系统。实现、原生参考和测试见[最后六项记录](../validation/rechecks/2026-11-21/zemax-variable-import/last-six/README.md)。

schema 10的表面可带完整 `Placement` 链，记录相邻坐标操作与可编辑坐标断点参数，不用最终世界坐标反推原生变量。带链时每个表面都有记录，根记录没有坐标断点操作；坐标值必须有限，断点操作必须附在透明坐标参考面上。额外参数键为 `r0/r1`（外区半径/圆锥）、`b0`（分区边界）、`pN/sN`（内/外相位）、`t0/t1`（倾斜面切线）、`f0..f4`（坐标偏心/倾斜），只有实际模型中存在的键才能标为变量。构造模型前校验完整链和参数身份，低schema不能夹带这些新语义。变量与精确源值的保留边界见[22项记录](../validation/rechecks/2026-11-21/zemax-variable-import/remaining-variables.md)。

2026-09-06 起，已解析目录玻璃使用 `catalog_glass` 组件保存完整色散公式/系数、折射率与消光表格、波长范围、制造商和 AGF 元数据，恢复时不再按名称选择另一目录的材料。旧 `catalog` 名称快照仍可读，但无法恢复旧文件未保存的系数；旧版应用可能拒绝新组件。容器版本不变。详见 [材料快照修复与兼容边界](NUMERICAL_REPAIR_2026-09-06.md)。

当前顺序光学快照 schema 为 11；schema 1–10 经有界迁移和同一验证器读取。schema 7新增表面ShapeVariables，schema 8新增ImportVariableWarnings和BlockedVariableProperties，schema 9新增LensLengthUnit，schema 10新增额外形状/相位参数身份及完整Placement坐标链，schema 11新增模型玻璃材料和动态坐标求解/拾取；新字段有最低版本和身份/数量校验，旧文件缺省保持旧语义。2026-10-01 新增视场 `VignetteDecenterX/Y` 和 `VignetteAngleDegrees`，与原有 X/Y 压缩因子一起无损保存；旧文件缺失的新字段默认 0。新字段必须有限，旧版应用应拒绝未知快照版本，避免静默忽略会改变光线的数据。该次更新的容器 2 / 工程负载 4 不变。FDMO/FDRE 本地行支持八槽/视场编号保存；未经原生列核实的 ZMX 导入行保持兼容只读，REQS 仅保存需求起点标记。[实现和验证边界](ZEMAX_OPERAND_SUPPORT.md#2026-10-01-第二十三批视场状态与完整瞳孔变换部分完成)。主要不变量：

- 视场、波长、表面表存在且非空；
- 波长有限且为正，恰有一个主波长；
- 表面编号从 0 连续；
- 厚度、半口径、坐标、环境、拾取/求解和操作数参数在允许域内；
- 类型化引用指向存在的表面、视场和波长；
- Zemax 兼容行中的不透明整数槽不被误判为 Workbench 引用；
- Zemax 只读兼容行保留导入时的八个参数槽位，编辑其他行时不会把这些原始数值裁剪到光瞳坐标范围；只读状态不表示该操作数已实现计算；
- Zemax 顺序导入遇到未映射 `TYPE` 时，可把原始类型、曲率、圆锥常数和 `PARM` 槽位作为不可计算几何组件保存；该 payload 只保证原生 STAROPT 往返，不表示追迹或有损商业格式导出已支持；
- 递归组件种类、子节点和集合数量在工厂运行前验证。
- 多配置继承表只能引用存在的从属配置、表面以及 `radius`、`thickness`、`conic`、`semiDiameter`、`material`、有效的 `shape:系数键` / `grin:系数键` / `model:参数键` 属性；旧文件没有该可选表时，从基础配置与从属配置的实际差异推断断开关系，避免下一次传播覆盖历史定制值。

普通参数不接受 `NaN`。无穷只在有明确光学意义的位置允许，例如平面曲率半径、无限光栅周期、无限薄透镜焦距和物面正无限厚度；其余厚度以及波长、孔径、坐标、环境、视场渐晕因子和引用不允许无穷。

## GRIN 空间材料组件

2026-10-03 初期记录：顺序 schema 6 新增 `gradient_index` 材料 kind，当时容器 2 / 工程负载 4 不变。Text 必须且仅包含 `name` 与 `profile`；初期支持 `gradient1`～`gradient4`，当前还支持下文的 `gradient5`。Numbers 必须精确包含该分布的全部系数、有限路径预算和全部积分误差/步长/次数设置。Gradient 2 保存 `n0Squared`（n²），不能当 n 使用。完整字段表见[材料保存契约](GRIN_MATERIAL_TRANSPORT_2026-10-03.md#保存契约)。

未知字段、缺项、非有限参数、非法模型/名称、非法预算、非整数或越界尝试次数及非空子组件均拒绝。没有“缺失系数补零”或“未识别材料退回目录名称”的分支。运行时绑定的体坐标不作为材料组件保存；重建后的正式顺序追迹在透射入射时重新绑定入口坐标。旧读取器遇到未知材料 kind 会拒绝。原四种分布的真实 STAROPT 往返和[限定共轴一阶接入](GRIN_PARAXIAL_AIMING_2026-10-03.md)均有阶段验证；[GRIN 材料约束](GRIN_CONTROL_OPERANDS_2026-10-03.md)使用既有槽位，兼容只读行不自动升级。后续已经增加 Gradient 5 及其显式色散，并完成 Gradient 1～5 的桌面材料创建、编辑、保存和受支持系数变量，见[编辑与边界](GRIN_MATERIAL_EDITOR_2026-10-04.md)。完整分析/偏振覆盖及原生 ZMX GRIN 映射仍未完成，不能再将已实现的桌面编辑列为缺口。

## 事务构建

加载顺序：

1. 验证文件框架、长度、压缩、版本和校验和；
2. 反序列化并迁移旧 schema；
3. 验证完整顺序/非序列状态、网格资产哈希和交叉引用；
4. 在临时 `Optic` 中构建全部对象；
5. 仅在全部成功后替换当前系统。

保存前也运行同一快照验证，非法内存状态不能写成原生工程。

## 兼容边界

桌面“保存”只写 `.staropt`。当前 `.optic.json` 快照可导入；ZMX、SEQ、LEN 和通用顺序文本是交换格式。旧品牌后缀及普通 `.json` 不作为工程路由。导入后保存会要求 STAROPT 目标，不覆盖原交换源。

工作区布局、应用偏好、计算缓存、`.starrdb` 光线数据库、公差定义和插件二进制不进入工程文件；只有非序列STL规范网格作为工程资产内嵌。非空非序列场景只能由 STAROPT 无损保存；旧 JSON、ZMX、SEQ、LEN 等顺序交换格式会明确拒绝导出，不会静默丢弃非序列数据。STAROPT 可往返 Workbench 评价函数代码以及当前注册的 383 个 Zemax 2026 R1 顺序兼容类型；这只是数据模型和只读兼容边界，不代表这些 Zemax 操作数已经完整实现。

## 物理相干镀膜组件

2026-10-02：schema 6 新增 `coherent_multilayer` kind；容器和工程负载版本不变。`Numbers.count` 为 0–4096 的整数，`Numbers.thickness_i` 为各层非负有限 nm 厚度，`Children.material_i` 为完整材料快照，顺序由入射侧至基底。保存不依赖材料显示名重新查库；缺失层、厚度或材料内部必要系数均拒绝，重建后核对规范快照，不能补默认折射率。旧版不认识此 kind 时应拒绝，不替换为空膜层。旧经验膜层 kind 含义不变，详见[物理镀膜追迹与保存](COHERENT_COATING_TRANSPORT_2026-10-02.md)。

## 镀膜模块实验格式

内置镀膜模块的 `.coating.json` 是单独编辑的实验文件，不是 STAROPT 新版本或独立软件；不自动应用到当前镜头。其字段与兼容约定只在 [镀膜文件契约](FILE_FORMATS_AND_PLUGINS.md#镀膜实验文件) 维护，STAROPT 原有镀膜 kind 的含义不变。

## 延伸区与 TSAG（2026-10-02）

顺序 `SurfaceSnapshot.ChipZone` 为 mm 单位的有限非负数，缺省为 0；旧文件缺字段继续可读，字段及净半径之和必须有限。容器和 schema 版本不变。TSAG 本地八槽完整保存；兼容导入的四个数据槽不补造为六个、不自动升级。原生外部延伸区列尚未验证，含非零值的文本处方导出会失败，使用 STAROPT 保留。见[实现与验证](DIRECTIONAL_SAG_OPERAND_2026-10-02.md)。

## Gradient 5 色散组件 · 2026-10-03

第四十批扩展 `gradient_index` 的 profile 值为 `gradient5`。Numbers 使用 `n0/nr2/nr4/nz1/nz2/nz3/nz4` 和既有九项积分设置；Text 仍仅 `name/profile`。无色散时不保存子组件；有色散时仅允许名为 `dispersion` 的 `gradient5_dispersion` 子组件，Text 为空、不可再有子组件。

色散 Numbers 必须完整包含 `referenceWavelengthNanometers/minimumWavelengthNanometers/maximumWavelengthNanometers/kCount/lCount`，以及三行 K/L 系数 `k1_1`…`k3_kCount`、`l1_1`…`l3_lCount`。计数为 1～8 的整数，系数按参考折射率升幂排列，每组行长相同；L 采用 μm² 约定。参数表严格检查，不默补缺失项或忽略多余项。工程负载仍为 v7、顺序快照 schema 6；不识别此 profile 的旧程序明确拒绝。原生 SGRIN.DAT/ZMX 映射尚未实现，详见[范围与验证](GRADIENT5_DISPERSION_2026-10-03.md)。
