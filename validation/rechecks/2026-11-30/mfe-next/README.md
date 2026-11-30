# 方向功率与平面物理光学评价函数

2026-11-30，继续“评价函数 42 项兼容保留接通”的已授权工作。此前 24 项之外，本轮增加 **POWF、POWP、POPD、POPI、FICP** 五个受限可执行代码。目录 **370/383**；13 项仍保留，其中 6 个功能代码 CMFV/FICL/LPTD/OSCD/UDOC/ZPLM、2 个定义待核实 OGSS/SPHD、5 个 Unused。没有宣称所有模式或外部协议兼容完成。

## 实现和边界

- POWF/POWP：共用收敛复验的四维真实光线传递，保留两个交叉项，支持 Data 4..7 的 T/S/Y/X 功率（D）和 13..16 EFL（工程长度）。有限/无限物距、瞳内位置、旋转像散、实际材料、厚透镜与正式 DLS 有检查。限透射和均匀单位折射率边界；环形汇总的原生焦点约定尚未验证。原斜高斯的移动边缘坐标保留为显式轴模式。
- POPD/POPI/FICP：实际处方平面间用共享标量角谱传播完整复场，逐面施加实体孔径及共享模式 2 理想透镜相位。起始高斯用无限平面解析归一化，截断和吸收不重新归一化。高斯接收模式通过复共轭重叠积分计算耦合，保留相位。
- 限轴上、平行平面、同一均匀被动介质和单个相干 X/Y 分量。普通曲面玻璃及折射率变化界面、GRIN、反射、镀膜、散射、任意 Jones 输入仍明确拒绝。这里的标量范数不能冒充高 NA 矢量通量。边界能量、Gaussian/透镜相位采样、接收器解析度、正向距离、有限数与工作预算有校验。
- POPD Data=0..4、11..13、21..24，Xtr1=Xtr2=0；半宽为 2σ。POPI Data=0..8、0 基逐行像素；零振幅相位报错。FICP 仅 Data=0 总功率耦合。峰值/像素强度 W/mm²，复振幅 √W/mm，坐标与半宽输出用工程长度。
- 正式分析入口位于波前菜单，复用原设置/图形/数据/文本/导出。源功率、源/接收半径、中心、曲率、起止面、波长、视场与网格随工程保存，并支持撤销/重做与多结构上下文。POP 输入按需 STAROPT v44、快照 schema 13；原族 v40 和 NSC v41..43 门槛保留。导入行不因保存 POP 设置而解除只读，外部文本导出保护保留。
- 所有缓存限单个有序评价批次，键包含实际候选和完整不可变输入。距离、接收模式、分量及材料改变均有核验；没有跨批次复场缓存。

## 测试和原失败记录

`connected-final.trx`：**265 通过、0 失败、0 跳过**。包含解析高斯展宽、功率守恒、吸收、孔径截断、模式尺寸/偏移/曲率相干重叠、正式 DLS、像素与指标一致、设置撤销/重开、旧版本拒绝、导入/导出保护、目录计数、旧近轴相位与斜高斯，以及真实窗口/参数/指南。

最终离屏图像复核发现滚动视口仍裁掉部分输入边框，增加真实 viewport 边界断言并约束原设置面板的横向排列；`viewport-final.trx` 5/5。随后统一数值输入最小宽度 120 DIP，最新 `viewport-inputs-final.trx` **5/5**。都是前述用例的重复核验，不额外累计通过数。图像位于 [ui](ui)，实际复核宽/窄窗；五主题、三语逐项切换保持同一数据对象与工程版本，不重算。

保留的原记录：

- `real-power-initial.trx`：18 通过/11 失败，测试夹具的 legacy 导入重置理想透镜模型并触发不存在的材料引用；改用真实 typed surfaces 后 `real-power-final.trx` 29/29。
- `pop-initial.trx`：9/9，最初引擎解析与失效域检查。
- `pop-connected-initial.trx`：157 通过/1 失败，版本拒绝测试误按 JSON 读取二进制 STAROPT；修正压缩载荷与校验和测试后通过。
- `pop-combined-initial.trx`：252 通过/2 失败，实际窗口锁定提示缺译；补共享翻译后通过。
- `pop-ui-recheck.trx`：12 通过/1 失败，新增章节后旧指南过滤计数仍写 27，修正为 28；两种 POP 窗口已经通过。

过程中两次测试夹具编译发现不存在的几何刷新方法，修正为正式 `SurfaceGroup.Renumber` 后执行。一次默认测试输出被另一后台 testhost 占用；等待释放后完成，没有终止用户程序或其他进程。翻译数字守卫曾检出 4D 及 zero-based 的字面量差异，改为与源参数严格相同后 sync/check 均为 0 missing/0 errors。初轮环境/编译失败不计测试通过数。

## Release 和验证范围

沿用 `src/OpticalSystemDesign.App/bin/Release/net10.0`，没有独立输出目录。最终 `release-prepare.txt` / `release-verify.txt` / `launcher-check.txt` 及 `binary-hashes.json` 记录构建、启动回执和产品/测试 DLL 字节一致性。构建 0 警告/0 错误，Prepare/Verify/原入口检查通过；App/Application/Core 与最新测试副本三项 SHA-256 全部相同。共享语言目录 4876 条翻译、4254 个静态 UI 出现点，check 为 0 missing/0 errors（不代替动态显示检查）。全过程只运行离屏窗口，没有打开、关闭或控制用户的应用。

未运行完整 95 镜头精度矩阵，也没有新增商业环境捕获或原生协议认证。95 示例/464 配置的 Release 完整性检查不等于这些例子的 POP 适用性或精度通过。

定义依据：[优化操作数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Optimization_Operands_Alphabetically.html)、[POP 二阶矩半宽](https://optics.ansys.com/hc/en-us/articles/43071087416339-What-is-the-size-of-my-POP-beam)、[视场功率图](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Power_Field_Map.html)、[光瞳功率图](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Power_Pupil_Map.html)。本地限制和未认证定义不得外推为来源软件全模式行为。
