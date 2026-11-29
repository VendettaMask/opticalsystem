# FFT MTF 选定光瞳复核

OpticStudio 的 FFT MTF 将 Sample Size 定义为瞳面光线网格。分析单独检查采样是否可能引起混叠。桌面现按所选光瞳计算并保留现有 0.5 波相邻相位差检查。内部数值验证接口仍可显式请求多档收敛分析。[OpticStudio FFT MTF 帮助](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/FFT_MTF.html)

## 桌面默认设置的耗时

通过 Release 的 WorkbenchApplication 打开各自的 ZMX，调用面板使用的 MergeSettings 与 RunAsync。向新旧版本提供“验证原采样”、采样 64、上限 256，旧版相对 RMS 目标使用默认 0.001。按原生捕获选择频率范围、视场及波长。每个组合启动独立进程，记录同一文档首次与再次计算的墙钟时间，排除程序启动、文件打开和绘图。自动硬件开启，本机 NVIDIA GeForce RTX 4060。下表为单次观测值。

| 处方 | 旧版首次 | 新版首次 | 新版再次 | 旧／新追迹计数（首次） |
| --- | ---: | ---: | ---: | ---: |
| Beam Expander | 0.753 s，出曲线 | 0.164 s，出曲线 | 0.013 s | 15474 / 3005 |
| Double Gauss 5 degree field | 0.844 s，验证预算不足 | 0.193 s，出曲线 | 0.016 s | 66173 / 3034 |

同样设置关闭 GPU 后，新版光瞳自相关路径的首次耗时分别为 0.154 和 0.195 秒。单独保留 GPU 的完整二维变换但关闭自动验证，两例首次实测为 0.603 和 0.567 秒。最终版桌面自动模式对这两例均使用完整 64×64 复光瞳进行两个方向的自相关，内部零填充到 128，避免为小图初始化 GPU。较大网格的 CUDA 调用通过硬件测试。

## 数值与欠采样

| 处方 | 原生配置与横轴 | 对 OpticStudio 的最大 MTF 绝对差 | 对旧固定 64 的最大绝对差 |
| --- | --- | ---: | ---: |
| Beam Expander | 全部视场、全部波长，至 1.7188733854 cycles/mrad | 0.000033608 | 5.56 × 10⁻¹⁶ |
| Double Gauss 5 degree field | 视场 1、波长 3，至 50 cycles/mm | 0.001072953 | 3.34 × 10⁻¹⁶ |

每例比较原生 API 数据中子午和弧矢各 300 个频率点。扩束镜原生角频率由 cycles/arcsec 换算至 cycles/mrad，两例横坐标最大绝对差均低于 8 × 10⁻¹⁵。最终桌面路径两次运行的曲线与关闭 GPU 的新路径输出完全相同。两组原生参考均为轴上视场。另有离轴 Cooke 系统、独立复数 DFT、自相关方向和复相位的单元验证。

Lens pivoted about a point 在 64×64 的相邻节点最大相位差为 0.59324 波。最终桌面设置在 0.154 秒内给出采样不足和提高采样的提示，曲线数为 0。显式加密验证在回归测试中可恢复该例。未对 OpticStudio 本机运行计时。

## 复验记录

[逐点误差、追迹计数、原生参考位置和曲线 SHA-256 对照](comparison.json)　[46 项定向测试，含物理 CUDA](selected-grid-cuda.trx)

最终 Release 应用和测试在独立输出目录编译，46 项全部通过。正式构建入口检测到应用仍在运行，依照入口规则停止。退出后下次正常启动会根据源码变化重新构建。

计时使用仓库的 FftMtfTiming20261127，参数依次为仓库根目录、处方名与 64，加上 `--gpu --curves`、对应的 `--setting` 参数与输出路径。before、reference 和 desktop-final 分别记录旧版的旧设置、旧版固定采样数值对照及新版桌面自动硬件结果。每份计时 JSON 含最终生效设置、报告、Release Core 哈希及实际设备。相同曲线按原始字节校验后共用一份，逻辑文件名在 comparison.json 的 curveFiles 中索引。
