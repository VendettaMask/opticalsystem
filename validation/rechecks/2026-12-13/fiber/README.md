# 矩形径向梯度介质的非序列追迹复核

## 复核范围

以原始 grating-grin-fiber.ZMX 和只把第 6 个对象的二次系数从 −0.001 改到 −0.0008 的副本分别验证。OpticStudio 26.1 用独立实例和临时副本采集，运行前校验安装目录、数据目录的 GRIN1.DLL 与工厂哈希一致。产品不执行 ZMX 中指定的 DLL。原文件 SHA-256 为 B82F6C39F3D3AD522E47864802F7775240C1AA7B61E8CFBE6BBDC05866AD4BD5。两次原生追迹均成功，死光线错误为零，独立实例已关闭。设置保持原有分裂、偏振、关闭散射和 0.55 µm 波长。三组光源每组 100 条，原始参考共 47,300 条记录，编辑后共 52,690 条。

程序采用与圆柱梯度介质相同的径向折射率模型和四阶积分，按矩形边界求交，使用实际边界折射率以及每一步的横向电场投影。入射功率光栅表为每个级次提供独立功率，电场按该级衍射方向投影。多层膜使用 COFN 指定数据表的透明材料和光学厚度。矩形探测器 NSC_DETE 的报告面号与 CBLK 侧壁均为 0，内部计算面号和手工对象保持原有语义。

## 实测结果

下表的统一输入采用原生 ZRD 中每条源光线的初始 Jones 向量。其余路径、分支选择和功率全部由本地追迹器重算。按源光线、探测器、终点逐个配对并沿父记录检查完整探测路径。共享的祖先段按路径重复计数。ZRD 的界面方向记录为入射方向，比较时取下一段，积分段直接比较切向量。探测器终止和进入梯度介质后第一步之间没有单独的出射方向参考。光程由原生段长乘该段折射率累加。

| 量 | 原件 | 改系数后 |
| --- | ---: | ---: |
| 配对探测击中 | 900 / 900 | 1,032 / 1,032 |
| 完整探测路径上的点数 | 46,700 | 51,476 |
| 缺失 / 多余 / 对象或面号不符 | 0 / 0 / 0 | 0 / 0 / 0 |
| 最大位置差 mm | 4.263315e−14 | 2.844339e−14 |
| 最大方向向量差 | 5.578802e−16 | 6.938894e−16 |
| 最大累计光程差 mm | 7.105428e−14 | 4.263257e−14 |
| 修正横向投影前单次击中功率最大差 W | 7.932745e−10 | 7.936701e−7 |
| 修正横向投影后单次击中功率最大差 W | 1.367933e−10 | 6.128396e−11 |
| 原生随机偏振的探测总功率 W | 2.794923444111 | 1.558489333558 |
| 回放同一入射偏振的探测总功率 W | 2.794923386427 | 1.558489321358 |
| 软件默认非偏振双模总功率 W | 2.794923906342 | 1.555302832959 |

默认双模与原生随机偏振抽样不同。改系数后有侧面入射、分裂及接近最小相对强度的分支，默认双模与这次随机原生结果相差约 0.00319 W。统一输入回放的总功率差约 1.22e−8 W。默认追迹没有从原生参考读取电场。没有降低采样、删除弱分支或者调整原始强度门槛。这里只对照通向探测器的完整路径，未对所有逃逸段逐一配对。

默认模型原件共 8,400 条分支记录和 190,000 段，修改后为 16,200 条和 577,800 段，均包括祖先记录。光栅表的三个透射级次和三个反射级次都指定 0.3333，额外声明功率为 2.9994 W。软件单列这项增益，没有把表格重归一化。默认模型在 STAROPT v77 保存前后均核对了完整追迹、能量和世界坐标网格顶点的序列化摘要，核对相等。离屏界面通过真实编辑控件输入、撤销、重做、保存、重开，三维场景见 original.png、edited.png、reopened.png。编辑后和重开后的显示字节相同。

隔离输出定向测试共 18 项全部通过，0 跳过。NonSequentialFiberGrinTests 3 项，NonSequentialGrinTests 5 项，NonSequentialIdealCoatingImportTests 10 项。

## 限制

矩形体要求等截面、平行端面且与其他对象包围盒分离。启用梯度体散射、相干或 PSF 运算仍会阻断。逐面多层膜当前支持单一明确表面、透明材料的光学厚度记录，要求能解析本地或用户数据目录中的膜系库。浸入式复合表面、吸收膜、任意用户 DLL 等缺少支持的组合继续由导入诊断或追迹检查拒绝。上述结果没有证明其他光栅、膜层、复杂介质或所有视角均与原生逐像素一致。

## 复核入口

从仓库根目录运行，保留原始 native.json.gz 即可重算。它记录独立 ZOSAPI 会话导出的完整精度字段。其 SHA-256 为 0461BB56585C95A347E0762017CDFCC46F2A59A928B198D42389A3229D913EE3。脚本 native.py 用于重新生成参考，会启动独立的授权实例并覆盖本目录参考。随机偏振每次独立生成，建议在隔离副本运行并保留这份基线。

```powershell
$d = (Resolve-Path validation/rechecks/2026-12-13/fiber).Path
$l = "$env:USERPROFILE/Documents/Zemax/Samples/Non-sequential/Fibers/grating-grin-fiber.ZMX"
dotnet build src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj -c Release --artifacts-path "$d/build" -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1
dotnet run --project "$d/probe/test.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -- "$l" "$d"
python -B "$d/compare.py"
$env:OPTICAL_NSC_FIBER_EVIDENCE = $d
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release -m:1 -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false --artifacts-path "$PWD/obj/fiber-20261213" --filter "FullyQualifiedName~NonSequentialFiberGrinTests|FullyQualifiedName~NonSequentialGrinTests|FullyQualifiedName~NonSequentialIdealCoatingImportTests|FullyQualifiedName~NonSequentialDiffraction|FullyQualifiedName~NonSequentialGrating" --results-directory "$d" --logger "trx;LogFileName=fiber.trx"
```

comparison.json 为最终数值。before-transverse-projection.json 保留首次跑通后未修正电场的结果，before-detector-face-number.json 记录修正报告前的路径差异，fiber.trx 为离屏测试及回归测试记录。
