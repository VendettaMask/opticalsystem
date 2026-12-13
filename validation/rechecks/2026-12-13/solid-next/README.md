# STEP 平面直边闭合体的非序列追迹

## 可用范围

沿用 AP203 单个毫米制闭壳、单个外边界、每面至多一个内孔的导入。平面、直线、端点、边环方向、三角剖分前后的定向边、体积符号及流形检查必须全部通过。平面剖分只连接原始顶点，接缝和孔洞的内部对角线必须相互抵消。光学检查不接受显示弦差或原件声明精度作为平面近似依据。源文件和 ZMN 保持原字节，重开后重新验证原始几何与网格哈希。面号使用 ZMN 的零基分组。无 ZMN 时仅接受不超过 51 个面的零基顺序。源面涂层、布尔组合、额外体散射等未接通的组合仍受保护。

通过检查后可以修改位姿、比例、是否参与追迹、材料和交互，同时支持普通反射、吸收和折射。光学 BVH 和外接盒使用相同的正比例，面法向不受比例改变。原始反向边环按 FACE_BOUND 的方向标记归一，反向实体、缺面、非共面直边、损坏的面号表、变换后不可分辨的面会阻止开启。STAROPT 86 用于启用光学作用或设置新光学属性的 STEP。仅显示且保持原有参数的旧工程保持 84，其他功能另有版本要求时取高值。

## 独立数值核对

使用 D 盘新生成的 4 个 STEP 模型，分别为 4×4×2 mm 的箱体、相同实体的逆环编码、带 2×2 mm 轴向通孔的箱体和凹角棱柱。独立 OpticStudio 26.1 实例按每份控制处方原设定追迹一条光线，保存完整 ZRD。17 组对照包括 15 个条件以及在原生系统直接进行比例编辑和保存重开的两个阶段。测试覆盖正常入射和斜入射、从后面入射、反射镜、通孔穿透、通孔内壁折射与全反射、凹角避空、禁用对象、正比例、ZMN 改面号。N-BK7 的入口和出口被 ZMN 分别从面 0、1 改为 5、4，经逐面核验。[原生结果](native.json)、[原生编辑和重开](native-edit.json)、[本地重开结果](core.json)、[各组误差](score.json)。

|比较指标|全 35 段最大差|
|---|---:|
|落点欧氏距离|2.66453526×10⁻¹⁵ mm|
|出射方向向量差的模|5.66104887×10⁻¹⁶|
|法向量差的模|0|
|累计几何长度|1.77635684×10⁻¹⁵ mm|
|累计光程|2.66453526×10⁻¹⁵ mm|
|光线功率和两面探测器总功率|0 W|

原生 ZRD 方向为各段入射方向，出射方向对照次段入射方向，吸收终点不虚构出射方向。光程由每段原生长度乘对应折射率累加，未扣偏移或拟合。各组对象号、面号及段数全部核对。此处没有将光线数加总为新样本文件数。15 个控制条件均在本地存档、重开、重新追迹并比较全部序列化测量值。另由本地单元测试检查偏振分光后的功率收支，独立 ZRD 的这 17 组没有开启偏振和分光。

## 原件和限制

两份发行样本引用的 STEP 有 16 个面边界超出原始声明精度，且包含圆柱、圆环和有理曲面。它们在 Zemax 均设置为显示并始终忽略，继续按该设置导入。主动启用这些混合曲面仍会被阻止，未用显示网格替代光学曲面。完整曲面信息见[源几何核验](../step-next/README.md)。[再次运行 Freeform](packaged.json) 的原件、比例 1.05 和保存重开各追迹 100,000 支、829,694 段，全部 10,201 像元与先前产品基线逐值相等。先前报告的 69 个超 10⁻¹² W 像元仍保留。White LED 在本项验证中只核对原始模型与关闭状态。

## 复现

在仓库根目录使用 PowerShell。下列命令使用隔离输出，复用已归档的原生数据。独立原生重采需要 OpticStudio 26.1 和配套 Python，调用 native.py 时去掉 --extract。运行后独立实例关闭。shapes.py 可重建测试目录下的 4 个合成 STEP 文件。

```powershell
$q = 'validation/rechecks/2026-12-13/solid-next'
$env:TEMP = (New-Item -ItemType Directory -Force "$q/temp").FullName
$env:TMP = $env:TEMP
dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj --artifacts-path .tmp/step-20261213 -c Release --filter 'FullyQualifiedName~NonSequentialStep' -p:RestoreLockedMode=true -p:NuGetAudit=false -p:UseSharedCompilation=false
Set-Location $q
python -B native.py --extract
dotnet run -c Release --project Check.csproj -p:UseSharedCompilation=false -- packaged
dotnet run -c Release --project Check.csproj --no-build
python -B compare.py
```

[隔离的离屏和核心测试结果](step-final.trx)
