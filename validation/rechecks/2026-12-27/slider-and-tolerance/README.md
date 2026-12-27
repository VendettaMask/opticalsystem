# 优化变量滑块和顺序公差表核查

Windows x64，2026-12-27。使用默认 Release，测试输出中的 App、Application 和 Core 三个程序集已与默认输出逐个核对 SHA-256。启动检查识别到 95 个示例和 464 个窗口。本次只核查变量范围、处方写回和公差导入与执行流程，未做跨软件光学精度认证。

默认 Release 构建和启动校验通过，0 警告、0 错误。82 项定向测试全部通过，含新增的 7 项回归。离屏测试覆盖切换镜头、切换变量、无改动应用、负间隔修改和恢复、撤销、STAROPT 保存重开及独立公差文件往返。厚度联动测试分别验证了指定调整面及关闭联动时的像面位置。

## 优化变量滑块

通过工作台的打开文件接口逐一读取产品内置的 95 个顺序 ZMX。对每个内部面按旧算法复算厚度上下限。原算法将下限固定到至少 0.001 mm，所以 50 个镜头中的 86 个零厚度和 74 个负厚度无法在滑块上表示。打开窗口本身不写回，直接点“应用”可能写入被截断的值。

使用实际滑块候选生成逻辑，检查各面可调半径和厚度的初始值是否落入闭区间，并检查下限严格小于上限。共 1,246 个可调数值，越界 0 个。拾取目标保持受控。[逐镜头核查表](slider-audit.csv)列出了零、负间隔数量和修复前后的越界数。

## 制造示例的公差表

源文件为 [Apochromatic_for_Cost_3_TDE_defaults.zmx](../../../../src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx)。从源文件逐行读取记录，按操作数类型核对程序载入值、表面、调整面或元件终止面、Zernike 项号和顺序。长度以厘米给出，导入后统一为毫米。所有 50 行均已匹配，数值比较使用绝对误差 1e-12。[逐行核查表](tolerance-audit.csv)保留原数值和换算倍数。

| 类别 | 行数 | 核查项 |
|---|---:|---|
| COMP | 1 | 第 5 面补偿范围 ±5 mm |
| TWAV | 1 | 0.6328 µm，作为检测波长控制行 |
| TRAD、TTHI | 9 | ±0.2 mm，4 个调整面依次为 2、5、5、5 |
| TEDX、TEDY、TETX、TETY | 28 | 7、7、2、12 行，保留起止面相同的单面项及不同限值的重复项 |
| TEZI | 5 | 第 2 至 45 项，RMS 0.00006328 mm |
| TIND、TABB | 6 | 折射率和阿贝数偏差，均不乘长度倍数 |

使用原表运行双侧灵敏度，返回 48 行误差。补偿器和检测波长不单独计作误差。其他 94 个样例的单行全零 TOFF 仍按空表处理。未映射的类型或不支持的附加字段保留原文并默认停用。

[厚度调整面](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/TTHI_Tolerance_on_Thickness.html)用于反向吸收厚度变化。[检测波长](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/TWAV_Test_Wavelength.html)按行顺序作用于后续的条纹公差。[TEZI](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/TEZI_Tolerance_on_Surface_Irregularity_Using_the_Standard.html)的偏差为长度量。元件倾斜的两个面号可相同，见[单面倾斜说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v242/en/OpticStudio_User_Guide/OpticStudio_Help/topics/TETX_TETY_TETZ_Tolerance_on_Element_Tilts.html)。
