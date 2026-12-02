# 非序列文件导入

2026-12-02：原生管状光源使用柱侧面的均匀面积采样、均匀立体角和前端原点。零旋转半径、无多项式项的反射／吸收环面薄壳映射为有限矩形口径的解析圆锥柱面；原格式第 3、4 参数为未使用字段，保留来源但不误作曲率。非零旋转半径、高阶项、折射薄壳及混合端口尚未承接，仍阻断。

POB 多边形资源将未配对长边在已有、严格共线的顶点处分段，保持平面、坐标、面号和逐面交互，再执行完整闭合、流形、连通、朝向及自交检查。不会填补缝隙或跳过检查。完整映射累计 **31／64**；新增增亮膜示例的原保存 100 万条光线通过情况与限定范围见[本批记录](../validation/rechecks/2026-12-02/nsc-surface/README.md)。

受限源工作区的预览回退按实际模板／父对象／材料引用及坐标依赖的已验证闭包构建，不再把依赖对象单独送入验证器。对明确的几何无效或未支持模型保留其源记录，跳过不可生成的预览；其他有效几何继续显示。原阻断原因、参考坐标和字节保留，预览成功不会开启尚未支持的传播。

2026-12-02：环形圆锥透镜的前后光学面、中心孔及内圆柱壁接入正式求交，支持以指定径向位置给出的厚度转换。普通透镜和等径圆柱的镜面／吸收材料按实际交互执行。材料拾取当前支持此前定义的折射透镜，保留稳定引用；修改母透镜材料后，追迹、属性及三维显示同步更新，不能把未知材料求解固定为缓存值。

本批新增独立环带菲涅耳几何示例，完整映射 **29／64 → 30／64**，34 份仍待补；原件没有光源，以五个环带的独立传播验证，保持原材料和数量。高阶非球面系数、不同前后内／外径、非折射截锥、模型／偏移材料求解及未承接的相位／膜层组合仍阻断。[原件与功能证据](../validation/rechecks/2026-12-02/nsc-annular/README.md)。

组合实体支持 `+`、`-`、`&`、`^`、`$` 的从左到右运算，使用自身材料和首字母父对象的局部坐标；父几何修改后实时更新。支持球体、封闭圆柱、矩形体、普通旋转透镜、封闭圆环体及有效闭合网格；父对象的活动膜层、相位和散射继承、嵌套布尔、CAD/NURBS 仍明确阻断。直线凸多边形拉伸支持相同前后缩放及背端偏心，以精确平面网格求交。按需 STAROPT 51。

2026-12-01 组合实体批次将完整映射增至 **29／64**，35 份仍待补。新增六边形透镜、镜座和复杂导光管三份原件均为无源几何设计；独立射线检查与原件零源状态分别记录。[逐文件证据及限制](../validation/rechecks/2026-12-01/nsc-boolean/README.md)。

在非序列模式选择“文件 → 示例”“导入 Zemax NSC”或“打开”。完整映射的 ZMX 直接进入原生对象编辑器；仍有物理或资源限制的设计也可以编辑。选择对象、位姿或数值参数，输入原文件单位的数值并点击“应用”。拾取驱动的数值需编辑其驱动对象。选择对象可查看原始记录，“原始文件”显示完整设计，“追迹限制”列出阻断原因。几何预览使用可确定的组内坐标、已映射几何和参考关系。完整追迹仍需全场景映射成功。取消、文件损坏或读取失败会保留当前工程。

示例和非序列导入支持撤销。以 STAROPT 保存源对象时，工程内嵌当前 ZMX 字节及几何预览。v34 还可保存解析到的外部数据、光源分布、锥形薄壳、曲面、对象不透明度、局部 XYZ 旋转顺序和追迹相交上限。v33 文件仍可打开。重开无需重新定位原 ZMX。普通文件打开和启动参数也识别纯 NSC 的 MODE 记录；混合文件优先使用已有的顺序端口实现，端口无法完整解析时打开非序列对象表。

## 当前支持

- MEMS 微镜按实际矩形像素求交，支持三个倾角、旋转铰轴、行／列／像素寻址及每字十五位三进制状态。当前要求镜面材料，停用的已知散射参数保留；未实现的活动散射组合不放行。
- 三维透镜阵列支持普通均匀透镜模板、非正交方向、线性至四次间距和元素刚体倾斜。保留活模板引用、材料和母对象光线身份；相交实例、额外膜／相位／散射／嵌套及其他模板仍阻断。按需 STAROPT 50。新阵列原件为无光源的几何设计，以全部 30 个实例的独立求交和传播控制核对，不添加光源到原件。
- 2026-12-01 本批完整映射为 **26／64**，38 份仍待补；新增 MEMS 原件按保存的 10 万条源光线完成。[逐文件身份、测试与限制](../validation/rechecks/2026-12-01/nsc-geometry/README.md)。下文历史批次数字保留其当时范围。

- 常频直线衍射光栅复用标准透镜基底，保留主级次、最多 40 行已核实原生表格记录、逐通道反射／透射份额和局部刻槽相位；支持分裂开关及随机选支，非传播级次按已声明约定走零级路径。变量频率、衍射 DLL、超半球及散射组合仍有明确限制。奇次／偶次非球面透镜复用共享解析几何与边界，但不忽略其余未映射设置。
- 普通旋转透镜与网格共用逐面无损理想膜。保留原文件已关闭的朗伯设置，重新启用不受支持的组合时明确拒绝；不执行外部 DLL。角度体散射支持均匀折射实体、指数自由程及均匀立体角锥，表面／体内散射由同一全局散射开关控制，波长转换及未实现 DLL 仍阻断。
- 非相干偏振探测器按实际占用保存精确 Stokes 数据，不以最坏情况稠密估计拒绝稀疏图案；实际分配仍受原数值槽上限约束。新增四份原件按保存的全部源光线完成追迹，纯非序列现为 24／64；详见[实际范围与验证](../validation/rechecks/2026-12-01/nsc-common/README.md)。
- 矩形、椭圆、点光源、螺旋灯丝及单光线；固定值、优化变量的保存值、位姿和参数拾取。同列拾取及跨列拾取均重新求值。灯丝沿曲线等弧长发光，方向覆盖整个球面，支持分数及负圈数，并保留参考对象和位姿。
- 正数绝对参考、负数相对参考和包含关系。保留对象备注，并沿用主程序参考坐标链。
- 矩形体、球体、透明圆柱及圆台、标准透镜、偶次非球面透镜、空对象和平面矩形。折射标准透镜允许前后净半径、机械半径独立，保留平面环带与锥形侧壁；超半球及反射／吸收材料仍有导入限制。实体材料使用原文件目录中的材料身份；矩形体保留反射/吸收行为。
- POB 多边形资源的三角面、四边面、缩放、面编号及闭合性检查。支持逐多边形反射、吸收或材料交互，同一面号内的不同交互分别生效。纯非序列折射 POB 支持逐面 `I.transmission` 无损理想膜，保留分光、偏振反射相位及全内反射。几何和逐面膜参数嵌入 STAROPT，删除原始 POB 后仍可重开和追迹。
- 普通及彩色矩形探测器的已有偏振分量，以及非偏振、非相干数据的参数 17 镜像：左右、上下及双向，分别保留总功率或复制各份功率。局部坐标、角度、颜色和数据库重建共用该规则，复制不增加传播光线或能量账本。彩色探测器未使用的参数 11 不解释为 PSF，原始记录仍完整保留。矩形探测器支持单一发射中心波长的标量 Huygens PSF；多波段活动光源、PSF 非零偏振分量，以及偏振／复场／PSF 与镜像的活动组合仍有明确限制。光源随机偏振与固定 Jones 状态分别导入。
- 已实现的波片、显式光谱和真彩色设置见[彩色波片](NSC_COLOR_FRINGES.md)。绘图分辨率保留在原始记录中，求交使用共享 Core 几何。
- 光源支持系统波长、XYZ、xy、u′v′、D65、色温、均匀功率光谱及黑体光谱。色温在完整 CIE 1931 可见观察者上积分黑体颜色，再按指定发射波段拟合非负光谱，与直接采样黑体光谱分别处理。选定源光谱后以其波段发射，覆盖原系统波长编号。流明输入按实际波谱的 CIE 1931 明视觉响应转换为瓦特保存。

透明圆柱/圆台由两个平面及精确侧面组成，原点位于前端面；偶次非球面使用已有的逐面光学组件，保留系数、独立口径和前后材料。POB 中的面号 n 对应 STARMESH 面号 n+1，原始记录保留供应方编号。其他几何、端口及活动属性按文件逐项列出。

## 106 个内置文件的原生追迹支持

2026-11-30 的逐文件检查覆盖 106 个原始设计。其中 64 个为纯非序列设计，20 个可以生成原生模型并执行光线追迹，其余 44 个支持打开和编辑，完整传播仍待补齐。另有 42 个混合模式文件，整机路径验证见[混合模式检查](../validation/rechecks/2026-11-29/nsc-followup/README.md)。

色温与独立机械半径批次时可完整追迹数量为 19，见[当时边界](../validation/rechecks/2026-11-30/nsc-lens-color/README.md)。后续补齐标量 PSF 后，衍射极限成像文件成为第 20 个可执行示例；两个照明文件仍保留未映射对象／全局设置，未删去原设置计为通过。[PSF 功能与验证](../validation/rechecks/2026-11-30/nsc-psf/README.md)

| 分类 | 文件 |
| --- | --- |
| Birefringence | Color Fringes.ZMX |
| Colorimetry | Example 1  Two-color mixing gives white.ZMX |
| Coherence Interference and Diffraction | Interference Example 1- A Simple Interferometer.ZMX、Interference Example 3- Coherence Length Reduces Fringe Visibility.ZMX、Interference Example 4- Diffraction Limited Imaging.ZMX |
| Fibers | Fiber with tilted face.ZMX、Light pipe.ZMX、Polygonal lightpipes.ZMX |
| Miscellaneous | Cones.zmx、Even asphere.zmx、Integrating Sphere.zmx、User aperture sample.zmx |
| Ray splitting | Beam splitter.ZMX、Twyman-Green.ZMX |
| Reflectors | 3 helical lamps with reflectors.ZMX |
| Sources | Array of diodes.ZMX、Diode sample.ZMX、Projector Modeled Using an IES Data File.ZMX、simple LXHL-BD01 LED model.ZMX、sobol sampling.ZMX |

20 个文件的可执行状态属于功能验证。衍射极限成像按原设置完成 1000 条光线、8000 段及 99×99 PSF，见[PSF 记录](../validation/rechecks/2026-11-30/nsc-psf/README.md)。相干长度示例的原设置 10 万条光线、30 万段传播及额外启用相干探测的同数量验证见[相干长度记录](../validation/rechecks/2026-11-30/nsc-coherence/README.md)。分光器原文件关闭表面散射；逐面高斯参数保留，追迹使用原镀膜和偏振设置，见[高斯参数与源光线数修复](../validation/rechecks/2026-11-30/nsc-gaussian/README.md)。三灯丝反射器的原设置 300 万条源光线追迹、三维模型、编辑和工程重开验证见[灯丝记录](../validation/rechecks/2026-11-30/nsc-filament/README.md)。此前两例干涉仪的工作区打开、逐面膜参数及完整源光线数追迹见[干涉仪记录](../validation/rechecks/2026-11-30/nsc-expansion/README.md)。独立逐像素精度验收按各文件记录保留，IES 投影仪和光管的数值边界见[此前报告](../validation/rechecks/2026-11-29/nsc-followup/README.md)。

场景设置中的“表面散射”控制已有表面 BSDF 的执行，关闭时保留模型并按原几何的镜面／折射交互追迹。导入保留原 NSCD 散射开关。逐面理想膜或关闭表面散射的工程使用 STAROPT 37，较早格式继续采用原有默认行为。非序列探测器的资源预算按实际波长数据槽计数，重复波长行继续保留独立发射权重。

灯丝源使用按需 STAROPT 39 保存。其长度和半径随原文件单位转换为 mm，圈数、功率和光线数按原值保留。单位识别和各对象的转换能力分别验证，未实现相应单位转换的对象仍会阻断完整传播。

单光线源保留独立的布局／分析光线数，每条光线携带总功率除以发射数量的功率。编辑器的两个数量字段、撤销、临时数量覆盖及保存重开使用同一数据。单源保存的分析数量可达 1000 万，场景总源光线仍受现有 1000 万上限约束；交互临时覆盖仍最多 100 万。非默认单光线源数量、超过旧单源 100 万上限的数量或高斯散射参数按需保存 STAROPT 41。

光源“偏振与相干”中的相干长度以 mm 保存，0 不引入有限相干长度退相干。非零值使用中心波长平方除以相干长度得到均匀的相位波长带宽；中心波长继续用于材料、折射、衰减、光路和探测器波长归类。随机相位波长随同一条源光线的分裂分支继承，也用于探测器像素中心相位换算。几何／Sobol 与相位采用独立抽样流；同种子和源顺序可重放。为保证波长始终为正，非零相干长度须大于实际发射波段中最大中心波长的一半。零权重及未参与当前发射的光谱数据不增加相干组预算或引发相位带宽校验失败。

纯非序列导入的同一文件光源使用一个明确的共同相干组；不同名义波长继续分开统计。本地新建光源仍默认独立，已保存工程的相干组不自动改写。旧导入工程需要重导原文件或手动指定同组，才能采用新的导入分组。相干长度使用按需 STAROPT 42；携带有限相干长度复场的光线数据库使用 STARRDB 3，旧标量和普通复场仍分别写 1／2。

纯非序列 POB 的内置高斯散射及矩形面的已知 `Gaussian_XY.DLL` 参数可映射为不可变的逐面数据；运行时不加载 DLL。宽度使用投影方向余弦，已知 XY 模型前三项分别为存活功率比例、入射面内宽度和垂直入射面宽度，额外保存槽不解释为其他混合散射分量。实际高斯传播目前支持非偏振、非相干矩形反射面，散射比例 1、散射射线数 1；比例 0 不执行散射。其他参数可在全局表面散射关闭时保留，启用尚不支持的折射、部分散射、分支数或复场组合会明确拒绝。完整混合高斯／Lambertian、任意 DLL、偏振散射和体散射仍未实现。`Mixed Lambertian Gaussian Specular Scattering.ZMX` 的原光源方向为零，仍保留阻断，未擅自推断发射方向。

内置示例附带 29 份配套资源，其中包括从 Zemax IMAFiles 读取的三张原始位图。位图、IES 和其他源数据的可用性与相应发光、散射或衍射模型的实现情况分别记录。

POB 读取同时支持旧资源省略默认交互标记的写法。原始 ZMX 和资源保留字节及文件名大小写；`asset-index.json` 记录资源来源、哈希及引用示例。[本轮验收](../validation/rechecks/2026-11-23/nsc-objects-layout/README.md)保存接入后的检查结果；[首轮](../validation/rechecks/2026-11-23/nsc-import-repair/README.md)和[第二轮](../validation/rechecks/2026-11-23/nsc-import-resources-spectra/README.md)保留各自的历史结果。

## 后续文件的目录约定

设计文件与配套资源放在同一个数据根目录下，资源沿用原来的子目录和文件名。例如：

```text
DataRoot/
  Samples/
    Prisms/
      design.zmx
  Objects/
    Polygon Objects/
      Prism45.pob
    Apertures/
      hexagon.uda
    Sources/
      IESNA/
        Projector.ies
      Source Files/
        source.dat
    Bitmaps/
      image.bmp
  Images/
    image.bmp
```

读取器从设计文件所在目录向上查找，最多检查八层目录。每层先检查同目录文件，再按扩展名查找上述资源子目录；IES 和源光线数据也可放在该层的 `Sources/IESNA`、`Sources/Source Files`。文件名按大小写不敏感匹配，磁盘上的原始名字保持不变。新增文件沿用相同规则，`asset-index.json` 用于来源核对，不参与运行时文件筛选。

内置目录构建后位于 `Examples/NonSequential`，保留相同结构。POB 成功映射后的网格嵌入 `.staropt`，工程重开从工程内读取几何。

## 维护检查

维护工具支持单文件检查及批量检查：

```text
dotnet run --project tools/OpticalSystemDesign.NscValidation -- source.zmx result.json
dotnet run --project tools/OpticalSystemDesign.NscValidation -- --audit source-directory result.json
```

批量结果保存每个源文件的 SHA-256、对象映射数量和全部诊断。[资源接入检查](../validation/rechecks/2026-11-23/nsc-objects-layout/README.md)记录资源原字节与构建输出、独立目录查找、棱镜实际命中与全反射、移除资源后的保存重开。[直接导入检查](../validation/rechecks/2026-11-23/nsc-direct-import/README.md)记录现行菜单、文件选择、简短失败提示及撤销流程。

## 定义依据

参数与坐标映射依据官方说明：[参考对象和坐标顺序](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Object_Placement.html)、[拾取列编号](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/SOLVETYPE.html)、[标准透镜](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Standard_Lens.html)、[偶次非球面透镜](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Even_Asphere_Lens.html)、[探测器矩形](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Detector_Rectangle_Object.html)。

资源与光谱依据：[POB 定义](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Polygon_Object.html)、[源颜色与光谱](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Sources.html)、[CIE 普朗克定律](https://cie.co.at/eilvterm/17-24-005)、[光度学定义](https://www.cie.co.at/publications/basis-physical-photometry-3rd-edition)。
