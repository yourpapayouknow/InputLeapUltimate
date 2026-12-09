# Progress

## 2026-09-09

- 已确认根因：ad-hoc 签名的 designated requirement 随 CDHash 改变。
- 已确认用户要求直接实施完全免费的固定身份方案。
- 正在核验本机工具和签名流程。
- 已备份登录钥匙串和旧版 `/Applications/InputLeap.app`。
- 已创建 `/Users/mac/Library/Keychains/InputLeapSigning.keychain-db` 并导入十年期固定本地签名身份。
- 已修复 App Bundle 资源目录并将稳定签名、严格校验接入 `build-app.sh`。
- 已验证完整签名、Info.plist 绑定、资源封装以及双包 requirement 稳定性。
- 完整测试 74/74 通过。
- 已安装差异测试构建；等待完成从旧身份到固定身份的唯一一次辅助功能授权刷新。
- 用户已完成唯一一次迁移授权；随后连续覆盖正式 3.0.5 和 3.0.6，均无需重新授权并恢复安全连接。
- 源码提交 `a3ca620` 与历史提交 `faeb303` 已推送 `main`，标签 `v3.0.6` 已创建。
- Windows 117/117 测试、服务自检、最终部署、端口与连接检查通过。
- MSI/DMG 已构建、验证并上传，GitHub Release `v3.0.6` 发布完成。
- Windows gsudo 凭据缓存已关闭，活动会话为 0。
