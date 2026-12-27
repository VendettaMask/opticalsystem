# 顺序模式热结构与 OpticStudio 2026 R1 的对照

独立的 OpticStudio 26.1.0 后台实例通过 ZOS-API 生成基准。7 组处方各有 20 °C、−40 °C、80 °C 三个配置，共 21 个工况、81 条表面记录。表中均为绝对误差。结果只适用于下列样本和采样条件。

| 核对项目 | 由常温处方生成的最大误差 | 导入热结构的最大误差 |
|---|---:|---:|
| 有限半径 mm | 3.553×10⁻¹⁵ | 2.126×10⁻¹¹ |
| 轴向厚度和间隔 mm | 7.106×10⁻¹⁵ | 3.042×10⁻¹² |
| 光学半径及机械半径 mm | 0 | 0 |
| 589 nm 相对折射率 | 0 | 0 |
| 有限有效焦距 mm | 1.422×10⁻¹⁴ | 1.305×10⁻¹¹ |
| 像面光线 Y 坐标 mm | 5.330×10⁻¹⁵ | 1.137×10⁻¹² |
| 偶次非球面 A4 mm⁻³ | 0 | 0 |

[逐项数值及绝对误差](comparison.csv)包含两条计算路径，每条 435 个数值。第一条 `base` 只读单结构常温 ZMX，在本程序生成两个温度点。第二条 `mce` 导入原生多重结构 ZMX，解析热拾取并重算。原生多重结构文本中的曲率等数值精度有限。平面用零曲率核对，排除无限半径和无光焦度的平板组所返回的 EFFL 占位值 10¹⁰。0 表示双精度读值与基准相同。

## 装配工况

前六组为两片 N-BK7 镜片或平板。厚度为 6、4 mm，常温中心空气间隔为 5 mm，末面至像面间隔为 35 mm，镜筒等效 TCE 为 12×10⁻⁶/K。球面组四面半径依次为 70、−60、85、−90 mm。下表展示 80 °C 时的原生结果，本程序从常温生成后舍入到同一位数相同。

| 标识 | 条件 | 第二面后厚度 mm | 有效焦距 mm |
|---|---|---:|---:|
| flat | 平板，隔圈 23.6 ppm/K | 5.007080000000 | 无有限值 |
| zero | 球面，隔圈 0 ppm/K | 5.000728587463 | 38.513266215816 |
| al | 球面，隔圈 23.6 ppm/K | 5.005384362322 | 38.514541150231 |
| asphere | 同 al，第二面 A4 为 10⁻⁶ mm⁻³ | 5.005414121141 | 38.514549299639 |
| mount | 同 al，两镜片均有平边 | 5.008948708438 | 38.515517265545 |
| lowpressure | 同 al，气压 0.5 atm | 5.005384362322 | 38.502323739862 |
| doublet | 内置 Objectives/Doublet.zmx 的副本，固定半径求解 | 3.001476000000 | 100.019634791697 |

doublet 的第二面后是 F2 玻璃。其余各组的第二面后是空气。气压除 lowpressure 外均为 1 atm。al 的末面至像面中心间隔在 −40 °C、20 °C、80 °C 分别为 34.975038312129、35、35.024961545802 mm。

玻璃由材料目录 Alpha1 决定几何缩放，温度和气压对折射率的影响由环境匹配开关控制。隔圈间隔在接触位置计算。设镜筒或隔圈的膨胀倍率为 m，前后表面为 1、2，中心间隔为 d，带撇号表示目标温度，则

```text
m = 1 + TCE × 10⁻⁶ × (T′ − T)
d′ = m × d + (sag₁′ − m × sag₁) − (sag₂′ − m × sag₂)
```

无平边时，在基准接触半径及其随隔圈膨胀后的半径分别求带符号矢高。mount 的两片光学半径为 10、12 mm，延伸区为 0.5、0.75 mm，机械半径为 12、15 mm。平边段采用曲面延伸区末端的矢高。若误将曲面一直延伸到机械外径，此例的中心间隔误差会达到约 4.44 µm。隔圈 TCE 为 0 时，镜片曲率变化仍会改变接触矢高。这一处理参考了[装配热膨胀说明](https://optics.synopsys.com/hc/en-us/articles/43071055192723-How-does-OpticStudio-model-the-thermal-expansion-of-optical-mounts)，温度配置流程参考[热分析说明](https://optics.synopsys.com/hc/en-us/articles/43071134350995-How-to-model-thermal-effects-using-OpticStudio)。

## 复核方法

- [原始 ZMX 与原生读数](native.zip)包含 7 份单结构处方、7 份多重结构处方及 native.csv。采集器为 [Native.cs](../../../../tools/diagnostics/Thermal20261227/Native.cs)。在装有授权版本的 Windows 上，使用 .NET Framework 64 位 C# 编译器，引用安装目录下 ZOSAPI、ZOSAPI_Interfaces 和 ZOSAPI_NetHelper 三个 DLL。依次传入安装目录、独立输出目录、内置 Doublet.zmx 路径。
- 采集器新建独立应用，开启折射率环境匹配，执行 `RunTool_MakeThermal(0, 2, -40, 80, false)`。每个配置读取真实面数据、GetIndex、EFFL 和像面 REAY。波长 589 nm，轴上视场，归一化入瞳坐标 (0, 0.7)。像面不重新调焦。原生编辑器末尾的空白 MOFF 占位行不计入本地操作数。采集完成时本机原生库打印了一行 FRU 初始化提示。进程正常返回，7 组输出、配置数量和逐面记录均已检查。
- [回归测试](../../../../tests/OpticalSystemDesign.Tests/ThermalConfigurationTests.cs)独立读取归档中的处方和数值，检查两条路径、温度往返、改变玻璃和装配参数、保留及重建基准、保存、重开、撤销。数值断言对从常温生成的几何量使用 10⁻¹² mm，对导入多重结构使用 5×10⁻¹¹ mm，折射率为 10⁻¹⁴。另有[离屏界面测试](../../../../tests/OpticalSystemDesign.Tests/MultiConfigurationPickupPanelTests.cs)。

离屏检查覆盖[深色设置面板](thermal-1050-settings.png)和[浅色窄窗口结果](thermal-680-generated.png)。下方命令只复跑热结构和拾取面板测试。扩大到多配置、环境、材料库、文件导入、矢高及快照验证等相关测试后，Release 下 485 项通过，0 失败、0 跳过。正常启动入口已完成 Prepare 和 Verify，校验 95 个示例的 464 份窗口配置。这项校验只涉及启动与工作区。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~ThermalConfigurationTests|FullyQualifiedName~MultiConfigurationPickupPanelTests"
```

几何模型适用于均匀温度、线膨胀和等效轴向支承。镜筒和隔圈对应各自的行间距。未验证所有面型与求解组合，也未计算装配应力、夹紧变形、径向干涉、温度梯度或有限元热变形。ZMX 导出为当前结构，保存完整热拾取请用 STAROPT。
