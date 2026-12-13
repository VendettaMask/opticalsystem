# LED 同入射重放和有限口径圆锥面求交

验证日期为 2026-12-13。仅改了非序列标准透镜 IntersectLens 的局部求交，使用原光谱、分束、偏振、散射、每根最多 100 次相交、5000 段、最低相对强度 10⁻⁶ 和完整 181 × 180 极坐标探测器。未启动 Zemax，本轮使用已存档的原始 ZRD 和独立 Zemax 26.1 测量。功率均以 W 计，长度为 mm。[全量统计](summary.json) · [独立几何复算](geometry.json) · [125 项定向测试](conic.trx)

## 发现及改动

[512 条光线的存档](../led-total/sample.zrd) 中，第 371 条发射光线（从零计 370）从外壳反射到芯片的凹面。原逻辑求无限延伸面后只检查一个交点。该射线和半径 1 的球面有两处正向交点，同属顶点侧，离轴半径为 0.902558086 和 0.104360580，只有第二处落在有效半径 0.3 内。第一个点被口径排除后，原程序跳过了第二个点，错打到远端侧壁。

复用原已验证交点，将隐式圆锥方程沿光线展开，利用斜率和二次项计算另一根，再按原容差核实正向传播、内孔、外口径、弧矢残差和法向。原近赤道处理及其他表面不改。原生命中第 2 面，本地命中从第 3 面修正为第 2 面，位置误差 0.456954 → 5.68e−15，单根衍生分支 [2075](before/tree370.json.gz) → [12](tree370.json.gz)。[10 例新增测试](../../../../tests/OpticalSystemDesign.Tests/NonSequentialClippedConicTests.cs) 包含正反面、球面、抛物面、双曲面、内孔、对侧片、近根和起点在表面的情形。

## 发射条件相同的重放

[探针](probe/Program.cs) 从 [512 根](../led-total/sample.zrd) 和 [8192 根](../led-total/sample2.zrd) 读取源段坐标、方向、波长、功率和复电场，将横向场投影回源的 Jones 基，保留原模型每个物体、介质、探测器及追迹参数，以一批独立源运行。不将任何下游命中或功率作为计算输入。原生与本地的漫反射随机数不同。表中仅对无漫反射的探测链按物体顺序和深度一对一匹配，相同序列多解时选择最近终点。所有漫反射、死光和未匹配能量都保留在总账，未从误差中扣除。

|发射数|本地分支数前 → 后|本地段数前 → 后|匹配的原生镜面链前 → 后 / 总数|修正后配对逐段最大功率差|
|---:|---:|---:|---:|---:|
|512|18,006 → 7,256|223,253 → 43,084|2,586 → 2,647 / 2,647|4.87e−14|
|8192|277,724 → 114,922|3,417,798 → 671,206|42,235 → 42,883 / 42,897|3.62e−15|

首个物体均一致，入射折射率与功率之差均为 0，首交点差不超过 3.00e−14。配对链全段最大坐标差 2.79e−6，最大方向差 2.32e−7，折射率差为 0。匹配数不能替代全路径合格。修正后，本地另有 9 和 111 条无漫反射的探测链未配对。其中 9 和 98 条所属的原生发射根报告过死光。两批原生死光分别为 0.01956329326 和 0.01238960049，两批全部本地探测量减原生分别从 +0.01559235 变为 +0.01828275、从 +0.01243235 变为 +0.01333515。详见[修正前](before/replay.log)、[修正后](replay.log)和两目录下完整的逐根 JSONL。

## 剩余圆环面差异

8192 组的原生漏配 14 条来自 4 根光。用 [80 位精度四次方程](geometry.py) 按原生分歧点前一段重算。6、9 号电极弯头的圆环大半径 0.2、小半径 0.05、轴向 X、角度 0° 至 90°。原生与本地进入分歧位置前的坐标差小于 8.21e−14，方向差小于 7.25e−14。原生采用的内部搜索或容差机制无法从历史 ZRD 唯一确定。

|发射根，从零计|漏配数|记录和独立几何结果|
|---:|---:|---|
|2853|4|原生环面命中角 90.168759°，越过弯头端角。本地下一命中为锥形导线，独立径向残差 9.02e−17。|
|4492|1|两正根 3.101077400 和 3.115316650 都落在有效角内。本地取前者，原生取后者。|
|7108|4|两个有效正根 1.393131379 和 1.413092434。本地取前者，原生取后者。|
|7727|5|本地命中弯头 3.169831584，另有有效正根 3.204157940。原生下一命中为外壳 4.846829533。|

未通过更改角度范围或跳过有效近根来仿造上述记录。

## 100 万条全量整机、编辑及保存重开

[独立核心追迹](full/Program.cs) 直接读取打包原件 led_model.ZMX，SHA-256 为 4BD31577EC3FFD4DEF9FD8F1F87158CEE3B1D930ECB8DECBDAD8DED55EF3ACE1。实际把探测器半径由 10 改至 11，并将 STAROPT 保存重开，核对活动和备用波长、探测器参数。三次每次 1,000,000 条，记录每对象面片数、分支、逐波长所有探测格和命中数。半径变化不改变极坐标角度。编辑和重开结果逐字节相同，SHA-256 均为 7047CB656218CF5721BA711022B6A39F05C52861F0A211CD4685B87018088683。原件、编辑、重开分别用时 101.34、93.73、99.09 秒。此项仅验证模型及面片生成，不代表 UI 截图检验。

原件前值来自 [led-total](../led-total/led-fixed.json)，另两组采用 [crystal](../crystal/README.md) 各自的旧记录，构建不同。对照使用 [crystal 原生各阶段](../crystal/native-led.json) 继续追迹的独立发射，严格模式仍发生死光并中止。所有 32,580 个格子均计入，未扣除死光、重标定或选择较好的一次。

|阶段|MAE 前 → 后|最大格差前 → 后|本地减原生总量前 → 后|
|---|---:|---:|---:|
|原件|3.411644e−5 → 3.406225e−5|5.194072e−4 → 4.577026e−4|+0.007473886 → +0.007492762|
|编辑|3.375266e−5 → 3.385615e−5|4.338188e−4 → 3.989590e−4|+0.006430509 → +0.006450910|
|重开|3.386902e−5 → 3.376771e−5|4.753872e−4 → 4.173628e−4|+0.005421988 → +0.005442387|

原件分支 36,514,212 → 14,639,215，截断功率 2.025079e−4 → 6.319686e−6。原件 RMS 从 5.759148e−5 增至 5.759536e−5，编辑 MAE 略升，三组绝对总量差均增大。整机仍未通过全部要求。

## 固定功率门槛

[5 个固定角度原生数据](../../2026-12-08/remaining-24/native-led-paired/native-led-paired.json) 各以原角度、原生方向、原生方向及复电场运行。前后 [15 组结果](fixed.json) 完全一致。初始方向改用原生值后，折射率和功率差仍为 0。使用精确求和将轴上 180 格的 3.11e−15 误差消除，另外各例的求和差本就为 0。复用原生方向及复电场后的 60°、120°、150° 本地末段功率减原生仍分别约 +2.13818e−12、+2.17135e−12、−1.99572e−12，均超出 1e−12 门槛。与 [80 位物理解](../led/analytic-order.csv) 的差不超过 1.02e−15。60° 和 120° 的原生值与物理解间距大于 2e−12，两者在 1e−12 内没有共同解。未改折射、累计或物理功率，也未代用[比较功率](../led/POWER-COMPARISON.md)。

## 复验

以下 PowerShell 命令从工作区根目录运行。独立输出目录仅用于本次验证。原始输入重放和完整原件追迹分别约 10 秒与 5 分钟，独立几何和数值核算需要 Python、mpmath 和 NumPy。仅重算现有证据可直接进入此目录运行最后两条命令。

```powershell
$repo = $PWD.Path
$d = Join-Path $repo 'validation/rechecks/2026-12-13/led-input'
$env:TMP = $env:TEMP = (New-Item -ItemType Directory -Force "$d/temp").FullName
$env:DOTNET_PROCESSOR_COUNT = 5
dotnet build src/OpticalSystemDesign.Core -c Release --artifacts-path "$d/isolated" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet test tests/OpticalSystemDesign.Tests -c Release --artifacts-path "$repo/obj/led-input-20261213" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 --filter 'FullyQualifiedName~NonSequentialClippedConicTests|FullyQualifiedName~NonSequentialAnnularLensTests|FullyQualifiedName~NonSequentialLensRimTests|FullyQualifiedName~NonSequentialConicRimTests|FullyQualifiedName~NonSequentialPowerComparisonTests|FullyQualifiedName~NonSequentialPowerClosureTests|FullyQualifiedName~NonSequentialCommonTraceTests|FullyQualifiedName~NonSequentialBooleanOpticsTests|FullyQualifiedName~NonSequentialRayTracerTests' --results-directory "$d" --logger 'trx;LogFileName=conic.trx'
dotnet run --project "$d/probe/test.csproj" -c Release -p:NuGetAudit=false -- "$repo" "$d" > "$d/replay.log"
Set-Location "$d"
dotnet run --project full/Full.csproj -c Release -p:NuGetAudit=false -- fixed edited reopened
python -B geometry.py
python -B compare.py
```
