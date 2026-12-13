# 单次波长转换与单角度光谱分光膜

2026-12-13。样例为 Phosphors and Fluorescence 目录下的 Fluorescence Example using Waveshift.ZMX。原件 SHA-256 为 E299731DD2247D9F260F8266F7F5F0A9F129CB008170E85E9BC7BC2A674D6E1D。隐藏独立 OpticStudio 会话加载 D 盘副本。原件未写入。ZMX 中没有外部 DLL，使用原生五个对象。两份镀膜库中的有效表逐行相同，详见 native.json。关于此示例可查 [Ansys 波长转换示例](https://optics.ansys.com/hc/en-us/articles/43071086463891-How-to-model-fluorescence-using-bulk-scattering) 和本机 2026 R1 OpticStudio 英文手册第 644 页。

## 全量追迹

每组保持 1,000,000 条原始发射，打开分光、偏振和散射。每台探测器对比 100 × 100 全部网格，包括空格。表中单位均为 W。编辑将对象 2 的平均自由程从 0.50 mm 改为 0.75 mm。两边分别存档并独立重新加载。

|阶段|探测器|本地总功率|原生总功率|逐格 MAE|最大绝对误差|
|---|---:|---:|---:|---:|---:|
|原件|4|0.4382979231|0.4375647692|3.12214e-6|3.16765e-5|
|原件|5|0.3669030000|0.3679620000|8.99021e-7|5.96347e-5|
|编辑|4|0.3373989231|0.3374605385|2.68083e-6|2.62547e-5|
|编辑|5|0.5126460000|0.5125570000|8.66511e-7|6.91551e-5|
|重开|4|0.3373989231|0.3364158462|2.68413e-6|2.66541e-5|
|重开|5|0.5126460000|0.5140660000|8.96301e-7|7.00270e-5|

Core 每次有 100 万个探测器终点。原件转换 633097 次，原生 632038 次。均匀厚度 0.5 mm 除以 0.5 mm 平均自由程，按指数分布理论期望为 632120.56 次。编辑本地转换 487354 次，原生 487443 次，理论 486582.88 次。原生自身独立重开又变为 485934 次。随机发射和散射序列未配对，保留所有实测误差，不作固定小误差门槛通过声明。原件剩余 4.42e-35 W 属于最低强度截断。STAROPT 83 保存重开后本地逐格功率、命中、计数及几何汇总逐字节相同，SHA-256 为 08a65830696f98b5f8221cd10fc04514f2ca303f5c57151f8f5a2f3adb641e9a。原件与重开的五个对象分别有 1、6、6、1、1 个显示面。隔离测试中改名样例通过界面编辑，检查了场景、保存重开和旧版拒绝。wave.trx 为最初界面未通过的记录，wave3.trx 为修正后的 21/21，通过范围见下方命令。

## 分支控制与边界

额外独立的 16,384 条 ZRD 仅用于核对体散射事件。转换的 10,160 条光线，原生输出功率与输入功率之比相对 450/650 的最大绝对误差为 1.147e-13。原生锥内平均方向余弦 0.9924399，理论 0.9924039。单一正权重降为 0.4 仍按相对权重归一。无对应输入槽时按原波长继续。源允许多次、一次和禁用散射的控制见 controls.py 和 summary.json。完整全量结果只用原始发射数。interim.log 记录最初全反射透射率为零时的错误截断，probe.log 为修正后结果。

限制为单个系统波长槽转至更长波长，且光谱表只有 0° 一组，在各系统波长处有精确、无损、无相位且 S/P 一致的功率记录。多转换行、插值、未知膜和缺库明确拒绝。此项没有验证 X_WAVESHIFT 分析过滤器。

## 复验

从唯一源码目录用 PowerShell 执行。依赖已安装的独立 OpticStudio 和系统 Python 的 numpy。

```powershell
$d = (Resolve-Path validation/rechecks/2026-12-13/waveshift-next).Path
$env:TEMP = "$d/temp"
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force "$d/temp"
$f = (Get-ChildItem src/OpticalSystemDesign.App/Assets/NonSequentialExamples -Recurse -Filter "*waveshift*.zmx" -File | Select-Object -First 1).FullName
$py = "D:/Program Files/ANSYS Inc/v261/commonfiles/CPython/3_10/winx64/Release/python/python.exe"
& $py -B "$d/native.py"
& $py -B "$d/controls.py"
dotnet build src/OpticalSystemDesign.Core/OpticalSystemDesign.Core.csproj -c Release --artifacts-path "$d/isolated" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet run --project "$d/probe/Wave.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -- "$f" "$d"
python -B "$d/compare.py"
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --artifacts-path "$PWD/obj/waveshift-next-20261213" -m:1 -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --filter "FullyQualifiedName~NonSequentialWavelengthShiftTests|FullyQualifiedName~NonSequentialBulkScatterTests|FullyQualifiedName~NonSequentialPowerComparisonTests|FullyQualifiedName~NonSequentialBulkAbsorptionSwitchTests" --results-directory "$d" --logger "trx;LogFileName=wave-recheck.trx"
```
