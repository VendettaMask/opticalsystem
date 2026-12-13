# LightningTrace 原件离线诊断

在本目录运行 `./audit.ps1`。按 ../catalog.csv 的 SHA256 验证原件，读取完整记录，并关联 ../verification/nsc-import-audit.json 的已有导入诊断。未改变原件、未绕过阻断、未启动应用或 Zemax，也没有进行数值验收。下文源码路径均相对 src/OpticalSystemDesign.Core。

## Lightning Trace Demonstration 2

13/13 对象有映射。1 为 1 W 点光源，2–3、5–7、9–11 为标准镜片，4、8 为环形光阑，12 为 BARCHART.BMP 幻灯片，13 为屏幕。100 条布局光线、1,000,000 条分析光线，500×500。NSOV 指定 12 倾斜 Z 和 13 倾斜 X/Y。原件没有 NSLT。

* ENVD 20 1 1 的第三项触发 FileIO/ZemaxNonSequentialReader.cs 第 213 行。需核对目录玻璃参考环境和补偿值。FileIO/ZemaxNonSequentialReader.Native.cs 第 584–594 行尚不能处理 AR。5 和 11 的前后面、6 和 9 的前面、7 和 10 的后面共 8 项需要实际膜系和入射角、波长响应。
* 原件第 1874 行起的 REAB×2、DIVI、REAY×5、DMFS、MNCA/MXCA/MNEA/MNCG/MXCG/MNEG、TRAC×35 是顺序评价记录。Optimization/MeritFunction.SequentialData.cs 中的 REAB 取顺序光线 Y 方向余弦，不能直接当作 NSC 对象或探测器编号。须核实 MODE NSC 时的实际作用，区分物理场景可执行性和评价函数可执行性。
* FTYP 声明 3 个波长，但文件有 24 条 WAVM，另 21 条为 550 nm，权重均为 1。读取器第 198 行收集全部 WAVM，需对照实际有效波长，不应直接删行或改权重。

## Lightning Trace Optimization Demonstration

3/3 对象有映射。1 为 OSRA_GW_02.IES，2 为圆锥反射面，3 为 100×1000 探测器，NSOV 指定其 Z 位置。100 条布局光线、10,000,000 条分析光线。ENVD 20 1 0 已通过。UNIT L，光源 P3 为 2000 lm，色温模式 6、6500 K、400–800 nm 七点拟合，读取器 Native.cs 第 548–565 行按光谱将流明转换为瓦。探测器应按各波长响应还原光度。

原件 526–532 行 DMFS、BLNK、NSDD 1 0、NSLT 1 0 1、NSDD 1 3 0 0、OPGT 5（1000）、NSDD 1 3 -9 1（Spot Radius）。需要真实的清空、LightningTrace、探测器读取、单侧功率约束和半径评价状态链。普通追迹替代 NSLT 或只给总瓦数均不能验收。

## 资源和设计接口

NonSequential/NonSequentialTracingEngine.cs 第 241–257 行流式发射，单次光线和像素数未越界。Native.cs 第 166–168 行将变量作 VariableSnapshot。NonSequential/NonSequentialDesignEngine.cs 第 82、133 行将累计发射预算约束为单次上限，而训练和独立验证分别至少需要 2 百万、2 千万条总光线。需分离两种预算。

按 NonSequentialFieldBudget.NumericSlots 和 NonSequentialDesignEngine.Validate 第 89–100 行计算，单个场景和每个目标当前各占一份探测器。示例 2 假设设置一个设计目标需要 2×500×500×4×8+24×6=16,000,144 槽。优化示例按两个目标需要 3×100×1000×8×8+2×31×6=19,200,372 槽。上限 8,388,608。以上为静态推算。应复用相同探测器和相同过滤条件的累加器并实测峰值，不降低采样、不提高内存限额。
