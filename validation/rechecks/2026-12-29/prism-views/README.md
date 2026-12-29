# 非序列棱镜设计与对象材料

2026-12-29 使用 Avalonia 离屏渲染生成 51 张界面截图。Release 定向测试共 29 项，全部通过。运行时没有操作用户正在使用的桌面窗口或项目。

## 操作核对

1. 在“零件设计 → 棱镜设计”中输入尺寸。对照[二维截面](Light-section.png)和[三维视图](Light-model.png)，同一个自定义截面的右侧面都标为面 2。切换视图时尺寸、方向和选面保留。透明显示和缩放只影响预览。
2. 添加后右键棱镜，在[对象属性的几何页](Light-properties.png)修改形状，在[材料页](Light-material.png)设置玻璃、交互和逐面属性。新建时沿用环境介质，图中的 N-BK7 和 99.2% 是测试时在材料页输入的值。修改几何后核对已设的材料和透射率。
3. [双棱镜装配](Light-pair.png)的[间隙详图](Light-gap.png)放大显示 A3 与 B1 之间的法向间距。两块对象一起创建、一次撤销。创建之后各自编辑，间距没有持续约束。
4. 检查[窄窗口](Light-narrow.png)、[英文深色](Dark-model.png)、[日文材料页](Lumen-material.png)、[Pixel](Pixel-section.png) 和 [Isekai](Isekai-model.png)。窄窗采用上下布局，操作按钮留在滚动区外。

## 复测

在仓库根目录执行以下 PowerShell 命令。测试覆盖棱镜几何、预览交互、无效输入、材料保留、逐面光线交互、撤销、重开和对象组织。

```powershell
$env:OPTICAL_PRISM_CAPTURE=(New-Item -ItemType Directory -Path 'validation/rechecks/2026-12-29/prism-views' -Force).FullName
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore -v:q --filter "FullyQualifiedName~NonSequentialPrismDesignTests|FullyQualifiedName~NonSequentialGrinPrismTests|FullyQualifiedName~NonSequentialRayLibraryTests|FullyQualifiedName~NonSequentialOrganizationTests"
```

本次新增的 31 条中、英、日文词条与运行时目录一致。全项目本地化检查仍报告 48 条其他模块的缺译和目录未同步。
