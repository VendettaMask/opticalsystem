# 示例表面相位窗口恢复

**最终 `surface-phase-delivery.trx`：105 项通过、0 失败／跳过。** 离线参数读取 11 项通过，三语本地化检查零缺失／错误。

用户的 Achromatic singlet 左下方仍显示“当前版本尚不支持此示例窗口”。已有正式表面相位计算与菜单，缺口在原窗口类型 381 未映射到 `Surface Phase`；这三个示例原来被转换为不可用占位。

读取实际版本 2000 的保存记录，恢复如下参数：

| 原示例 | 表面 | 波长编号 | 网格 | 显示 |
| --- | ---: | ---: | ---: | --- |
| Achromatic singlet | 2 | 1 | 65×65 | 反相灰度 |
| Reflection hologram | 1 | 1 | 65×65 | 三维表面 |
| Transmission hologram | 1 | 1 | 513×513 | 反相灰度 |

`source-settings.json` 记录实际原件哈希、原记录头、窗口 GUID 及设置。95 份原 ZDA 哈希全部与已发布资源对应，原文件未改写；原 GUID、布局结构、窗口顺序及 95 个独立工作区／464 个窗口保持。只新增原类型映射和读取参数，生产代码不按镜头名选择实现。

相位仍由共享物理相位轮廓计算，以 waves 为单位；不以零图或其他分析替代。保留原高密度相位采样，不把 513 缩成已有 257 上限；非相位面形的原上限不变。反相灰度通过原科学绘图控件及 `InverseGray` 色表实现，仅反转颜色，表格和统计值不变。新枚举追加在现有值之后，保持先前显示类型的数值身份。

读取器拒绝未知版本、越界选择、超过当前能力的网格、未支持的显示类型或非零扩展选项，不能用当前默认值覆盖未读取的去项／Modulo／等高线设置。现行顶点相位移除与原 Zernike 拟合去项没有混为一项。

验证包括原三个窗口实际读入和计算、Binary-2 原系数及两全息构建距离的独立相位公式、完整网格及物理孔径空白、数据量和颜色、宽／窄窗口及原尺寸 PNG。另回归既有表面分析、相位操作数、五主题窗口和全部 95 个原示例布局。未知头、移除选项、显示、网格的离线读取控制共 11 项通过；最终 C# 回执与图片留在同目录。没有运行新外部数值捕获或完整精度矩阵。

`surface-phase-windows.trx` 保留首次中间结果：104 项通过，一项新增解析断言在十进制恰好中点出现 2.22×10⁻¹⁶ 的舍入差异。仅将该断言改为 10⁻¹² waves 的绝对误差检查，产品相位计算没有调整；随后相同 105 项全部通过。

定义与枚举核对使用官方[表面相位说明](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Surface_Phase.html)、[显示枚举源定义](https://developer.synopsys.com/docs/zemax-opticstudio-zos-api-2026-r1/reference/_i___show_as_8cs.md)及[采样枚举](https://developer.synopsys.com/docs/zos-api-interface-2024-r1/namespace_z_o_s_a_p_i_1_1_analysis.xhtml)。ZDA 字段的位置由本机原记录与其实际光学面／波长交叉核对，不声称官方 API 文档定义了该二进制布局。
