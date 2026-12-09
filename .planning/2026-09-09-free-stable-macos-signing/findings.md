# Findings

- 当前已安装 App 使用 linker-generated ad-hoc 签名，designated requirement 绑定 CDHash；重建后 CDHash 改变，TCC 因而视为不同程序。
- 构建脚本目前只组装 App Bundle，没有对完整 Bundle 执行稳定身份签名。
- 本机当前没有有效代码签名身份。
- 免费可行方案是固定的本地自签名代码签名证书；其目标是稳定本机代码身份，不提供 Apple Developer ID 的公网信任与公证能力。
- SwiftPM 资源包原先位于 `.app` 根目录，会导致完整 Bundle 签名报 `unsealed contents present in the bundle root`；已改为 `Contents/Resources` 并增加运行时资源定位。
- Swift 链接产物自带 linker ad-hoc 签名；完整 Bundle 签名前必须移除，否则签名临时文件可能被错误纳入资源封装。
- 登录钥匙串会要求交互确认；专用空密码钥匙串配合仅含本地自签证书的私钥与 `apple-tool` 分区访问，可让自动构建无弹窗签名。
- 双包验证结果：CDHash 从 `844b8927...` 变为 `7a86b495...`，designated requirement 均为 Bundle ID 与证书根指纹 `7b69f225...` 的组合。
- 首个稳定签名构建已安装并成功启动；由于它从旧 ad-hoc 身份迁移，当前必须完成唯一一次辅助功能授权刷新。
- 用户刷新一次授权后，CDHash 为 `7a86b495...` 的差异测试构建、`844b8927...` 的正式 3.0.5 构建、`206f802f...` 的 3.0.6 构建均直接启动并显示安全连接；后两次覆盖没有再次授权，实际证明 TCC 权限随固定 requirement 保持。
- Windows 3.0.6 共 117/117 测试通过，服务自检通过；最终 Service、worker、WinUI 均来自 `release-v3.0.6-final`，服务 Automatic、TCP 24800 Established、UDP 24801 正常监听。
- v3.0.6 MSI 的 6 个 WinUI MUI 无效 LCID 已按既有方案清空，ICE 无错误（保留 ICE60 警告），管理安装解包 526 个文件且 WinUI 为 3.0.6.0。
- GitHub Release `v3.0.6` 已发布；MSI SHA-256 为 `d47be9d5ee38c9af0b97b9b4fd3a7d17683aa1bdc0fe9941b61c1fd06b5b3821`，DMG SHA-256 为 `65034b85961e45d83faaa1fe7a7125401c32881e8f2f9ab9a8bfe9333fd3cf8c`。
