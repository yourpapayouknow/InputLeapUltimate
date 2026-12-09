# 免费稳定 macOS 签名实施计划

## 目标

让 InputLeap.app 在本机后续重新构建时保持稳定代码身份，避免每版都重新授予辅助功能权限；全程不购买 Apple Developer Program。

## 成功标准

1. 使用固定的本地自签名代码签名证书完成整个 App Bundle 签名。
2. `codesign --verify --deep --strict` 通过，Info.plist 与资源进入签名封装。
3. 对两个内容不同的 App 重新签名后，CDHash 不同而 designated requirement 相同。
4. 构建脚本默认使用固定身份，身份缺失时明确失败，不能静默退回临时签名。
5. 安装最终包并验证一次授权后的下一次更新不再要求授权。
6. 提交并推送代码；修正 v3.0.5 发布资产（若本地验证通过）。

## 步骤

- [completed] 核验本机签名工具、构建脚本和 App Bundle 结构。
- [completed] 备份登录钥匙串与已安装 App，创建并导入固定自签名身份。
- [completed] 最小修改构建脚本，强制稳定签名并校验。
- [completed] 构建并执行双包身份稳定性测试。
- [completed] 安装、完成一次最终授权，再以不同构建覆盖并验证授权保持。
- [completed] 重新生成并校验发布资产，提交、推送并更新 GitHub Release。
- [completed] 追加本轮 5W1H 历史记录。

## 风险边界

- 自签名证书可免费解决本机 TCC 身份漂移，但不能替代 Apple Developer ID 公证；其他 Mac 首次安装仍可能出现 Gatekeeper 提示。
- 私钥只保存在本机登录钥匙串，不进入 Git、DMG 或 Release。
