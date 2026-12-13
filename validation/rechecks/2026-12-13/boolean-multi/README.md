# 纯非序列布尔体的 NCOM 配置

原件为 `Geometry Creation/Boolean Example 1-  basic operations.ZMX`，SHA256 为 `4A734F4416B8669A43119745E9032BACB11F8DD0E582AE57A8731F7148D78791`。原先 4 个对象均有映射，MNUM 和 10 条 NCOM 无法执行，见[上一轮导入记录](../seq/registration/current/nsc-import-audit.json)。本次直接读原件得到 CanApply=true，无导入诊断。

## 支持范围

配置按稳定对象 ID 保存。原件中表面 1 的第一组 NCOM 改变对象 1 的说明，第二组控制对象 3 的布尔表达式。只接受单组纯 NSC 中已核验的球体说明、原生布尔体表达式和独立固定值。重复列、缺列、非法对象、未知对象类型、未支持的求解及非法表达式仍阻断。位置、父对象和几何参数跨列共享。原生工程含此表时需要 STAROPT 72，当前列和其他列均持久化。

[20 项定向测试](configuration.trx) 全部通过，其中 3 项新增用例覆盖配置约束、双球求交、离屏编辑器下拉切换、表达式编辑、撤销、重做、保存重开、拒绝旧版及重开后五列切换。App 隔离构建 0 警告、0 错误。完整测试项目在生成测试程序集后因证据复制任务禁止把派生内容放入 validation 目录而中断，直接运行生成的独立测试程序集通过。下方命令把通用构建输出指定在仓库的 artifacts 路径以避开该冲突。

## 实际追迹

原件无光源也无探测器。对原始组态和只把球 B 的中心 Z 从 1 改为 1.25 mm 的组态，分别逐列执行。对每列使用 X=0、±0.6 mm，Y=2.5 mm，Z=±3 mm，方向为朝向实体的 ±Z，波长 550 nm。光线总计 60 条。两次独立 ZOS-API 26.1 采集均使用临时副本并关闭自有会话，读取前后检查原始字节。首轮调试的 .NET 数组切片错误在二次采集前已修复。

| 配置 | 说明 | 运算 | 原始显示三角形 | 改后显示三角形 | 两档实测交点合计 |
|---|---|---|---:|---:|---:|
| 1 | A OR B | A+B | 9072 | 10656 | 24 |
| 2 | A AND NOT B | A-B | 7704 | 8424 | 24 |
| 3 | A AND B | A&B | 5040 | 6192 | 24 |
| 4 | A XOR B | A^B | 14112 | 16848 | 48 |
| 5 | NOT A AND B | A$B | 6408 | 8424 | 24 |

[本机逐点记录](check.jsonl)与 [Zemax 原生段数据](native.json)的[逐配置对照](comparison.json)共匹配 144 个边界，最大位置误差 5.551115123125783×10⁻¹⁶ mm，方向差 0，最大累计光程差 8.881784197001252×10⁻¹⁶ mm。只对照对象 3 的实际交点，光源起点与离开场景后的显示延长线不计作碰撞。每个组态均独立保存并重开一次，再检查 4 个对象的世界坐标网格哈希、当前列、说明、逐条射线的交点、出射方向、法线、面号和光程，全部相同。Null 对象没有物理网格。这里检查三维几何和求交，未对照屏幕截图或厂商三角化细节。

## 面号和法线为何不同

1. [产品实现](../../../../src/OpticalSystemDesign.Core/NonSequential/NonSequentialTracingEngine.Boolean.cs)保存物理父对象索引乘以一百万再加局部面号，并据此回查膜层和材料。两个单面球体得到 1 和 1,000,001。将父序号直接当作原生面号时，A$B 一列的 24 个边界原始编号不同，已在 comparison.json 保留原始统计。
2. [对调操作数的独立 Zemax 控制](native-swapped.json)将布尔对象位置补偿为第一个操作数的原始球心高度。A$B 对应 B−A、A−B 对应 B$A，其他操作对调左右。所有 144 个原生交点、出射方向及原生法线均与对应组态一致，交换并集、交集和异或顺序后 96 个原生面号互换。原生差集按被减体、减体排序。
3. [按两球方程独立判定归属](face-proof.json)得到 144/144 个产品面归属正确。48 个切除面上原始法线方向相反，直接向量差最大 2。原生输出与父球外法线相同，产品输出与布尔实体外法线差最大 4.44×10⁻¹⁶。建议对照时解释单面双球的面号和法向约定，保留底层物理归属。未验证的多父体、多面、嵌套布尔体和带镀膜切除面不据此推断。

## 复查命令

已有采集结果时，只需在仓库根目录运行以下两个离线脚本。

```powershell
$d = 'validation/rechecks/2026-12-13/boolean-multi'
python "$d/compare.py"
python "$d/face-proof.py"
```

完整复验时，先生成隔离构建和探针记录。探针项目引用本目录 build 中的隔离 Core，测试工程使用独立的 artifacts 输出目录。下列 Zemax 命令需要本机授权和 Ansys 自带的 CPython。

```powershell
$d = 'validation/rechecks/2026-12-13/boolean-multi'
$file = "$HOME/Documents/Zemax/Samples/Non-sequential/Geometry Creation/Boolean Example 1-  basic operations.ZMX"
dotnet build src/OpticalSystemDesign.App -c Release -m:1 --artifacts-path "$d/build" -p:RestoreLockedMode=true
dotnet test tests/OpticalSystemDesign.Tests -c Release -m:1 --artifacts-path artifacts/validation/ncom-independent-test -p:RestoreLockedMode=true --filter "FullyQualifiedName~NonSequentialTextConfigurationTests|FullyQualifiedName~NonSequentialBooleanTests"
dotnet build "$d/probe/test.csproj" -c Release -m:1
dotnet "$d/probe/bin/Release/net10.0/test.dll" $file "$d/probe/bin/check.staropt" > "$d/check.jsonl"
$py = 'D:\Program Files\ANSYS Inc\v261\commonfiles\CPython\3_10\winx64\Release\python\python.exe'
& $py -B "$d/native.py"
& $py -B "$d/native.py" --swap
python "$d/compare.py"
python "$d/face-proof.py"
```
