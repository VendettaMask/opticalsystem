# 软件体检故障修复，2026-12-05

源码与正常输出：`D:\Projects\opticalsystem`，起始提交 `6b7203c8959bd33dda85dae29f55ec4858f61ff1`；本批包含未提交修复。全程后台／离屏，没有启动、关闭或重启用户的应用。最终机器结果见 `summary.json`。

## 实际修复

- 倾斜像面原保存的 1280×960 探测器被源图百万像素限制误拒绝。输出、逆畸变及导出改用独立 2,097,152 像素预算；源卷积仍为 1,048,576，谱通道数值槽、工作量、4096 边长与精度门槛不变。实际计算并导出全部 1,228,800 像素。
- PSF 行序测试的外侧参考原本截到归一化视场 1，不能代表扩展源格点。改用双高斯与单透镜目镜的独立扩展物理视场，原 `1e-7` 门槛不变。
- `NSCS 22` 的像素插值与相干功率归一分别导入。插值接入位置功率、Stokes／复场、实际编辑器、撤销重做、数据库重放与保存重开；物理命中和角域命中只计一次。PSF 不执行此插值。内部精确分界归前一格，不加偏移容差。外矩形开／闭边界差异仍保留为未认证范围。
- 机械口径在真实拾取求值后执行净口径约束，不替换成缓存常数。106 份原始字节全部保留，最终纯非序列 **35/64** 可导入、**29** 阻断；42 份混合模式的范围另计。逐件原因见 `remaining-blockers.json`。
- 原格式衍射级次效率已含界面损耗，接通入射功率定义，不再重复乘菲涅耳系数。旧自建通道相对效率定义保留。超单位表不静默归一：额外功率单列 `DeclaredPowerGainWatts`，界面显示 Warning。账本仍按原 `1e-8` 门槛检查 **源 + 明示增益 = 探测 + 吸收 + 逃逸 + 截断**。
- 冻结实际 AGF 材料绑定，避免同名辅助材料替代。AGF IT 的每毫米 Beer 系数插值后换算 k；显式 n/k 与 PCHIP 不变。新物理定义与绑定使用按需 STAROPT v59，低版本夹带拒绝。场景身份使旧结果失效，BSDF 协议保持原义。

## 原件功能验证与原生比较必须分开

新增黑体光栅、多级衍射光栅及照明原件分别保留 10,000,000、1、10,000,000 条原分析光线；每份原始、编辑后、保存重开后都实际完整追迹。三份合计 60,000,003 条，三维使用实际几何面，编辑后的探测器所有通道及账本重开一致。最终复验记录以 `final-gain-regression.trx` 为准。

`native-*.json` 为独立 OpticStudio 26.1.0 后台会话。彩色探测器通过专用逐像素接口读取瓦特；其源功率可能以流明表示，两者不直接相除。`rawSafeShape` 只描述 Safe API 数组，`shape` 为实际像素尺寸；逐像素与 Safe 数组顺序也独立核对。旧错误读取保留在 `*-invalid-reader.json`，错误形状的中间记录不作参考。

黑体原生追迹在几何错误时提前停止，`referenceEligible=false`，不作完整原件误差验收。多级衍射原件仅有一条扩展源随机采样，位置／波长选择不同，原件栅格差值只能报告，不能当作同光线传播误差。另有只替换源为同一 +Z、1 W、波长 1 的控制；反射 5 级恢复，归一化空间分布在 `1e-10` 内。完整透射绝对功率仍有约 `7.8e-10 W` 差异，未达到试验性的 `1e-10 W` 全功率门槛。相关失败 TRX 保留，不能称全功率认证通过。

原生条纹控制另加反射探测器，实测 1 W 源的探测功率约为 2.0425 W；其原表两个方向合计超过一。`native-fringes-power-audit.json` 只验证这一非被动输入的实际行为，不能解释成被动系统产生能量。

`new-originals-pixel-comparison.json` 报告原保存光线数的绝对瓦特误差，既不对齐随机样本、不拟合补偿，也不添加新的宽松验收门槛。双筒和扩束镜的完整 640×480 图像使用原冻结参考，见 `image-comparison.json`；其右边缘既有未认证差异继续报告，不通过裁边或清零掩盖。没有执行新一轮 95 镜头全光学验收。

## 验证与失败记录

`before-health-regression.trx` 是体检 371 项中 369 通过、2 失败的原记录。`image-first.trx` 与 `detector-first.trx` 的新增测试／内部边界失败均保留。`final-regression.trx` 的 426 项通过属于中间版本；`final-verified.trx` 的 467 项中 3 项因新表校验拒绝既有文件而失败，后续改为真实增益模型并重新验证。不得把这些文件合计成互不重复的通过数。

最终 **471 个不同当前用例的最新结果通过**：467 项范围记录、91 项增益／材料／原件复验与最后 7 项界面复验按当前测试名去重。旧能量校验测试的替代名称不重复计数。91 项运行的一个新增反射控制因自身未设置双面接收而失败，修正控制设置后通过；首个界面复验还发现旧 v49 预期，现独立核对冻结材料及新定义必须为 v59 后通过。以上原失败文件均保留。最后正常启动 Verify、四个程序集副本 SHA-256 及两份完整图像结果见 `summary.json`，不能把功能测试通过解释成全部原生数值门槛通过。

`Capture.csproj`／`Capture.cs` 是实际复算器的可构建来源，直接引用正常 App 输出，`Private=false`，不复制一套产品运行时。`--nsc-detectors` 执行三份原件的完整原采样，缺省执行全部导入审计及两份完整图像；`--field-check` 为独立小型视场控制。复算请传入仓库绝对路径及新的忽略目录作为输出，不能覆盖这里的冻结参考。迁移后的工具已实际构建并运行，首次缺少输出目录的工具失败也保留。

原生属性控制的 21 份 ZMX／ZDA 经逐字节复核，按内容去重归档为 `native-property-controls.zip`；`native-property-controls-index.json` 给出原路径、条目、大小与 SHA-256。不得把归档视为删除唯一证据。临时读取／编译失败日志同样保留。

定义参考：[NSC 衍射效率已包含菲涅耳损耗](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Diffraction_from_NSC_Objects.html)、[效率表与能量约束](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Diffraction_object_properties_non_sequential_component.html)、[玻璃透过率与 Beer 模型](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Defining_Transmission_Data.html)。
