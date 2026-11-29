# Afocal Riflescope：能量、照明与成像 15 项复核

本组原始镜头为 `src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal/Afocal Riflescope.ZMX`，SHA-256 为 `36db5e0bd00f9435dbd0495d0bff5f5ccfa121ae95114dc75b11efdccf66570b`。逐项机器可读结论见 `audit-energy-imaging.json`。原图、原生 CFG 与原生截图均保留；本次没有操纵或重新捕获原生软件窗口。

| 索引 | 输出 | 结论与原因 |
|---|---|---|
| 18 | Encircled Energy | 设置差异：产品使用 mrad，原生使用角分；原自动范围、取样与参照也不同。`encircled-energy-aligned.png` 使用 10 角分对应的 2.908882086657216 mrad 范围，并保留当前角主光线参照。没有原生逐点数据，不宣称数值认证。 |
| 19 | Diffraction Encircled Energy | 已修复角窗口和真实瞳孔加密恢复。正式 Runtime Automatic 原 0–5 mrad、全 3 场×3 波长在 dense 512/1024 两档相位解析，RMS 0.000497958 < 0.001；使用 16,760,832/100,000,000 nominal cells。请求 64 与实际 physical 1024 分别显示，Fixed 64 保留诊断。 |
| 20 | Geometric Line Edge Spread | 实现错误已修复：无焦光线坐标原本已经是 mrad，却被再次乘以 1000 并标为 µm。现在按真实角坐标建立直方图，5 角分对应半宽 1.454441043328608 mrad。原生两面板与产品同图双曲线仍是表示差异。 |
| 21 | Extended Source Encircled Energy | 原图使用修复前的稀疏点源替代面积源，并误乘无焦坐标。最新共享 Core 按真实发光面积取样、保留 mrad。产品默认均匀方形源宽 0.25°；原生 CFG 实际选择 LETTERF.IMA、宽 3.5355339059327378°。专项图对齐字母源与 2000 角分角范围，另保留产品默认结果。 |
| 44 | Relative Illumination | 两侧均不适用。原生截图写“无法计算相对照度…”，产品说明需要有限像共轭。不能把原始瞳孔投影面积改名为无焦相对照度。 |
| 45 | Incoherent Irradiance | 缺少同输入原生映射/截图。本次导出当前结果用于追溯，不能据此声称一致或原生不支持。 |
| 46 | Radiant Intensity | 缺原生映射。当前为 ±15°角窗内 W/sr；中央截面取全局 Y=0，离轴主峰不一定穿过它，近零中央截面不等于无光线。 |
| 57 | Contrast Loss Map | 缺原生映射。当前为 97×97 瞳孔点对子午/弧矢对比度的贡献，单色 0.587 µm、实际频率约 0.343 cycles/mrad，不能拿另一种 MTF 面图代替。 |
| 65 | Image Simulation | 缺原生输入与图；当前显式要求相对照度权重，在无焦系统被同一物理前置条件拒绝。保留诊断和权重设置。 |
| 66 | Geometric Image Analysis | 同上；内置源、实际光线核和相对照度权重不能与未提供的原生图直接比较。 |
| 67 | Geometric Bitmap Image Analysis | 同上；没有同一位图源和原生结果。 |
| 68 | Light Source Analysis | 缺原生映射。当前委托归一化角辐射强度分析，65×65 角网格；没有物理依据将其改成有限像方能量图。 |
| 69 | Partially Coherent Image Analysis | 缺同源原生输入与图；无焦相对照度权重前置条件明确拒绝。没有关闭权重来伪造输出。 |
| 70 | Extended Diffraction Image Analysis | 缺同源原生输入与图；当前默认同时请求相对照度权重，保留明确不可用诊断。 |
| 71 | Jones Pupil | 表示/输入差异：产品绘出完整 Jones 矩阵四个复分量的实/虚部；原生绘出固定 Jx=0、Jy=1 输入下的矢量/椭圆。热图、特定偏振矢量及整瞳透过率是不同物理读数。 |

## 本次代码与回归边界

`GeometricLineEdgeSpreadAnalysis` 按像方类型选择 mrad 或 µm，连同 typed axis 与数值元数据一致修正；参数页半宽标签按系统类型显示。

无焦衍射累计能量高档窗口与既有全 FFT 共用同一出瞳直径、波长相关网格间距和非零场投影椭圆伸长。窗口内使用独立 Fourier 频点，窗口外总功率及完整图像质心通过同一离散瞳孔的 Parseval 总功率和解析 Fourier 一阶矩获得。各波长只组合强度；谱权重、理想峰归一化和标量振幅插值沿用原路径。没有把裁剪窗口重新归一化为 1，也没有放松相位阈值、收敛误差或资源预算。

新增测试覆盖无焦 mono/poly、非零场投影、chief/centroid、角坐标平移不变、相位保护与有限像方回归。低档全 FFT 和受限窗口同节点比较仅验证有限和实现等价，不能代替独立加密收敛。

`energy-imaging.trx` 是一次 VSTest 测试宿主连接超时记录，不能计为测试通过。直接调用实际 xUnit 测试方法的证据分开保留：`checks.json` / `checks-direct.log` 为原工作流 8 项；`checks-bounded.json` / `checks-bounded.log` 为 15 项窗口、dense、相位及有焦回归；`checks-pixel-spectral.json` / 同名 `.log` 为额外 4 项低采样/PixelArea vertex、有限主周期与非等权/重排波长断言，共 19 项。`checks-factory-guards.json` / 同名 `.log` 另记录 Fixed 64、Automatic 明确上限 64、取消及输入不变检查。正式全源 Runtime 成功运行另列，不混入这些小档检查计数。

## 正式 Runtime Automatic 全源证书

`ee-runtime-automatic-default.json` 是本任务自有探针调用真实 `WorkbenchRuntime.BuildAnalysisData("Diffraction Encircled Energy", null)` 的正式结果；开始/结束为 2026-11-21 19:57:14 / 20:01:13 +08:00。输入仍为菜单中的原始镜头，所有 3 视场×3 波长保留，原自动范围固定为 0–5 mrad，NumPoints=401，参考为质心。原生截图使用 10 角分，约为 2.908882 mrad；本次保留产品真实默认范围，没有为匹配截图收窄认证域。

| 阶段 | 档位 | 最大相位步 / 波 | 相位通过 | 对上一档 RMS 变化 |
|---|---:|---:|---|---:|
| 原请求兼容网格 | 64 | 1.9359647976 | 否 | — |
| 固定物理支持的 dense 候选 | 128 | 0.9537676806 | 否 | — |
| 同上 | 256 | 0.5625254656 | 否 | 0.0080972992 |
| 同上 | 512 | 0.2909339595 | 是 | 0.0020532253 |
| 同上 | 1024 | 0.1480308295 | 是 | 0.0004979579 |

512/1024 两档相位均通过原 0.5 波界限，最终 RMS 小于原 0.001 目标；最大绝对变化仍如实保留为 0.0022506093，不冒称逐点误差小于 1e-7。该协议的判定、全域/源指纹保护和 100,000,000 总预算未改，实际用量 16,760,832。返回 1024 physical 档，名义兼容网格和固定物理支持的 dense 采样是不同约定，不能把同一个数字当成相同实际密度。

最终读窗间距为 0.0120459895872 mrad，833 像素宽。各色实际受光节点和存储宽度完整记录在正式 JSON 的 `IlluminatedFourierPupilNodes` / `StoredFourierPupilWidths` 中。各波长只组合强度，保留完整独立 Fourier 图像的总功率与功率加权质心，未把窗口末端归一化成 1。

开始前实际加载的 Source/Core/Application/Probe SHA-256 和物理指纹见 `ee-runtime-automatic-default-run-identity.json`；Core 为 `836157a9…ca9a97`，Application 为 `e44d44f5…17f71d`，均已与 Stage9 默认 App 副本逐字核对。`probe-runtime-source.cs.txt` 的 SHA-256 与该身份记录中的 ProgramSha256 一致。每档真实曲线、全部 12 个相位结果及步骤写入 `checkpoints/runtime-automatic-default/`，完整日志为 `ee-runtime-automatic-default.log`。正式运行的启动身份和逐档证据均在计算时写入。

Stage10 最终默认 App Release 构建通过 0 警告/错误，只追加轴标签去重。新图由同一正式未舍入 Data 重放实际 AnalysisPanel，图签使用既有 `DiffractionEnergySummary`，请求 64 / 实际 1024 / RMS 0.0498% / 目标 0.1% 明确显示；mrad 与有焦 µm 由 typed 单位生成。重放仅通过共享标签方法更新显示文字，原始正式 JSON 和曲线点保留。该证书是数值自收敛，原生没有逐点数据，本组不宣称原生数值一致性认证。

## 历史兼容网格高档复验

原文件、全 3 视场×3 波长、64 起步、10 角分固定完整半径域、Adaptive 上限 2048，沿用 0.5 波相位界限、相对 RMS 0.001 / 绝对 1e-7 精度，以及 100,000,000 nominal-pupil-cell 总预算。原始报告见 `ee-angular-window-adaptive-2048.json`，运行日志见同名 `.log`；源码及所加载 DLL 身份见 `angular-window-source-identity.json`。

| 采样 | 最大相位步 / 波 | 相位通过 | 对上一档 RMS 变化 |
|---|---:|---|---:|
| 64 | 1.9359647976 | 否 | — |
| 128 | 1.5962785912 | 否 | 0.0309100641 |
| 256 | 1.0944700235 | 否 | 0.0113688954 |
| 512 | 0.8855201431 | 否 | 0.0044539885 |
| 1024 | 0.6528907216 | 否 | 0.0055292578 |
| 2048 | 0.4647058004 | 是 | 0.0037940487 |

该历史 expanded 路径在 2048 与上一档的最大绝对变化为 0.0110792721，未建立两档已解析收敛；累计使用 67,092,480 nominal cells，下一 4096 档本身需 201,326,592，超预算。这是采用 dense 早恢复的原因，不能把该旧路径的失败当成最终产品仍不收敛，也不能提高预算来掩盖实际密度增长过慢。

`ee-adaptive-2048-before-fix.log` 保留修复前的有限像方 guard 异常；当时异常并不是超时。本次修复后已正常返回带完整收敛报告的 Unavailable。

`explicit-domain-probe-cpu-cancelled.log` 是一次 10 角分探针的 420 秒 CPU 截止，取消点位于实际 stop aiming 追迹，不能当成数学失败或未收敛。另一个 `ee-angular-dense-auto-domain-adaptive-1024.json` 早期成功结果没有启动时身份记录，只作为支持证据；最终结论使用上方自有 Runtime 正式链，不用来源未核实的运行替代它。

## 专项截图

- `encircled-energy-aligned.png`：10 角分同范围的几何累计能量。
- `diffraction-encircled-energy-recovered.png`：正式全源 Automatic 0–5 mrad 数据的实际面板和共享图签。
- `line-edge-spread-fixed.png`：修复后的 ±5 角分线/边缘扩散。
- `extended-source-default.png`：保留产品默认均匀面积源。
- `extended-source-aligned.png`：LETTERF.IMA 同源专项对比。字母源只复用现有源文件，没有运行该目录下的其它镜头。

对应 JSON 保留实际输入、范围、采样和曲线点；`*-latest.json` 是本次当前实现的原始输出。每一项证据路径和状态均在审计 JSON 中对应原索引。9 项缺失原生参照、1 项不适用、1 项表示差异、1 项设置差异与 3 项修复分别记录；不把缺少参照说成一致或原生不支持。
