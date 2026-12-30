# 非序列 P0 与 P1 专项验证

2026-12-30 在 Windows 上使用 .NET 10 Release，界面测试运行于 Avalonia Headless。验证范围限于下列功能与用例，未运行全产品发布验证和前台桌面操作。

## 复现

从软件仓库根目录执行以下命令。测试使用独立临时工程和数据库。

```powershell
dotnet test tests/OpticalSystemDesign.Tests --no-restore -m:1 -c Release --filter "undefined" -v:minimal
```

本轮 158 项通过，0 项失败，0 项跳过。含重复波长的区域功率与路径贡献核对、PSF 波长别名和探测器镜像回归。

## 核对结果

| 场景 | 结果 |
| --- | --- |
| 1 W，587.6 nm，2 mm N-BK7 平行板 | 自动精确条件只选中 1 条直达光路，0.917066497 W。手写 `SEQ(Q1,T2,T2,D3)` 匹配 4 条，共 0.918698428 W。选区合计与探测器一致。 |
| 非吸收读数与分裂 | 非吸收探测器上游 1 次命中记录 1 W。下游分裂不重复计入。预筛选排除所有记录的分光界面，收支仍记录 1 W 入射和反射、透射之和 1 W。 |
| 插值与角度 | 中心命中分配到 4 个像素，取 1 个像素为 0.25 W。角度图全域为 1 W。极点分配到 36 个方位格，跨 0° 选取 3 格为 3/36 W。 |
| 体探测器 | 无损穿越 3 层累计 3 W、3 次入格，吸收 0 W。中间切片为 1 W，代表光路终点在该体素内。 |
| 追加与收敛 | 追加两次累计 2 W。每批 1 W 的收敛任务在第 10 批停止，均值 1 W。保存与不保存光线数据库的像素、各次监测值、误差和停止批次一致。重新打开后路径与能量表维持批次均值。 |
| 停止与异常 | 监测目标独立设置门槛，第 9 批单项目标超限后第 12 批才通过。全黑目标用尽预算仍不收敛。切换查询筛选保持原图条件，同名数据库被替换时拒绝混用。 |
| 交互 | 热图拖动选区、加入监测、原模型高亮与恢复、单项 1% 改为 2%、关闭保存并运行收敛任务。 |

## 另外运行的扩展回归

开发期间以下筛选范围共 72 项，71 项通过，1 项失败。与上方专项回归存在重叠，不累加计数。

```powershell
dotnet test tests/OpticalSystemDesign.Tests --no-restore -m:1 -c Release --filter "FullyQualifiedName~NonSequentialRegion|FullyQualifiedName~NonSequentialVolumeDetectorTests|FullyQualifiedName~NonSequentialPolarDetectorTests|FullyQualifiedName~NonSequentialExecutionTests|FullyQualifiedName~NonSequentialStrayLightTests|FullyQualifiedName~NonSequentialBsdfTests" -v:minimal
```

`NonSequentialPolarDetectorTests.CompleteLedOpticsMatchTheSameNativeIncidentRaysInDirectionOpticalPathAndPower` 的 5 条原厂参考光线中，3 条功率差超过 1 × 10⁻¹² W。最大差值 2.1724844145865063 × 10⁻¹² W 与[已有记录](../../2026-12-14/led-cap-entry/summary.json)一致。保留原测试和精度门槛。该项仍未通过。
