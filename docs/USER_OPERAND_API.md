# UDOC 本机外部程序 API

按用户 2026-12-01 的选择，外部程序使用本软件 API 重新编译。这里没有实现原厂 ZOS-API 的二进制服务器，现有依赖该服务器的 EXE 不能直接互换。

在评价函数编辑器点击 **UDOC 程序**，选择程序编号 0..99，再选择已编译的本机程序。绑定包括绝对路径和 SHA-256，随本机设置保存；修改程序后需要重新绑定。绑定不写入 STAROPT，打开工程不会注册外部程序。

新建本地 UDOC 行：Prog# 为程序号，Data=0 执行；Data=1..1000 读取同一镜头本轮较早成功调用写入的槽，不再次启动进程。四个传入值由 `session.Arguments` 获取。超时为 ms，0=50000，范围 1..600000。返回数组属于镜头，不属于程序号，不跨候选、配置或评价保留；缺少槽明确报错。原始 ZMX 导入行仍只读。

共享 Core 程序接口位于 `OpticalSystemDesign.Core.Extensions.UserOperandSession`。完整可编译示例在 [`tools/OpticalSystemDesign.UserOperandSample`](../tools/OpticalSystemDesign.UserOperandSample/Program.cs)。新建 .NET 10 控制台程序并引用 Core 项目，或引用安装目录中相同版本的 `OpticalSystemDesign.Core.dll`：

```csharp
using OpticalSystemDesign.Core.Extensions;
using OpticalSystemDesign.Core.Optimization;

await using var session = await UserOperandSession.ConnectAsync();
var effectiveFocalLength = await session.EvaluateAsync(new MeritOperandDefinition
{
    Type = "EFFL", ZemaxIntegerParameters = [0, 1],
    ZemaxDataParameters = [0, 0, 0, 0]
});
await session.PublishResultsAsync(new Dictionary<int, double>
{
    [0] = effectiveFocalLength,
    [1] = session.Arguments[0] * effectiveFocalLength,
    [1000] = session.Arguments[3]
});
```

`GetSystemAsync` 读取完整光学快照；`EvaluateAsync` 运行真实共享 Core 计算；`SetSurfaceRadiusAsync` 和 `SetSurfaceThicknessAsync` 修改服务器的独立镜头副本，单位为 mm。后续查询读取修改后的模型，当前工程和其他优化候选不受影响。递归 UDOC/ZPLM/CMFV/TOLR、依赖有序表状态的操作数和保留项不能作为独立 API 查询。

每次调用拥有随机私有管道、会话令牌、独立进程及候选镜头副本；连接限定同一系统用户。协议 v1 使用四字节小端长度加 JSON，单消息不超过 8 MiB；每次调用最多 1024 个请求、128 次光学查询。SDK 串行发送请求，处理取消。只有程序正常退出且有限槽 0 已返回，结果才发布到有序评价表。崩溃、超时、取消、非法请求或部分结果失败不会发布部分槽。超时和取消仅结束本次启动的进程树。

镜头副本隔离不等于操作系统沙箱；本机程序仍以当前用户权限运行。只应绑定自己选择的程序。程序路径、哈希或启动参数不能由导入工程设置。

本地 UDOC 行要求 STAROPT 48／快照 schema 15；普通文本导出拒绝丢失该本地定义。更高版本功能按实际内容选取上限。功能与失败验证见[本批证据](../validation/rechecks/2026-12-01/operand-completion/README.md)。
