# 非序列共享衍射、体散射与探测器存储复查

2026-12-01。纯非序列原件可完整追迹从 **20/64 增至 24/64**，本批新增 4 个，余下 40 个仍保留明确限制。106 份输入文件的 SHA-256 与上批逐一相同，未修改原始处方、活动设置、光线数量或资源内容。

| 新增原件 | 保存的源光线数 | 本批接通的共用路径 |
| --- | ---: | --- |
| `Colorimetry/Example 3 Grating Splits up Color.ZMX` | 1,000,000 | 常频光栅、旋转后的 Jones 输运、彩色探测器稀疏 Stokes |
| `Diffractives/Diffraction grating fringes.zmx` | 50,000 | 表格多级分裂、逐通道功率、刻槽相位 |
| `Ray splitting/Ronchi test.zmx` | 300,000 | 主衍射级次、透镜逐面理想膜、非吸收探测器 |
| `Scattering/Bulk scatter.ZMX` | 1,000,000 | 指数自由程、角度体散射、介质吸收和传播 |

四份原件合计 **2,350,000 条源光线**，通过产品共享 Core 的普通追迹入口完成原保存数量，探测帧有正接收功率，源功率账本误差小于 `1e-8 W`。实际分支、段数、逐项功率和探测帧见 [summary.json](summary.json) 的 `SavedCountTraces`。分裂分支记录会带上继承的路径前缀，因此段数不能解释为独立物理事件数量。Ronchi 的探测器不吸收，接收帧功率不能混同于终止探测器吸收功率。

## 共用实现和保留边界

- 普通圆锥透镜基底的投影直线光栅使用共享矢量衍射求解器。主级次、反射／透射通道各自的多级能量份额和相位进入真实子分支。无法传播的级次按已声明的零级回退约定处理。法向入射旋转光栅原先会产生虚假 Jones 损耗，现有 0°、37°、90° 独立控制。刻槽相位与几何光程分开，有限相干长度的相位波长不会改变刻槽相位。
- 普通透镜复用网格的逐面理想膜数据；面编号转换覆盖前后面、侧壁及环带。非偏振路径也执行均匀介质的 Beer 吸收。该修复不代表吸收界面的完整复折射率电场输运已经完成。
- 已知角度体散射使用指数分布自由程及均匀立体角锥，保留材料、容器优先级、随机种子、相位、光程、功率和既有终止上限。体内事件具有独立 `VolumeScattered` 身份；路径过滤 `Vn` 仅匹配体散射，`Sn` 包括表面及体内散射。
- 非相干偏振探测器保留全部像素、波段和五个 Stokes／纵向功率平面，以实际占用的稀疏单元计入原有数值槽预算。每个占用单元保守计入 20 个八字节槽，包含字典和不可变快照。未提高原有 `8,388,608` 槽上限；相干及 PSF 仍使用原稠密保护。对照用例逐像素核对稀疏／稠密值、快照独立性及超限拒绝。
- 原生属性编辑接通光栅频率、主级次、分裂表、体散射平均自由程／锥角及逐面膜；覆盖非法草稿保留、应用、撤销／重做、保存和重开。数据按需使用 STAROPT 49；体散射数据库使用 STARRDB 5，旧功能继续按原规则使用 v1–v4。中英日及浅／深主题画面保存在本目录六张 PNG 中。
- 已知但关闭的 Lambertian 参数保留为类型化数据；启用后若物理组合仍未实现会明确拒绝。奇次非球面复用已有解析实体几何，但相关原件仍有未核实标志，因此未计入新增可用文件。

没有按文件名选择计算分支，没有冻结未知拾取、删除活动参数、降低采样或放宽精度／存储保护。`--trace-sample` 及编辑器回放的少量光线只用于诊断／工作流检查，不是上述原件完整追迹的验收依据。

## 最终验证与历史失败

最终官方 VSTest 记录为 [common-current-build.trx](common-current-build.trx)：**234 项通过，0 失败，0 跳过**，其中本批新功能 30 项。覆盖原始光线数量追迹、解析光栅方向及相位、角度分布统计、功率守恒、稀疏存储、体散射数据库、原生编辑和已有导入／偏振／PSF／相干长度／探测器／工作区回归。重复运行不累加为不同用例。

正常 Release 的 Prepare／Verify 保留 95 个顺序示例工作区和 464 个窗口配置。最终 Core、Application、App 在产品输出和测试输出的 SHA-256 逐一相同，详见 `BinaryIdentities`、[构建回执](build-receipt.json)、[Prepare](release-prepare-final.log) 和 [Verify](release-verify-final.log)。未启动或控制用户的桌面程序。

中间结果如实保留：

- `common-focused.trx` 的 3 项初次失败来自夹具将纵向功率遗漏、对子分支数过度限定，以及误把非吸收探测器账本零值当作无接收；断言已按实际物理定义改正。
- `common-integration.trx` 的 3 项失败暴露了真实的体内事件数据库协议缺口，随后增加 v5 事件身份并通过回放验证。
- `common-workflow.trx` / `.log` 记录受限环境的 testhost IPC 超时。此前执行审批也出现超时，未将其报告为产品测试失败或自动审核拒绝。临时直接调用 xUnit 方法／断言的 `direct-workflow.json` 和 `direct-regression.json` 只作诊断记录，不能替代官方 TRX。后者的 3 项失败为两个旧 UI 选择器未考虑本地化、一个旧预算夹具仍预期稠密存储拒绝；现已分别校正，并保留相干模式的原保护断言。
- `common-final.trx` 已有 234/234 通过；其后共享工作区的其他已授权功能更新了产品构建，故使用当前构建再次执行同一范围，以 `common-current-build.trx` 为最终依据。第一次 Verify 的过期源指纹记录在 `release-verify.log`，最终 Verify 已通过。

逐次结果见 [test-results.json](test-results.json)，逐文件支持范围及本批前后阻断项见 [import-audit.json.gz](import-audit.json.gz)。全量原始诊断仍在工作目录 `tmp/nsc-common-20261201/final-import-audit.json`；压缩归档保留所有 106 个文件的身份、支持状态、对象数量和阻断代码计数。

## 尚未完成的范围

40 份纯非序列文件仍涉及双折射传播、布尔／阵列／扫描实体、其他源和探测器、GRIN、荧光、散射模型及未核实的共有属性。`NSCS 22` 的末标志、部分 `NSCS 4` 标志和源参数拾取列没有足够格式证据，仍保守阻断。本机没有 Zemax／OpticStudio 安装，不再以新商业实例对照作为完成本批工作的前置条件，也没有据此声称新商业像素精度认证。未运行完整光学精度矩阵；这里证明的是声明物理范围内的功能、解析控制、数据保存和回放一致性。

## 物理定义的公开依据

以下是技术核对依据，原文件来源身份保留在审计中；未调用商业运行时。

- [Diffraction Grating object](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Diffraction_Grating_non_sequential_geometry_objects.html)：局部刻槽方向、频率和主级次。
- [Diffraction object properties](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Diffraction_object_properties_non_sequential_component.html)：反射／透射级次表和分裂通道份额。
- [Diffraction from NSC objects](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v242/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Diffraction_from_NSC_Objects.html)：刻槽相位及非传播级次约定。
- [Bulk scattering](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Bulk_scattering.html)：平均自由程、角锥和随机相位。
- [Odd Asphere Lens](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Odd_Asphere_Lens.html)：前后奇次非球面参数定义。
