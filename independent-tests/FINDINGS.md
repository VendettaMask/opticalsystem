# 独立测试本轮发现（2026-12-24，继续扩展）

运行命令（当前环境的 NuGet 审计缓存不可写，关闭审计查询只作用于包还原，不改变计算）：

```bash
dotnet run --project independent-tests/IndependentAcceptance.csproj -c Release -p:NuGetAudit=false
```

最新结果：**150 项，149 通过 / 1 失败**（约 13.8 秒）。唯一保留失败是 `CORE-DIFFRACTION-03`。初版本 32 项，随后到 63、76、83、100、110、118、120、124、130、134、140、142、145 项，现扩到 150 项（累计新增 118 项）。没有修改产品源码。

## F2（保留，唯一确认缺陷）— 有效入口光瞳单透镜未显式设置 IsStop 时，Huygens PSF 静默返回全 NaN

- 测试 ID：`CORE-DIFFRACTION-03`
- 系统：与独立基础测例一致的 N-BK7 双凸单透镜，入口光瞳直径 8 mm，轴上视场，d 线 587.6 nm；像面移到近轴焦面，系统孔径有效，不设置 `IsStop`。同一系统的 FFT PSF 返回有限非负值。
- 调用：`DiffractionEngine.ComputeHuygensPsf(optic, (0,0), d线, numRays:32, imageSize:64, pixelPitchMillimeters: DefaultHuygensImageDeltaMillimeters(...))`。
- 结果：**4096/4096 像素为 NaN**，且不抛异常、不返回不可用状态。
- 对照：只把后表面 `IsStop=true`，同一调用得到 **4096/4096** 个有限非负值（最小 `0.0004812541546022374`，最大 `91.09968031462913`）。`CORE-DIFFRACTION-02` 通过。
- 公开入口诊断（入口光瞳仍为 8 mm，像高/焦距由原系统计算）：
  - 无 IsStop：`EstimateExitPupilDiameter()=0`，`EstimateExitPupilLocation()=0`。
  - 后表面 IsStop：`EstimateExitPupilDiameter()=7.836456022108628 mm`，`EstimateExitPupilLocation()=-95.75038068988871 mm`。
  - `DefaultHuygensImageDeltaMillimeters(..., 32)` 在无 IsStop 时仍返回有限像元间距 `0.001267188394349819 mm`（对焦面，工作 F 数约 12.1993）。
- 线索：无 stop 时 Huygens 路径取得零出瞳距离/直径，其孔径与有限单元包络计算出现 0/0，随后 `Math.Max(NaN, ...)` 传播为 NaN，像素包络检查全部失效，最终静默输出 NaN 网格。至少应返回 `AnalysisDataUnavailableException`，或者按有效入口光瞳正常给出有限结果；不能返回 NaN 数组。
- 独立测试已允许“有限结果或显式 `AnalysisDataUnavailableException`”两种正确结果；当前两种都不满足。

## F1（已收窄测试前提；不是已确认的产品缺陷）

初轮 `CORE-ENERGY-02` 直接构造固定采样的 `DiffractionEncircledEnergyAnalysis`，用 **像距 50 mm** 的相对焦面约差 46 mm 的单透镜，要求在 64→128→256 档收敛。初轮确实复现了漂移：

| pupilSampling | 60 µm 末端能量 | 相邻档最大逐点差 |
| ---: | ---: | ---: |
| 32 | 1.000000 | — |
| 64 | 0.984447 | 5.289e-2 |
| 128 | 0.880505 | 1.097e-1 |
| 256 | 0.249048 | 6.315e-1 |

继续独立探针（不修改产品代码）把固定采样加深到 512 / 1024 / 2048（2048 档没有足够预算给 4096 像面，改用 imageSampling=2048）：

| pupilSampling | 60 µm 末端能量 |
| ---: | ---: |
| 512 | 0.085092 |
| 1024 | 0.048348 |
| 2048 | 0.023187 |

这说明该离焦波前在 256 档仍未解析，继续增加采样时固定网格积分持续变化。随后用公开的 `WorkbenchRuntime` 走产品默认自适应入口验证同一相对焦面输入：

- `Outcome = Unavailable`，没有发布任何曲线；
- `FourierSamplingValidation.Validated = False`、`ReturnedPupilSampling = 0`，原因文字为 `The declared pupil-sampling budget did not establish result convergence.`；
- `RequestedPupilPhaseSampling.Status = UndersampledPhase`，最大相邻相位步长 `15.299466407519446` 波；
- 中继逻辑按文档没有把固定采样未收敛的曲线当作已收敛结果发布。

作为同域正向对照，改用该单透镜的近轴焦面后，固定采样 128 / 256 / 512 档的 60 µm 末端为 `0.980620 / 0.976092 / 0.975351`，相邻档最大逐点差为 `4.739e-3` / `1.415e-3`，均低于原 `5e-3` 门槛；默认自适应入口也给出 `Success`。因此初轮失败属于**测例把固定采样入口误当成默认自适应入口，并在严重欠分辨的条件下要求收敛**，不是已确认的产品缺陷。`CORE-ENERGY-02` 已改为焦面 128/256/512 固定采样收敛控制，现通过；`APP-ENERGY-01` 又把默认 WorkbenchRuntime 的正确保护固化为独立用例并通过。

仍需产品侧知悉的边界：直接调用 Core 的固定采样分析类不会自行判定并改成 `Unavailable`；默认工作台入口有自适应收敛保护。本次没有把这一分工差异升级为缺陷，只记录实测行为。

## 本轮新增覆盖（145 → 150 项，5 个新用例：2 个 headless UI + 3 个应用操作）

- **离屏 UI 启动**：`UI-MAINWINDOW-01` 以 `HeadlessUnitTestSession` 启动 `OpticalSystemDesign.App.App`，通过反射调用 internal 隔离 `MainWindow(settings, WorkbenchApplication, WorkspaceSessionStore)`，设置 1280×800、Light、zh-CN；显示窗口后核对 `IsVisible`、正尺寸、>100 个视觉后代、产品标题。工作区路径是唯一临时目录并在 finally 删除；没有启动桌面进程或触碰用户应用窗口。
- **真实 Ribbon 操作**：`UI-HISTORY-01` 在 headless MainWindow 中经 `Prescription.UpdateSurface` 把前表面半径 +3 mm，核对应用状态后按 AutomationId 找到真实 `ribbon-undo` Button，核对它由禁用变启用，再用真实 `Button.ClickEvent` 点击并核对半径恢复。该链路覆盖 UI 事件→工作区事件→命令可用性→undo 操作。
- **文档操作**：`APP-DOCUMENT-02` 通过 `WorkbenchApplication.Documents.SaveAsync` 保存修改后的 native `.staropt`，`NewBlank` 后 `OpenAsync` 恢复表面数量与修改半径并记录 CurrentPath。
- **分析服务操作**：`APP-ANALYSIS-02` 调 `WorkbenchApplication.Analyses.MergeSettings("Spot Diagram", null)` 和 `RunAsync(AnalysisRequestDto)`，核对 DTO 视图 `AnalysisOutcome.Success`、非空 PlotPanes/ReportText 和 Provenance。
- **可视化操作**：`APP-VISUALIZATION-01` 核对 `GetVisualizationOptions()` 列表面、`BuildSceneAsync(TwoDimensional)` 返回非空 2D scene 且 Summary.SurfaceCount 与实时文档一致。

本轮同时给独立验收工程加入 App 项目引用与 `Avalonia.Headless 12.1.0` 包引用（均未改产品项目/源码）。五项新增均通过；没有新的已确认产品缺陷。完整套件约 13.8 秒（比纯 Core 约增加 4.6 秒，主要是两次 headless App session）。

## 上一轮新增覆盖（142 → 145 项，3 个新用例）

- **高斯/六角采样规则**：`CORE-SAMPLE-04` 核对 hexapolar 采样数 `1+3n(n+1)`、中心点/单位圆约束，以及环形高斯求积的节点数、总权重 `1-obscuration²` 和半径区间。
- **应用层报告路径**：`APP-REPORT-01` 验证 `WorkbenchRuntime.BuildAnalysisReport("First Order")` 生成非空有效焦距内容，`BuildAnalysisView("First Order")` 返回成功。
- **sRGB 线性化边界**：`LAB-CAMERA-08` 核对 0、0.04045 分界点、1 的 sRGB→线性值，以及 0..1 扫描的有限、单调非减性。
- 另扩充 `CORE-WAVEOPT-01`：对带限高斯标量场核对前进传播的 L2 范数守恒（相对容差 1e-12）。

三项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（140 → 142 项，2 个新用例）

- **FloatByStopSize 系统孔径**：`EDGE-APERTURE-01` 核对浮停式孔径在没有 IsStop 时必须抛出 `InvalidOperationException`；把前表面设为 stop、半口径 3.5 mm 后，核对 `Paraxial.EstimateEntrancePupilDiameter()` 返回 7 mm。
- **归档损坏边界**：`EDGE-ARCHIVE-01` 将 64 字节任意数据交给 `ProjectArchiveStore.Inspect(Stream)`，核对应明确抛出 `InvalidDataException` 而非解析为空条目。

两项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（134 → 140 项，6 个新用例）

- **剩余切趾模型**：`CORE-APOD-02` 核对 Hann、Polynomial、Super-Gaussian、Tukey 的解析强度、边界终点及 exponent<2 / alpha>1 的拒绝。
- **网格矢高几何**：`CORE-GEOM-04` 构造 5×5 线性 `GridSagGeometry`，核对带偏心的网格内插值精确解码平面 `x+2y`、支持域外返回 NaN、缺点格被拒绝。
- **更多材料模型**：`CORE-MATERIAL-04` 核对 AbbeMaterial 的 Nd、Vd、F/d/C 归一化色散斜率及透明消光；`CORE-MATERIAL-05` 核对 MaterialRegistry 的 BK7 别名与 N-BK7 目录色散一致。
- **物理光学边界**：`CORE-WAVEOPT-02` 对 AngularSpectrumEngine 核对非方阵、非正网格间距、负传播距离和非有限场样本的显式拒绝。
- **公差指标接线**：`WORKFLOW-TOL-10` 用 `MtfToleranceMetric.Configure(tolerancing)` 检查每个正权重视场生成一个 operand、`HigherIsBetter=true`，以及配置后的 `Evaluate().Criterion` 等于该 MTF 指标的视场加权值。

六项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（130 → 134 项，4 个新用例）

- **成像模拟**：`CORE-IMAGE-01` 在 Cooke 三片式上以 `AberrationMode=None`、三原色默认波长、16×16 均匀 RGB 源运行 `ImageSimulationEngine.Simulate`，核对输出宽/高/通道数、全量有限非负像素、非负统计量，以及中心像素保持对应通道的均匀强度（容差 2e-2）。
- **物方锥角孔径**：`CORE-APERTURE-04` 对有限物距的 `ObjectConeAngle` 孔径核对 `EPD=2d·tan(θ)`（θ 为代码字段存储的半角），并拒绝大于 180° 的非法值。
- **MTF 公差指标**：`WORKFLOW-TOL-09` 在 Cooke 三片式上分别构造 Average/Tangential/Sagittal 的 `MtfToleranceMetric`，核对每视场一一对应、one-based field number、0..1 调制范围、T/S 平均等于 Average，以及整体 `Evaluate` 等于视场权重加权平均。
- **相机传感器视场配置**：`LAB-CAMERA-07` 调用 `CameraImageOptics.ConfigureSensorField(480,5.86)`，核对切换为 `ParaxialImageHeight`、单视场中心 X=0、Y=`480×5.86 µm/2` 的毫米物理半高。

四项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（124 → 130 项，6 个新用例）

- **First Order 全字段/应用层路径**：`ANALYSIS-FIRST-02` 核对有限光焦度状态、EFL、F-number、EFL 倒数光焦度与 `Paraxial` 一致；`APP-FIRST-01` 从 `WorkbenchRuntime.MergeAnalysisSettings("First Order", null)` 出发验证应用层返回同一 EFL 和 F-number。
- **薄透镜高斯束**：`CORE-GAUSS-02` 自建理想薄透镜加 50 mm 空气间隔，用 `[[1,50],[0,1]]·[[1,0],[-1/50,1]]` 解析矩阵计算复 q，逐项核对 GaussianBeam 的束腰位置、瑞利长度、输出腰斑和像面光束半径。
- **更多材料/相机/文件边界**：`CORE-MATERIAL-03` 核对多项式色散 `n=sqrt(a0+…+ak λ^pk)` 及偶数长度系数数组拒绝；`LAB-CAMERA-06` 核对 CameraImageOptics 线性插值缩放保留常量、对同一尺寸也执行 sRGB→线性转换；`EDGE-JSON-01` 核对 OpticJsonStore 读取畸形 JSON 抛出 `JsonException` 而非返回空光学系统。

六项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（120 → 124 项，4 个新用例）

- **基面分析**：`ANALYSIS-CARDINAL-01` 把 `CardinalPointsDataAnalysis` 的 EFL、六个物/像位置对与 `Paraxial.EstimateCardinalPoints` 交叉核对，覆盖焦点、主面与节面。
- **分析目录完整性**：`ANALYSIS-CATALOG-01` 在有效 Cooke 三片式上实例化 `AnalysisCatalog.Names` 中全部注册分析（>=100 且名称大小写不敏感唯一），确认每个入口都可构造出非空分析对象。
- **真实光学公差回滚**：`WORKFLOW-TOL-08` 用 `DelegatePerturbation` 对真实后表面半径加 1 mm，独立 probe 算得新 EFL，核对 `MonteCarlo` 每轮 merit 等于该 EFL 残差平方，试验后半径与 EFL 完全恢复。
- **应用层默认 MTF**：`APP-MTF-01` 通过 `WorkbenchRuntime.MergeAnalysisSettings("MTF", null)` 和 `BuildAnalysisData` 运行内置 Cooke 三片式的默认 MTF，核对 Success、存在曲线及全部坐标有限。

四项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（118 → 120 项，2 个新用例）

- **默认 RMS Spot merit 的端到端优化**：`WORKFLOW-OPT-06` 使用真实 `MeritFunctionCatalog.CreateDefaultRmsSpot` 生成操作数并注册单透镜像面距离变量，初始为 50 mm 的严重离焦系统；DLS 优化后目标 merit 降到初值 1% 以下，像面距离保持在 [20,120] mm 且从 50 mm 向焦面移动。该用例贯通 merit Wizard→逐光线 operand→真实光学→DLS，而非仅手写标量目标。
- **应用层默认 Spot Diagram 路径**：`APP-SPOT-01` 使用 `WorkbenchRuntime.MergeAnalysisSettings("Spot Diagram", null)` 合并默认参数并调用 `BuildAnalysisData`，核对 `Success`、存在 plot pane、散点坐标全部有限，验证默认设置与运行时分析封装。

两项均通过；没有新的已确认产品缺陷。

## 上一轮新增覆盖（110 → 118 项，8 个新用例）

- **波前/点列/光扇分析数值一致性**：`ANALYSIS-WAVE-01` 从真实 `WavefrontAnalysis` 输出反算去除 piston 后的样本 RMS 与 PV，核对 `RmsWaves`、`PeakToValleyWaves`、物理 OPD 换算和 `RayCount`；`ANALYSIS-ZERNIKE-03` 核对 15 项系数数组、热图有限性、`EstimatedStrehlRatio = exp(-(2π·RMS_center)²)`；`CORE-SPOT-02` 在多波长下核对质心加权均值归零以及 RMS/最大半径对加权采样光线的手算值；`ANALYSIS-RAYFAN-01` 检查轴上对称单透镜切向光扇在光瞳反演下的奇对称性与轴上零点。
- **Gaussian 分析输入/输出一致性**：`ANALYSIS-GAUSS-02` 核对 `ParaxialGaussianBeamAnalysis` 的半径、束腰、束腰位置、瑞利长度与 `Paraxial.GaussianBeam` 直接结果逐项一致，并返回 3 个物理面行。
- **多波长/多配置**：`NSC-SCENE-03` 在 550/650 nm 等权双波长下用 16 条 Sobol 点锥光线核对 `PowerByWavelength` 含两个 one-based 波长键、各谱探测功率为正且总和为 1 W、与总探测功率和能量账目闭合；`WORKFLOW-MCE-04` 核对 `AddSurfaceBeforeImage` 返回旧像面编号、将目标为旧像面的 operand 行从 3 改到 4，且全部配置同步增加一个表面；`WORKFLOW-SERIAL-04` 核对原生 STAROPT 保存/读取两个独立厚度配置和 active index。
- 另扩充既有测试：`CORE-COATING-SURFACE-01` 增加可见光波长扫描，核对理想四分之一波抗反射谱在 550 nm 取峰值且透过为 1，并保留 S/P/平均三条系列。

新增门禁全部通过，没有新的已确认产品缺陷；唯一保留失败仍为下方 F2。

## 上一轮新增覆盖（100 → 110 项，10 个新用例）

- **表面/点列分析数值**：`CORE-SURFACE-01` 调用真实 `SurfaceAnalysis` 矢高图，把每个有限输出点与 `Geometry.Sag` 逐点对齐，核对有效样本数/最小/最大值，并核对球面顶点曲率 `1/R` 与 x 向解析斜率 `x/sqrt(R²-x²-y²)`；`ANALYSIS-SPOT-01` 在真实 `SpotDiagramAnalysis` 上核对 RayCount 等于散点图上点数、质心参考使均值 x/y 为零、报告 RMS/GEO 与散点半径（mm→µm）精确一致。
- **实验室引擎继续扩展**：`LAB-COATING-02` 核对镀膜实验材料表 CSV 解析出的 n/k、导出再导入的数值保持，并拒绝乱序波长和未知表头；`LAB-ASSEMBLY-01` 调用 OpticalAssembly `AssemblyConjugates.Calculate`，核对单透镜两表面生成 4 个顶点/曲率中心反射共轭且至少一个为有限位置；`LAB-CAMERA-05` 核对 2×2 满填充像元孔径平均等于每通道 2×2 算术均值，输出尺寸减半。
- **权重/公差/孔径**：`CORE-WAVEFRONT-03` 直接构造两点不同强度和 OPD，核对强度加权 RMS 等于手算 weighted residual，且与不加权控制值不同；`WORKFLOW-TOL-07` 对表面条纹 Irregularity 模式应用最大值，核对生成的 `IrregularGeometry` 的 Spherical/Astigmatism 系数均为 `λ·fringes/4`、Coma 和角度为 0、归一化半径等于半口径并正确恢复；`CORE-APERTURE-03` 对有限物方数值孔径核对 `EPD=2d·tan(asin(NA/n_object))`，并拒绝 NA 大于物方折射率的无效请求。
- **额外边界**：`EDGE-CAMERA-01` 拒绝负/NaN 线性光学像素、长度不匹配的光电子数组、过小宽度及负光电子数；`EDGE-SAMPLE-03` 拒绝 0 个或超过上限的圆盘采样，以及轴采样数超过 1024；扩展 `CORE-WAVEOPT-01` 让非横向向量角谱在未请求投影时被显式拒绝。

新增门禁全部通过，没有新的已确认产品缺陷；唯一保留失败仍为下方 F2。

## 上一轮特殊场景与边界覆盖（83 → 100 项，17 个新用例）

- **非法薄膜/表面输入**：`EDGE-FILM-01` 核对负膜厚、零波长、90° 入射、对非偏振光取单复振幅、非法 Fresnel 入射余弦（0、1.01）和非正折射率均被显式拒绝。
- **缩放/FFT/光线边界**：`EDGE-SCALER-01` 核对 LensScaler 对 0、负、NaN、∞ 因子及倒置/缺失表面范围的拒绝，并核对 factor=1 返回与源隔离的副本；`EDGE-FFT-01` 核对 FFT PSF 的 pupilSampling=0、非 2 的幂网格、小于光瞳的像网格和负 `imageDelta` 均被拒绝；`EDGE-RAY-01` 核对 (0.9,0.9) 默认拒绝且 `allowOutsideUnitPupil` 仅对显式请求生效、field 1.01 和 coordinate 1.1 仍拒绝、负/越界表面索引返回 null。
- **空状态与统计边界**：`EDGE-ENERGY-01` 在空视场、空波长列表上均返回 `Unavailable` 且不制造曲线；`EDGE-WAVEFRONT-01` 核对长度不匹配、负权重、NaN OPD 拒绝，以及无有效样本返回 `AnalysisDataUnavailableException`；`EDGE-ZERNIKE-01` 核对空全秩拟合、0 项拟合和遮蔽比 0.96 的拒绝；`EDGE-POLAR-01` 核对零/负/NaN Jones 输入的拒绝。
- **预算/序列化/多配置边界**：`EDGE-BUDGET-01` 核对迭代次数 -1/1001、未知优化器、lower>upper 的变量、MonteCarlo -1/10001 与补尝迭代 501 的拒绝；`EDGE-SERIAL-01` 核对 snapshot schema 0、空 fields、null name 和 `Optic.FromSnapshot` 的非法 schema 拒绝；`EDGE-SERIAL-02` 核对 STAROPT 截断/非法 magic buffer 的拒绝；`EDGE-MCE-01` 核对多配置 row/config 索引越界、NaN 值和负半口径的拒绝。
- **物理边界**：`EDGE-TIR-01` 用同一真实光线交互模型分别在临界角上、下核对全内反射分支（法向分量反向、切向保持）和 Snell 透射（`sinθt=(n1/n2)sinθi`、单位向量）；`EDGE-GEOM-01` 确认向前反向的球面求交返回 `NoRoot` 而非伪造命中；扩展现有 `CORE-GEOM-03` 检查环形面超出球面定义域时显式返回 NaN；扩展 `CORE-POLAR-01` 检查 45°、椭圆和圆偏振在轴上正常入射保持相同功率。
- **多视场/多波长与离轴**：`CORE-ENERGY-03` 给同一单透镜加入第二视场和第二波长，核对 3 条系列（2 个视场 + 衍射极限）、41 个有限径向节点和零半径起点；`CORE-MTF-04` 在内置 Cooke 三片式 20° 视场上核对 Tangential 与 Sagittal MTF 不再相等且均有限，补上轴上对称控制的离轴极值对照。
- **无探测器的非序列场景**：`NSC-SCENE-02` 仅保留 8 条 Sobol 点锥光线、不放置探测器，核对 8 条分支全为逃离、没有伪造探测器帧、探测器功率 0、逃离功率 1 W、总能量账目闭合。

所有新增边界门禁通过；未发现新的产品缺陷。唯一保留失败仍为下方 F2。

## 上一轮新增覆盖（76 → 83 项，7 个新用例）

- **表面物理镀膜分析**：`CORE-COATING-SURFACE-01` 在实际镜片前表面装配 `CoherentMultilayerCoating`，以折射率 `sqrt(1.5)`、中心厚度 `550/(4·sqrt(1.5)) nm` 的理想四分之一波膜运行 `SurfaceCoatingAnalysis` 的角度扫描，核对法向 `(S+P)/2` 反射为 0、透过为 1，且离轴反射上升。这贯通了薄膜模型→表面交互→分析系列链路，不只是直接调用薄膜求解器。
- **面形公差**：`WORKFLOW-TOL-06` 对球面后表面施加 Fringe-Zernike 面形公差，核对几何实例被替换、口径内矢高实际改变且有限，`Revert` 后恢复原始几何实例。
- **像元孔径与相机辐射度**：`LAB-CAMERA-02` 核对 2×2 像元采样输出尺寸、填充因子/有效面积电荷缩放、Gauss 节点权重和为 1 且严格位于实际有效方形内；`LAB-CAMERA-03` 核对相同噪声种子逐样本可重复、不同种子产生不同 raw DN、噪声开启与参考 RAW 路径分离、期望光电子数组不被噪声改写；`LAB-CAMERA-04` 从均匀线性 RGB 场推入 Camera SensorPipeline，按 `E = linear·irradiance·pixelArea·exposure·λ/(hc)·QE` 与 Bayer 通道逐像素核对光电子数。
- **其他采样/坐标**：`CORE-SAMPLE-02` 核对 4×4 等面积矩形网格仅保留圆内 12 个中心并保留逐点反射对称、权重为 1，1×1 仅为中心且零采样轴被拒绝；`CORE-COORD-02` 用两个带平移/旋转的全局坐标系核对 `MoveWithFrame` 的旧/新坐标系点与方向映射协变。
- 另扩充既有测试：`CORE-WAVEOPT-01` 增加矢量角谱均匀 X 偏振平面波传播的保持检查；`CORE-GAUSS-01` 增加 `M²=4` 时光束半径/派生腰斑/发散角乘 2、嵌入瑞利长度不变的检查。用例数不变。

新增门禁全部通过，没有新的已确认产品缺陷；唯一保留失败仍为下方 F2。

## 上一轮新增覆盖（63 → 76 项，13 个新用例）

- **近轴与交互**：`CORE-PARAXIAL-02` 核对主面/节点重合、主面对单透镜中心的对称、前后焦距与 `-A/C`、`-D/C` 的关系；`CORE-THINLENS-01` 直接调用薄透镜真实光线交互，核对 `u_out = u_in - y/F`、`v_out = v_in - x/F`；`CORE-APERTURE-02` 核对 EPD 与 F-number 孔径互相推导。
- **优化与 merit**：`WORKFLOW-OPT-05` 对优化器目录中全部 5 种规范实现运行同一一维二次目标，均报告成功并接近根；`ANALYSIS-MERIT-01` 核对 `EFFL`/`REAY` merit operand 与公开近轴 EFL、直接追迹像面高度一致。
- **非序列独立场景**：`NSC-SCENE-01` 自行构造 `SourcePoint` 半角 30°、8 条 Sobol 光线和 `DetectorRectangle`，核对 8 条分支全命中、总探测功率 1 W、八项分支各 1/8 能量、全部落点位于 z=5 平面且不超过 `5·tan30°` 半径、吸收/逃逸/截断均 0、100×100 探测器像素功率和为 1。
- **更多分析入口**：`ANALYSIS-SEQ-02` 在 Cooke 三片式上扩展运行 34 个分析入口（MTF 家族、PSF/Huygens/截面、OPD、干涉图、质心/最佳拟合球波前、Jones/偏振族、表面矢高/曲率/斜率/相位、离焦、RMS 扫描、色焦移/倍率色差/轴向像差、畸变、渐晕、辐射强度），检查 Success、有限曲线和数值表，并确认未知分析名被明确拒绝。与 `ANALYSIS-SEQ-01` 的 12 项合并覆盖 45 个不同分析名。
- **公差/多配置/物理光学**：`WORKFLOW-TOL-05` 应用表面条纹 Power 公差到球面，按 `c_new = c_old + λ fringes / r²` 手算新半径并核对恢复；`WORKFLOW-MCE-03` 用原生 `MultiConfigurationOperand` THIC 行核对基配置传播、非基配置断开链接后的独立编辑以及 CRVT 曲率→1/R 半径转换；`CORE-WAVEOPT-01` 以 16×16 均匀场验证标量角谱传播保持单位振幅并施加精确的 `exp(i k d)` 相位。
- **新几何与实验室入口**：`CORE-GEOM-03` 核对环形面两主子午线分别还原为切向/弧矢球面；`LAB-CAMERA-01` 用已知光电子数走相机传感器流水线，核对 5000e- 满阱、0.5 DN/e- 增益、黑电平 64 的 ADC 输出 `[64,114,564,2564]`、饱和计数及 Bayer 相位；`LAB-COATING-01` 用 CoatingDesign 示例实验解析 `H L^2 (H L)^2`，核对七层展开顺序和每层 `λ/(4n)` 物理厚度，并验证配组错误拒绝。

这些新增门禁均通过。没有发现新的已确认产品缺陷；唯一保留失败仍为下方 F2。

## 前一轮新增覆盖（32 → 63 项，31 个新用例）

新增用例的共同原则仍是：自建光学输入、公式或守恒量做预期，不引用产品既有测试夹具/断言；Core 与 Application 仅用公开类型。

- **Fresnel/薄膜**：Fresnel S/P 振幅互易（`CORE-FRESNEL-03`）；S/P/非偏振平均与吸收膜 R+T+A（`CORE-FILM-03`）；斜入射四分之一波厚度的法向波矢公式（`CORE-FILM-04`）；膜厚解析导数对中心差分（`CORE-FILM-05`）；薄膜光谱网格、峰值和 FWHM 自洽（`CORE-FILM-06`）。
- **材料/几何/坐标/高斯/切趾**：Cauchy 与 Sellmeier 色散公式及异常数组拒绝（`CORE-MATERIAL-02`）；偶次非球面法线梯度与球面求交方程（`CORE-GEOM-02`）；带旋转的坐标正反变换与长度保持（`CORE-COORD-01`）；自由空间高斯束半径、波前半径、瑞利长度和发散角闭式（`CORE-GAUSS-01`）；Gaussian/CosineSquared/Zemax 切趾解析曲线（`CORE-APOD-01`）。
- **波前/Zernike/偏振/孔径**：Zernike Fringe 之外的 Standard 和环形遮蔽拟合恢复（`CORE-ZERNIKE-02`）；重心参考去除 piston/tilt 后的 RMS/PV 直算（`CORE-WAVEFRONT-02`）；Jones 光瞳中心的对角对称、零交叉极化和单位圆外无效掩码（`CORE-JONES-01`）；两个裸界面的偏振功率透过乘积与轴上旋转对称（`CORE-POLAR-01`）；指定物理口径外的光线被渐晕（`CORE-APERTURE-01`）。
- **衍射/MTF/采样**：焦点固定采样 128/256/512 圈入能量收敛（修订后的 `CORE-ENERGY-02`）；Huygens 非法 numRays/imageSize/pitch 拒绝（`CORE-DIFFRACTION-04`）；轴上圆瞳 MTF 截止频率 `1/(λF#)` 且焦面单调（`CORE-MTF-03`）；确定性均匀圆盘瞳孔样本的重复性、权重和与单位圆约束（`CORE-SAMPLE-01`）。
- **优化/公差/多配置**：带有效边界约束的 DLS 边界最优（`WORKFLOW-OPT-03`）；在真实单透镜后表面半径上优化 EFL 目标并核对报告 merit（`WORKFLOW-OPT-04`）；固定种子随机公差可重复并恢复原状态（`WORKFLOW-TOL-03`）；两阶段补尝器只优化本阶段变量且不扰动前一阶段结果（`WORKFLOW-TOL-04`）；多配置显式断开链接后的基配置传播（`WORKFLOW-MCE-02`）。
- **持久化/交换/归档**：复杂内置系统的真实 JSON 文本往返（`WORKFLOW-SERIAL-02`）；`OpticJsonStore` 经磁盘原子写入和读回（`WORKFLOW-SERIAL-03`）；`.txt`/`.seq`/`.len` 顺序文本格式往返（`WORKFLOW-EXCHANGE-02`）；ZMX 对多视场、多波长、stop、半口径和 conic 的往返（`WORKFLOW-EXCHANGE-03`）；原生 STAROPT 保存/读回及单文件 `.starpack` 创建、检查、资源恢复与工程重开（`WORKFLOW-ARCHIVE-01`）。
- **非序列与分析入口**：NSC 能量各项非负及总账守恒（并入 `NSC-TRACE-01`）；106 个内置非序列示例 SHA-256 全量核对（`CATALOG-NSC-01`）；在 Cooke 三片式上运行 12 个常用分析入口（Cardinal/Seidel/Spot/Ray Fan/Field Curvature/RMS vs Field/Wavefront/Zernike/FFT PSF Cross Section/Surface Sag Table/Relative Illumination/Paraxial Gaussian Beam Data），核对 Success、有限坐标/数值和未知分析名拒绝（`ANALYSIS-SEQ-01`）；Application 默认自适应圈入能量对严重离焦返回 Unavailable、对焦面成功（`APP-ENERGY-01`）。

新增用例编写时出现的失败都先作为测例输入/预期问题复核，而非直接归因产品：例如 `CreateBlank` 只有两个面不能作为“经过一段距离后的高斯束”；`SemiDiameter` 默认只是绘制/标称口径，必须设置 `SemiDiameterDefinesPhysicalAperture` 才成为物理渐晕；未对焦 MTF 不应要求随频率单调；DLS 的 `Operand.Target` 已在求解器内执行 `value - Target`，测例的 `Evaluate` 不能再预先减去目标。修正这些独立测试输入后，新增 31 项全部通过，没有把产品问题或真实计算失败用宽容差掩盖。

## 非失败备注

在有 stop 且对焦的单透镜上，Huygens 与 FFT PSF 的 RMS 半径在相同像素网格下仍差约 18%（Huygens 采样从 32 提到 256 后）；这一差异没有保留为断言，可能与 FFT 高采样/波前采样约定有关，需主线确认后再决定是否纳入独立门禁。

## 范围声明

- 本轮只新增/修订 `independent-tests/` 下的独立测试、说明和结果记录；未改动 `src/`、`tests/`、应用资源或产品构建脚本，`git diff` 为空。
- 独立测试现直接使用 Core、Application 的公开 API，以及 Application 依赖的 CameraImaging、CoatingDesign 实验室引擎的公开类型；不调用 UI 或任何既有产品测试/夹具。
- 完整套件退出码为 1 是因为仍保留了已确认的 `CORE-DIFFRACTION-03`。
