# ZPL 评价宏

从评价函数编辑器的 **ZPL 评价宏** 打开原生编辑窗口。选择编号，编辑源码或载入 ZPL00.ZPL 至 ZPL99.ZPL，应用验证成功后冻结到工程，不依赖原文件再次存在。支持 Unicode BOM 或严格 UTF-8。编号草稿及非法输入保留；还原读取工程内容，移除已存宏可撤销，文件切换清除旧草稿。

本实现扩展了可执行语言，但**尚不是完整 ZPL**。文件、CALLMACRO/跨宏传值、GUI、完整光学属性/求解器及全部内置函数未接通，未知命令即使位于死分支或 END 后也会被拒绝。原始导入评价行只读，未取得新的原生语言或数值认证。

## 有序调用

本地 ZPLM 的 Mac# 选择已保存源码。Data=0 执行，要求本次明确写入有限 OPTRETURN 0；Data=1..50 不执行，只读取同一镜头本轮较早成功调用已写入的槽。数组属于镜头，不属于宏号，不跨候选、配置或评价缓存；失败不发布部分槽，未写入的槽报错。

六个有限传入值 Hx/Hy/Px/Py/Ex/Ey 通过 PVHX/PVHY/PVPX/PVPY/PVEX/PVEY 获取，不限于归一化坐标。后续 Data>0 行的传入值不会改变前次调用。

```text
metric = OCOD("EFFL")
focus = OPEV(metric, 0, PWAV(), 0, 0, 0, 0)
OPTRETURN 0, focus
OPTRETURN 1, POWR(PVHY(), 2)
```

OCOD 以名称生成不透明类型值，也接受运行时字符串。OPEV 固定 7 个参数，OPEW 固定 9 个参数，其余字段遵循正式评价列。系统状态控制、递归宏/程序、CMFV 和保留项不可作为独立查询；依赖前序行的数学代码由 Core 明确返回上下文错误，不猜测原厂数字枚举。

## 语言范围

- 数值赋值、+ - * /、科学计数法、括号、= <> < > <= >= == !=，逻辑 ! & | ^。行首 ! 是注释，表达式内为逻辑非；# 保留旧注释。
- IF/ELSE/ENDIF、单行 IF THEN、FOR/NEXT、END、OPTRETURN。FOR 支持逗号形式与等号形式，进入时冻结起止值和步长；活动计数器不可改写。
- DECLARE DOUBLE/INTEGER、1..4 维数组、一基下标、RELEASE，总计最多 262144 单元。INTEGER 目前要求精确整数，不静默截断。
- 字符串变量以 $ 结尾，支持字面量、连接和 $==/$!=/$</$>/$<=/$>=，单值最多 360 个 UTF-16 单元。SLEN/SVAL 以及 $QUOTE/$TAB/$NEWLINE/$LENSNAME/$GLASS/$UNITS/$LEFTSTRING/$RIGHTSTRING/$GETSTRING/$GETSTRINGC/$STR 可执行。
- LABEL/GOTO 最多 300 个文本或正整数标签；GOSUB/SUB/RETURN 最多 100 个全局变量子程序、100 层调用。主程序有子程序时需要 END。跳出 FOR 清理循环状态，跳入未启动的循环体报错。
- 数学函数 ABSO、ACOS、ASIN、ATAN、SINE、COSI、TANG、SQRT、EXPE、LOGE、LOGT、POWR，三角单位 rad。
- 处方读取 NSUR、NWAV、PWAV、THIC、RADI、CONI、SDIA、GLCX/Y/Z。NSUR 为最后像面编号；长度使用镜头单位，RADI 平面返回 0。

## 实际输出与光学读写

PRINT 捕获本次输出，不在优化时打开窗口。支持空行、字符串/数值列表及末尾逗号续行。FORMAT 支持 m.n、.n、EXP、INT 和单个 C 数值格式 d/i/u/f/F/e/E/g/G；部分 C 标志组合未支持并明确拒绝。宽度最多 360，精度最多 17，默认固定六位小数。$STR 与 PRINT 使用同一格式；总输出最多 262144 字符。

Core 的 ExecuteDetailed 返回输出和稀疏槽。编辑窗口 **检查运行（传入值为 0）** 对草稿使用六个零传入值，显示真实 PRINT 与 OPTRETURN，不改工程；工程变化后需重新检查。

RAYTRACE 接受四个归一化坐标和可选一基波长号，缺省主波长。共享追迹后可读局部 RAYX/Y/Z、RAYL/M/N，全局 RAGX/Y/Z/L/M/N，局部法线 RANX/Y/Z、RAYV 及成功 RAYE=0。长度使用镜头单位，无穷远物面没有有限交点。孔径截光由实际掩模给出；失效传播/TIR 的原厂错误码未接通，失败明确报错，不把无效交点当作成功零值。镜头修改后需重新追迹。

SURP/SETSURFACEPROPERTY 支持 COMM、CURV（逆镜头单位）、THIC、GLAS（已解析材料）、CONI、非负固定 SDIA、TCE，对应代码 1..7；STOPSURF 设置实际光学面为光阑。UPDATE 执行共享拾取依赖、重建坐标并使缓存失效，完整求解器刷新和自动半口径不在当前实现范围。含写入命令的宏先复制候选镜头，后续查询读取副本，不改变当前工程或其他候选。

## 预算、保存及验证

每份源码最多 256000 字符/4096 行，每表达式 256 节点/64 层，控制块 16 层；每次最多 100000 个计数操作及 128 次 OPEV/OPEW/RAYTRACE 查询，支持取消。工程最多 100 个不同编号，总源码最多 1000000 字符。

早期只读标量语言按需 STAROPT v46；扩展语法 v48。扩展语法最低需要快照 schema 15，其他功能可能提高[版本要求](STAROPT_FILE_FORMAT.md#版本选择)，旧 schema 14 仍可读取早期语言。版本身份由实际源码编译决定，低版本夹带扩展语法拒绝；组合其他功能选择最高门槛。源列表不可变并随撤销、候选和保存往返，有损文本导出拒绝。

2026-11-30 的 238 项早期验证保留于[原证据](../validation/rechecks/2026-11-30/mfe-zpl/README.md)。扩展语言及五项新路径的[当前证据](../validation/rechecks/2026-12-01/operand-completion/README.md)和[具体计算边界](MERIT_EXTENSIONS_2026-12-01.md)单独记录，不扩展为完整语言或商业精度认证。外部程序使用用户选定的[本软件 UDOC API](USER_OPERAND_API.md)。

定义来源：[宏优化与返回数组](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v25101/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Optimizing_with_ZPL_Macros.html)、[数值函数](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v26103/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Numeric_Functions.html)、[格式化输出](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/FORMAT.html)、[真实追迹](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/RAYTRACE.html)、[表面属性](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v252/en/OpticStudio_User_Guide/OpticStudio_Help/topics/SETSURFACEPROPERTY_SURP.html)。
