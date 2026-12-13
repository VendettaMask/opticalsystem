# DAT 文件光源原生对照

## 范围与结果

两个原设计的 NSC_SFIL 均已转成可追迹对象。完整原件仍由各自的 STEP 导入、自由曲面或优化记录、荧光等独立问题阻断。下表是保留原光源及其设置、外加一个平面探测器的独立光路，**不计入整机通过数**。两条光路均按原分析射线总数追迹。

|原件|发射条数|命中条数|ZRD 探测器 W|本地探测器 W|绝对差 W|
|---|---:|---:|---:|---:|---:|
|Freeform optimization|100000|91698|0.01815061901895|0.01815062145174|2.433e−9|
|White LED Phosphor|2500000|2292450|0.91612846820252|0.91612843224299|3.596e−8|

- 发射数、命中数与原生完全相同。两组验收都执行了源对象编辑、三维发射包络、工程保存重开重追和编辑功率翻倍。重开所有像素逐值一致，改为双倍功率再保存重开后每个像素恰为双倍。
- 原生 NCE 通量网格是 lm，完整 ZRD 段功率是 W。逐个像素以 CIE 1931 标准观察者的 683·Y(λ) 将 lm 转回 W，31×31 全部像素最大绝对差分别为 2.6981e−11 和 4.5068e−10 W，平均绝对差 2.7871e−12 和 4.7897e−11 W。未按峰值、功率或比例拟合。若使用 1e−12 W 门槛则这两项仍会超差。
- 独立读取 DAT 并由直线与探测器平面求交后，双精度相对通量累加结果和本地每像素最大差分别为 3.80e−19 和 1.12e−16 W。原生按其另存的文件流明数（参数 7）及单精度相对通量归一化可以解释差异。用原始文件的每条通量乘总条数，除以参数 7 后转单精度，再乘单元流明数除以总条数，仅用于离线归因。这样和 ZRD 实际总发射差不超过 1.01e−14 W，探测器差不超过 6.89e−14 W。该对照依赖原生只读字段，不能独立证明该字段的算法。产品使用全文件双精度平均通量和实际系统波长，不读取参数 7 作为计算输入。

## 通用实现

[Ansys 文件光源格式及归一约定](https://ansyshelp.ansys.com/public/Views/Secured/Zemax/v242/en/OpticStudio_User_Guide/OpticStudio_Help/topics/Source_File.html)定义了二进制数据头、五种长度单位、相对权重和次序。支持 208 字节二进制头的七项通量记录及相同内容的文本 DAT。按位置和方向直接发射，以全文件平均通量归一。随机顺序使用本地种子的一次无放回排列，子集不承诺与原生私有随机次序相同。禁止超量请求及损坏、不完整或另带逐光线光谱记录。导入沿用工程 16 MiB 限额。STAROPT 82 直接内嵌原 DAT，编辑器支持替换文件。

Freeform 为 465 nm、1 lm、随机顺序。White 为 470 nm、单元 2.485572 lm、5×5 零间距矩形阵列、−0.2 mm 预传播。三维图形使用所有发射起点的实际范围及布局光线，包络只用于显示，不人为增加折射或挡光几何。两原件都没有验证非零阵列间距的原生方向，本地用非零间距的独立用例验证。

## 复现

- [native.py](native.py) 从原件保留完整光源段，删除原探测器拾取关系，放置固定半宽 11 mm、Z=5 mm 的探测器。独立 ZOS API 实例只加载临时副本，完成后关闭。控制处方和 ZRD 不提交。原始二进制源和设计仅保留摘要。已捕获[原生网格与功率](native.json)。
- [Program.cs](Program.cs) 验证原件仍拦截，独立重放、保存、编辑、复测。主机独立 Release Core SHA256 7FCB235AC424DA220E616F7EBA45D49F66AF3FC643765DAC29E7641EF4552BDE。核心类 NonSequentialRayFileTests 含 12 个用例，隔离运行均通过。界面类 NonSequentialRayFileEditorTests 由统一界面测试覆盖。
- [compare.py](compare.py) 以外部观察者表和原始光线做独立比较。见[本地结果](local.json)和[全部误差](error.json)。离线复核在本目录运行以下命令。需要新原生数据时去掉第一条命令的 --extract。

```powershell
python native.py --extract
$lib=(Resolve-Path ../../../../src/OpticalSystemDesign.Core/bin/Release/net10.0/OpticalSystemDesign.Core.dll).Path
dotnet run --project Replay.csproj -c Release "-p:CoreDll=$lib" -p:UseSharedCompilation=false
python compare.py
```
