# ZPL 评价宏

从评价函数编辑器的 **ZPL 评价宏** 打开原生编辑窗口。选择编号，编辑源码或载入命名为 `ZPL00.ZPL` 至 `ZPL99.ZPL` 的文件，点击应用后冻结到工程，不依赖原文件再次存在。支持 Unicode BOM 或严格 UTF-8，导入为草稿，应用验证成功才修改工程。编号间草稿与非法输入保留；还原读取工程内容，移除已存宏可撤销；文件切换清除旧工程草稿。

在评价表中新建 ZPLM 本地执行行，Mac# 选择编号：

- Data=0 执行一次宏，返回本次 `OPTRETURN 0`。
- Data=1..50 不执行宏，只读同一候选镜头本轮有序评价中已写入的返回槽。返回数组属于镜头而非宏编号；其他宏成功写入的槽可共享，未写入槽报错。数组不跨评价、候选或结构缓存。
- Hx/Hy/Px/Py/Ex/Ey 是普通有限传入值，通过 PVHX/PVHY/PVPX/PVPY/PVEX/PVEY 获取。后续 Data>0 行的传入值不参与前次宏调用。
- 失败调用不会发布部分返回；未知语句、未定义变量、非有限数和无效引用都报错，不补零。

例如，用真实镜头厚度构造一个长度指标，并返回输入参数平方：

```text
length = PVHX()
FOR surface, 1, NSUR(), 1
    length = length + THIC(surface)
NEXT surface
OPTRETURN 0, length
OPTRETURN 1, POWR(PVHY(), 2)
END
```

NSUR() 为最后像面编号。THIC、RADI、SDIA 和 GLCX/Y/Z 使用工程长度单位；RADI 的平面半径按公开语言定义返回 0。光学相互作用和曲率仍使用真实处方，函数不会修改镜头。

查询正式光学评价，例如当前主波长的 EFFL：

```text
metric = OCOD("EFFL")
focus = OPEV(metric, 0, PWAV(), 0, 0, 0, 0)
OPTRETURN 0, focus
```

OCOD 使用名称生成不透明类型值，只能赋值或传入 OPEV/OPEW；不猜测原软件数字枚举。OPEV 固定 7 个参数，OPEW 固定 9 个参数，后续字段按正式评价参数顺序。系统状态控制、递归宏／外部程序和保留操作数不可作为查询。依赖前序评价行的数学代码会由正式 Core 返回上下文错误。

## 受支持范围

支持标量赋值、+ - * /、= <> < > <= >=、括号、科学计数法、!/# 注释、IF/ELSE/ENDIF、单行 IF THEN、FOR/NEXT、END 和 OPTRETURN。FOR 支持逗号形式和 `FOR counter = start, stop, step`，起止值与步长在进入循环时冻结，可嵌套；不能重写活动计数器。未知语句即使位于未执行分支或 END 后，也会在整份源码编译时被拒绝。

数学函数：ABSO、ACOS、ASIN、ATAN、SINE、COSI、TANG、SQRT、EXPE、LOGE、LOGT、POWR，三角角度为 rad。只读处方函数：NSUR、NWAV、PWAV、THIC、RADI、CONI、SDIA、GLCX、GLCY、GLCZ；另有六个 PV 函数和 OCOD/OPEV/OPEW。

每份源码最多 256000 字符／4096 行，每表达式 256 节点／64 层，控制块 16 层；每次执行最多 100000 个计数操作和 128 次 OPEV/OPEW 查询，全部路径支持取消。工程最多 100 个不同编号，总源码最多 1000000 字符。

这不是完整 ZPL：数组、字符串变量、子程序、PRINT／文件／外部程序、镜头修改和其他命令暂不支持。导入评价行仍只读保留，原文件列与完整语言未取得新的原生认证；本地执行行不经过未验证文本导出。不能用本实现替代 UDOC 的外部 API。

## 保存与验证

宏源码、编号和其他评价分析上下文共同保存，源列表不可变。按需 STAROPT v46／快照 schema 14；低版本夹带宏会拒绝，未用宏的原功能保留较低所需载荷，NSC v45 和 POP v44 不变。普通源快照保持完整数据；有损文本导出拒绝。

本轮 238 项不同定向检查通过，包括正式 DLS、返回槽顺序／候选／结构隔离、失败原子性、工程事务／通知／撤销／重开、三语五主题和 820／420 DIP 离屏编辑。原失败、画面及默认 Release 核对见[证据](../validation/rechecks/2026-11-30/mfe-zpl/README.md)。没有新增商业环境采集或完整精度矩阵。

协议来源：[宏优化与返回数组](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Optimizing_with_ZPL_Macros.html)、[ZPLM 与传参](https://optics.ansys.com/hc/en-us/articles/43071134436883-Optimization-using-a-ZPL-Macro-the-ZPLM-operand)、[数值函数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Numeric_Functions.html)、[FOR/NEXT](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v251/en/OpticStudio_User_Guide/OpticStudio_Help/topics/FOR_NEXT.html)。实现的是可核实的语法和公开生命周期子集，验证范围不能扩展为全部语言或商业执行等价。
