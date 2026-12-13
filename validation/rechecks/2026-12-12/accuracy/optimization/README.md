# 近轴工作 F 数、实光线工作 F 数与介质内参考面

2026-12-12。独立后台 OpticStudio 会话生成原生输入及读数，每次退出时只关闭脚本创建的实例。Core 使用正常 Release 输出和相同的 ZMX，各组测试均核对文件 SHA-256。完整误差见 [summary.json](summary.json)。

## SATP 4 与多重结构

原生光阑类型编码 4 为近轴工作 F 数。ZMX 将其保存为 `FNUM value 1`，普通像方 F 数保存为 `FNUM value 0`。两种结构在物距 200 mm、孔径值同为 4 时，原生入瞳直径分别为 18.00099057216406 mm 和 13.356561601888714 mm。此前 SATP 4 无法解算，ZMX 读取也未区分这两个 FNUM 子类型。

本次按物距和介质通过近轴传递计算入瞳。原生 [5 组镜头](native-satp.json) 覆盖远物、有限物距、孔径值 4 和 8、首面和次面光阑、浸没像方。入瞳直径最大误差为 2.84e-14 mm，第一、第二面近轴高度均为 1.42e-14 mm，第一面真实边缘光线高度为 2.13e-14 mm。[原生两配置 SATP/APER 文件及读数](native-satp-mce.json)另验证了两种孔径定义独立切换。当前不支持非共轴倾斜光瞳的近轴工作 F 数。

[测试代码](../../../../../tests/OpticalSystemDesign.Tests/ParaxialWorkingApertureTests.cs)还覆盖界面服务编辑、撤销、重做、STAROPT v67 保存重开、版本降级拒绝，以及变更物距时重新计算。现有 ObjectConeAngle 保留原内部枚举序号，MCE 编码仍为 5。详见 [OpticStudio 孔径类型](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Aperture_Type.html)与[近轴工作 F 数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Paraxial_Working_F.html)。

## WFNO

原先 WFNO 复用了 ISFN 的近轴计算。修复后由轴上主波长的主光线和四条实光线计算全瞳均方根数值孔径，使用系统出瞳定义时依然遵从该设置。[原生读数](native-fnumbers.json)独立生成，以下基线为已接通 SATP 4、尚未改 WFNO 的版本。失追迹时保留错误，不缩小光瞳、不限制输出至显示上限。[修复前](wfno-before.json)和[修复后](wfno-after.json)记录全部六项操作数。定义参见 [OpticStudio Working F/#](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Working_F.html)。

| ZMX | Zemax WFNO | 原绝对差 | 现绝对差 |
|---|---:|---:|---:|
| [0](paraxial-0.zmx) | 3.935590315274 | 0.064409685 | 9.73e-14 |
| [1](paraxial-1.zmx) | 3.848348172151 | 0.880386704 | 1.15e-14 |
| [2](paraxial-2.zmx) | 7.925062366004 | 2.088050893 | 6.52e-13 |
| [3](paraxial-3.zmx) | 3.448453804432 | 1.512530868 | 5.42e-14 |
| [4](paraxial-4.zmx) | 2.218508629406 | 0.560866755 | 1.15e-14 |

五组中 SFNO、TFNO 最大差均为 6.52e-13，ISNA 为 7.84e-16，ISFN 为 6.66e-16。第 4 号镜头修复前两个方向均无法求值。以上五组为轴上对称系统，不能由此推断任意视场和非对称光瞳的数值等价性。

## 曲面光阑与带符号光程

[原生 6 条光线](native-reference.json)中，从归一化瞳孔 0.5 开始，S1→S2 段交点位于反向。满瞳时，S1→S2 光程为 −43.3910264425472 mm，S2→S3 为 131.94296065337144 mm。两侧均为 N-BK7 的 S2 无折射率跳变。参考面采用带符号交点，不变更射线传播方向，光阑仍参与截光。仅同介质且无界面作用的内部虚参考面使用带符号衰减，保证两段合并后与直接通过相同玻璃厚度一致。

[逐条结果](reference-errors.json)中，18 次交点的 Y/Z 最大误差分别为 5.68e-14 和 1.29e-13 mm，方向余弦最大差为 9.16e-16，累计光程最大差为 1.42e-13 mm。两段 PLEN 最大绝对差分别为 2.56e-13 与 5.68e-14 mm。功率及几何独立检验，几何采用原生 PLEN 和实际方向，不从透过率反推斜程。CUDA 路径已同步虚参考面判据，但此处未执行 GPU 数值对照。

## 玻璃透过率仍有残差

[42 组原生偏振控制](native-transmission.json)测量厚度 5 mm，使用 S2 / S1 功率比消去首个空气到玻璃界面的透射损失。相邻 IT 节点参考厚度相等时，对原始双精度透过率作线性插值，再换算至实际路径长度。相邻参考厚度不同时保留每毫米吸收系数插值。[旧算法实测](transmission-before-transmission.json)及[新算法实测](wfno-after-transmission.json)均加载与 ZMX 对应的 SCHOTT AGF。

| 玻璃 | 波长数 | 原功率比最大差 | 现功率比最大差 | 现超过 1e-10 |
|---|---:|---:|---:|---:|
| N-BK7 | 14 | 1.00e-7 | 4.38e-9 | 14 |
| F2 | 14 | 1.72e-7 | 5.16e-9 | 14 |
| N-SF6 | 14 | 1.15e-4 | 1.07e-8 | 13 |

**原始绝对功率比有 41/42 组仍超出 1e-10。** 另有 [6 条虚参考面光线](native-power.json)的功率比均超过 1e-10，最大 7.55e-9。原生满瞳负段 P2/P1 为 1.0047272513418137，后续正向段抵消重复距离。分段比大于一并不代表总输出功率增加。

[独立假设检验](transmission-models.json)比较四种组合。仅诊断脚本将 AGF 表节点按二进制 32 位编码再转回双精度后，在原始 T 上做双精度插值得到的最大差为 2.56e-12。它表明剩余偏差符合数据表存储精度的特征。没有证据确认原生内部实现，产品未截断表格数据，仍报告原始绝对差。在本目录运行 `check-errors.py`，任一原始功率比超过 1e-10 就返回非零状态。

## 未新增未经证实的评价函数定义

[ZOS-API 的可注册检查](native-satp-mce.json)显示 OGSS 和 SPHD 可注册，但同样可注册的 BIPF、COSA、HACG、QOAC、TRAN 在[官方操作数表](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Optimization_Operands_Alphabetically.html)中标为 Unused。可注册不足以证明可求值。因此未为这七项指定常量或猜测映射，现有计算接入率仍为 376/383。

## 复现

原生采集依次使用本目录的 `native-satp.py`、`native-mce.py`、`native-fnumbers.py`、`native-reference.py`、`native-power.py` 和 `native-transmission.py`，需要独立 ZOS-API 许可和仓库现有 Python 环境。原生保存会更新 ZMX 及哈希，重复检查已有数据无需重新生成。正常 Release 输出完成后，在仓库根目录执行以下 PowerShell 命令。

```powershell
$w = 'validation/rechecks/2026-12-12/accuracy/optimization'
dotnet build "$w/Measure.csproj" -c Release
dotnet "$w/bin/Release/net10.0/Measure.dll" $w wfno-after
python "$w/check-errors.py"
```
