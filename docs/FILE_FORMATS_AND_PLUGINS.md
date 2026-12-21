# 文件格式与插件

## 按用途选文件

| 用途 | 文件 | 应核对的内容 |
| --- | --- | --- |
| 继续编辑镜头和场景 | `.staropt` | [容器、负载和快照版本](STAROPT_FILE_FORMAT.md#版本选择)，接收端能否读取所需功能 |
| 传递工程和依赖 | [`.starpack`](PROJECT_ARCHIVES.md) | 先查看收集清单。恢复到新目录后核对外部输入、实验资料和结果引用 |
| 单独保存顺序快照 | `.optic.json` | 逐结构核对孔径、单位和采样设置。快照未包含整个桌面工作区 |
| 导入非序列 ZMX | [设计文件与 Objects 目录](NONSEQUENTIAL_IMPORT.md#后续文件的目录约定) | 保留相对路径、大小写与资源字节。检查源对象表列出的限制 |
| 保存微纳周期结构 | [`.micro.json`](USER_GUIDE.md#微纳光学设计) | 先应用结构属性。重开后检查周期、材料、入射角、求解器、傅里叶阶数或网格和时窗。光栅设计另存 JSON，光谱表可导出 CSV |

2026-12-01 MEMS 微镜及三维透镜阵列接入原生参数、编辑、几何和追迹，按需使用 STAROPT v50，早期文件门槛保留。原始 NSC 文件和资源字节不变，参数化实例不通过改变文件采样来放行。[支持范围](NONSEQUENTIAL_IMPORT.md) · [验证](../validation/rechecks/2026-12-01/nsc-geometry/README.md)

2026-12-01 本地五项评价路径、扩展 ZPL 及真实构建全息光路按需使用 STAROPT v48／快照 schema 15，低版本夹带新数据拒绝，外部原行继续只读。UDOC 按用户选择使用本软件 API 重新编译程序；本机绑定不随工程传递，原厂 API EXE 二进制互换不在本实现范围。[实际范围](MERIT_EXTENSIONS_2026-12-01.md) · [API 与示例](USER_OPERAND_API.md)

2026-12-01 纯非序列光栅、透镜逐面理想膜、角度体散射及停用朗伯参数接入原生工程，按需使用 STAROPT v49。体散射数据库采用带明确事件声明的 STARRDB v5；原始 ZMX 与引用资源字节不改写。[导入范围](NONSEQUENTIAL_IMPORT.md) · [格式契约](STAROPT_FILE_FORMAT.md)

2026-12-01 非序列矩形／彩色探测器参数 17 映射为原生镜像模式，非零值按需使用 STAROPT v47；不改变源文件字节或光线数据库格式。彩色探测器未使用的第 11 参数不再误用为矩形探测器的 PSF 开关。[导入范围](NONSEQUENTIAL_IMPORT.md) · [格式契约](STAROPT_FILE_FORMAT.md)

2026-11-30 纯非序列单色标量 PSF 导入保留原波长号，按实际光程及逐像素中心累加整面波元；相位通道独立于 Jones，原文件关闭偏振时不自动加入偏振 Fresnel 损耗。PSF 参数使用 STAROPT v45，含几何相位的光线数据库使用 STARRDB v4，旧协议仍按需读取和写出。[导入范围](NONSEQUENTIAL_IMPORT.md) · [格式契约](STAROPT_FILE_FORMAT.md)

2026-11-30 纯非序列导入补齐色温的 CIE 颜色积分／发射谱拟合，以及折射标准透镜的独立净半径、机械半径、平面环带与锥形边缘。独立后机械半径按需保存 STAROPT v43，旧值省略时保持原有共同机械半径。仍有未映射设置的原始示例保留实际限制。[功能范围](NONSEQUENTIAL_IMPORT.md) · [格式契约](STAROPT_FILE_FORMAT.md)

2026-11-30 纯非序列源属性导入相干长度并转换为 mm，同一文件的光源具有明确的共同相干组；不同中心波长仍分别统计。新参数使用 STAROPT v42，有限相干长度的复场数据库使用 STARRDB v3；此前 v1／v2 继续读取和按需写出。[功能与范围](NONSEQUENTIAL_IMPORT.md) · [格式契约](STAROPT_FILE_FORMAT.md)

2026-11-30 评价函数分析输入以快照 schema 12／按需 STAROPT v40 保存，光源和参考图直接冻结像素，公差方案保存编号与原设置。删除外部输入后仍可重开评价；文本格式拒绝静默丢失这些输入。新代码的本地可执行列与未经核实的外部原始列分别保留，不能把本地接通当作原文件认证。[本批支持和剩余项](MERIT_ANALYSIS_OPERANDS_2026-11-30.md)

2026-11-30 纯非序列导入保留逐面高斯散射参数和原执行开关，单光线源实际使用保存的布局／分析数量。已知高斯方向模型由共享 Core 计算，不执行外部 DLL；其他活动散射组合仍明确阻断。数据和单源数量扩展按需使用 STAROPT v41，原格式继续按其功能版本读取。[导入范围](NONSEQUENTIAL_IMPORT.md) · [格式契约](STAROPT_FILE_FORMAT.md)

系统多配置行覆盖渐晕、主波长、光阑、视场类型、无焦／远心、变迹、六种孔径类型及两种表面显示控制。全局行目标为 0，显示行绑定实际表面，离散状态采用固定值或拾取。含这些行的工程按需使用 STAROPT v38。任一配置采用近轴工作 F 数（SATP 4，ZMX `FNUM value 1`）时要求 v67，该配置使用快照 schema 17。共轴模型适用范围见[系统行契约](MULTI_CONFIGURATION_SYSTEM_OPERANDS.md)。

顺序 ZMX 导入的 XFIE／YFIE／FLWT／WAVE／WLWT 现进入有序多配置行表，固定值与变量状态使用实际视场／波长模型，桌面编辑、正式优化和原生工程保存共用绑定。WAVE 使用 µm，长度型视场统一为内部 mm；尚未核实的外部求解列继续诊断保留，不自动变成本地拾取。含这些行按需保存 STAROPT v32，见[系统多配置行](MULTI_CONFIGURATION_SYSTEM_OPERANDS.md)和[唯一格式契约](STAROPT_FILE_FORMAT.md)。

顺序 ZMX 多重结构导入保留 GLSS 材料行及其原始顺序，材料值可在各结构列编辑并随 STAROPT 保存。SDIA 为 0 时保留零值和该结构的浮动孔径停用状态；CLAP、SQAP 等显式表面孔径独立参与截光。坐标／倾斜面 PRAM 行显示原一基参数号。格式版本见[原生格式](STAROPT_FILE_FORMAT.md)。

坐标间断现可在镜头属性的“倾斜/偏心”页设计与编辑，包括五个参数、顺序、优化变量及持续的参考面返回。上下插入透明坐标行延续原介质；应用、撤销和原生重开保留依赖。偏心输入按当前镜头显示单位换算，导入源单位与编辑器显示单位分别处理；快照 schema 11／工程载荷 v30 的返回字段及兼容约束以[原生格式](STAROPT_FILE_FORMAT.md)为准。详见[操作方式](SURFACE_PROPERTIES_EDITOR.md#坐标间断的设计与编辑)。

## 单文件工程归档

“文件 → 工程归档”创建和恢复 `.starpack`，收集当前未保存工程、外部输入、实验室资料及选定结果。STARPACK v1 使用 ZIP64、资源清单和 SHA-256 内容去重；恢复到新文件夹后打开其中的 `main.staropt`，并重绑输入路径。日常保存继续使用 `.staropt`。操作、格式和读取预算见[工程归档](PROJECT_ARCHIVES.md)。

非序列“优化与公差”可保存自有完整实验 ZIP（`OpticalSystemDesign.NscExperiment` v1），包含单份 STAROPT 源场景/内嵌网格、完整引用材料/别名、冻结方案与结果及 SHA-256 清单；重放不依赖当前工作区/原 STL 或用户材料目录。256 MiB 总包/展开预算，材料/方案各 4 MiB，严格版本/字段/协议及原子写入。轻量方案 JSON 仍要求原项目。复场 CSV 另含单波长/组/模态/分量/单位和有效掩码，空相位不补零。用户已要求跳过需 Zemax 的原生项，未覆盖商业语义不因此变为支持；详见[当前非序列契约](NONSEQUENTIAL_PHYSICS_DESIGN_IMPORT_2026-11-04.md)。

非序列对象页现有专用“导入 Zemax NSC”检查入口，保存原始 ZMX 字节、全部记录及逐对象/资产诊断；只允许已完整映射的明示基本子集事务应用。完整商业 NSC、ZAR/ZOS、混合端口、DLL/CAD/布尔及逐面属性仍有缺口；不将无损读取清单算成可执行全量导入。普通顺序 ZMX 打开/交换行为保持。详见[支持矩阵](NONSEQUENTIAL_PHYSICS_DESIGN_IMPORT_2026-11-04.md#zemax-nsc-支持矩阵与真实检查)。

渲染后的分析/布局/镀膜/探测器及SFR图片统一保存为无损PNG，包含完整外框；PNG物理密度元数据记录捕获时的打印DPI。“设置 → 格式与字体”的可调整草案独立保存画布宽高、原图比例锁定和DPI，默认1920×1080、锁定比例、150DPI；完整源图居中放入画布，留白位于图框外。报告仍使用原图比例和原纸面图尺寸。图像模拟原始结果允许PNG及真正的24位无压缩BMP，拒绝JPEG等输出扩展名且不替换已有文件。导入JPEG以及实验包保留原始输入文件的行为保持；保存原始像素结果不会套用绘图缩放。

文件入口核对日期为 2026-12-21。本页说明文件入口、导出边界和插件接口。STAROPT 的二进制布局、版本与迁移只在 [格式契约](STAROPT_FILE_FORMAT.md) 维护；操作数逐项参数和历史验证只在 [支持规范](ZEMAX_OPERAND_SUPPORT.md) 维护。

顺序ZMX同步半径、厚度、圆锥、已有形状/Gradient 1系数变量及对应多配置单元格，并支持有限物距、像面曲率、倾斜面切线、双区形状边界/内外相位、坐标偏心/倾斜和模型玻璃Nd/Vd/dPgF。主光线偏心/倾斜求解和坐标参数拾取按依赖动态重算；模型玻璃三参数参与实际色散与优化。原生工程保留各配置参数身份、变量掩码、模型协议、链接及完整动态坐标链。有坐标链或未支持诊断的有损ZMX导出会明确拒绝。其它未映射求解、部分Gradient 1近轴系数及物理膜系商业映射仍有边界，完整清单和95文件保存重开核对见[当前记录](../validation/rechecks/2026-11-21/zemax-variable-import/last-six/README.md)。

ZMX 配置先应用 GLSS/THIC/CRVT/PRAM/EDVA，再求解同列曲率、厚度、玻璃与参数拾取依赖；GLSS 可将镜面切换为空气或玻璃。支持坐标断点主光线 X/Y 偏心求解，坐标间断（含零厚度）逐行保留为透明参考面，下游面编号与原文件一致，入射参考法线作为可选平面元数据随快照保持；它只定义断点报告角度，不改变交点法线。厚度/曲率本地拾取随 STAROPT 保存，参数与材料配置按各配置求值保存。未声明任意跨列拾取及全部外部求解支持；旧导入工程须从原 ZMX 重新导入才取得修正后的配置。范围与MM/CM回归见[光学检测修复](OPTICAL_TESTING_PROPAGATION_REPAIR_2026-11-01.md)。

ZMX `OBSC` 作为圆形/环带遮挡的补集导入，保留单位、半径、`OBDC` 偏心和相关配置参数；STAROPT 与 ZMX 往返保留该物理掩模。它不等同于 CLAP 环孔或 DIAM/MEMA 的外径。实现、MM/CM 往返与固定原生光线验证见[遮挡修复](OBSCURED_REFERENCE_REPAIR_2026-11-01.md)。其他未映射遮挡形状不由此取得支持认证。

圆形/环形通光孔`CLAP`保留`OBDC`偏心，矩形`SQAP`按X/Y半宽建立实际通光域；`APDX/APDY`配置偏心及`APMN/APMX`尺寸随单位转换。偏心圆孔、矩形和浮动半径可经STAROPT及ZMX往返，普通外形半口径不替代显式孔径。旧STAROPT若已丢失原偏心或形状，需要从原ZMX重新导入；其他未映射形状不外推支持。见[通光孔径修复与实证](CLEAR_APERTURE_REPAIR_2026-11-03.md)。

CODE V / OSLO 顺序文本导入保留有限厚度的正负号，不再将负厚度静默改成零。这项修复仅防止导入阶段改变处方，不代表支持两种格式的全部命令；此前已按零厚度保存的工程需要从原始文件重新导入。验证见[本轮修复记录](PRIORITY_RELIABILITY_REPAIR_2026-10-26.md)。

顺序文本导出的有限数值使用 invariant `G17`，避免极小厚度被十位小数格式化为零；CODE V / OSLO 公共子集保留名称中的 `!`、`#` 和 `//`，不把名称剩余部分作为注释丢弃。有界 UTF-8 文本读取拒绝非法字节序列。分析和镀膜 CSV 对可能被表格软件执行的文本加前导单引号，有限数值（含负数）保持数值内容；CSV 仍按原规则处理引号、逗号和换行。详见[续修说明](FULL_RELIABILITY_REPAIR_2026-10-26.md)。

## 设计报告导出

相机原始数据交换与报告截图分开：`.scene-linear.zip` 保存冻结镜头/源谱、逐节点和逐任务 float64 功率、W/m² 图、文件摘要与共用物理标尺的 Gray16 PNG；完整尺寸、面积和行序由清单定义，打开时检查求和/单位与编码一致性。`.scene-sfr-rois.json` 是对应批次的多 ROI 伴随记录，保留任务、方向、坐标、窗口、逐项曲线/质量和源清单/辐照度摘要；打开时需要原批次并重测原始像元，不重复保存像元。二者不经过显示 Gamma、QE 或 ISP，也不等同于 `.scene-sfr.zip` 单 ROI 实验或按导出画布设置生成的曲线 PNG。操作与预算范围见[场景线性数据](SCENE_SLANTED_EDGE_SFR.md)。

HTML、PDF、Word、Markdown 使用共享的工程报告结构与完整原图。前三者采用统一的钢蓝/浅灰配色、正式 Logo、封面、目录及编号图表；Markdown 保留相同语义结构与 SVG 标志资源，外观由阅读器决定。Zernike 三类系数表均带实际公式与 n/m；Word 使用原生可编辑公式。Word/PDF 的详细采样记录是可选附录，HTML/Markdown 可以展开查看。图像、处方过滤、快照、原子发布与资源上限见[设计报告导出](MARKDOWN_REPORT_EXPORT.md)。

## 无焦参考与 POB 导入补充（2026-10-24）

顺序 ZMX 导入保存 ROPD 参考模式并处理逐结构 AFOC/NCOM；反序坐标断点和 REAA/REAB/REAC 参考面随配置保留。原生快照嵌入已解析的多边形面片及材料，工程重开不依赖外部 POB。缺少资源时继续保留不可计算载荷，不能替换成平面。

可计算 POB 限定为毫米单位、单个标为体积的对象、V/T/R 面片且没有未映射的面膜层/散射覆盖；资源查找限定文件名及有界父目录。四边形展开为三角面，顶点与材料按原值保存。开放壳、多对象、非毫米、未知记录或材料等明确拒绝/阻断。组内偏振、组内场景路径和 ZMX 无损重导出尚未实现；当前不宣称任意网格封闭性、NSC 或优化通用支持。实际验证和剩余差异见[四无焦专项](AFOCAL_REPAIR_2026-10-24.md)。

## 分析 CSV 的输出来源（2026-10-13）

有实际绘图点时保留既有 12 列 CSV：`pane,series,x_quantity,x_unit,x,y_quantity,y_unit,y,value_quantity,value_unit,value,label`，数量和单位来自类型化元数据，数值保持 invariant / round-trip 精度。空绘图子窗不会遮蔽仍存在的顶层曲线。图表与表格并存时仍导出绘图数据，保持旧消费方式；本轮没有增加混合多表 CSV 或完整工程数值交换协议。

没有绘图点时，优先逐列、逐行导出 `AnalysisTableDto`；若含非空行分组，追加 `row_group` 列。无表格时导出指标/值摘要，表头为 `metric,value`。逗号、引号、换行、空格和已格式化单元格文本保留，不从显示字符串推断量纲或重新计算数值。表格行列数不一致时明确拒绝，无可导出数据时也报错；有明确列定义的零行表格可以只输出表头。桌面继续使用已有大小限制和原子写入，格式化失败不会覆盖旧导出文件。验证状态与源/证据哈希见[当前状态](CURRENT_STATUS.md)及[本轮账本](validation/RELIABILITY_FIXES_2026-10-13.json)。

## 原生 STAROPT 工程

桌面“保存”只写 `.staropt`；当前 `.optic.json` 数据快照和商业顺序文本用于导入或显式交换，不覆盖源文件。STAROPT 完整保留顺序配置、多配置行/变量/拾取及非序列场景和网格资产；容器、负载、快照版本、校验和临时构建顺序见 [唯一格式契约](STAROPT_FILE_FORMAT.md#工程负载)。

旧经验膜层与损耗模型保留兼容含义，不自动变为真实膜系或 BSDF。物理相干膜层使用单独的 `coherent_multilayer` 组件，见 [组件契约](STAROPT_FILE_FORMAT.md#物理相干镀膜组件)。

`.starrdb` 保存可重新生成的非序列追迹结果，不嵌入工程。完整分析与有界 3D 布局各自使用结果会话；格式、生命周期和过期校验见 [数据库契约](NONSEQUENTIAL_PHASE2_STRAY_LIGHT.md#分支输出和-starrdb)。

当前[全入射角对数重建与绝对XYZ校准](XYZ_LOG_RECONSTRUCTION_2026-11-01.md)：已知Cornell光谱配置可显式选`CornellAstmSpectralLog/1`、尺度和原波段/入射节点；全部八入射角在550 nm的40个切片通过能量与链路核对，协议10/v18。默认仍为原线性协议9/v17，不宣称通用ASTM兼容。绝对XYZ正值模型使用协议11/v19，需显式导入来源/条件/模型摘要绑定的校准文件；Mystic/Cayman新增通过原开发留出门槛，Blue Acrylic仍拒绝。旧1–9不升级，实测背面和全31波段未认证。

非序列 BSDF/BTDF 支持自有 CSV v1/v2、Speos v8/v11 TEXT、已核验 archive-3 的 .brdf v8 与 .anisotropicbsdf v7/v9/v11 二进制，以及显式声明的 Zemax Monochrome 或校准 XYZ .BSDF。新v11 White使用共享单元参考功率的MeasuredBsdfGrid/6、STAROPT v14；无White的θ线性模型仍为协议5/v13，旧协议4及原非负XYZ继续写v12，其他旧模型保持原版本。商业文件需显式入射侧，固定轴使用对象局部坐标。XYZ另选辐射度校准JSON：原非负系数模型保持协议4/v12，有域约束的有符号映射仍为协议7/v15；显式条件的非负经验颜色模型使用协议8/v16，将绝对XYZ角节点映射后积分得到TIS，拒绝越域或非被动功率。正值JSON上限4 MiB、旧线性JSON仍为64 KiB；节点及条件进入STARRDB、相机、工程冻结摘要，旧1–7不升级。两份已知CIE1931/D65条件实测光谱派生XYZ的550 nm校准通过原留出门槛并可导出，其他三份仍拒绝，见[当前XYZ条件、校准和边界](XYZ_KNOWN_CONDITIONS_2026-11-01.md)。Core/API拟合保留实测来源，失败或条件未知不能导出带拟合证据的正式校准，桌面没有拟合向导。23组White实际追迹功率与正常入射方向矩通过；603点方向逐值仍只覆盖White关闭，White开启完整二维对标、固定轴/BTDF商业认证和历史发布XYZ观察者仍开放。见[原生比较范围](WHITE_SPECULAR_RUNTIME_2026-10-31.md)及[v11格式范围](SPEOS_V11_XYZ_2026-10-31.md)；未知二进制、活动v8/v9、Retroreflection、其他ASTM配置与Radiance XML产品导入仍未实现。

按用户决定不提供旧名称兼容。原生 JSON 路由只接受大小写不敏感的 `.optic.json`；普通 `.json`、旧品牌后缀和退役外部格式均在工程读取/写入前拒绝，不通过内容嗅探绕过后缀边界。底层 `OpticJsonStore` 仍校验当前原生快照结构，它不是通用外部字典读取器。

## 初始结构共享界面和过渡实验文件

自主拓扑数据的可空 `cementedInterfaces` v1 扩展显式列出相邻元件和唯一共享面 ID；两侧面型、顶点、净/机械口径必须一致，实际编译为一个玻璃—玻璃界面。空值不写入，保持原单片记录的序列化和内容指纹。当前自主调度仍拒绝胶合组，需要后续版本接入。

`SpcTransitionFiles` 使用独立 `InitialStructureSpcTransitionV1` 身份、冻结父绑定与 SHA-256 包装，有界原子保存零厚度实验状态。该 API 文件不属于普通 `.optic.json`、拓扑计划或自主检查点，不增加产品文件关联，也不提供搜索断点恢复；实体化后须重新走原普通物理/制造验收。范围见[M3.1 说明](INITIAL_STRUCTURE_M3_1_2026-10-30.md)。

## 初始结构镜头库与检索准备记录

`.lens-library.json` 使用 `InitialStructureLensLibraryV1` v1 和 SHA-256 包装，有界读取/原子保存。条目保存明确的来源种类、标题、位置/任务身份、使用依据、源文件哈希、拓扑/结构限制、源编译快照指纹、实际描述符，以及分开的已知取得费用和描述符索引费用。来源为空、条目身份重复、数据不合法或包装哈希不一致均拒绝；未知的原设计费用保持未知。载入库不计算描述符或追迹，显式收录才建索引。

准备配置/结果增加可空 `Retrieval` v1，空值省略，旧计划、记录与内容指纹保持。启用时计划嵌入完整冻结库，准备报告保存库身份、来源、筛选和拒绝、尺寸/固定逐面口径变换、原输入复用、完整原规格验收和实际费用。文件不是可恢复准备检查点，也不新增普通 `.optic.json` 的读取路由。入口与原验收边界见[M3.2](INITIAL_STRUCTURE_M3_2_2026-10-30.md)。

## 镀膜实验文件

双面实验显式使用schema2：新增`Duplex` v1（`Optimize=Front/Back/Both`、`Evaluate=Front/Back/WholePlate`、`Symmetric`）和`BackLayers`，两面均按各自外侧→基板保存。两面优化必须评价整片；对称模式由`Layers`派生背面，`BackLayers`必须为空。`Duplex`、背面处方、有限基板厚度和出射介质都进入schema2完整输入指纹，旧结果或公差不能跨对象复用。schema1保留旧指纹、原单面协议及显示设置语义，不自动升级；未知版本和不一致模式明确拒绝，旧读取器拒绝schema2，防止背面静默丢失。

物理厚度仍是唯一保存的层数值。OT/QW/FW由参考波长的真实n换算，历史与界面多选不进入文件。双面候选增加`BackLayers`，`Run.Duplex`记录优化对象、初始两面、独立变量数与实际指导光谱点数，设计路径身份为`duplex-target-constraints/1`。正式导出保留正面`layers.csv`并增加`back-layers.csv`、`evaluation.json`；双面公差的`BackThicknessNm`与CSV背面列保存实际误差，不把设计对称当成误差相关。详见[双面与编辑契约](COATING_EDITOR_DUPLEX_2026-11-02.md)。

参考单位元数据新增可选`ReferenceWavelengthNm`，缺项以目标中心初始化，null不写出；该字段不进入物理指纹，不隐式缩放d。双面数据合同`Duplex.Version=1`保持，新增可选`OptimizationVersion=2`选择`duplex-analytic-restoration-quality/2`，缺项维持原双面v1。新路径成本存`Run.Duplex.Analytic`，普通功率点、灵敏度点和密集复验分别计数，不混称等价调用。

膜层编辑器按TFStudio截图从基底侧显示和编号；该视图不改变文件、CSV、富剪贴板及Core的外侧→基板数组顺序。逐行操作与保存通过视图映射，单纯打开/关闭、浮窗或显示重排不能倒转处方。见[显示与物理顺序](COATING_EDITOR_LAYOUT_2026-11-03.md#保留的产品语义)。

膜层剪贴板富数据`OpticalSystemDesign.CoatingLayers.v1`含完整材料/物理厚度/变量/源参考波长，接收方按完整材料身份合并且保留自己的λ₀，另有物理nm的TSV退路。恢复目录独立于实验，版本1草稿含会话GUID、时间、原始编辑JSON及SHA-256，以独占锁及有界原子文件保护；不写入原实验或储存结果。公式边界、数据上限和损坏恢复规则见[工程操作契约](COATING_WORKFLOW_ANALYTIC_2026-11-02.md)。

镀膜界面布局另外保存为用户设置目录中的 `coating-workspace-layout.json`，格式版本1包含 `Version`、`Tree`、`ActiveDockables` 和 `ActivePage`。`Tree`为不含控件/实验数据的Dock结构JSON，保存标签次序、分栏比例和浮窗几何；活动引用单独保存，恢复时重新绑定当前四类面板。该文件不进入 `.coating.json`，不存膜层、光谱或优化结果，不改变实验指纹。使用原子有界读写，拒绝未知版本、面板、节点及重复/无效引用，失败保留当前布局；窗口坐标按可用屏幕与缩放率修正。使用约定见[镀膜停靠计划](COATING_DOCKING_PLAN_2026-11-02.md)。

2026-11-02：schema 1 增加可空 `StackGeometry` v1，保存 `ExitMediumId`、`SubstrateThicknessMm`、`IncludeBackSurface` 和 `Version`。缺失时保持旧前表面显示；新字段本身不进入原前表面设计结果指纹，材料快照和前面处方仍沿用原规则。完整基板的评估光谱使用共享 Core `incoherent-substrate-scattering/1`，T 为进入出射介质的功率、A 包含有限膜层及基板吸收；`system_` 数值列标明当前完整系统显示。此设置不把旧正式验收改为整个基板，也不添加背面膜层编辑或相干厚基板条纹。保存重开、导出与支持范围见[模块说明](../labs/CoatingDesign/README.md)和[验证](../validation/rechecks/2026-11-02/coating-workspace/README.md)。

schema 1 新增可选 `ReferenceExample` 来源记录（原示例ID/提交、名称/注记、1 mm基板厚度、出射介质与单面评价模式），材料可选 `HoldTabulatedEndpoints` / `DisplayColor`；缺省字段不写入，保留旧输入指纹。显式 `catalog_glass` formula `tabulated nk pchip-clamped/1` 和 `formula 2 pchip-k-clamped/1` 随原始系数/n/k保存，重开按同一规则复算。端点规则不改变测量有效域；解析n仍在其声明域内。不支持这些新formula的旧运行时不能作为兼容重算环境。该映射仅用于[五套内置参考处方](COATING_REFERENCE_EXAMPLES_2026-11-01.md)，不表示可任意导入完整TFStudio项目。

协议 4 的 `GeneralWork.QualityProtocol` 当前记录 `worst-reflectance/8`：DLS严重未可行起点的预处理在强收缩时延续，最多占主额度一半，其余进入共享不等式质量步；近可行、已可行及其他优化器保持原切换/质量方向。新增`ReflectancePreconditionerIterations`与`QualityIterations`均为主优化迭代的子集，局部反射率优化二者合计为实际主迭代，不额外增加N。`QualityRestarts`只记录实际重启；历史版本保持原身份。`QualityPasses`为原约束阶段的子集。`Run.QualityStartLayers`保存质量起点。窄带可选`PassbandProtocol="measured-passband-constraints/1"`、`BandMetricEvaluations`、`BandSensitivityBatches`记录带指标批次及其中的膜厚导数批次，后者不能与前者相加。

`GeneralWork.SearchSamplingProtocol="search-peak-reference/2"`及`SearchPeakReferenceBatches`记录与正式采样解耦的搜索峰值种子批次（含恢复起点、目标交接及LS）；查询计入指导工作量，该批次不提供验收判定。

显式`SearchMatchedFeedback`研究API可写可空`Run.StructureFeedbackWindows`及末轮`StructureFeedback`，身份为`matched-structure-feedback/1`。每轮保存真实父处方/原型、转移处方/原型、匹配根及其工作记录、短程起止处方、完整试探起止处方/原型、正式保留基线指标/各OD和接受标记；探索点可被下一轮使用，未接受不冒称正式改进。每轮最多256个指导候选、min(4,Starts)个ceil(sqrt(N))主额度短程、一个N主额度完整试探，最多两轮；这些工作在旧Search之外，匹配、内部恢复/质量与密集复验仍单列，异质计数不相加冒充完整查询。普通Search/Generate不启用额外反馈，旧记录保持空，不补造身份；schema 1及输入指纹不变。实测材料快照及原门槛随实验保存，见[验证与默认启用边界](COATING_RESAMPLED_FEEDBACK_2026-11-01.md)。

新增可选`GeneralWork.ReflectanceMetricIterations`记录DLS未达标结果的额外光谱灵敏度度量续算，每窗口最多ceil(sqrt(Q))步、累计最多Q步，Q为主质量阶段额度；它在主调用≤N之外单列。跨窗口保留阻尼/网格，只有正式最差损失收益超过原R收敛分辨率1e-5才授予下一窗口。1e-5不作为放宽的验收门槛。`Run.ReflectanceMetricStartLayers` / `ReflectanceMetricResultLayers` / `ReflectanceMetricAccepted`保存正式起点、试探和密集判定；已通过结果跳过。`Run.TargetRepairWindows`保存每次续算的旧/新额度、目标、最好分数、冻结超限和`CertifiedProgress`/`ContractingRecovery`原因；`TargetRefinementIterationLimit`为恢复、LS和余量质量阶段共享额度。

2026-11-01 窄带正式采样`Result.SamplingProtocol="extrema-anchored-band-domain/2"`在原`anchored-band-domain/1`窗口端点、闭区间及半高边缘采样上，用共享Core细化已观测的通带和截止局部透射极大值，并要求相邻两级Checks判定稳定。每级最多64个候选，超限或不足以括区时不确认收敛。可空`Result.ExtremaRefinementEvaluations`记录本次Evaluate各级极值额外查询，`ExtremaRefinementComplete`记录最终级完成状态，不代表全局光谱证明或完整优化成本。原Checks/Converged数值阈值、Core带指标版本、schema 1和输入指纹保持；指导采样`search-peak-reference/2`独立不变。历史缓存不补造字段或通过状态，对比旧膜系须在同一最终采样下冷复算并保留原记录，见[采样修正与反馈对照](COATING_TOPOLOGY_FEEDBACK_2026-11-01.md)。

`Run.ReflectanceMetricWindows`保存每个窗口的迭代偏移、额度、起点/候选膜厚、正式最差损失、收敛/接受状态及起止阻尼；`ReflectanceMetricIterationLimit`为累计Q额度，`ReflectanceMetricStopReason`区分原采样分辨率下的小收益、无正式改善、达标或限次。`ReflectanceMetricAccepted`为是否至少保留一个窗口，接受后`ReflectanceMetricResultLayers`指最终保留结果；拒绝试探仍保存在窗口记录。

`GeneralWork.PassbandQualityProtocol="passband-margin-quality/2"`、`PassbandQualityIterations`和`PassbandQualityAcceptedCandidates`记录实际通带余量工作。它与恢复及LS合计≤N；原质量、旧方向、修正方向及联合抛光窗口各≤ceil(sqrt(N))，合计≤4ceil(sqrt(N))，不另增共享N。`Run.PassbandQualityStartLayers`、`PassbandQualityIterationLimit`、`PassbandQualityStopReason`及`PassbandQualityTrials`保存正式起点、额度、停止原因和试探。每个试探含实际膜厚、正式指标、截止OD、收敛及接受状态；`Bounds.MinimumPeakTransmittance`、`MaximumWidthErrorNm`、`MinimumOpticalDensities`与`ViolationCeilings`分别为前一保留点的实际峰值下界、距目标宽度最大误差、依声明次序的各截止OD下界及原目标超限上界。该阶段允许达标后改善余量；每个保留点必须同时遵守这些实际边界和原门槛。旧记录不补造字段，schema仍为1，结果字段不改变输入指纹。

逐项目标保护当前记录`GeneralWork.TargetProtectionProtocol="target-violation-envelope/3"`、`TargetProtectionPasses`、`ProtectedTrialRejections`、`DenseProtectionRejections`；保护阶段是原约束阶段的子集，拒绝次数不等于光学评价次数。版本3的 DLS 未完成幅度目标采用原尺度主方向及独立计数的密集逐项校正。`TargetDirectionRestarts`仍只记录实际发生的版本2方向恢复，局部0或1次，顶层可累计。`Run.TargetViolationCeilings`保存峰值T、宽度、峰位、依序各截止OD的起点归一化超限界；`TargetEnvelopeSampling`区分`dense-start`和短筛选`guidance-start`。`TargetProtectionPhase`增加`pareto-target-correction`，保留原阶段值。`DenseValidations`包括实际指导复验/反馈及最终候选保护调用，`DenseProtectionRejections`保留各层累计值，不被末次0/1覆盖。

新增可选`GeneralWork.NonlinearConstraintCorrectionProtocol="trial-constraint-correction/1"`与`NonlinearConstraintCorrections`记录共享Core实际修正迭代，不与主/窗口迭代相加。`PassbandCorrectionIterations`为`PassbandQualityIterations`的子集，含修正方向与最终抛光、合计≤2ceil(sqrt(N))；`Run.PassbandCorrectionStartLayers`、`PassbandCorrectionIterationLimit`、`PassbandCorrectionStopReason`记录最后修正窗口。未选分支的试探保存在方向记录中。`PassbandCorrectionAttempts`含累计步骤、阻尼尝试、回溯比例、最大指导超界、指导目标及是否采用修正；非有限指导值写null，不能用于达标判断。正式保留试探仍在`PassbandQualityTrials`中，原实际Bounds逐点保持，schema与输入指纹定义不变。`Run.PassbandDirectionTrials`保存同起点两方向的膜厚、指标、各OD、收敛/通过、额度、实际迭代/评估、选择标记及各自Trials/CorrectionAttempts；`PassbandDirectionSelectionBounds`为旧方向结果的实际余量及原超限。修正方向只有逐项支配该基线才选用，最终抛光继续保护所选点。`PassbandQualityTrials`保留所选路径，工作计数包含两方向（包括未选用者），不能将分支试探拼成一条物理迭代链。新增高反修正工作仍在原额外Q窗口中计数；它不引入新的Q额度。

新增可选 `InequalityStepProtocol="active-set-inequality-step/1"`、`InequalitySubproblems`、`InequalityActiveSetIterations`、`InequalitySubproblemLimits`记录共享数值步及未收敛限次，数值步成功不等于物理验收通过。设N=`MaximumIterations`，`TargetComparisonRuns` / `TargetComparisonIterations`单列额外方向比较：局部最多一次、最多N次。`TargetRepairProtocol="pareto-target-correction/3"`的恢复含续算、后续硬约束LS及余量质量阶段共享额外N次；`TargetRepairContinuationIterations`是`TargetRepairIterations`的子集，不能重复相加。`TargetRepairAcceptedCandidates`计恢复保留点，`TangentTrialEvaluations`计切空间试探。随后`TargetParetoPolishIterations`另计硬约束LS，最多`ceil(sqrt(N))`次且使用恢复剩余额度，`TargetParetoAcceptedCandidates`计其保留点。这些工作**在主调用≤N之外**，顶层搜索可累计多个局部。`Run.Evaluations`含各附加阶段的向量评价；光谱/灵敏度计指导查询，密集验收另计调用，不能混为所有单波长求解总数。

`Run.TargetDirectionTrials`保存两种方向各自的膜厚、正式指标、分数、通过状态、真实迭代/评价和停止原因，`TargetRepairBaselineDirection`记录选择。`TargetRepairStartLayers`及`TargetRepairViolationCeilings`保存主基线，`TargetRepairGoalIndex`为最初校正项。新增`TargetRepairContinuationStartLayers` / `TargetRepairContinuationCeilings`保存授予续算窗口时的最好正式结果及其上界。`TargetRepairStopReason`与`TargetParetoStopReason`区分实际限次、无保留下降及完成状态；不代表全局驻点证明。

`TargetRepairTrials`继续保存实际膜厚、正式指标、超限、采样收敛、是否保留及`GoalIndex`；新增`Stage`为`target-restoration`或`monotone-pareto`，`ViolationCeilings`为该步正式保留上界，`RestorationViolation`为当前目标缺口与上界超限的最大值。候选可用原快照交回同一Core复算，并非内部轨迹全量日志。历史字段与旧文件缺字段保持空/零，结果字段不进入输入指纹，schema仍为1。详见[当前余量优化与续算](COATING_MARGIN_REFINEMENT_2026-10-31.md)、[前次权衡修复](COATING_TRADEOFF_REPAIR_2026-10-31.md)与[目标方向阶段](COATING_TARGET_BALANCING_2026-10-31.md)。

2026-10-30 光谱测量身份：新计算的 `Result.SpectrumMetricsVersion` 为 `log-scaled-half-maximum/2`，从原始 log(T) 量取相对半高宽，绝对 T 不归一化。旧结果缺此可空字段时不补造历史身份，输入指纹不变。全反射无通带时边缘/FWHM 为 null；有限 log(T) 的绝对数值下溢与全反射分开，见[边界修复](COATING_SPECTRUM_EDGE_REVIEW_2026-10-30.md)。

2026-10-30 兼容扩展：schema 1 可保存 `Settings.DesignProtocolVersion`（空旧协议、2、窄带专用3、通用试验4）、旧试验 `Target.Structure.PrototypeFamilyVersion`，以及运行记录的 `DesignProtocol`、`Screening`、`TemplateEvaluations`、`NarrowBandCompetition`、`GeneralWork`。协议 4 的身份为 `general-constraint-coating/4`，工作量分别记录指导光谱点、灵敏度点、解析导数批次、约束/加密次数与完整复验次数，不将这些异质工作相加冒充等价计算量。匹配试验可选 `InitialMatchingLayers` 保存各相位起点，`Before` 仍指裸滤光片。短程记录/候选的 `OriginPrototype` 保存连续优化前的镜段/腔阶及材料顺序；不能当作优化后处方。结果的 `MaterialSuitability` 保存可复算的材料诊断和能量。新增可空字段省略，旧输入指纹不变；打开/编辑保留版本并按材料快照重算，不自动升级旧模式。新建窄带默认仍为协议3，协议4须显式选择，见[通用修正](COATING_GENERAL_FIXES_2026-10-30.md)。

2026-10-31 生成认证记录：协议4窄带Generate可保存`Run.SeedRankingProtocol="dense-feasibility-allocation/1"`及`SearchSeedValidations`。每项含`Layers`、`Metrics`、各`OpticalDensities`、`SamplingConverged`、`Passed`、`Violations`，可空`Prototype`、`InitialLayers`、`RefinementRun`保存实际起源及子调用。分别保存原层和最终层；Passed仍由原正式采样与Checks决定。最多12项认证、最多min(Starts,12)项新增精化，每项主迭代≤min(N,ceil(sqrt(N)))；额外约束/恢复工作按既有子运行字段另计。父评价/主迭代汇总子运行，异质光谱工作分开。完整Search不写这两个新字段，旧字段为空不补造；schema及输入指纹保持。见[当前生成流程](COATING_GENERATION_CERTIFICATION_2026-10-31.md)。

内置镀膜模块使用 `.coating.json` schema 1，实验编辑状态与镜头 `.staropt` 分开；文件隔离不是独立产品或进程。保存膜系、完整材料公式/n/k 表和来源/有效范围、目标、采样/约束、候选、运行算法与版本、停止原因、评价次数、求解器版本、输入 SHA-256、光谱和逐项指标；公差结果还记录种子与输入哈希。正式 `BoundedFile` 提供有界读取和原子替换；格式/输入非法或结果哈希不匹配明确拒绝。重开有结果的实验后以冻结快照重新计算。此格式不承诺兼容 TFStudio 文件，也不进入当前镜头。

导出目录含 `layers.csv`、`spectrum.csv`、`metrics.csv`、`run.json`、`material-suitability.json`、`experiment.coating.json`。CSV 使用 nm、原始 R/T/A 比例以及 ln(T)/OD，保留 G17 数值，不使用界面舍入值或 OD 显示饱和值；每个文件原子写入，整个导出目录不是多文件事务。参见[镀膜实验室说明](../labs/CoatingDesign/README.md)。

## 公差文件

公差定义使用 `*.startol.json`，保存版本、操作数顺序和启用状态、类型、表面、上下偏差、分布、注释、评价准则、Monte Carlo 数量/种子、补偿迭代和良率阈值。公差编辑器独立跟踪未保存状态；新建、打开、镜头库载入和退出都会与原生工程一起进入统一保存确认。写入使用同目录临时文件和原子替换。

加载时验证表面范围、有限且有序的偏差、重复操作数以及至少一个有效非补偿操作数。文件版本、指定频率 MTF 准则和旧版本迁移见 [公差保存契约](TOLERANCING.md)。该格式不宣称兼容 Zemax 专有 `.TOL`。

## CAD 交换

“文件 > 导出 CAD”输出 AP203 `CONFIG_CONTROL_DESIGN` 的 `.step` / `.stp` 毫米模型：

- 顶层是镜头装配体，每个连续光学材料区间是独立命名的平面三角 `MANIFOLD_SOLID_BREP` 镜片零件；三角面共享边拓扑，胶合组按材料分件。
- 网格直接采样每个表面的真实 `Geometry.Sag(x,y)`，再通过该表面的 `CoordinateSystem` 转换到全局 XYZ；不复用查看器的轴对称旋转网格。
- 未支持的几何类型不会按平面解释。STAROPT和原生 JSON 将其数字、文本及递归子组件保存为不可计算的 opaque payload；追迹、分析、优化、公差、布局和导出前统一报告面号、原始类型及阻断原因。
- opaque 几何只允许保存到能完整保留该 payload 的原生格式。STEP、ZMX、CODE V SEQ、OSLO LEN及制造图纸等有损导出默认拒绝，不提供静默降级开关。
- 镜片实体外径使用前后面的 `MechanicalSemiDiameter`，光学曲面采样覆盖净半径加 `ChipZone`；机械半径不得小于该覆盖范围。物理孔径只表示通光范围，不被误切成材料孔洞；曲面边缘外的机械延伸形成平坦环带并连接侧壁，不扩大有效通光口径。
- `SurfaceSamples` 和 `AngularSamples` 是最低种子密度，默认继续细分到最大弦高误差不超过 `0.005 mm`；单片默认上限为 `500,000` 个三角形，超限会失败而不是静默降精度。
- 写出前检查非有限 Sag、占位自由曲面、退化面、非流形边、法向、正体积和三角网格自相交。错误包含镜片或表面编号；没有基底实体定义的反射面跳过并返回警告。
- 文件先写入目标目录中的临时文件，再原子替换目标；取消或失败不会破坏已有 STEP。

CI 在固定 `ubuntu-22.04` 生成 Cooke、非球面、偏心双锥面和胶合 Tessar STEP 样例，并把 fixture 作为 artifact 上传。FreeCAD/OpenCascade 导入验证在独立 job 中运行，固定使用 Ubuntu Jammy 的 `FreeCAD 0.19.2+dfsg1-3ubuntu1` 包，检查可导入性、唯一实体数量、形状有效性和正体积，并始终上传安装、版本和验证日志。验证环境安装失败只表示第三方验证环境不可用；商业 CAD 仍需按发布清单抽检。

SolidWorks 启用 3D Interconnect 并保留组件链接时，FeatureManager 会在 SolidWorks 文档根节点下显示一个带链接箭头的 STEP 根组件，再列出镜片零件；外层是宿主文档包装，不是文件中重复的装配体。若需要原生 SolidWorks 层级，可在“工具 > 选项 > 系统选项 > 导入 > 常规”中关闭 3D Interconnect 后重新导入，或对已导入根组件执行“断开链接”。

该路径仍是分面交换，不保留解析球面/非球面、NURBS、光学材料、镀膜、公差、机械倒角或镜筒约束。`.staropt` 仍是无损光学工程格式；进入机械设计或制造前必须在目标 CAD 中复核。

## 商业顺序格式

CODE V SEQ 与 OSLO LEN 导出共用能力/偏振校验、处方读取、逐面输出与数值格式化，分别保留各自命令词、标题、空白、系统换行、最多 10 位小数的格式以及光阑/反射标记。公共写出器不扩大受支持的格式子集；不支持的数据继续明确拒绝，见[公共实现重构](DUPLICATE_CODE_REFACTOR_2026-10-26.md)。

2026-10-05 保存边界修复：多个配置必须通过 STAROPT 完整保存。应用 SaveAsync/SaveDocumentAsync 在写入 ZMX、SEQ、LEN、旧原生 JSON 等单镜头格式前拒绝操作，原文件、路径和脏状态不变。活动镜头导出不能等同于整工程保存。保存期间继续编辑时，“保存并继续”仍阻止关闭/切换，直到当前修订已保存。见[修复与回归](AUDIT_RELIABILITY_FIXES_2026-10-05.md)。

ZMX 切趾设置现已读取 `GFAC <因子> <类型>`，支持均匀（0）、高斯（1）和余弦立方（2），并在 STAROPT 保存、重开和 ZMX 导出中保留原始类型及因子。系统属性用带“Zemax”后缀的选项显示这些设置，参数标为“因子”；原有高斯模型仍使用 σ。高斯光线强度为 `exp(-2Gρ²)`，G=0 为均匀强度；余弦立方按当前入瞳半径和物面到入瞳的距离计算，因子仅保留、不参与计算。验证范围和依据见 [ZMX 切趾与布局修复记录](ZEMAX_APODIZATION_LAYOUT_FIX.md)。

支持的扩展名：

- Zemax `.zmx`；
- Zemax 玻璃目录 `.agf`，在构建或离线工具中转换为 Workbench 存储；
- CODE V `.seq`；
- OSLO `.len`；
- 通用顺序 `.lens`、`.dat`、`.txt`。

坐标断点上的光阑会保留为独立参考面，晶体/连续介质经过参考面时延续实际体坐标与晶轴；该身份支持 STAROPT 保存、克隆和往返。零半径 `OBSC 0 0` 不遮挡中心点。基础环曲面的旋转半径按原生 `PARM 1` 读写并换算单位，`PARM 2` 起的七项非球面系数和圆锥基底按原参数读取，未映射的活动 Zernike 项仍明确拒绝；零项数下的默认归一化半径不会被误当作活动几何。旧工程若已经丢失光阑、参考身份或半径，应从原 ZMX 重导入，不按镜头名称补值。范围与原生控制见[介质/光阑修复](MEDIUM_REFERENCE_REPAIR_2026-11-03.md)。

ZMX 导入边界包括编码检测、顺序模式验证、`UNIT` 长度单位缩放、系统孔径、角度/物高/近轴像高/实像高视场、像方无焦标志、渐晕、波长、`GCAT`/`GLAS`、标准面、偶次/奇次非球面、基础环曲面、坐标断点、反射镜材料连续性、光阑、净半直径 `DIAM`、机械半直径 `MEMA` 和 `APMN`/`APMX`。布局光线按系统入瞳的归一化坐标发射；用户固定 `DIAM` 的有光焦度表面或光阑面建立同半径的圆形口径；光焦度结合几何曲率与材料变化/反射判断，同介质曲面虚拟参考面不因此建立隐含孔径（显式孔径仍生效），固定的平面光阑仍截光，`APMN` 继续建立中心遮拦。自动 `DIAM` 是包络真实光线的估算值，包括自动光阑半口径，不额外变成截光孔径。Tessar RA256 的原生逐光线捕获验证了自动光阑估值不能充当硬边界，见[复验报告](ZEMAX_RA256_SINGLE_RAY_REPAIR_2026-10-07.md)。`MEMA` 作为独立表面属性保留，只控制镜片实体外边界，绝不扩大入瞳或光线通光范围，也不从相邻 `DIAM` 推算；原生工程保存/重开、处方表、布局机械边界、制造数据、CAD 网格和 ZMX 再导出使用该值。源文件没有 `MEMA` 时才回退为该面的净半直径加本地延伸区（当前 ZMX 延伸区映射未实现，导入默认为 0）。长度单位会统一转换为 Workbench 内部毫米；非球面系数按当前几何公式的幂次同步缩放，多配置 `CRVT`、`THIC`、`APMX`、`APMN` 和 `PRAM` 也应用同一转换。

当前 ZMX 顺序导入器明确拒绝 Zemax 非序列文件、未支持的坐标断点顺序、经纬仪视场以及不可表示的环曲面项。有符号厚度按源值保留，不再把负厚度笼统视为非法。未映射到 Workbench 可计算几何的顺序 `TYPE` 不会让整个导入失败；导入器会把原始 Zemax `TYPE`、曲率、圆锥常数和 `PARM` 数据保存为不可计算的只读 opaque payload，UI 显示为不支持面型，追迹、分析、优化、布局和有损导出前由能力检查明确拦截。顺序 ZMX 导入保留全部结构，并从 `MNUM` 的第二个数读取当前结构（从 1 开始编号）。缺少有效的当前结构编号时打开结构 1。

`GLAS` 的模型玻璃求解（1）使用指定的折射率、阿贝数和相对部分色散。材料拾取（2）使用源面的材料。玻璃替代求解（3）以当前牌号的目录色散参与追迹，替代选材的优化限制记录在导入诊断中。

`GCAT` 和 `GLAS` 先解析打包 Zemax 数据，再解析 独立的 refractiveindex.info 静态材料目录。无厂商同名玻璃按有序 `GCAT` 消歧。未匹配玻璃不会终止导入：保留原名称和其余处方数据，以 `UnresolvedMaterial` 标识，底部状态栏持续提示材料名与表面号；禁止用 GLAS 的 nd/Vd 参数或空气替代。STAROPT 保存/重开保留该状态。几何布局正常显示，但不生成依赖缺失材料的光线或分析结果；补选有效材料后恢复计算。缺失材料时保留文件中的厚度值，不执行依赖光线的 MAZH 厚度求解。`CORNING3` 中的 `C7980` 显式匹配本地目录的 `C79-80`，使用目录色散数据，不是参数近似。验证与示例见 [ZMX 切趾与布局修复记录](ZEMAX_APODIZATION_LAYOUT_FIX.md)。

当前60个AGF目录转换为版本化压缩 `zemax-glass-catalogs.ogdb`，包含5,047条源记录。CDGM/CDGM-H/CDGM-ZEMAX202309/CDGM20113-P已直接替换为官网2026年9月单一CDGM（352种材料）；旧查询键指向当前CDGM，不保留旧版选择入口。辅助目录旧CDGM不参与回退，官网已移除的牌号维持未解析；显式STAROPT材料快照仍保留原存储数值。其他59家AGF记录保持。解析器支持公式1–13、UTF-16、缺失值、旧式短记录和重复名称。用户补充目录转换为用户目录中的 `.ogcat`，成为可复用材料目录。见[官网原件与更新验证](../validation/rechecks/2026-11-04/material-library-details/README.md)。

ZMX 导出写入 `UNIT MM`、系统孔径、视场、像方无焦标志、波长、主波长和有序 `GCAT`。导出只对可无损表达为 Zemax `STANDARD`、`EVENASPH`、`ODDASPHE` 和基础 `TOROIDAL` 的几何写出 `TYPE`；环形物理孔径写为 `APMN`，其它 Workbench 特有或尚未映射到 Zemax 的几何/孔径会明确失败，不再静默降级为 `TYPE STANDARD`。像方无焦按 Zemax 风格作为像空间角度坐标处理：点列图、光线扇形、RMS Spot、FFT/MMDFT/Huygens PSF、MTF 和波前/OPD 会在最终像面使用相对主光线的角度坐标（mrad）、角频率（cycles/mrad）和屈光度离焦（D）；波前参考由参考球切换为垂直主光线的平面。CODE V、OSLO 和通用顺序文本只覆盖公共表面字段。完整状态应使用 STAROPT。

ZMX 评价函数保留代码、参数、目标、权重、注释和禁用状态。可读取或往返不等于可求值；未经核实的原生列保持只读，不能补零并自动升级。注册范围、受限执行数量、逐项参数与原生验证缺口统一见 [操作数支持规范](ZEMAX_OPERAND_SUPPORT.md)。

## 文档服务

桌面统一通过：

```csharp
await application.Documents.OpenAsync(path);
await application.Documents.SaveAsync(path);
```

`OpticalDocumentService` 委托规范 `WorkbenchRuntime` 识别 STAROPT、当前 `.optic.json` 快照或商业格式适配器。旧连接器、Compatibility 项目及旧名称兼容层已删除，生产调用和行为测试统一使用 `WorkbenchRuntime`。

## 插件模型

程序集与接口已随产品统一命名；旧插件需针对当前 `OpticalSystemDesign.Core` 和下述接口重新编译，不承诺旧程序集的二进制兼容。旧工程格式的兼容导入不受此接口更名影响。

插件实现：

```csharp
public interface IOpticalSystemDesignPlugin
{
    string Name { get; }
    void Register(PluginRegistry registry);
}
```

可注册几何工厂、材料实例和分析工厂。示例：

```csharp
public sealed class ExamplePlugin : IOpticalSystemDesignPlugin
{
    public string Name => "example";

    public void Register(PluginRegistry registry)
    {
        registry.RegisterGeometry("example-plane", () => new PlaneGeometry());
        registry.RegisterMaterial(new ConstantIndexMaterial("EXAMPLE-N", 1.52));
        registry.RegisterAnalysis("example-report", optic =>
            new SpotDiagramAnalysis(optic));
    }
}
```

目录发现使用 `new PluginLoader().LoadFromDirectory("plugins")`，进程内测试可使用 `LoadFromAssembly`。单个插件加载或注册失败只记录到 `PluginRegistry.Warnings`，不得阻止其他插件。当前插件模型是进程内全信任模型：DLL 会被加载到 Workbench 进程中执行，适用于本地受信任扩展，不适合作为运行未知第三方代码的沙箱。注册表对外发布只读集合视图，插件仍只能通过 `RegisterGeometry`、`RegisterMaterial` 和 `RegisterAnalysis` 增加能力。

## 已退役格式

退役外部字典和旧品牌快照均不再导入或导出，没有旧名称筛选器、兼容开关或通用 `.json` 工程分派。把旧字典改名为 `.optic.json` 也不能绕过当前原生快照的结构校验。不得恢复旧品牌后缀支持。

`zemax-zmx` 是 ZMX 的格式标识；不再附带历史参考软件版本。通用 JSON、原生快照、STAROPT、ZMX、SEQ、LEN、通用顺序文本和 .NET 插件基础设施保留。

## 镀膜快照读取的严格性

镀膜 schema 1 只接受可完整重建的材料模型；共享组件读取器用于旧工程的默认值补齐不能进入实验室快照路径。重建后核对规范字段和系数，缺失系数明确报错。文档读写受 64 MiB 共享上限约束；该实验格式未改变 STAROPT 版本或现有兼容 kind。数据字段和资源约束见[计算契约](COATING_DESIGN_LAB.md#资源和材料限制)。

## 镀膜日常设计扩展 · 2026-09-28

schema 1 新增可选 Structure/Search/Tolerancing 设置，缺省时不参与序列化，以保持旧实验指纹和重开兼容。候选可保存局部 RunRecord；公差保存实际膜厚、角度、逐项检查和错误，可额外导出 tolerance.csv 与 tolerance.json。材料交换为显式 wavelength_nm,n,k 或 wavelength_um,n,k 表头的 CSV/TSV，2–10000 行、4 MiB 上限；原有解析材料不会静默改为插值表。数据范围、正态误差和浮点边界说明见[计算契约](COATING_DESIGN_LAB.md)。

## 镀膜输入指纹的跨平台兼容（2026-10-05）

镀膜工程的输入指纹自 2026-10-05 起固定使用 LF，避免随平台换行改变。读取、保存和导出仍验证实际输入，可兼容此前 LF/CRLF 指纹；验证成功后规范化结果与公差指纹。计算重开仍重新计算光谱，修改输入不会因兼容旧换行而获准复用旧结果。见[修复与验证](AUDIT_RELIABILITY_FIXES_2026-10-05.md)。

## 延伸区的导出边界（2026-10-02）

本地 `ChipZone` 已进入 JSON/STAROPT；CAD/STEP 曲面延伸到净半径加延伸区，然后生成机械平环。外部 ZMX/CODE V/OSLO/通用处方的非零延伸区列尚未验证，当前明确拒绝导出，避免静默丢失。TSAG 原始 MFE 行仍禁用保留，本地八槽可执行。见[完整范围](DIRECTIONAL_SAG_OPERAND_2026-10-02.md)。

## NSC 相机实验（2026-10-31）

斜边使用独立 `.sfr-experiment.zip`，保留 `OpticalSystemDesign.MonochromeSlantedEdge` schema 1 容器标识。单色当前算法为 `MonochromeLocalFourierEdge/3`，镜头多波长为 `PolychromeLocalFourierEdge/1`；`UseLensWavelengths` 必须匹配身份。多波长各帧的 `Spectrum` 保存原波长编号、nm、原始/归一化权重、主波长标记，另存 `ReferenceWavelengthNanometers`；读取和写出时逐行与内嵌镜头核对，不能只更换模式标签。六个条目仍包含冻结镜头与浮点结果、JSON SHA-256、线性像元/SFR CSV、显示 PNG 和说明；曲线 CSV 保留完整瞳孔两列。当前记录必须有与曲线一致的对照差值，64 MiB 有界原子写入/校验读取。单色 V3 与多波长当前版可按各自冻结快照复算，单色 V1/V2 保留原身份供查看/另存，禁用跨版本复算。不改变旧相机、STAROPT 或 NSC 版本。[完整斜边契约](MONOCHROME_SLANTED_EDGE_SFR.md)。

相机实验容器仍为 `OpticalSystemDesign.CameraExperiment` schema 1、`.camera-experiment.zip`，NSC 功率输入使用 `CameraLabV9-NscDetector/1`。`Request.NscDetector` 是 `OpticalSystemDesign.CameraNscDetector` schema 1，内嵌分波长带积分 W/像元（固定负局部 Y 起始）、探测器尺寸/世界坐标轴、波长表、场景/会话/数据库身份、追迹设置、源 ID、路径筛选及警告。曝光、QE、噪声、ADC 和 ISP 参数仍各自保存。

空的 `NscDetector` 不进入序列化，V5–V8 旧实验与旧采样报告身份保留。NSC 复算只开发内嵌功率，不依赖原 STARRDB，也不重跑场景或叠加顺序主像。对照 ZIP 另外包含 `nsc-detector.json` 和顶部起始的 `detector-power.csv`。相机容器及展开数据保持 256 MiB 上限，物理采样和像素上限保持；不更改 STAROPT、STARRDB 格式。操作和支持域见[相机说明](CAMERA_IMAGING_LAB.md#非序列分析到-raw--isp)。
