# 标准透镜截面扫掠体

原件 `Geometry Creation/Swept Object Example 1-  a ring lens.ZMX` 的 SHA256 为 `3E7A95C993224047A823A5586C1023EF8F4DA20C9EBCEE634F0D00679F501556`。修复前遇到 `NSC_SWEE` 和 `NSCS 37` 两个阻断，不能生成可追迹文档。现在原件 3 个记录均可导入，诊断为空。父镜与扫掠体都参与追迹，第三个记录是空对象。

## 路径与适用范围

* 按父对象的稳定 ID 取当前的透镜几何，父镜姿态与扫掠体本地坐标独立。修改父镜曲率、扫角、中心和材料后重新计算。编辑、撤销重做及 STAROPT 73 保存重开均已离屏验证，旧格式拒绝含新对象的载荷。原件没有光源，未向原件自动加光源。
* 处理前后等径、无台阶和内孔的标准透镜，局部轴平行 Z，截面方向在 XY 平面内。支持离心截面、双端帽、正负扫角至整周、对象位置和倾斜变换。其它父对象、截面跨轴、局部斜轴、开放端帽、非实体和未知 CAD 属性明确拒绝。保留毫米导入范围。没有按样例名或固定镜片数据选路。
* 由有向角裁定半径区间。母线满足 `(ρ−R)² + d² + (1+k)z² − 2Rc·z = 0`，其中 d 为切面偏心。代入光线，消去 ρ 后在有限区间隔离四次方程的所有实根，再代回原曲面精化并筛除非物理分支。平面、轴向光线、内外侧壁和端帽独立求交。显示面片仅用于显示。定向测试检查了网格闭合和改变显示弦高后追迹逐位相等。
* [应用重开后截图](reopened.png)使用额外添加的 1 W 轴向光源，沿 X=20.5 mm、Y=0 mm 入射。应用真实运行光线数据库及布局追迹，出射功率为 1 W，两个交点保存重开前后完全一致。[9 项离屏测试](sweep.trx)含 6 项扫掠体及 3 项 NCOM。[隔离应用构建](App.log)为 0 警告、0 错误。

## 编辑器语言

在 `localization/ui-presentation-translations.tsv` 中添加扫掠体相关 24 条，保留晶体 6 条，补全 ABg、目标球、BRDF 和朗伯散射缺少的 13 条。工具生成 `src/OpticalSystemDesign.App/Assets/Localization/ui.catalog.json`，同时纳入已存在的“近轴工作 F 数”翻译。[同步](sync-language.log)及[检查](check-language.log)均为 5262 条译文、4461 次界面出现、0 缺失、0 错误。

## 独立 OpticStudio 26.1 对照

[独立采集](native.py)使用隐藏新进程及临时副本，关闭自有会话并核实原件字节。每一组都比较全部发射，包括未命中、各方向多次进入、两端帽和玻璃内反射。Zemax 的当前段报告入射方向，下一段报告本界面的出射方向。光程按原生分段折射率乘距离累计。四组几何分别保存为 STAROPT 后重新载入并在本地逐项比较三维世界顶点哈希、各段交点、外法线、方向、光程和功率，均逐位一致。

| 组别 | 光线 | 交点 | 扫掠体面片 | 最大位置差 mm | 最大方向差 | 最大光程差 mm | 最大法线差 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 原件 180° | 56 | 90 | 4288 | 5.58e−14 | 1.12e−16 | 5.69e−14 | 3.69e−13 |
| 改为 −120°，中心 (0.25,22)，前曲率半径 2.5 | 56 | 88 | 2902 | 8.75e−15 | 1.25e−16 | 5.33e−15 | 7.88e−14 |
| 整环 360°，中心 (0,17) | 52 | 106 | 8448 | 7.95e−15 | 1.25e−16 | 7.11e−15 | **0.823981** |
| N-BK7，150° | 56 | 100 | 3628 | 2.62e−12 | 1.75e−13 | 3.79e−12 | 3.69e−13 |

共 220 次发射、384 个有限交点，功率最大差 0。上表位置、方向和法线使用三维欧氏距离。见[逐项最大值和对应光线](comparison.json)、[原生记录](native.json)和[本地记录](local.json)。扫掠体面号与外法线直接比较。父透镜 SLEN 侧壁使用已有产品编号 3，对应原生 0。父透镜背面原生法线朝局部负 Z，产品按外法线表达，对照中按此约定换向。原始记录完整保留。

**整环法线仍有原生差异。** 没有按原生异常值修改几何。[额外 16 条原生控制](meridian.json)将轴向入射点 X 从 0 变化至 ±0.001 mm。X=1.987601755e−15 mm 时原生 Nx 为 −0.750802，而相邻 X=−1e−14 和 +1e−14 mm 时分别约为 0 和 0.03176。原生交点高度与解析式最大差 1.27e−14 mm。独立按球面截面的母线与径向矢量计算，整环 96 个曲面交点上本地法线最大差 1.78e−15。[复核数据](meridian-check.json)保留所有控制。整环是空气材料，出射方向一致不代表整环玻璃在该经线上已验证。

端帽反向射线最初从实体内部 2 mm 处发射，原生单光线工具按空气入射，终段报 RayError。[玻璃无效起点记录](invalid-inside.json)保留原始对照，未用作有效证据。正式四组采用同一条直线并把端帽起点移至外部 9 mm 处，全量重新采集，检查无 RayError。

## 复验

在仓库根目录运行。已有记录可直接执行末两条 Python 命令。完整复验需本机 Zemax 授权，集成测试输出单独放在 obj 下以避免与证据目录混用。

```powershell
$d = 'validation/rechecks/2026-12-13/sweep'
$f = (Resolve-Path $d).Path
$l = "$HOME/Documents/Zemax/Samples/Non-sequential/Geometry Creation/Swept Object Example 1-  a ring lens.ZMX"
$py = 'D:\Program Files\ANSYS Inc\v261\commonfiles\CPython\3_10\winx64\Release\python\python.exe'
$env:DOTNET_PROCESSOR_COUNT = 6
$env:OPTICAL_NSC_SWEEP_EVIDENCE = $f
dotnet build tools/OpticalSystemDesign.Localization/OpticalSystemDesign.Localization.csproj -c Release -m:1 --artifacts-path "$f/build" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false
dotnet "$f/build/bin/OpticalSystemDesign.Localization/release/OpticalSystemDesign.Localization.dll" check .
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release -m:1 --artifacts-path "$f/build" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release -m:1 --artifacts-path "$PWD/obj/sweep-20261213" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --filter "FullyQualifiedName~NonSequentialSweepTests|FullyQualifiedName~NonSequentialTextConfigurationTests" --results-directory $d --logger "trx;LogFileName=sweep.trx"
& $py -B "$d/native.py"
& $py -B "$d/meridian.py"
dotnet run --project "$d/probe/test.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -- "$l" "$d"
python -B "$d/compare.py"
python -B "$d/meridian_check.py"
```
