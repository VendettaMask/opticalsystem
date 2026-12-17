# 三维对象移动和旋转手柄

2026-12-17 · Windows · .NET 10 · Avalonia 离屏复查

[沿轴移动](move.png) · [绕轴旋转](rotate.png) · [深色主题](dark.png) · [缩放与布局光线](zoom.png)

## 结果

40 项交互、变换、光线和工作区检查，加上 6 项独立渲染检查，共 46 个不同用例通过，0 失败，0 跳过。带光线的操作在本机工程和内存示例中各跑一次，只计一个用例。示例布局用例检查 95 个示例的 464 个窗口。正常 Release 输出已通过 `Prepare` 和 `Verify`。词库检查覆盖 5,924 条译文、4,812 处界面文本，缺译和错误均为 0。

## 范围

- 真实窗口接收鼠标按下、移动、松开和键盘事件。在 850 至 1410 宽的窗口中覆盖 Light、Dark、Pixel、Isekai、Lumen 五套主题，中文、英语、日语及 1、1.5、2 倍显示缩放。
- 选中透镜和盒体后沿 X 平移 3 mm，检查两者和未直接选中的引用子对象只移一次，无关对象不动。拖动期间比较场景身份和修订号，松手后检查增量、取景、整组撤销和重做。另测绕 Z 轴转 90°、局部 X 平移 2 mm、正对视线的轴、侧视圆环、Esc、切换选择、工具互斥、切换表格。
- 在含光源、透镜和探测器的测试场景及本机 DLP 工程复查。有光线时以手柄为中心滚轮放大，检查手柄屏幕长度不变。沿全局 Y 拖动 2 mm，预览期间布局会话 ID 和工程身份不变，松开后重新生成光路，撤销后恢复场景身份。用户文件没有保存到磁盘，验证截图只取通用场景。
- 单独启用离屏 GPU 验证，检查 OpenGL 和 ANGLE / Direct3D 11、深度与透明、几何复用和视角。GPU 用例检查底层绘制，手柄交互在 Avalonia 离屏窗口检查。未运行整套光学精度矩阵。

## 复现

在仓库根目录构建 Release 测试项目，按下列筛选条件运行。设置 `OPTICAL_NSC_PICTURE_EVIDENCE` 可写出通用截图。默认测试场景由用例创建。可选的 `OPTICAL_NSC_INSPECT_PROJECT` 指向含标准透镜和布局光线的非序列文件，仅供本地复核。GPU 检查单独在支持原生上下文的 Windows 主机上运行。

```powershell
$tests = 'tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj'
dotnet build $tests -c Release --no-restore
dotnet test $tests -c Release --no-build --filter 'FullyQualifiedName~NonSequentialHandleTests|FullyQualifiedName~NonSequentialViewportNavigationTests|FullyQualifiedName~NonSequentialTransformTests|FullyQualifiedName~NonSequentialWorkspacePresentationTests|FullyQualifiedName~NonSequentialSpherePortTests|FullyQualifiedName~NonSequentialOrganizationTests|FullyQualifiedName~NonSequentialLayoutPreviewTests|FullyQualifiedName~NonSequentialSceneWorkspaceTests|FullyQualifiedName~SequentialExampleWorkspaceTests.AllPackagedPrescriptionsOpenTheirOwnSavedWindows'
$env:OPTICAL_SCENE_GPU_CHECK = '1'
dotnet test $tests -c Release --no-build --filter 'FullyQualifiedName~SceneMeshRenderingTests'
```
