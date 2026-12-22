# 单透镜可加工性分析（Lens DFM）

[Core 入口](../src/OpticalSystemDesign.Core/LensDfm/LensManufacturabilityAnalyzer.cs)对稳定的顺序处方执行只读分析。调用方在分析期间应保持输入和配置不变。支持单面、单片和按处方顺序逐片分析，包括胶合件中的各片。桌面入口见[可制造性评估](MANUFACTURING_DRAWINGS.md)。此版本没有优化器注册、组装分析、整机公差追迹或处方写回。

## 调用

```csharp
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.LensDfm;
using static OpticalSystemDesign.Core.LensDfm.LensManufacturabilityAnalyzer;

var cfg = DfmConfig.Load("PrecisionGlass");
var s1 = new OpticalSurface { Number = 1, Material = "N-BK7", Radius = 26,
    Thickness = 5, SemiDiameter = 9, MechanicalSemiDiameter = 10 };
var s2 = new OpticalSurface { Number = 2, Radius = -26,
    SemiDiameter = 9, MechanicalSemiDiameter = 10 };
var input = new LensManufacturabilityInput(s1, s2) { ObjectId = "example/L1", Allowance = 1 };
var one = AnalyzeLens(input, cfg);
var face = AnalyzeSurface(s2, cfg, rear: true);
var fast = AnalyzeLens(input, cfg with { Mode = DfmMode.Fast });
var hard = fast.Assessment.HardFailure;
var objective = fast.Assessment.Penalty;
var json = DfmExport.ToJson(one);

// 实际应用传入稳定的 Optic 快照。没有明确外径的元件会报告缺失。
var system = Optic.CreateDemo();
var all = AnalyzeAllLenses(system, cfg);
// 下列外径仅为内置示例的演示输入，生产系统应提供实际图纸尺寸。
var sized = AnalyzeAllLenses(system, cfg,
    lens => lens with { Diameter = lens.LensNumber == 1 ? 27 : 23 });
var csv = DfmExport.ToCsv(sized);
var batchJson = DfmExport.ToJson(sized);
```

可用第三个参数 `configure: lens => lens with { ... }` 按片补充已知的外径、唯一标识、工艺要求、真实夹具接触直径及检测口径。默认标识由系统名与原始面号组合，非跨编辑的永久 GUID。光学模型和接口长度始终用 mm，编辑器单位只影响显示。外部数据在调用前乘以 `LensLengthUnit.Millimeters()` 转换一次。角度为 rad，带 Degrees 后缀的量为度。

[输入和结果类型](../src/OpticalSystemDesign.Core/LensDfm/DfmContracts.cs)中，Geometry 保存径向厚度和交点，Surfaces 保存面形、曲率、拟合结果和剖面，Checks 逐项给出规则、值、阈值、单位、余量、危险位置、来源和状态。MessageKey 和 AdviceKey 为可本地化键，调用层可按 RuleId 与数值组织文案。CSV 每行对应一个检查，JSON 另含完整曲线。快速模式减少采样并省略分布数组、材料、设备候选、镀膜和组合公差，仍保留几何检查、拟合、定心、理论检测需求和已计算规则的惩罚。快速结果只用于初筛。

## 口径与几何约定

- 局部光轴沿 +Z，曲率中心在顶点右侧时 R 为正。使用原生 IGeometry.Sag 和共享的旋转面一、二阶导数。平面沿用项目的零半径及无穷远约定。缺失、无穷斜率、零曲率对应的无穷半径通过可空数值及关联检查表示，半球保留 90°。
- D 优先取显式直径，其次取最大明确机械半口径的两倍。只有单侧尺寸或由 ChipZone 推得时标记估算。只有净半口径时报告 Unknown。CA1 和 CA2 分别取显式通光直径、圆形物理光阑直径或两倍 SemiDiameter。加工直径 Dp = D + ΔD，默认的 1 mm 为直径总余量，单边 0.5 mm。显式的 0 是有效输入。
- 普通面按连续曲面计算。指定 FlatFromRadius、明确的预留边界或较小的单侧机械半径时，在边界外保持该处矢高。已知非平面外环不能按平边输入。实数域要求 1 − (1 + K)c²r² ≥ 0。加工区失效保留成品几何结果。
- T(r) = CT + Sag2(r) − Sag1(r)。ET = T(D/2)，加工边厚为 T(Dp/2)。分别记录两面净口径处厚度、成品区极值、加工外环最小值、厚度变化和交点。自适应细分加入区段边界，按 T″、T′ 的变号位置细分和二分寻根，再检查 T 的零点和极小值。有限搜索不构成连续域数学证明。
- 径厚比分别为 D/CT、D/ET、D/Tmin。厚度比为 Tmax/Tmin，相对变化为 (Tmax−Tmin)/CT。材料数据有效时输出 B = Et³/[12(1−ν²)]，E 用 MPa，B 用 N·mm。等厚板值仅用于相对比较。
- 表面斜率 s = dz/dr，倾角为 atan(|s|)。取前面方向因子 q = +1，后面 q = −1。按需求的凸面锐角约定输出 EdgeAngle = π/2 − q atan(s)，同时输出由柱面沿材料内部到切线的实际夹角 MaterialAngle = π/2 + q atan(s)，两者互补。倒角由径向内缩 w、相对径向的角度 β 定义。切线段从 r₀ = D/2 − w 处起，切深 h(r) = q[Z(r₀)−Z(r)] + (r−r₀)tan β。检查全切段、净口径侵入和两面切后余高。未给倒角时不假设零倒角。
- CA/D 和 (D−CA)/2 分开检查。球面按 |R|/D、|R|/CA、|R|/Dp 记录，归一化矢高为 |Sag(D/2)|/D。弧长为 ∫ds，回转面积为 ∫2πr ds。球面使用解析值，其余使用径向折线积分。
- 钟形夹具 Z = |D1/R1 − D2/R2|，平面项为零。D1、D2 优先取 ContactDiameter，使用净口径估算时标记 Estimated。双球面球心距 L = |R1 − R2 − CT|，轴向敏感性为 atan2(ΔCenter,L)。默认 0.001 mm 是示例扰动。完全同心时报告 Concentric，方向不唯一。非球面不套用顶点球心结论。
- 非球面最小二乘 BFS 在指定 FitDiameter（默认 CA）上拟合有符号曲率，使用等径向权重或面积权重 r，允许移动顶点时用加权平均残差求活塞量。偏离为 z − zBFS − offset，报告有符号剖面、绝对峰值和位置、PV、RMS、斜率及二阶导数。与现有最小去除体积拟合使用不同目标函数。
- 子午曲率为 z″/(1+s²)^(3/2)，弧矢曲率为 s/[r√(1+s²)]。光滑轴心取极限，带一次项的尖点标记曲率未知。曲率变号判定拐点。局部凹面半径与最小刀具半径及安全余量比较仅作初筛，不提供三维刀具干涉认证。

## 材料、工艺及检测

显式 Properties 优先，其次按完整材料名查配置 Materials，最后读取已绑定且名称匹配的目录玻璃热膨胀数据。材料配置须含 Source，可分别配置冕牌、火石、高折射率、氟磷酸盐、熔融石英、CaF2、MgF2、蓝宝石和其他晶体。未提供的物性保留未知。CaF2 单列晶向、解理、薄边、热应力、划伤和亚表面损伤复核。没有从折射率推导机械常数。

Requirements、Capability.Tolerances、Capability.Uncertainties、Tight 以 ToleranceKind 为键，依次为设计允许量、供应商可达到的最小允许量、测量不确定度及组合风险的严格阈值。尺寸项均为非负单侧绝对允许量，表面 PV、RMS、粗糙度和中频误差用 mm，定心和楔角用 rad，均匀性无量纲，应力双折射用 nm/cm。划痕和麻点分别按同一分级体系比较，等级不计算 U/T。能力裕量 = 设计允许量 − 能力值，测量比为同单位 U/T。Tight 未配置时不猜测严格程度。

固定圆锥系数和附加项，分别在 R1、R2 上下限副本上重算矢高，对外径和加工余量允许的半径区间搜索边厚极值，并叠加 CT 最不利偏差。未提供的公差变化按固定参数处理。检查边厚独立要求与极限叠加的冲突。仅覆盖独立对称公差的几何包络，非概率良率。跨零半径、无法保持同一分支或尚未支持的半径扰动会单独报告。

空气中球面反射检测 NA = 检测直径/(2|R|)，R 数 = |R|/检测直径。保留 CA 所需值，另按 TestDiameter 计算。候选镜头需满足 NA、口径、行程和凸面工作距离，缺失能力不算通过。几何筛查以 |R| 为行程及凸面工作距离需求。非球面记录 BFS 与曲率，CGH、轮廓仪、拼接和非零位仪器验收尚未接入。

平行定向沉积的相对厚度由 cos θ 估计，变化为 1 − cos θmax。结果不预测实际均匀性。仅对平行平板单面薄膜且有完整弹性及膜层输入时提供 Stoney 参考曲率 6(1−ν)σtf/(E t²)，膜厚用 mm，应力用 MPa。变厚度、双面膜和曲面不作这一推断。

## 规则与输出

[完整 JSON 配置](../src/OpticalSystemDesign.Core/LensDfm/profiles.json)随 Core 嵌入。外部文件用 `DfmConfig.Load("CustomVendor", path)` 加载。Defaults 与 Profiles 中选定项按属性递归合并，数组整体替换。内含 PrecisionGlass、SmallDiameter、LargeDiameter、FusedSilica、CaF2、CustomVendor。除给定经验值外，尺寸范围、材料属性和供应商能力留待配置。Class 可取 Commercial、Precision、HighPrecision、Custom，仅表示来源分类。配置应更新 Version、Source、Scope 及 Capability.Source。

下例为可放入 Profiles 的合成测试片段，数值仅用于演示配置语法，无供应商含义。

```json
{
  "Example": {
    "Version": "example-1",
    "Source": "Synthetic example",
    "Scope": "Software tests only",
    "Rules": {
      "CenterThickness": { "Lower": 1, "Scale": 0.2 },
      "EdgeAspect": { "Upper": 25, "Scale": 5 },
      "MinimumAspect": { "Upper": 30, "Scale": 5 },
      "RadialMargin": { "Lower": 0.5, "Scale": 0.1 },
      "AsphericDeparture": { "Upper": 0.2, "Scale": 0.1 },
      "DepartureSlope": { "Upper": 0.1, "Scale": 0.05 },
      "LocalCurvatureRadius": { "Lower": 2, "Scale": 1 },
      "TestNA": { "Upper": 0.4, "Scale": 0.1 }
    },
    "Capability": {
      "Source": "Synthetic equipment",
      "Class": "Custom",
      "MaximumDiameter": 60,
      "MinimumToolRadius": 2,
      "Tolerances": { "CenterThickness": 0.04 },
      "Uncertainties": { "CenterThickness": 0.005 },
      "Objectives": [{ "Id": "fixture", "NA": 0.5, "Diameter": 30, "WorkingDistance": 65, "Travel": 80 }]
    },
    "Tight": { "CenterThickness": 0.025, "SurfacePV": 0.0002 }
  }
}
```

规则按度量的 RuleId 绑定。Scale 必须正，Weight 非负，Enabled 控制启用。上下限分别用 max(0, (L−x)/Scale)² 和 max(0, (x−U)/Scale)²，乘权重，同一面同 Group 只取最大惩罚。Boundaries 递增，Ratings 比边界多一个。下限型在边界取右级，上限型取左级。重设分档时同时更新限值和分档，或同时将两个数组置空。没有经验限值的原始数值可正常输出，不能据此证明工艺合格。

Assessment 按最严重风险分级，A 表示已评估项未发现风险，B 为一般风险，C 需专项评审，D 为几何或配置工艺硬约束失效。几何错误和已确认的硬限制单列 HardFailure 并加有限 HardPenalty。只有缺失或不支持且没有有效几何时不判 A。Preliminary 为真时所有等级均为初筛。Coverage 表示已返回且适用的检查项中有结论的比例，快速模式不含跳过的项目。分类与 RuleId 区分成品失效、加工余量失效、设备不足、资料缺失和不适用。

## 支持范围与验证

### 变更文件

- [LensDfm](../src/OpticalSystemDesign.Core/LensDfm) 新增 DfmContracts.cs、DfmConfig.cs、profiles.json、DfmEvaluation.cs、LensManufacturabilityAnalyzer.cs、RadialFace.cs、LensGeometry.cs、SurfaceGeometry.cs、ProcessChecks.cs、ToleranceChecks.cs。
- [Core 项目](../src/OpticalSystemDesign.Core/OpticalSystemDesign.Core.csproj)嵌入默认配置。[SurfaceDifferentialMetrics.cs](../src/OpticalSystemDesign.Core/Services/SurfaceDifferentialMetrics.cs)将既有旋转面导数方法开放给同程序集调用，公式保持不变。
- [应用服务](../src/OpticalSystemDesign.Application/Services/PrescriptionService.LensDfm.cs)在处方副本上评估，向[单片分析页](../src/OpticalSystemDesign.App/Panels/LensDfmView.cs)提供逐片结果、剖面采样和 CSV 导出。[图形控件](../src/OpticalSystemDesign.App/Panels/LensDfmPlot.cs)将半径对应到两张图的坐标。[面板测试](../tests/OpticalSystemDesign.Tests/ManufacturabilityPanelLayoutTests.cs)验证选片、临时外径、图表联动和几何筛查。

### 适用范围

支持平面、球面、圆锥、偶次与奇次非球面、Forbes Q、Forbes 法向斜率、径向归一化多项式和矢高连续的双区面。Forbes 和径向归一化多项式采用数值微分。光栅只评估基底。自由曲面、柱面、环曲面、非圆孔径、偏轴、倾斜、反射面、不连续台阶等返回 Unsupported。额外外缘结构当前只支持指定平环和直线倒角。

[几何验收](../tests/OpticalSystemDesign.Tests/LensDfmTests.cs)覆盖需求中的 14 类场景。[工艺与配置验收](../tests/OpticalSystemDesign.Tests/LensDfmProcessTests.cs)覆盖倒角、保护边、材料、极限状态、设备筛选、外部配置、快速模式和数值回归。

```powershell
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --filter "FullyQualifiedName~LensDfm|FullyQualifiedName~Manufacturing|FullyQualifiedName~Manufacturability|FullyQualifiedName~BestFitSphereOperand|FullyQualifiedName~OpticalDrawing"
```
