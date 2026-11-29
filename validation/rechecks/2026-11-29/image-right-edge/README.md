# 无焦图像模拟右边缘复核

两份处方都用工作台的 Image Simulation 分析入口导出完整 PNG，再与独立 OpticStudio 26.1 会话导出的原尺寸 PNG 逐通道比较。坐标从左上角 (0, 0) 开始。每张照片计入 307,200 个像素，共 921,600 个 8 位通道值。比较直接使用整数绝对差，包含四边及角点。

## 原尺寸结果

| 处方 | 全图最大单通道误差 | 最大值位置，修复前 → 后 | 全图平均绝对误差 | 最右 16 列平均绝对误差 | 全图 P99 |
| --- | ---: | --- | ---: | ---: | ---: |
| 双筒望远镜 | 184 → 184 | B (638, 245)，前后相同 | 2.4266 → 2.4266 | 2.3541 → 2.3541 | 31 → 31 |
| 扩束镜 | 95 → 92 | G (639, 205–215) → G (639, 206–214)，区间每一行都达到最大值 | 1.4870 → 0.7713 | 4.2605 → 2.8270 | 9 → 6 |

| 处方 | 工作台原尺寸输出 | 原生原尺寸参考 | 完整逐通道绝对差值图 |
| --- | --- | --- | --- |
| 双筒 | [修复前](../full-resolution-image/corrected/Binocular_System/photo-on.png) · [修复后](Binocular_System/after.png) | [独立复算](Binocular_System/native-auto.png) | [修复前](Binocular_System/diff-before.png) · [修复后](Binocular_System/diff-after.png) |
| 扩束镜 | [修复前](../full-resolution-image/corrected/Beam%20Expander/photo-on.png) · [修复后](Beam%20Expander/after.png) | [独立复算](Beam%20Expander/native-auto.png) | [修复前](Beam%20Expander/diff-before.png) · [修复后](Beam%20Expander/diff-after.png) |

![修复前后右侧 32 列使用同一色标](right-edge-before-after.png)

图中横轴对应原图的 480 行，纵轴对应原图第 608 至 639 列。每格取该像素 R、G、B 三个绝对差中的最大值，青色圆圈标出第一个全图峰值。

## 为什么这两个峰值仍然存在

对每份处方保持同一个物体、同一像元间距、同一中心，只将探测器从 640 × 480 扩为 704 × 544。原坐标 (x, y) 对应新坐标 (x+32, y+32)。在同一物理位置对照两次独立输出。上表全部使用原尺寸参考。

| 处方、原坐标 | 工作台修复前 → 后 RGB | 原生 640 × 480 RGB | 原生 704 × 544 同位置 RGB | 工作台修复后 704 × 544 同位置 RGB |
| --- | --- | --- | --- | --- |
| 双筒 (638, 245) | (83, 132, 184) → (83, 132, 184) | (90, 140, 0) | (90, 140, 185) | (83, 132, 184) |
| 扩束镜 (639, 205) | (67, 95, 0) → (63, 91, 0) | (44, 0, 0) | (63, 92, 0) | (63, 91, 0) |
| 扩束镜 (639, 206) | (67, 95, 0) → (63, 92, 0) | (44, 0, 0) | (63, 92, 0) | (63, 92, 0) |

用左右亮度不同的灰阶位图重复实验，源图左侧 24 列取 240，右侧 24 列取 48，中间取 96。这个控制关闭像差与相对照度，以隔离边界取样。扩束镜 (639, 205) 的原生输出在原尺寸下是 (239, 0, 0)，扩大探测器后是 (48, 47, 0)。双筒 (638, 245) 的原生输出从 (47, 47, 0) 变为 (47, 47, 47)。这说明同一物理位置上的原生导出颜色依赖探测器范围，扩束镜原尺寸的红通道还能复现源图左侧的亮度。实验定位到导出位图的边界取样行为，无法从 PNG 确定其内部实现。工作台在两种尺寸共有的全部物理位置上，逐通道差值为 0。两系统的全图仍有其他数值残差。

| 处方 | 固定间距时的两张原生照片 | 两张工作台照片 | 左右亮度控制的原生导出 |
| --- | --- | --- | --- |
| 双筒 | [640](Binocular_System/native-640.png) · [704](Binocular_System/native-704.png) | [640](Binocular_System/workbench-640.png) · [704](Binocular_System/workbench-704.png) | [640](Binocular_System/sides-640.png) · [704](Binocular_System/sides-704.png) |
| 扩束镜 | [640](Beam%20Expander/native-640.png) · [704](Beam%20Expander/native-704.png) | [640](Beam%20Expander/workbench-640.png) · [704](Beam%20Expander/workbench-704.png) | [640](Beam%20Expander/sides-640.png) · [704](Beam%20Expander/sides-704.png) |

## 通用修复及独立点光源验证

在像方无焦的角域 PSF 中，偶数 N 个采样的光学零点位于第 N/2 列。光学 +Y 转为位图行向下后，零点位于第 N/2−1 行。生成几何 PSF、提取衍射 PSF、放置零像差点响应和执行 CPU/GPU 卷积现在共用这一横向原点。卷积在边界内累加每个有效贡献，不跨行取值。两份处方用相同算法计算。

独立点光源位图将中心绿点放在 (320, 240)。扩束镜原生非零响应的水平偏移覆盖 −16 至 +15，修复前工作台覆盖 −15 至 +16，修复后覆盖 −16 至 +15。三者的垂直范围均为 −15 至 +16。双筒的中心绿点远小于整个 PSF 窗口，在此位图显示阈值下，原生水平、垂直偏移均为 −1 至 +1，工作台均为 −2 至 +2。此次核中心修复没有改变双筒照片导出的任何 RGB 值。[扩束镜原生点光源](../full-resolution-image/native/Beam%20Expander/impulse.png) · [工作台修复前](Beam%20Expander/impulse-before.png) · [工作台修复后](Beam%20Expander/impulse-after.png)

## 复算设置

使用随应用发布的 Binocular_System.ZMX 和 Beam Expander.ZMX，输入同一张 640 × 480 位图。两端均选结构 1、视场 1、主光线、RGB 0.606 / 0.535 / 0.465 µm、几何像差、32 × 32 光瞳采样、32 × 32 PSF、3 × 3 视场采样，固定孔径与相对照度开启。源图比例 1:1，保护带为零。源图全高分别为 2.1213203° 和 0.1°。主对照的原尺寸与像元间距均为自动。改变探测器覆盖范围的独立控制显式指定方向余弦像元间距，双筒为 0.0006170083819857626，扩束镜为 0.0000012262726782259223。[输入文件哈希与原始设置](../full-resolution-image/README.md) · [控制源图](source-sides.png) · [原生分析设置](https://ansyshelp.ansys.com/public/views/secured/zemax/v26103/en/opticstudio_user_guide/OpticStudio_Help/topics/Image_Simulation.html)

用上轮正常 Release 的 Core 程序集重算，两份修复前 PNG 的 RGB 值与原记录完全相同。新原生自动尺寸导出也与上轮参考逐通道一致。修复后的两份照片分别在 CPU 和 RTX 4060 CUDA 上全幅导出，均与各自绘图数据逐点相符，CPU 与 GPU 的 921,600 个 RGB 通道值均完全相同。修复后 RGB 字节的 SHA-256 分别为 `b7a2ed9da72764a0e133f5eebbcaf9fd2494e61ff3ff422692435f54ec7a8db0` 和 `1699cd16383662092516be7b2ac52feb8e4e03a7724a256fb032308d34291241`。

用 Python、Pillow、NumPy 和 Matplotlib 运行 `python compare.py`，可从保存的原始导出重新生成统计和差值图。JSON 列出所有并列最大值及每个位置两端的通道值。[比较脚本](compare.py) · [完整统计](comparison.json)

正常 Release 构建为 0 警告、0 错误。149 项定向回归全部通过，含硬件卷积、奇偶尺寸点响应、完整出图以及两份处方的全图、四边和最右 16 列误差检查。[最终测试记录](right-edge-final.trx)
