# 近轴高斯光束／单模光纤窗口 — 2026-12-04

**最终 142 项通过，0 失败／跳过；22 项原设置读取控制通过。** [正式 TRX](laser-beam-final.trx) · [默认构建与哈希回执](build-summary.json) · [功能与支持范围](../../../../docs/LASER_BEAM_ANALYSES.md)

## 实际恢复与边界

[source-settings.json](source-settings.json) 记录一个类型 520 和六个类型 461 的原始文件／侧车 SHA256、稳定 GUID、原状态与恢复参数。反向撤销恰好这七窗的 JSON 修改，能恢复完整修改前文档；95 个示例、464 窗口及所有其他数据保留。

SELFOC 原波长 2、所选表面 3、Y 向、M²=1、嵌入束腰 `.005 mm`、面 1 到束腰 `-.872049 mm` 保持。共享近轴矩阵和实际 GRIN 入口介质计算逐面参数；相位曲率的无穷保留，M² 仅缩放原定义的半径／发散量。新增二次径向 GRIN 独立谐振矩阵、轴向变折射率积分控制，既有均匀介质 Gaussian 操作数回归保持。

五份原光纤输入按 64×64、原波长、源／接收 NA=.1、包含源、非偏振和快速投影成功计算；相干复振幅、实际光程、孔径及归一化来自原共享 Engine，没有改采样或套用光斑／强度替代式。SELFOC 总耦合为 `0.9751871420443744`、系统效率 `0.99966453696269653`、接收效率 `0.97551439106493432`；这是本软件原参数重算，不是新增外部数值认证。

Optical interconnect 原输入另含字节偏移 132 的未核实非零选项，视场 Y=.2。保留该标记，正式窗口给出明确未计算原因；不猜测其私有设置含义或把它计作计算成功。界面合并、工作线程规范化及请求指纹均保留标记，防止它被默认值覆盖。无透射功率的已支持请求则报告系统／总效率 0，接收比值未定义。

## 检查与画面

- 142 项范围：新增共享分析、实际文件、GRIN 解析控制、源／接收相干归一化、相位上限、惠更斯／快速投影、取消与真实瞳孔进度、不可用输入、原 GBPx／FICL／DLS 回归、GRIN Profile 相邻回归和本地翻译目录。
- 类型 520／461 原设置读取 22 项控制全部通过，包括长度转换、M²／方向、独立波长／表面／视场、采样阶数、两端 NA、未核实字段保留及其他不支持选项拒绝。
- `pictures/` 有七窗 × 两外观 × 两尺寸的 28 张正式 PNG；涵盖成功报告和明确不可用报告。浅色中文／深色英文分别为 1000×850、460×560，标题另检查实际内嵌中英日资源。逐面报告在窄窗按数值键值分组，原完整表及原精度数据保留在导出结构；英文实际报告通过无 CJK 残留检查。无独立 PNG 绘图入口。
- 目视检查 SELFOC 高斯报告、SELFOC／GRIN 互连的耦合报告及英文窄窗，原生滚动、完整数值和现有字体／主题保持。未进行全产品 DPI／主题认证。
- `build-summary.json` 记录默认 Release 与测试 Core／Application／App 及工作区资源字节相同，95／464 保持。统一 Prepare／Verify 完成，未创建替代目录或关闭用户程序。

首轮 `laser-core-initial.trx` 保留实际偏轴输入的资格失败；`laser-delivery-initial.trx` 保留两个测试翻译期望与已有词条不符，以及新发现的未核实标记在设置合并中丢失。已修正实际合并流程并回归，后续 142 项通过记录保留。最后在画面走查中发现英文原表头仍有中文，改为使用既有标签翻译的报告分组，最终重新运行 142 项全部通过。编译中一次补丁插入位置错误已纠正，失败时统一启动脚本未启动旧产物。

参考定义：[Paraxial Gaussian Beam](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Paraxial_Gaussian_Beam.html)、[Single Mode Coupling](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v261/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Single_Mode_Coupling.html)。没有新建外部软件采集，也没有运行或重分类 95 例完整精度矩阵；受限标量耦合和严格共轴 Gaussian 的边界见功能文档。
