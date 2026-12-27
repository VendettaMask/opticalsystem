# Optical System Design 独立验收测试

这是独立于 `tests/OpticalSystemDesign.Tests` 的另一套测试：不复用它的测试代码、夹具或断言，不依赖它的构建输出，也不修改既有测试工程。Core 用例只用 Core 公开 API 自建镜头和场景；另有 Application 默认运行入口以及 CameraImaging、CoatingDesign 实验室公开数值入口的独立门禁。

## 目的

从项目文档中提取可独立验证的承诺，检查光学模型到工程输出之间的基本正确性：

- 物理基础：Fresnel 功率系数及其互易、Brewster 角与全反射、薄膜相干传输、吸收功率守恒、偏振功率
- 顺序光学：厚透镜 ABCD、实光线 Snell、近轴/实光线焦点一致、近轴高斯束、球面/非球面几何、坐标变换
- 材料：N-BK7 目录值、Cauchy/Sellmeier 色散、吸收与透明介质
- 衍射与成像：FFT PSF、MTF 截止与 T/S 对称、Huygens 有/无 stop 行为、圈入能量、Zernike、波前统计、切趾
- 采样与数值：确定性瞳孔采样、优化边界、随机公差、敏感度、阶段补尝
- 工程：快照 JSON、磁盘持久化、ZMX/文本格式交换、多配置、单文件工程归档与资源恢复
- 非序列：场景导入、能量账目、随机种子确定性、内置示例清单完整性
- 分析入口：在内置 Cooke 三片式上用独立调用检查 45 个不同分析名、数值表/曲线有限性与未知名称拒绝
- 实验室引擎：相机光电子数/光子辐射度转换、噪声种子、满阱/ADC/Bayer/像元孔径，镀膜设计公式展开与四分之一波厚度的独立数值检查

## 运行

```bash
cd /Users/starlab/Documents/opticalsystem
dotnet run --project independent-tests/IndependentAcceptance.csproj -c Release -p:NuGetAudit=false

# 列出用例
dotnet run --project independent-tests/IndependentAcceptance.csproj -c Release -p:NuGetAudit=false -- --list

# 只跑某个 ID 子串
dotnet run --project independent-tests/IndependentAcceptance.csproj -c Release -p:NuGetAudit=false -- CORE-FRESNEL
```

`-p:NuGetAudit=false` 只关闭 NuGet 漏洞数据联机查询。当前 macOS 运行环境的 NuGet 审计缓存目录不可写，不关闭时其中一个依赖工程的 NU1900 警告会被视为错误而阻断构建；它不改变任何计算或断言。

退出码：0 = 全部通过；1 = 有断言失败；2 = 参数/过滤没有匹配项。

## 独立性约定

- 只引用 `src/OpticalSystemDesign.Core`、`src/OpticalSystemDesign.Application` 以及其引用的 CameraImaging/CoatingDesign 实验室引擎的公开类型；不引用产品测试工程，不使用内部类型或反射。
- 预期值来自 `docs/COMPUTATION_FORMULAS.md` 的公式、守恒量或独立手算矩阵，不读取产品现有测试的冻结数组。
- 自建 `Optic`、薄膜栈、几何、优化问题、公差问题及快照；不读取既有测试夹具。
- `independent-tests/` 只写系统临时目录并在 `finally` 清理，不写产品源码树或用户目录。
- 运行时间目标小于 2 分钟，单进程、确定性输入。

## 当前范围

当前是扩展后的第十六批，共 **150 个用例**。覆盖物理公式与材料色散、几何/坐标/切趾、近轴高斯束、实光线/偏振/Jones 光瞳、薄透镜与主平面、FFT/Huygens 衍射与 MTF、波前/Zernike、角谱自由空间传播、优化器目录与 merit operand、默认 RMS Spot merit 的真实 DLS 优化、两阶段公差补偿、真实镜面半径公差、MTF 公差指标、表面条纹/面形/不规则度公差、多配置链表/链接、快照与文件交换、STAROPT/`.starpack` 归档、成像模拟、非序列点源探测器场景与功率账目、45 个不同分析入口及全目录实例化、Application 默认自适应圈入能量保护与默认 Spot/MTF/First Order 分析与报告、WorkbenchApplication 文档/分析/可视化操作，以及 Avalonia headless 的 MainWindow 启动和真实 Ribbon 撤销点击，另有 CameraImaging/CoatingDesign/OpticalAssembly 实验室数值入口；另含空视场/空波长、非法输入、能量预算、TIR 分支、离轴不对称、表面分析数值、点列图指标一致性等门禁。InitialStructure 专用流程、完整菜单/全部窗口的 UI 交互和截图逐像素矩阵尚未纳入。

## 当前独立测试结果（2026-12-24）

150 项中 **149 通过 / 1 失败**（约 13.8 秒）。唯一保留失败为无显式 IsStop 时 Huygens PSF 静默返回全 NaN（`CORE-DIFFRACTION-03`）。完整结果、初轮 30/2 到 32→48→56→63→76→83→100→110→118→120→124→130→134→140→142→145→150 的扩展记录、F1 复核收起过程与各新增门禁见 [FINDINGS.md](FINDINGS.md)。

UI 门禁自动在 Avalonia `HeadlessUnitTestSession` 内用隔离的 `MainWindow(settings, WorkbenchApplication, WorkspaceSessionStore)` 运行，不启动/占用桌面窗口，也不改变用户正在运行的应用；通过反射访问该 internal 隔离构造函数仅属于测试接线。独立验收项目现同时引用 App 和 `Avalonia.Headless 12.1.0`，运行命令不变（仍需 `-p:NuGetAudit=false`）。
