# 径向梯度折射率阵列复核

验证文件为 `Geometry Creation/Array Example 2-  an array of GRIN lenses.ZMX`。本机原件和应用内置样例的 SHA256 同为 `3A3E4A52C36A07C4D78CF748682CB8D10514BB60CD6705EEF24821E08CDF734D`。原件导入无诊断，含两条 1 W 实际源光线、一支独立圆柱透镜、同一透镜模板的三个阵列单元和三个空对象。没有探测器，因此比较出射功率。

## 范围

导入器仅识别完整、唯一、有限的 13 行 NSOG 数据，要求名称恰为 `GRIN1.DLL`（忽略大小写），保留的未定义字段全零。Core 使用内置局部坐标律 `n=N0+A r²+B r`，X、Y 同时设置正周期时相对各周期中心求半径。产品不查找、不加载、不运行外部 DLL。入口折射使用局部边界折射率，内部按 `p=n u` 的四阶 Runge–Kutta–Nyström 方法传播，分开积分几何长度和光程。边界位置用解析平面与圆柱交点，最后短切线段的光程按原生记录使用基准折射率，出射折射用边界实际折射率。内部点作为无对象命中的传播段进入光线库和三维布局，不虚增物理界面数。每个积分段计入最大段数，保留取消与暂停检查。

本轮支持无额外材料、无镀膜散射、无嵌套的等径平端折射透镜及其独立阵列单元。物理对象包围盒相交时拒绝曲线传播，偏振、相干和 PSF 相位模式拒绝执行。仅新增模型使用 STAROPT 75，旧版本伪装受拒绝。内置的径向一次项和周期选项本次没有原生数值对照。常规 0.1 mm 步长保持原始参数，另做了 0.05 mm 细步进控制。尝试 0.01 mm 时原生追迹有死光线，未提高原件 500 段上限，也未把该次尝试列为通过。

## 独立数值验证

`native.py` 对照本地已安装的 OpticStudio 26.1 出厂目录与数据目录中梯度模型的 SHA256，均须为 `571AAA551367285DB4C6820868A3A70B6CD70518CCE565279771DBE7078C64DD`。脚本只通过 ZOS-API 新建独立隐藏程序，使用临时副本和该安装的出厂支持，导出完整 ZRD 记录和 NCE 几何数据，最后关闭独立程序并复核原件摘要。`native.json` 和 `boundary-native.json` 均记录关闭状态。两组 ZRD 均启用了错误检查，遵守原件分裂、偏振和散射关闭设置。

`probe/Program.cs` 在 Core 中实际导入、运行光源、保存、重开和重算，比较世界坐标面片哈希、每一段的位置、方向、几何路径、光程及功率是否逐位一致。`local.json` 和 `boundary-local.json` 是重算记录。`compare.py` 按顺序核对每条物理传播段。ZRD 的第零记录为源点，末记录为绘图用的出射延长线，其方向作为最终出射对照。累计光程为 ZRD 各段 `index × pathLength` 之和。方向在介质内部按各步末切线比较，界面入射方向取上一步末切线，最终出射方向取后一条原生记录。入口刚折射后的瞬时方向在 ZRD 中没有独立记录。位置及方向用三维差向量的范数，功率和光程用绝对差。每段误差均须小于 1e-11，功率差要求为零。原件及两个参数控制均无对象号和面号差异。

|状态|传播段|最大位置差 mm|最大方向差|最大累计光程差 mm|最大功率差 W|
|---|---:|---:|---:|---:|---:|
|原件|175|1.465e-14|3.626e-15|1.777e-14|0|
|二次项从 −0.5 改为 −0.35|112|7.537e-15|1.888e-15|3.553e-15|0|
|步长从 0.1 减到 0.05 mm|332|9.058e-15|7.700e-15|2.132e-14|0|
|另设侧入射|26|4.441e-16|1.112e-15|4.441e-16|0|
|另设反向倾斜入射|56|1.124e-14|3.392e-15|1.422e-14|0|

原件第一束光先穿过独立透镜，再穿过阵列第一单元；第二束穿过第三单元。改 A 后第一束不再命中阵列，能量合计仍为 2 W。几何核对使用原生 NCE 前后半径、长度、位置、父对象编号、阵列个数、步距和轴方向，四个圆柱世界坐标包围盒完全相等。应用显示独立透镜 352 面、阵列 1056 面。没有声称不同软件内部采用相同的三角化策略。

## 侧面报告编号

[修复前记录](before-face/boundary-comparison.json) 中第一条光线第 1、26 段位于圆柱侧面，世界法向分别为 (−1,0,0) 和 (1,0,0)。原生 NSC_CBLK 侧面编号为 0，Core 平端标准透镜物理侧面编号为 3。纯非序列导入器现在只对由等径折射圆柱转换成的标准透镜保存 `CylinderBlockFaceNumbers`，独立体与阵列模板共用该来源。内部求交和边界行为继续使用物理面 3，正式分段记录中的侧面按来源报告为 0。手工标准透镜和缺少来源信息的旧档仍使用面 3。字段默认省略，既有项目版本策略不变，GRIN 样例使用 STAROPT 75。

[修复后记录](boundary-comparison.json) 中面号差异由 2 降到 0。修复后重新独立导出原生记录，两份摘要均与修复前相同。`compare.py` 的普通对照及 `--boundary` 严格断言均通过。[前后逐字段比较](face-delta.json) 显示常规 619 段完全不变，附加 82 段只有上述两个面号从 3 变为 0，其余字段均一致。

## 编辑与显示

`NonSequentialGrinTests` 5 项及导入修复、透镜阵列、环形透镜回归合计 49 项全部通过，见 `nsc-grin.trx`。覆盖真实面板写入二次项、撤销、重做、版本降级拒绝、保存重开、分析与布局追迹、有限段数截断、侧边和反向、非法参数及未知模型保护。离屏图为 [原始](original.png)、[编辑](edited.png) 和 [重开](reopened.png)。编辑与重开 PNG 摘要相同，为 `DD98D9531F377FEBC13C12CC1A30D87B6738C7CF9E2904ACB814BE540FCE3579`。独立 Core 与 App 构建均 0 警告 0 错误，用户程序未重启。

以下另外三件仅记录导入诊断，不能算作整机追迹验收。详见各同名 JSON。

- `GRIN prism.ZMX` 含 I.95 镀膜与散射、未通过闭合检查的 PECHAN.POB 及其梯度实体。
- `grating-grin-fiber.ZMX` 含矩形体梯度、HEAR2 和多个 I.99 面。
- `Gradium NSC.ZMX` 使用不同的 GRADIUM.dll 数据模式。

## 复现

在唯一活动源码目录中运行以下命令。原生程序仅在已有匹配安装与许可证的工作机上执行，已冻结的记录可直接离线比对。

```powershell
$d = 'validation/rechecks/2026-12-13/nsc-grin'
$l = 'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation/Array Example 2-  an array of GRIN lenses.ZMX'
$py = 'D:\Program Files\ANSYS Inc\v261\commonfiles\CPython\3_10\winx64\Release\python\python.exe'
& $py -B "$d/native.py"
& $py -B "$d/native.py" --boundary
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release --artifacts-path "$d/build" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet build "$d/probe/test.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet "$d/probe/bin/Release/net10.0/test.dll" "$l" "$d"
dotnet "$d/probe/bin/Release/net10.0/test.dll" "$l" "$d" --boundary
python -B "$d/compare.py"
$env:OPTICAL_NSC_GRIN_EVIDENCE = (Resolve-Path $d).Path
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release -m:1 -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path D:\Projects\opticalsystem\obj\nsc-grin-20261213 --filter "FullyQualifiedName~NonSequentialGrinTests|FullyQualifiedName~NonSequentialImportRepairTests|FullyQualifiedName~NonSequentialLensletImportTests|FullyQualifiedName~NonSequentialAnnularLensTests" --results-directory $d --logger "trx;LogFileName=nsc-grin.trx"
python -B "$d/compare.py" --boundary
python -B "$d/verify-face.py"
```
