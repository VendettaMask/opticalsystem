# Afocal Riflescope：MTF、PSF及波前 26 项核查

输入为内置 `Afocal/Afocal Riflescope.ZMX`，SHA-256：`36db5e0bd00f9435dbd0495d0bff5f5ccfa121ae95114dc75b11efdccf66570b`。范围为图库序号 30–39、48–56、58–64；逐项结论、历史设置、原图和新图路径见 [audit-diffraction.json](audit-diffraction.json)。已逐图查看现存原生/当前图，未操作原生程序、重拍原生窗口或修改光学处方。

## 已确认并修复的问题

1. **无焦扫描默认频率仍使用焦内数值。** 旧 Fourier 频率 0 按既有语义回退 50，另外两种离焦默认 20/50，视场扫描默认 10…60；在这里代表 cycles/mrad，均远高于约 6.8597 cycles/mrad 的主波长截止，得到全零图是设置错误。App 仅在用户未指定参数时，离焦扫描取真实角截止的 10%；视场扫描取截止的 1%、2.5%、5%、10%、25%、50%。公开尺度桥接复用共享出瞳物理定义；未按镜头名分支。显式保存的 0、20、50 和自定义频率保持原语义，没有夹限。焦内默认不变；无效处方打开参数面板仍可返回可诊断的缺省 0。通用结果行也改为从本次数据读取真实频率/离焦单位，修复图轴正确而图下注释仍写 cycles/mm、±mm 的问题。
2. **普通 FFT MTF 的 Automatic 路径不应一概排除无焦。** 固定 64 原请求仍有局部相位风险，必须保留 Unavailable；相同完整物理频域经 64→128→256→512 独立加密后，256/512 均通过原 0.5 波相邻节点检查，最终全 3 视场×3 波长 RMS 变化 `0.00031952571785201663 < 0.001`。已仅为普通 MTF 开放既有 Automatic 恢复。1024 和 2048 上限的显式 Adaptive 复验均返回 512，未改变局部相位、结果 RMS 或工作预算限制。
3. **Foucault 默认错误地禁止无焦模式。** 现在以原复光瞳 FFT→角刀口→逆 FFT 算子计算；角采样间隔为 `λ(mm)/D(mm) × N/Nfft × 1000 mrad`，来自真实出瞳直径，未引入虚构有限焦距。typed mrad 单位传递至结果摘要和图下注释；物理平面角谱模式继续使用 µm。

## 不能直接按截图外形判断的差异

无焦主文档明确说明，PSF 长度坐标改用角度、MTF 改用角频率、离焦改用屈光度；参见 [Ansys Afocal Image Space](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Afocal_Image_Space.html)。本组当前 mrad 与原生角分的换算：`1 mrad = 3.4377467708 角分`；原生 cycles/角分乘此数得到 cycles/mrad。

- 原生 Fourier/Geometric 离焦图的 `0.2000 cycles/角分` 是 `0.6875493542 cycles/mrad`。原生 Huygens 离焦保存的 **20.0000 cycles/角分** 则是 `68.75493542 cycles/mrad`，超过截止；其大于 1 的振荡不能作为需拟合的物理 MTF。
- PSF/表面 MTF/波前常为当前 2D 热图对原生 3D 表面；相机、色标及显示窗均未统一。Huygens PSF 总宽 `6.34 角分 ≈ 1.844 mrad` 与当前 `±0.9223 mrad` 对应；截线峰值约 0.739。FFT 截线则物理显示窗不同，不能把两者当同域数值证据。
- MTF Map 的旧 20 cycles/mrad 与原生 10 cycles/角分都在截止外；零图并非漏算。视场裁剪范围也不同。
- Wavefront Map 的当前显示减去最小 OPD，色标 0…0.3017 波；原生约 −0.2099…+0.093 波，两者 PV 约 0.3017、RMS 约 0.0718 波。这是显示 piston 偏置与相机差异，未改 OPD 参考或物理 PV/RMS。
- 56 Sampled MTF、63 Centroid Sphere Wavefront、64 Best Fit Sphere Wavefront 没有对应原生图，明确为 `missing_native`，不能借别的窗口标为通过。

## 验证证据及实际边界

[checks.json](checks.json) 汇总 **24 个实际通过的直接 xUnit 断言案例，不是 VSTest 结果**。其中 [初轮21例](checks-initial-21.json) 为14个新用例与7个已有物理回归；随后单独执行并通过的3例为：

- `MtfRowsCarryTheActualFrequencyAndDefocusUnits`：无焦结果行 cycles/mrad、±D，三算法视场频率摘要；记录于 [checks-final-small.json](checks-final-small.json)。
- `PartialGeometricFieldFrequencyKeysDoNotDiscardSavedValues`：分别仅保存 Frequency2=20、Frequency6=50，缺省其余频率，显式值均保留；记录于同一小档结果文件。
- `RiflescopeAutomaticMtfValidatesEveryFieldAndWavelengthWithoutRelaxingPhaseGate`：完整3视场×3波长，Fixed64仍Unavailable，Automatic成功、末两档相位已解、原RMS目标0.001不变，原64偏差大于目标；记录于 [mtf-automatic-check.json](mtf-automatic-check.json)。旧无结论长测未计入通过数。

完整 App 构建由主智能体统一串行执行；最终小档断言使用包含 partial-key 修复的最新DLL。构建中的 NU1900 是离线漏洞源访问警告，未将其写成零警告。

[mtf-all-adaptive-1024.json](mtf-all-adaptive-1024.json)、[mtf-all-adaptive-2048.json](mtf-all-adaptive-2048.json) 包含完整原请求域的每个结果节点及相位/误差报告；这是数值自收敛证据，不能描述成原生数值认证。

Foucault 的 [32](foucault-32.json)、[64](foucault-64.json)、[128](foucault-128.json)、[256](foucault-256.json) 独立加密保留实际采样、全功率和 16×16 归一化阴影。相邻阴影 RMS 变化约 0.02986、0.00751、0.00443；刀口透过率约 0.4546，功率变化较小。**恢复适用性不等于默认 32 阴影已收敛**；此原路径没有结果收敛认证，本次未发明阴影阈值、放松 Fourier 检查或将其标为 certified。

本机运行验证仅用共享 C# Core/Application 与离屏 Avalonia，不改变工作中用户界面。所有 `presentation_difference` / `settings_difference` 条目均明确了单位、定义、采样或视窗原因，不将视觉相似误写成严格数值一致。

新图通过真实 App `BuildResultContent` 和服务相同的 `PresentationKind` 绘制。`*-replayed.png` 直接使用本组已完成计算的全部真实 series 节点，当前 Runtime 仅重新格式化元数据，不重新插值、平滑或改变物理数据；对应 `*-replayed-provenance.json` 记录原始数值文件。原生 CFG 为保留的二进制文件，逐项记录 SHA-256；未猜测其未公开字段，带单位设置依据原生图头、图下注释及官方无焦单位契约核对。

PSF 默认成功，但其自动物理输出格随采样改变，显式 Adaptive 保持 Unavailable，要求固定正间距；FFT 截线默认成功、1024 上限未达到既有同域 RMS 目标。这两条无焦 Automatic 未随普通 MTF 开放。
