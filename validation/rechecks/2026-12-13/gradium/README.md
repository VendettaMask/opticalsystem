# 非序列 GRADIUM 轴向梯度介质

## 原件与处理范围

原件 Gradium NSC.ZMX 的 SHA-256 为 E972F905585D2182D86BCA55F4F1F56A500164AC0C696DAA736910EB5E98D925。独立 OpticStudio 26.1 实例在副本内采集完整数据 ZRD，未改动用户会话和原件。编辑副本只修改 NSOG 2，将轴向偏移从 1 mm 改为 1.1 mm。每份都保留原来的 100,000 条分析光线、0.55 µm 波长、0.25 mm 最大积分步长和不启用分裂、散射及偏振的设置。两份原生结果均无死光线错误，独立实例已关闭。

安装目录与数据目录 GRADIUM.dll 的 SHA-256 均为 88D6E50C900ADD248EA46E39D6E81F2004C21DDD237F9C8AB1CD87D10486285D，PROFILE.GRD 的 SHA-256 均为 D64678F00FF69D49FEA121D081B09E596492F9FA385A427E3D72D1D3CB6CFD59。产品从现有材料库按原始目录顺序读取第 9 行 G41SFN，以名称保存，不执行 ZMX 指向的 DLL。仅接受支持的 NSOG 参数、标准目录、独立的等径平凸或平端透镜。自定义目录覆盖、未知坯料、超出坯料范围、复杂镀膜和附加散射等组合仍会被阻断。

## 原生传播与物理导数

本次复核发现原生 NSOG GRADIUM 的轴向动量更新与折射率函数的数学导数存在差别。这一点会影响与其他光学软件或物理模型的比较。记参考折射率为 r，色散后为 n，Δ = λ² − λ₀²，Dᵢ = λ² − Lᵢ(r)。直接按材料库求 n² = r² + Δ Σ Kᵢ(r) / Dᵢ。数学导数对应的轴向力为

```
n dn/dz = dr/dz × [r + 0.5 Δ Σ (Kᵢ′ / Dᵢ + Kᵢ Lᵢ′ / Dᵢ²)]
```

从两组原生逐步数据核实，NSOG 传播中的最后一项采用负号。check.py 以原生上一步位置、方向和材料表为输入，独立进行四阶步进。取各自首条光线的连续内部步，标准正号下最大轴向方向差分别为 4.5565e−6 和 4.5610e−6，使用负号后均为 3.33e−16。详见 physics.log。没有拟合任何材料系数。负号约定仅用于 NonSequentialGradium 调用的 GradiumTransport，顺序 Gradient5 的解析导数保持原公式。原件的轴上折射率复核为 1.7476203816460762。曲面折射使用实际交点处折射率。

## 全采样对照

原生椭圆光源随机采样。独立对照使用每条原生光线的初始位置、方向、波长和功率，按 512 条分组回放整机。探测器和透镜保留原件属性，内部轨迹、方向、光程和功率均由本地引擎独立计算。默认椭圆源的整机运行另由离屏界面测试执行。probe/Program.cs 对照全部原生 ZRD 物体号、面号、坐标、光程和功率，界面出射方向取下一原生段的入射方向，内部积分点比较记录切向量。原生第一步之前未单独记录透镜内的入射方向。

| 量 | 原件 | 编辑件 |
|---|---:|---:|
| 对应击中 | 100000 / 100000 | 100000 / 100000 |
| 原生源后记录 | 2511275 | 2510663 |
| 面号或物体号不符、缺失 | 0 | 0 |
| 最大透镜出射位置差 mm | 2.209e−14 | 2.051e−14 |
| 最大探测位置差 mm | 4.503e−7 | 4.203e−7 |
| 最大方向向量差 | 4.672e−9 | 4.361e−9 |
| 最大累计光程差 mm | 4.322e−7 | 4.358e−7 |
| 最大逐段功率差 W | 0 | 0 |
| 额外内部积分步 | 7593 | 7532 |
| 额外点与对应原生末段的最大位置差 mm | 1.843e−14 | 1.778e−14 |
| 保存前后全量轨迹摘要一致 | 是 | 是 |

原生数据的末段长度最大为 1.199982e−5 mm，前一步剩余切线距离最小为 1.200001e−5 mm。程序保留已有的 1e−5 mm 终止条件，因此上述光线在出射前多积分一次，出射方向和探测位置存在小差异。对这些额外点已逐个验证其投影在原生末段范围内，原生所有界面和探测器点仍逐项对照。没有放宽数值门槛。

original.json 和 edited.json 记录数值及完整 ZRD 摘要。native.json 记录每份前五条原生轨迹及独立会话信息。每份完整 ZRD 约 627 MB，保留在本机忽略目录 native 中。archive.py 先以 API 样本核对二进制解析，再为每份全部 10 万条生成压缩边界表 *-boundaries.bin.gz。每行按小端序 <i16d 写入段数、起点 XY、前后界面 XYZ、探测器 XYZ 和入射方向、功率及末段长度。新的独立采集会得到不同随机起点和摘要。

## 界面及回归

按真实编辑控件修改、撤销和重做，三次分析均以原始 10 万条运行，探测功率均为 1 W。STAROPT 78 保存、拒绝降版本及重开验证完成，离屏三维见 original.png、edited.png、reopened.png。编辑与重开截图摘要相同。同步及检查本地化均 0 缺失 0 错误。

gradium.trx 记录 51 项中的 50 项通过，2 项 NonSequentialGradiumTests 和 5 项 NonSequentialGrinTests 全部通过。顺序 Gradient5MaterialTests 通过 43 项，另外一项旧帮助断言要求 LPTD 仍为 CompatibilityOnly，已反馈主任务独立处理。

## 复核命令

在仓库根目录执行。native.py 须使用具备 ZOSAPI 授权的独立环境，已有完整 ZRD 时跳过它。

```powershell
$d = (Resolve-Path validation/rechecks/2026-12-13/gradium).Path
$l = "$env:USERPROFILE/Documents/Zemax/Samples/Non-sequential/GRINs/Gradium NSC.ZMX"
$py = "D:/Program Files/ANSYS Inc/v261/commonfiles/CPython/3_10/winx64/Release/python/python.exe"
& $py -B "$d/native.py"
python -B "$d/archive.py"
python -B "$d/check.py"
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release --artifacts-path "$d/build" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet run --project "$d/probe/test.csproj" -c Release -p:NuGetAudit=false -- "$l" "$d"
$env:OPTICAL_NSC_GRADIUM_EVIDENCE = $d
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release -m:1 -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path "$PWD/obj/gradium-20261213" --filter "FullyQualifiedName~NonSequentialGradiumTests|FullyQualifiedName~Gradient5MaterialTests|FullyQualifiedName~NonSequentialGrinTests" --results-directory "$d" --logger "trx;LogFileName=gradium.trx"
```
