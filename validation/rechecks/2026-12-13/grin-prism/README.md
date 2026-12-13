# 非序列梯度多面体复核

2026-12-13，OpticStudio 26.1 独立进程，原件 GRINs/GRIN prism.ZMX，编辑仅把第 3 个对象的轴上折射率从 1.60 改为 1.61。原件、厂家 GRIN1 和 PECHAN.POB 的 SHA256 在 native.py 中锁定。独立进程只读取副本和已核对的厂家模型，应用本身在托管代码中执行梯度求值，没有加载样例 DLL。两个脚本都在 finally 中关闭自己创建的应用。

## 物理范围

- 从 POB 顶点和分片恢复分离的闭合凸多面体，逐壳体确定朝外法向和面交互，用半空间解析定位入射、全反射、金属反射与出射。三维使用原 18 个顶点、28 个三角形。POB 分片号与光学面号分开，ZRD 中同一面组的 hitFace 为 0。
- 在对象局部坐标按 GRIN1 的径向折射率和梯度传播，维持原来的四阶积分、1 mm 最大步长、1e-5 mm 末端切线条件和光程积分。角落允许真实的正亚单位相位折射率，未截值。交叠、非凸、开放多面体及不受支持的偏振和散射组合继续阻断。
- CBLK 入口和侧壁各自保留 I.95 及 NSCS 2。开启偏振和全分裂时，各自按实际反射或透射份额分出镜向与高斯散射通道。0.01 W 的第一条入射分为两条 0.00475 W 透射及两条 0.00025 W 反射。光线数据库用 GrinGaussian/1 声明散射透射，不降低旧版读入验证要求。
- 发现 POB 反射分片的相互作用原按完全反射计算。改为使用现有 MIRROR 复折射率基底与光线所在的梯度端点折射率。before-mirror 目录记录接通梯度后的中间状态，最初版本在导入阶段阻断，没有可比的原始实际追迹。

## 本地原始设置全量与持久化

全部保留 100 条分析光线、2000 次交点、100000 步、相对功率 0.001、真实散射和偏振。run.log 对每个状态先运行原文档，再重开 STAROPT 独立重跑，逐段哈希涵盖分支所有前缀中的面号、位置、方向、光程和功率，均相同。下表段数包含分支共享的路径前缀。功率差为各自独立随机采样与 Zemax 补充记录间的绝对差。

| 状态 | 分支 | 记录段数 | 本地命中 | 修复前探测 W | 修复后探测 W | Zemax 补充探测 W | 总功率差前→后 W |
|---|---:|---:|---:|---:|---:|---:|---|
| 原件 | 7228 | 2850005 | 284 | 0.730017560 | 0.640731931 | 0.629212649 | 0.100804911 → 0.011519282 |
| 编辑 | 7391 | 2954301 | 259 | 0.743736576 | 0.641765676 | 0.617359240 | 0.126377336 → 0.024406437 |

本地吸收、逃逸、探测和阈值截断之和分别为 1 和 1.0000000000000009 W。完整随机器不同，探测器总功率、命中次数与随机支路仍有差异。

## 原生追迹和逐段比较

native.json.gz 是严格原生采集的 API 元数据和每组首条完整轨迹。IgnoreErrors 关闭时，尽管 Succeeded 返回 true，ZRD 在原件第 9 条及编辑第 5 条停止，DeadRayErrors 分别为 0.0058342325 和 0.0013524316 W。第二个脚本只为诊断开启记录后续错误，捕获同一原始采样的全部 100 条，分别仍有 0.0048388728 和 0.0104894209 W 死光线。两套轨迹独立统计。严格模式的原生全量对齐仍未通过。

probe/Program.cs 读取 ZRD 中的实际入射位置、方向、功率、Jones 电场和波长索引。针对样例的 X=0 入射对称平面，选择落在该平面的确定性到达路径，按入射编号及全部对象号、面号序列配对，相同拓扑按功率递减依次取用。整机随机到达总数与功率仍以所有路径统计。位置和光程比较每个物理面，方向仅比较两个相邻物理面之间无中间梯度步的出射，功率取下一个原生记录的入射通量。其余路径及死光线不能视作通过。summary.json 列出每项匹配与未匹配数，*.jsonl 是逐入射结果，文件名末尾空后缀为严格追迹。

| 模式 | 匹配 / 原生 / 本地确定性路径 | 物理交点数 | 位置差最大 mm | 方向差最大 | 光程差最大 mm | 功率差最大前→后 W |
|---|---:|---:|---:|---:|---:|---|
| 严格原件 | 10 / 10 / 10 | 115 | 5.740e-6 | 9.253e-8 | 7.015e-6 | 5.706e-4 → 1.042e-11 |
| 严格编辑 | 5 / 5 / 5 | 60 | 7.139e-6 | 1.709e-7 | 6.458e-6 | 5.704e-4 → 8.544e-12 |
| 补充原件 | 126 / 126 / 126 | 1362 | 1.404e-5 | 3.766e-7 | 1.661e-5 | 5.742e-4 → 7.403e-10 |
| 补充编辑 | 116 / 116 / 116 | 1289 | 3.508e-5 | 9.956e-7 | 2.458e-5 | 5.760e-4 → 7.334e-9 |

另有 control 两组专门关闭散射以检查几何及分光。补充记录原件匹配 385 条，原生 385 条，本地 386 条。编辑匹配 432 条，原生和本地均 432 条。该对照不替代真实开启散射的结果。原件严格首条在第 231 段采用约 1.077e-5 mm 切线抵达 POB 面，本地仍按原 1e-5 mm 条件前进并用更短末段抵达，方向和光程由此出现细小偏差。没有为匹配数据调宽精度条件。

## UI 与数据库

压缩和发布流程改动后，ui-compressed.trx 同一组 2 项再次通过，原件、编辑、重开三张截图分别与改动前逐字节一致。结束后隔离 TEMP 下的非序列库目录为空。

ui-d.trx 的两个用例均通过。应用面板内实际修改了网格介质 BaseIndex，撤销、重做、全量追迹、完整三维、STAROPT 保存、低版本拒绝及再次打开均已走通。original.png 保留原始三维，edited.png 与 reopened.png 的 SHA256 同为 `94B93E283D5D8E2613C5F6677AC2DB5A46F0966D9CD0288D35314AFF4FB00BC4`。

分裂树的 2,850,005 条记录中有 344,110 个不同的分段实例。每个分支各自保存此前的全部轨迹及双模 Jones 场。之前 Brotli 快速级别难以压缩遥远的重复前缀。只在含多段子分支的块中使用质量 2，保留原窗口、解压字节、SHA256、读取协议、块大小和所有分段。compression.log 中同一原件第一块 99,906 段，序列化 118,150,656 B。质量 1 和 2 分别压缩至 25,905,353 B 和 6,131,046 B，逐字节解压核对一致。完整 UI 原件从 739,952,946 B 降至 153,636,108 B，编辑后从 771,281,711 B 降至 162,103,745 B。独立 Core 写库 roundtrip.log 中 152,089,639 B，写入 19.8 秒，回读并比较总计 22.5 秒，7,228 分支、2,850,005 完整分段的所有记录值一致。独立库与 UI 库的运行标识和元数据不同。

database.trx 的 46 项回归通过。原有取消及写入异常由 finally 回收未发布临时文件。修正发布前校验、会话重选时使用数据库创建时间、并发读取时共享删除权限。只登记本进程发布的托管库，删除前复核长度、修改时间和含原文件头校验值的前缀。exitcheck.log 另用两个独立进程验证了未显式 Dispose、读取锁阻止首次删除两种情形，均在托管退出时回收。没有扫描或删除既有文件。系统强制终止、断电、写入时直接跳过 finally 或一直存在的外部文件锁仍可能留下文件。

## 复跑

在仓库根目录使用 PowerShell。原生脚本仅在有授权的本机独立运行，原生采样重新运行可能不同，before-mirror 只与本次 ZRD 对应。测试时将当前进程 TEMP、TMP 指向有足够空间的独立目录。首轮读库时发现协议缺失，后续 C 盘空间不足，ui.trx 为磁盘失败记录。

~~~powershell
$d=Join-Path $PWD validation/rechecks/2026-12-13/grin-prism
$l=Join-Path $env:USERPROFILE "Documents/Zemax/Samples/Non-sequential/GRINs/GRIN prism.ZMX"
python -B "$d/native.py"
python -B "$d/supplemental.py"
dotnet build src/OpticalSystemDesign.Core/OpticalSystemDesign.Core.csproj -c Release --artifacts-path "$d/build" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
$env:OPTICAL_NSC_GRIN_PRISM_EVIDENCE=$d
$env:TEMP=Join-Path $d build
$env:TMP=$env:TEMP
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release -m:1 -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path "$PWD/obj/grin-prism-20261213" --filter "FullyQualifiedName~NonSequentialGrinPrismTests|FullyQualifiedName~NonSequentialTemporaryDatabaseTests|FullyQualifiedName~NonSequentialExecutionTests|FullyQualifiedName~NonSequentialStrayLightTests" --results-directory "$d" --logger "trx;LogFileName=repeat.trx"
New-Item -ItemType Directory -Force "$d/build/bin/OpticalSystemDesign.App/release"
Copy-Item "$PWD/obj/grin-prism-20261213/bin/OpticalSystemDesign.Tests/release/ILGPU*.dll" "$d/build/bin/OpticalSystemDesign.App/release"
dotnet run --project "$d/probe/test.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -- "$l" "$d"
python -B "$d/summarize.py"
dotnet run --project "$d/benchmark/bench.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -- "$l" "$d/build"
dotnet run --project "$d/exitcheck/check.csproj" -c Release -p:NuGetAudit=false
dotnet run --project "$d/exitcheck/check.csproj" -c Release --no-build -- lock
~~~
