# 顺序模式的系统温度与气压

## 计算与适用范围

空气折射率、参考温度下的波长换算、玻璃绝对折射率增量和系统空气归一化采用 [OpticStudio 2026 R1 的折射率计算说明](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Index_of_Refraction_Computation.html)。空气压力为绝对气压，单位 atm。系统空气的相对折射率恒为 1。局部气室以自身气压计算空气折射率，再除以系统空气折射率。

材料与工况的绑定可对照开源 [Optiland 的 MaterialAtConditions](https://docs.optiland.org/api/materials/materials.at_conditions.html)。本实现将修正应用到处方面的入射和出射介质，目录原件、其他工程和其他结构不共用修正后的折射率缓存。没有修改光线追迹方程，也不改变曲率、中心厚度、间隔和消光系数。

目录玻璃采用自身 TD 记录。辅助目录缺少该记录时，只有厂家、牌号、Sellmeier 公式和全部色散系数一致才能从随附目录补充，并将补充值存入快照。没有可用 TD 的目录材料按参考空气做换算，缺省参考条件为 20 °C、1 atm，内禀热光增量为零。常数、模型玻璃和 GRIN 保持已有模型。

ZMX 读取 ENVD 和每个结构固定的全局 TEMP、PRES，保留有序 PRES 与 GLSS 指定的局部空气压力。局部温度有别于系统温度、带求解的 TEMP 或 PRES、混用局部气室时末条 PRES 与 ENVD 不一致的情况会明确拒绝。ZMX 导出写出当前结构的环境开关、温度、气压和局部气压。多结构工程用 STAROPT 保存。

玻璃 TD 温度项和色散公式均使用换算到玻璃参考条件的波长。下面的数值已按此规则复测。带热拾取时的镜片及间隔变化另见[热结构对照](../thermal-configuration/README.md)。

## 固定镜头的连续切换

从内置 `Objectives/Doublet.zmx` 一次导入，在同一实例按表中次序修改环境。用 589 nm、轴上视场、归一化瞳坐标 (0, 0.7) 追迹到原像面。检查各面半径、厚度不变，光线未被截断。

| 匹配 | 温度 °C | 气压 atm | BK7 相对折射率 | 有效焦距 mm | 像面 Y µm | 光程 mm |
|---|---:|---:|---:|---:|---:|---:|
| 开 | 20 | 1 | 1.516740120461 | 99.999999 | −3.330213 | 131.336394 |
| 开 | 80 | 1 | 1.516916489099 | 99.974066 | −5.107207 | 131.338274 |
| 开 | 20 | 0 | 1.517159946994 | 99.910361 | −9.657043 | 131.340501 |
| 开 | 80 | 0.5 | 1.517090680329 | 99.936879 | −7.731914 | 131.339978 |
| 关 | 80 | 0.5 | 1.516740120461 | 99.999999 | −3.330213 | 131.336394 |
| 开 | 20 | 1 | 1.516740120461 | 99.999999 | −3.330213 | 131.336394 |

表中为本地 Release 结果。BK7 折射率另以目录 CD 和 TD 系数独立代入公式核对。焦距和光线落点用于回归检查，尚无这些新工况的商业软件实测对照。

## 复查入口

本地 Release 构建与启动前校验通过。以下筛选共 88 项通过，无跳过。运行时无需打开桌面窗口。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~SequentialEnvironmentTests|FullyQualifiedName~SystemPropertiesLocalizationTests|FullyQualifiedName~ZemaxPressureParityTests|FullyQualifiedName~EnvironmentSettingsUseDefaultsAndPublishSystemChange|FullyQualifiedName~AthermalGlassMapTests|FullyQualifiedName~PreparedPupilProvenanceTests|FullyQualifiedName~GlassCatalogTests|FullyQualifiedName~OpticSnapshotValidationTests|FullyQualifiedName~SequentialImportFidelityTests"
```

- [系统环境测试](../../../../tests/OpticalSystemDesign.Tests/SequentialEnvironmentTests.cs)覆盖不同波长和环境、热光系数缺失、负热光极点参数、非 20 °C 参考温度、材料替换、撤销重做、STAROPT 重开、ZMX 往返和局部 1 atm 气室。
- [真空腔测试](../../../../tests/OpticalSystemDesign.Tests/ZemaxPressureParityTests.cs)在原始工况下按既有参考数据逐面检查 144 条光线，标量和批量追迹各 1,152 次逐面比较。两种路径的最大坐标误差为 1.43 × 10⁻¹⁴ mm 以内，最大方向余弦误差为 8.89 × 10⁻¹⁶ 以内。
- 逐文件读取示例清单中 95 个 ZMX 的 ENVD。核对 115 个结构的温度、气压、开关与文件一致，再复制结构复查。94 个文件关闭环境匹配，只有 `Miscellaneous/vacuum cell.zmx` 开启。此项只检查环境数据传递。
- 在各结构的内存副本上启用匹配，设为 80 °C、0.5 atm。取主波长（未标记时取首个波长），按每个面的出射介质统计直接使用的目录玻璃，未展开双折射材料。69 个文件中的 295 项折射率均为有限正值，其中 274 项有热光系数。其余 21 项均在 `Zoom systems/Zoom lens.zmx` 的三个结构中，涉及 HIKARI LLF6 和 OHARA FSL5、LAH66、LAL8、TIH6。仅检查计算可用性和数据覆盖情况。
