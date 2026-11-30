# 2026-11-30 三平台测试版与 OTA 发布

源码 `6ddb22a76b8a4e5bcfa6245dd3bda74e8277cc30` 通过 [Desktop build and publish 46389013431](https://github.com/VendettaMask/opticalsystem/actions/runs/46389013431) 完成完整三平台打包、OTA 签名、公开上传和 Mac 更新源激活。[公开测试版 v1.0.4-test.20261130](https://github.com/VendettaMask/opticalsystem/releases/tag/v1.0.4-test.20261130) 已包含 Windows x64、Windows ARM64 与 Apple Silicon DMG。产品版本仍为 1.0.4，Windows 云端构建编号为 `46389013431`，Mac 构建号为 `1.59.1`。

发布源码包含此前同步的全部代码修改和本轮更新说明；新增日期标签固定到该提交，没有移动旧标签或替换旧发布。标签推送只触发一次完整发布。源提交之后的 `a70a6c668a183f85224c3bb58dd7a5bfe4cb23b5` 只激活签名 Mac 清单，不改变安装包的来源。

## 验证范围

| 项目 | 实际结果 |
| --- | --- |
| Windows x64 | 完整解决方案锁定还原与 Release 构建通过，零警告／错误；237 项发布检查、16 项实际包检查和 8 项实际包 OTA 辅助进程检查通过。测试零失败／跳过。 |
| Windows ARM64 | Windows x64 节点交叉构建，完整构建零警告／错误；237 项发布检查通过，零失败／跳过。两个架构重复执行同一组检查，不合计为不同测试。没有原生 ARM64 安装验收。 |
| Apple Silicon | 原生完整构建零警告／错误，153 项发布检查通过，零失败／跳过；DMG 挂载后核对 1822 个 bundle 文件。云端隔离副本的下载取消、待安装取消、篡改拒绝、更新替换与重启四项均通过。 |
| 公开附件 | 三份附件均为 uploaded；公开下载无认证 HTTP 200，Content-Length 与资产长度相同。服务端 SHA-256 与三平台构建日志、发布正文及 Windows 签名一致。未在本机再次完整下载约 925 MB 的安装文件。 |
| Windows OTA | 调用默认 Release 中实际产品的 `GitHubReleaseUpdateService.ParseReleases`，使用其嵌入公钥。两个架构在构建编号 0、45929502122、45940664796 下均识别本轮 `UpdateAvailable`；编号 46389013431 返回 `UpToDate`。8 组输入检查不计为新增测试用例。较新包验证完整签名、源码、架构、大小与摘要；已是最新版时按产品契约不返回安装包。 |
| Mac OTA | 云端对实际 DMG 与清单签名、核对公开资产后激活更新源。本机以固定公钥独立通过公开清单 Ed25519 验签；仓库 API 与公开 raw 地址逐字节一致，条目的发布页、下载 URL、长度及构建号与本轮公开包一致。 |

最终公开核对于 **2026-11-30 17:53（北京时间）**完成，完整身份、摘要、任务编号、输入组合和观察时间见 [verification.json](verification.json)。没有把签名清单、安装包、Actions 检查产物或源码重复入库；清单原件由 `updates/macos/appcast.xml` 的上述提交保存，原始云端检查和发布回执由本次 Actions artifacts 按 30 天保留。

交付文档通过 `verify-documentation.ps1 -Strict`：2254 份文档，失效链接、Markdown 围栏错误、本地专用链接和当前指南重复段落均为零。文档检查与产品测试分别记账。

## 独立普通 CI 与边界

为释放构建节点，取消了同次同步触发的两次重复主分支 CI `46388222516`、`46389012864`，保留相同发布源码的[标签 CI 46389013540](https://github.com/VendettaMask/opticalsystem/actions/runs/46389013540)。截至本次核对，该独立 CI 有 **5 个失败任务、5 个仍在运行**：三个系统的 Frozen evidence、Linux 内置模块 contracts 和 Repository quality 失败；三系统主测试及 Windows／Mac 模块 contracts 仍在运行。此处只记录实际状态，未完成失败归因或修复，未把取消、失败或运行中的 CI 记为通过。

发布与 OTA 检查成功不代表普通 CI 全部通过，也没有重新运行完整 95 镜头精度矩阵。安装包仍沿用现有 Windows 测试签名范围与 Mac ad-hoc 签名范围；本轮没有新增 Windows Authenticode、Apple Developer ID 或公证。没有控制、安装、关闭或重启维护者本机软件，云端 Mac 更新实验只使用任务自有隔离副本。

新版客户端可在“帮助 → 关于”启用“包含测试版”并检查更新，下载校验后自行选择安装。旧版尚不识别测试通道或带源码短码 EXE 名称时，仍需从本次发布页手动安装一次引导包。软件工程与用户设置沿用既有安装保护。
