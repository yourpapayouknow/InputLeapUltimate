# 文档索引

当前有效文档集中在本目录；历史计划与会话记录归档保留，不再维护。

## 当前有效

| 文档 | 内容 |
|---|---|
| [architecture.md](architecture.md) | 双端架构、模块地图、数据流、端口路径与已知缺口 |
| [control-protocol.md](control-protocol.md) | 控制面线协议契约，含 PacketStreamFilter 与 ProtocolUtil 格式 |
| [macos-platform-contract.md](macos-platform-contract.md) | macOS 输入捕获、注入、剪贴板与屏幕边界行为契约 |
| [reference-audit.md](reference-audit.md) | 三个上游参考仓库的固定提交、许可与借鉴边界 |
| [windows-implementation-plan.md](windows-implementation-plan.md) | Windows 11 原生端实施计划、待对齐任务与验收矩阵 |
| [bugunfix.md](bugunfix.md) | 缺陷核验、修复记录与回归证据台账 |
| [cross-screen-test-cases.md](cross-screen-test-cases.md) | Windows 与 macOS 双向手工验收用例 |

## 历史归档

计划按任务归档在 `.planning/<日期>-<主题>/`，每个目录保留当时的计划、调研与进度记录。

| 目录 | 主题 |
|---|---|
| [2026-07-21-mainline-swift-rewrite](../.planning/2026-07-21-mainline-swift-rewrite) | Swift 原生重构主线，阶段 1 至 11 |
| [2026-07-27-windows-core-parity-convergence](../.planning/2026-07-27-windows-core-parity-convergence) | Windows 核心协议与状态机对称收敛 |
| [2026-07-28-mac-large-file-responsiveness](../.planning/2026-07-28-mac-large-file-responsiveness) | macOS 大文件响应性修复，7 至 8 GiB 双机验收项已被后续 256 MiB 传输上限取代 |
| [2026-07-30-cursor-motion-upstream-parity](../.planning/2026-07-30-cursor-motion-upstream-parity) | 光标运动与原版行为对齐 |
| [2026-07-30-mac-windows-delayed-paste-debug](../.planning/2026-07-30-mac-windows-delayed-paste-debug) | 双端延迟粘贴与统一剪贴板调试 |
| [2026-08-02-shortcuts-delayed-paste-regression](../.planning/2026-08-02-shortcuts-delayed-paste-regression) | 快捷键延迟粘贴回归 |
| [2026-08-03-mouse-low-framerate-diagnosis](../.planning/2026-08-03-mouse-low-framerate-diagnosis) | 鼠标低帧率诊断 |
| [2026-09-08-windows-reconnect-release](../.planning/2026-09-08-windows-reconnect-release) | Windows 重连修复与 3.0.4 发布 |
| [2026-09-09-free-stable-macos-signing](../.planning/2026-09-09-free-stable-macos-signing) | macOS 稳定自签名与授权保持 |

会话历史按 5W1H 追加到 `history/history-<会话UUID>.md`。

## 规则入口

- 强制编码与协议规则：[codingrule.md](../codingrule.md)
- Windows UI 设计系统：[DESIGN.md](../DESIGN.md)
- 安装、权限与构建说明：[README.md](../README.md)
