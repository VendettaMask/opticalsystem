# 表面分析与输入偏振态（2026-12-01）

正式“分析 → 表面”有截图所示 11 项：矢高表、三种面形图及其截面、相位／相位斜率及其截面。共享几何／解析导数／相位批量评估，实际孔径裁切和局部坐标，单位及图形选择由 typed 数据传递。图签只显示实际表面、采样、有效点及有单位的范围。现有高级功能缺口见 [功能范围](../../../../docs/SURFACE_ANALYSIS.md)。

偏振光瞳图增加输入 Jones 矢量示意及透过率／椭圆方位彩图。示意位于图纸左下方，PNG 真实导出包含该项；保留原数学追迹表。圆偏振、零横向电场和无效光线不制造方位。低采样边缘椭圆的取景范围按实际点集保留边距。

最终 **220 个不同用例分批通过，0 未解决失败、0 跳过**，逐项来源见 [latest-test-results.json](latest-test-results.json)。完整 [completed.trx](completed.trx) 为 219 通过及 1 个计数断言失败；[connector-complete.trx](connector-complete.trx) 单独复验该断言通过，未重复累加用例。覆盖 11 项正式菜单动作和窗口、五主题／三语、四种地图显示与宽窄窗、真实 PNG、相位操作数、菜单／轴／指南、进度和偏振回归。既有 Rochon 两个结构各 197 节点 Ex/Ey 与方位控制仍通过；未产生新商业软件原生捕获，也未运行 95 镜头精度矩阵。原图标在三主题／三尺寸下对原像素基线保持；新增 11 款图标及两套主题资源通过检查。

最终画面位于 [final-captures](final-captures)，额外通用导出位于 [exports](exports)。[summary.json](summary.json)、[binary-identity.json](binary-identity.json) 记录测试／默认输出三份产品程序集字节一致。[release.json](release.json) 记录正常 Release 回执摘要及 95 示例、464 窗口完整性；Verify 通过。没有关闭或控制用户窗口，没有另设构建输出目录。

失败记录保留：initial.trx 为最早 14 项数值检查；ui-initial.trx 的 8 个新离屏用例缺少 AppBuilder 入口，另 1 项旧像素审计未提供其必需证据路径，随后修正运行配置；ui-second.trx 的 33 项均通过。final.trx 扩展运行暴露 5 个旧断言及 7 个因未开启渲染环境变量而跳过的入口。菜单总数、图标总数随新增功能更新；其余三个断言原 HEAD 已存在不匹配（结果页是 AnalysisResultTab、BuildPanePlot 为五参数、孔径已有物方锥半角），按真实类型／签名／现有选项更新，保留完整业务断言。completed.trx 开启真实 PNG 检查后 219 通过，旧总数 84 原本已落后 1 项，增加 11 项后的真实总数为 96；分类总数修正为 96 后，菜单总数也按 80＋11 更新为 91，另外补入原 HEAD 已有的 Foucault ReferenceFile 参数。两次单独复验的旧断言失败分别保留在 completed-contract.trx、completed-contract-final.trx；connector-complete.trx 单独复验整个连接器合同通过。copy-lock.json 记录共享 NSC 后台测试导致的构建拷贝锁；等待释放后重试，没有终止该进程。前期并发 NSC 源码暂态编译错误及一次图签局部变量重名已在最终构建前修正，不算成功验证。
