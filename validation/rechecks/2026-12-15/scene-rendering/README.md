# 三维视口：保留网格与原生 GPU

此次改动针对三维布局、实体模型及非序列视口的绘制成本，不改光学追迹、显示光线采样或窗口布局。代码边界与回退策略见 [三维场景绘制](../../../../docs/SCENE_RENDERING.md)。

## 验证结果

- [显示回归](display-regressions.trx)：66 项通过，0 失败，0 跳过。包含实体／透明／线框、图像面、材质、切面、方向指示、视图菜单、相机、图纸比例及 PNG 行为；显式启用了离屏像素检查。
- [随后深度与 GPU 专项](native-and-depth.trx)：6 项通过，0 失败，0 跳过；其中 5 项与前批重复，合计 **67 个不同用例通过**。新增逃逸尾段不消耗近处对象深度精度的检查，重跑两条实际硬件路径及真实镜头的三个显示模式。
- 真实设备为 NVIDIA GeForce RTX 4060。桌面 OpenGL 3.2 与默认 ANGLE/D3D11 的 GLES 3.0 均完成着色器编译、深度／透明目标绘制及同步像素回读，未进入软件回退。
- 原生检查覆盖前后提交顺序交换、实体遮挡、透明混合顺序、光线覆盖策略、20 次相机变化期间零重复缓冲上传、20,000 个三角形及 800 条线段的旋转，以及 Zoom lens 与 Binocular_System 的实体、透明切面和线框。
- 标准启动入口的 `Prepare` 成功：锁定依赖还原及普通 Release 构建通过，0 警告、0 错误；校验 95 个示例及其 464 个记录窗口。未执行 `Start`，未关闭或控制用户窗口。构建和输入验证结果另见 `prepare.log` 与 `verify.log`。

最终专项中的稠密场景为 1024×768，预热后记录 12 帧，每帧包含同步全图回读。桌面 OpenGL 中位数 **2.420 ms**，ANGLE/D3D11 中位数 **2.443 ms**，相机变化期间重复上传次数均为 0。这是此次离屏场景的完成耗时，不能换算成桌面交互帧率或宣称所有模型同速。完整设备字符串、原始输出、用例集合及文件 SHA-256 见 [receipt.json](receipt.json)。

## 原生网格图片

这些图片来自独立 GPU 颜色目标，只包含网格和光线层，透明底；未包含 Avalonia 另绘的背景、图例、图纸、文字和命令控件，不能当作完整软件窗口截图。

| 示例 | 实体 | 透明切面 | 线框 |
| --- | --- | --- | --- |
| Zoom lens | [图片](<native/Zoom lens-Solid.png>) | [图片](<native/Zoom lens-Transparent.png>) | [图片](<native/Zoom lens-Wireframe.png>) |
| Binocular_System | [图片](native/Binocular_System-Solid.png) | [图片](native/Binocular_System-Transparent.png) | [图片](native/Binocular_System-Wireframe.png) |

## 独立发现及边界

额外运行的非序列工作区“切换文件清除旧选择”Pixel 用例失败。对同一工作树编译替换本次改动前的 `OpticSceneControl.cs` 与 `OpticSceneControl.ObjectSelection.cs`，排除新增网格文件后，该用例仍以相同旧选择 ID 失败，见 [旧视口对照](baseline-workspace.trx) 与 receipt 中的对照源文件哈希。该旧问题未在本次修复，也未计入上述通过数。

软件绘图、图纸及交互检查采用隔离的 headless/Skia 会话；原生检查只创建离屏图形上下文。未验证前台鼠标交互、其他品牌显卡或其他操作系统，未重跑完整光学精度矩阵，也不据此得出光学数值一致性结论。透明显示是加权混合近似，原生与软件光栅不保证逐像素相同。

重放专项：

```powershell
$env:OPTICAL_SCENE_GPU_CHECK = '1'
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~SceneMeshRenderingTests'
```

完整显示回归额外设置 `OPTICAL_SYSTEM_DESIGN_VIEWER3D_REPAIR_CAPTURE_DIR`，过滤 `SceneMeshRenderingTests`、`SolidModelOpacityTests`、`Viewer3DGeometryTests` 和 `SolidModelAspectTests`。未设置硬件开关时，原生 GPU 用例明确跳过。
