# White LED Phosphor 独立核验

原件 SHA-256 为 43C4E2E95DA8BB950BF6E701CAD61AC7AE143D1EE7F04B508D87754939DCE9D0。ZOSAPI 独立隐藏会话操作副本，ZMX 不含外部 DLL。使用原件 NSCD 的散射开启、分光和偏振关闭、100 次相交和 500 段上限。每个阵列单元 100,000 根，5×5 合计 2,500,000 根。保留原数据和门槛。原件的 STEP 设为可见且光线忽略，未当作折射网格。

## 能运行，严格数值对照未通过

严格追迹的原生 Succeeded 为 true，DeadRayErrors 非零。额外的每单元 4096 根控制应有 102,400 根，严格模式的数据库只写入 134 根，最后一类异常包括在第 4 个对象终止的状态 257。严格原件探测器 0.0000137493 W，编辑 0.0000664064 W，重开 0.0000659268 W，均属提前结束的输出。保留在 original.json 及 summary.json 且不作完成声明。

另一次原生控制允许报错后继续，诊断控制数据库写入全部 102,400 根。下表按原件完整 250 万根规模对照这次继续追迹的输出，仅用于定位数值差异。每组按 100×100 全部探测器网格对比，均为 W。编辑把粒子密度从每立方厘米 3.1e17 改成 1.55e17。两边分别保存、重开后各追一次。未对齐随机数，也未用归一化掩盖原始功率差。

|阶段|本地功率|原生继续追迹功率|总功率绝对差|逐格 MAE|最大逐格绝对差|
|---|---:|---:|---:|---:|---:|
|原件|0.1952205759|0.1955545135|0.0003339375|2.448274e-6|1.410990e-5|
|编辑|0.2327075913|0.2324034359|0.0003041555|2.729016e-6|1.857507e-5|
|重开|0.2327075913|0.2325348142|0.0001727772|2.709579e-6|1.617572e-5|

本地原件共 33,909,514 段，369 个分支触发追迹上限，截断功率 0.0001058122 W。编辑和重开各 32,823,712 段，298 个分支触发上限，截断 0.0000812057 W。收支按当前模型均闭合。三次探针总时长 128.45 秒。STAROPT 85 的编辑和重开摘要包括 XYZ 转换后的全图 RGB、10 档光谱、各波长功率图、命中、几何和统计，SHA-256 均为 C88F6069211517AF5764778CCD7386F03FF8385655CDFC762D2B3E8D7C75AF6A。分支统计包含子分支继承的历史，不能将 Scattered 视为独立光子的数量。ZRD 光源初始功率和约 1 W，GetTotalRayEnergy 返回的 2.485572 未用于另行缩放。

## 物理与界面

- 本机 OpticStudio 2026 R1 英文手册 631 和 644–650 页与 API 的 ModelSettings 一致。按 Standard Photoluminescence 处理，关闭 Mie，读取 ZAS 吸收、单入射 ZES 光子发射谱和 ZQE 量子产率。按摩尔消光系数及密度计算自由程，连续发射波长仅取更长波长，乘量子产率和入射与发射波长之比后扣除剩余功率。不同角度的散射遵循前表面朗伯分布与体内全空间发射。额外控制中首程按散射与未散射射程之和除以首次散射数得到 0.08421942 mm，理论 0.08436718 mm。前面透射平均方向余弦及二阶矩 0.666174、0.499431。支持范围不包括基本模型、Mie、依入射波长变化的多列 ZES 或逐像元光谱模式。光谱表嵌入存档，可编辑介质参数与记录范围，未提供逐行谱表编辑界面。
- 连续波长逐光线按真实波长对 CIE XYZ 加权，单独累计用于真彩色的能量。总光谱记录 450–650 nm 内的 10 档。没有以分箱中心替代真实波长。此处只有功率图进行了独立原生网格对照，RGB 和分箱逐字节核对限本地存档前后。
- 显示面数按五个对象顺序为 6、6650、352、352、1。隔离回归 photo-step.trx 为 39/39，含 NonSequentialPhotoluminescenceTests 中的头部拒绝、解析自由程、光谱、真彩色、实际界面编辑、撤销重做、存档和降级保护。NonSequentialStepDisplayTests 还检查了 86 个 STEP 面标识、闭合、边界及防激活。三份原始谱文件已按原目录、字节和哈希纳入示例包。
- native.py 和 control.py 是额外开启分光、偏振的排查脚本，未混入上述设置对照。完整分光 ZRD 的无损压缩副本 ctrl-original.zrd.gz 约 6.24 GB，仅本机保留且未纳入版本库。已核对解压 SHA-256 与原始数据相同，见 verified.txt。独立原生会话均已结束。没有修改用户会话。

## 复验

在源码根目录执行。两个原生采集脚本需要本机已安装且有独立许可的 OpticStudio，分析脚本使用带 numpy 的系统 Python。新采集会因随机序列不同而产生新的逐格误差。

```powershell
$d=(Resolve-Path validation/rechecks/2026-12-13/phosphor).Path
$env:TEMP="$d/temp"
$env:TMP=$env:TEMP
New-Item -ItemType Directory -Force "$d/temp"
$f=(Get-ChildItem src/OpticalSystemDesign.App/Assets/NonSequentialExamples -Recurse -File -Filter "White LED*.zmx" | Select-Object -First 1).FullName
$py="D:/Program Files/ANSYS Inc/v261/commonfiles/CPython/3_10/winx64/Release/python/python.exe"
& $py -B "$d/original.py"
& $py -B "$d/continued.py"
dotnet build src/OpticalSystemDesign.Core/OpticalSystemDesign.Core.csproj -c Release --artifacts-path "$d/isolated" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet run --project "$d/probe/Wave.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -- "$f" "$d"
python -B "$d/analysis.py"
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --artifacts-path "$PWD/obj/waveshift-next-20261213" -m:1 -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --filter "FullyQualifiedName~NonSequentialPhotoluminescenceTests|FullyQualifiedName~NonSequentialStepDisplayTests|FullyQualifiedName~NonSequentialResourceLayoutTests|FullyQualifiedName~NonSequentialWavelengthShiftTests|FullyQualifiedName~NonSequentialBulkScatterTests|FullyQualifiedName~NonSequentialPowerComparisonTests|FullyQualifiedName~NonSequentialBulkAbsorptionSwitchTests" --results-directory "$d" --logger "trx;LogFileName=recheck.trx"
```
