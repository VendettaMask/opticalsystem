# 非序列对象属性与装配操作

2026-12-17 · Windows · .NET 10 · 现有 Avalonia 应用和文档服务

## 验证结果

Release 下 57 个测试类的 205 个不同用例均通过。主批次通过 138 项，扩展批次 70 项中有 7 项尝试从隐藏的散射页获取控件。在这些测试中先切换到“散射”页，再展开 BSDF 文件选项，保留原有导入与相机断言。最后复测 13 项全部通过，其中 8 项覆盖散射导入链路，5 项覆盖三维菜单与对象表定位。两批次有 3 项重叠，按完整用例名去重并采用最后一次结果。

## 复查范围

- 逐个创建并选中应用契约中的全部 33 种对象。遍历每页，展开可折叠区，检查输入控件的宽度、滚动条、最后一项可达性、底部操作区和编辑器唯一性。覆盖 Light、Dark、Isekai、Lumen、Pixel 五套主题，中文、英语、日语，七组窗口与字号组合。切页和浏览不改变场景或版本。
- 从三维右键跳到表格的 X 列，检查三维相机拖动仍可用。通过真实浮窗检查草稿保留、应用、撤销、切换工程、文件光源、透镜、探测器、网格和复杂散射设置。使用通用场景生成下列截图。
- 在本机另用含 33 个对象的 DLP 工程打开文件光源、标准透镜、矩形探测器。多选后从对象表右键移动 0.125 mm，再撤销并比较场景身份。没有保存工程，验证目录不含用户工程和其中的光线文件。
- 在不同参考系下检查整体位移、自定义旋转中心、两种旋转顺序、180° 附近小角度、按目标坐标轴对齐、父子同选、目标保护、非法输入、一次撤销及重做。重合球面的联动需明确勾选。
- 验证范围限于上述编辑、相关导入与分析联动及示例工作区。未运行完整光学精度矩阵，未操作用户的桌面应用。

[对象表](object-table.png) · [文件光源](properties.png) · [标准透镜](lens.png) · [移动](move.png) · [旋转](rotate.png) · [对齐](align.png)

## 验证方法

从仓库根目录运行 `dotnet build tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore`。对下列各组分别执行 `dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-build --filter "<筛选条件>"`。设置 `OPTICAL_NSC_PICTURE_EVIDENCE` 可保存截图。可选的 `OPTICAL_NSC_INSPECT_PROJECT` 用于本地复核含文件光源、标准透镜及矩形探测器的工程，默认在内存中创建示例。

```text
(FullyQualifiedName~NonSequential&(FullyQualifiedName~Editor|FullyQualifiedName~Inspector|FullyQualifiedName~WorkspacePresentation|FullyQualifiedName~SpherePort|FullyQualifiedName~SceneWorkspace|FullyQualifiedName~Transform|FullyQualifiedName~ViewportNavigation|FullyQualifiedName~Organization|FullyQualifiedName~NonSequentialBsdf|FullyQualifiedName~NonSequentialPrism))|FullyQualifiedName~SequentialExampleWorkspaceTests.AllPackagedPrescriptionsOpenTheirOwnSavedWindows
FullyQualifiedName~BsdfWindowTests|FullyQualifiedName~NonSequentialAbgScatteringTestsUi|FullyQualifiedName~NonSequentialBooleanScatterTestsUi|FullyQualifiedName~NonSequentialColorFringesTests|FullyQualifiedName~NonSequentialFiberGrinTests|FullyQualifiedName~NonSequentialGradiumTests|FullyQualifiedName~NonSequentialGrinTests|FullyQualifiedName~NonSequentialGrinPrismTests|FullyQualifiedName~NonSequentialPhotoluminescenceTests|FullyQualifiedName~NonSequentialStepDisplayTests|FullyQualifiedName~NonSequentialSweepTests|FullyQualifiedName~NonSequentialTextConfigurationTests|FullyQualifiedName~NonSequentialWavelengthShiftTests|FullyQualifiedName~OpticalAssemblyWindowTests|FullyQualifiedName~SpeosV11WindowTests
FullyQualifiedName~BsdfWindowTests|FullyQualifiedName~SpeosV11WindowTests|FullyQualifiedName~NonSequentialViewportNavigationTests
```

运行 `scripts/local-desktop.ps1 -Action Prepare` 后以 `-Action Verify` 校验本机正常 Release 输出，覆盖 95 个示例、464 个窗口。词库工具 `check .` 检查 5,919 条本地译文和 4,806 处界面文本，缺失和错误均为 0。

<details>
<summary>按测试类查看通过数量</summary>

| 测试类 | 通过 |
| --- | ---: |
| `BinaryZemaxBsdfWindowTests` | 2 |
| `CameraBsdfWindowTests` | 1 |
| `CommercialBsdfWindowTests` | 1 |
| `MeasuredBsdfWindowTests` | 1 |
| `NonSequentialAbgScatteringTestsUi` | 1 |
| `NonSequentialAnnularLensEditorTests` | 3 |
| `NonSequentialBooleanEditorTests` | 3 |
| `NonSequentialBooleanScatterTestsUi` | 3 |
| `NonSequentialBsdfTests` | 7 |
| `NonSequentialColorFringesTests` | 15 |
| `NonSequentialCommonTraceEditorTests` | 3 |
| `NonSequentialCompletePictureEditorTests` | 3 |
| `NonSequentialCrystalEditorTests` | 3 |
| `NonSequentialDetectorInterpolationEditorTests` | 3 |
| `NonSequentialDetectorMirroringEditorTests` | 3 |
| `NonSequentialDetectorMirroringTests` | 6 |
| `NonSequentialDocumentTests` | 1 |
| `NonSequentialFiberGrinTests` | 3 |
| `NonSequentialFilamentEditorTests` | 3 |
| `NonSequentialFreeformZEditorTests` | 1 |
| `NonSequentialGradiumTests` | 2 |
| `NonSequentialGrinPrismTests` | 2 |
| `NonSequentialGrinTests` | 5 |
| `NonSequentialHuygensPsfEditorTests` | 3 |
| `NonSequentialHuygensPsfTests` | 1 |
| `NonSequentialInspectorLayoutTests` | 7 |
| `NonSequentialLayoutPreviewTests` | 4 |
| `NonSequentialLensletEditorTests` | 2 |
| `NonSequentialLensRimEditorTests` | 3 |
| `NonSequentialMeritWindowTests` | 1 |
| `NonSequentialObjectInspectorCoverageTests` | 8 |
| `NonSequentialOrganizationTests` | 3 |
| `NonSequentialParametricGeometryEditorTests` | 3 |
| `NonSequentialPhotoluminescenceTests` | 6 |
| `NonSequentialPolarDetectorEditorTests` | 1 |
| `NonSequentialPrismDesignTests` | 14 |
| `NonSequentialProjectorEditorTests` | 3 |
| `NonSequentialRayFileEditorTests` | 2 |
| `NonSequentialRaySourceEditorTests` | 4 |
| `NonSequentialRingArrayEditorTests` | 3 |
| `NonSequentialSceneSettingsServiceTests` | 1 |
| `NonSequentialSceneWorkspaceTests` | 7 |
| `NonSequentialSlideEditorTests` | 1 |
| `NonSequentialSpherePortTests` | 3 |
| `NonSequentialStepDisplayTests` | 5 |
| `NonSequentialSweepTests` | 6 |
| `NonSequentialTemporalCoherenceEditorTests` | 3 |
| `NonSequentialTextConfigurationTests` | 3 |
| `NonSequentialTransformTests` | 6 |
| `NonSequentialTubeAndSheetEditorTests` | 3 |
| `NonSequentialViewportNavigationTests` | 5 |
| `NonSequentialVolumeDetectorEditorTests` | 2 |
| `NonSequentialWavelengthShiftTests` | 9 |
| `NonSequentialWorkspacePresentationTests` | 2 |
| `OpticalAssemblyWindowTests` | 2 |
| `SequentialExampleWorkspaceTests` | 1 |
| `SpeosV11WindowTests` | 3 |

</details>
