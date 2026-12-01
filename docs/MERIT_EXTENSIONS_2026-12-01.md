# 评价函数扩展：2026-12-01

本批把 CMFV、FICL、OSCD、LPTD 和 UDOC 接入实际计算路径，目录从 371／383 增至 **376／383 项受限执行，7 项保留**。这不表示五项的所有模式或完整宏语言已经兼容。

仍保留的 7 项为：OGSS、SPHD 缺少可核实的公开计算及参数定义；BIPF、COSA、HACG、QOAC、TRAN 是来源手册标记的 Unused。它们不会执行，不以零值占位。旧导入行的原参数保留；本批新接入五项的外部参数/残差标度未全部核实，ZMX 行仍只读，本地新建行可执行。

| 代码 | 已连接的计算 | 明确未完成的范围 |
|---|---|---|
| UDOC | 本软件原生双向程序 API、实际 Core 查询、独立镜头副本改值、1001 槽、正常退出/超时/取消及正式 DLS | 原厂 API EXE 二进制兼容不在用户选择范围；仅提供已列出的 API 方法 |
| FICL | 真实光线映射、相位光程、完整高斯源功率归一化、快速复重叠与独立 Huygens 高斯投影；Data=0..5/Pol=0 | CFG Data=6..11、偏振复场、离轴光纤定位、曲面像面和折叠/奇异瞳映射 |
| LPTD | Gradient 5 全毛坯区间的轴向斜率换号约束，包含全部内部极值、正式系数优化 | 原文件残差标度、相对倾斜/偏心及任意非球面毛坯边界 |
| CMFV | 两套真实记录光路决定全息相位及出射方向；读取相同光路的指定评价行或正式加权 RMS；桌面绑定、撤销和冻结保存 | 曲面/体全息、嵌套构建系统、HLGV 变量联动及外部 OFH 文件自动关联 |
| OSCD | Welford/Conrady OSC′，含相对近轴出瞳的纵向球差修正；公开技术手册处方的符号与标度检查 | Zone 非零的 Shack 全实光线定义、非共轴/非对称/反射/GRIN 及不满足当前物理传播范围的处方 |

FICL 使用 N² 个圆形 Gauss/周期求积点，Samp=1..5 对应 N=32..512；采样预算不缩减。输入和接收模式采用标量角谱高斯，限定 NA/n≤0.25。源模式启用时不将截断后的入瞳功率重归一化为 1；忽略源模式时采用实际入瞳切趾归一化。透射孔径掩模独立于用于微分映射的几何延拓，失效传播不能变成成功零值。快算法解析投影，Huygens 对像面相干场与接收高斯模式作独立的多阶收敛求积；功率等于复振幅模平方。相位以主光线为参考。当前不宣称任意高 NA 或多分支焦散的矢量耦合。

本软件 LPTD 残差定义为 `L * min(max(0,smax), max(0,-smin))`，其中 L 为毛坯实际轴向长度，smin/smax 为参考波长轴向三次斜率在整个区间的极值。求根包括斜率导数的所有实根；换用无量纲毛坯坐标避免长度单位改变根条件。目标 0 恰好表达斜率不换号，可允许驻点；没有拿 DLTN 或端点斜率比较替代。这个可用于优化的本地残差不能冒充未公开的原文件残差数值。

CMFV 的构建镜头须单配置、单视场、单个相同波长、浮动光阑口径、正半径平面记录光阑，无渐晕变换或虚传播。数据冻结进 `constructed_hologram` 相位组件，不在优化期间读外部文件。记录光束从共享追迹取得入射方向及含相位光程，干涉条纹梯度参与实际回放折转；不以无关镜头的评价表代替。对两束球面记录光的解析相位、梯度和实际回放方向有独立检查。Op#=0 采用共享正式残差的加权 RMS；正 Op# 为一基行值。

扩展 ZPL 增加数组、字符串、逻辑运算、标签跳转、全局子程序、格式化输出、真实光线查询和独立镜头副本上的常用表面修改。文件、跨宏调用、GUI、完整属性/求解器和所有原始光线失败码仍未接通，整份源码会拒绝未知命令。完整语法及使用见 [ZPL 评价宏](ZPL_MERIT_MACROS.md)，外部程序见 [UDOC API](USER_OPERAND_API.md)。不能把本批描述为完整 ZPL 支持。

保存要求：本地五项、构建相位组件及扩展语言使用按需 STAROPT 48／快照 schema 15，禁用行的数据也参与门槛检查；较早只读标量宏仍可使用 v46。容器保持 v2；并发 NSC v47/v49 规则保留，组合文档选择最高所需版本。低版本夹带新数据和有损文本导出拒绝。程序绑定仅在本机设置。

本批验证为解析、功能、优化、原生保存与离屏界面回归。没有新增商业软件采集或数值认证，也没有运行完整 95 示例精度矩阵。当前回执及失败记录见[定向证据](../validation/rechecks/2026-12-01/operand-completion/README.md)。

定义来源：[记录光学与 CMFV](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Constraints_on_Construction_Optics_for_Optically_Fabricated.html)、[光学构建全息面](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Optically_Fabricated_Hologram.html)、[单模耦合](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Single_Mode_Coupling.html)、[FICL 数据模式](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26102/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Fiber_Coupling_Operands.html)、[GRIN 单调性约束](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Using_Gradient_Index_Operands.html)。OSCD 使用 W. T. Welford, *Aberrations of Optical Systems*, 1986, §9.5、式 9.40；独立处方取 [MIL-HDBK-141, 表 11.9](https://wp.optics.arizona.edu/optomech/wp-content/uploads/sites/53/2016/10/ch7_12.pdf)，限于所印曲率/折射率的精度，不计作当前商业结果认证。
