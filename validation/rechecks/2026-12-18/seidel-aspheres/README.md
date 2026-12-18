# 赛德尔和 Petzval 非球面验证

2026-12-18 在默认 Debug 输出中完成离屏验证。定向测试通过 183 项，失败 0 项，跳过 0 项。测试范围含赛德尔报告、柱状图、相关评价函数、近轴折射与反射回归、扩展面导入以及非球面几何。未启动用户桌面，未生成新的 OpticStudio 捕获，也未运行 95 镜头精度矩阵。

## 软件自带的双非球面示例

通过 `SequentialExampleCatalog` 和 `WorkbenchRuntime.LoadAsync` 读取 `Objectives/Even Asphere.zmx`，输入 SHA-256 为 `e7523a0a2b8247667d53cd559eded64442af41318f2d985d61296d5c5d1756da`。波长 550 nm，入瞳直径 20 mm，最大视场 5°。两个分析入口均返回成功，系数报告有六张表，柱状图有七组数据。以下是当前软件重算结果，单位为 mm，显示到六位小数。

| 表面 | S1 球差 | S2 彗差 | S3 像散 | S4 场曲 | S5 畸变 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 2 | −0.604979 | −0.017965 | 0.003163 | 0.005433 | 0.004498 |
| 3 | 0.510216 | 0.018302 | 0.008934 | 0.003780 | −0.001170 |
| 累计 | −0.094763 | 0.000337 | 0.012097 | 0.009213 | 0.003327 |

Petzval 半径为 −83.0831 mm。两项色差均为零。测试分别将两面换成相同半径的球面，用入瞳、光阑间距和折射率独立计算光线高度，核对逐面及累计七项系数的差值。四次项改变 S1、S2、S3 和 S5，保持 S4、色差及 Petzval 半径。

## 实光线与解析核对

仅在独立测试副本中把像面移到近轴焦点。取归一化入瞳高度 p，在轴上用顺序实光线追迹得到像面交点 Y。将 −Y/p³ 对 p² 外推到零，消去五阶光线像差的首项。

| p | −Y/p³（mm） |
| ---: | ---: |
| 0.08 | −0.2655311442968915 |
| 0.04 | −0.2666433367741124 |
| 0.02 | −0.2669213872152909 |

后两点外推为 −0.2670140706956837 mm，报告中的横向球差 TSPH 为 −0.2670140709381327 mm，绝对差约 2.42 × 10⁻¹⁰ mm。此结果验证该例的小光瞳极限，不能外推为全口径误差保证。

单面解析测试覆盖正负半径的无球差圆锥、平基面二次项与抛物面等价、零曲率下的四次项、光阑外的畸变、边缘光线过轴、归一化系数、Forbes 基函数和高阶项隔离。非法系数、径向一次项、非平面像面和非对称面保持明确诊断。径向三次项非零时单独验证 PETC 可计算、赛德尔不可用。

## 复核命令

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Debug --no-restore -m:1 -nr:false -v:q --filter '(FullyQualifiedName~Seidel|FullyQualifiedName~ExplicitDistortionOperandTests|FullyQualifiedName~ReflectiveParaxialSignTests|FullyQualifiedName~ExtendedSurfaceImportTests|FullyQualifiedName~ZemaxQbfsUsesNormalDepartureFromItsBaseConic|FullyQualifiedName~WideAngleAspherePrecisionTests|FullyQualifiedName~GeometryModelsReturnFiniteSagAndIntersections|FullyQualifiedName~JsonStoreRoundTripsHighOrderFreeformGeometries)&AcceptanceScope!=RetiredReference&FullyQualifiedName!~123456' --logger 'console;verbosity=minimal'
dotnet run --project tools/OpticalSystemDesign.Localization -c Debug --no-restore -- check
```

本地化检查覆盖 5949 条本地翻译与 4816 个界面文本位置，缺失 0 项，错误 0 项。计算范围见[赛德尔系数报告](../../../../docs/SEIDEL_COEFFICIENT_REPORT.md)。
