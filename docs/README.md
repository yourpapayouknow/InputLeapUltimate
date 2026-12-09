# 文档索引

当前有效文档仅本目录 4 份；历史计划、协议/平台参考与完整缺陷台账归档在 `.planning/`，不再维护。

| 文档 | 内容 |
|---|---|
| [architecture.md](architecture.md) | 分层、仓库地图、键鼠/剪贴板/文件/QUIC 数据流、服务模式、端口路径 |
| [protocol.md](protocol.md) | 控制面与 QUIC 线协议、版本降级、剪贴板/文件剪贴板格式、fixture |
| [status.md](status.md) | 已验证基线、已关闭缺陷、开放缺口、待实机验收项 |
| [testing.md](testing.md) | 自动测试命令与覆盖、手工验收用例、证据记录 |

## 历史归档

计划按任务归档在 `.planning/<日期>-<主题>/`：

| 目录 | 内容 |
|---|---|
| [2026-07-21-mainline-swift-rewrite](../.planning/2026-07-21-mainline-swift-rewrite) | Swift 原生重构主线；含控制协议/平台行为参考与 reference 审计归档 |
| [2026-07-27-windows-core-parity-convergence](../.planning/2026-07-27-windows-core-parity-convergence) | Windows 核心协议与状态机对称收敛 |
| [2026-07-28-mac-large-file-responsiveness](../.planning/2026-07-28-mac-large-file-responsiveness) | macOS 大文件响应性（已被 256 MiB 上限取代） |
| [2026-07-30-cursor-motion-upstream-parity](../.planning/2026-07-30-cursor-motion-upstream-parity) | 光标运动生命周期对齐 |
| [2026-07-30-mac-windows-delayed-paste-debug](../.planning/2026-07-30-mac-windows-delayed-paste-debug) | 双端延迟粘贴与统一剪贴板调试 |
| [2026-08-02-shortcuts-delayed-paste-regression](../.planning/2026-08-02-shortcuts-delayed-paste-regression) | 快捷键延迟粘贴回归 |
| [2026-08-03-mouse-low-framerate-diagnosis](../.planning/2026-08-03-mouse-low-framerate-diagnosis) | 鼠标低帧率诊断 |
| [2026-09-08-windows-reconnect-release](../.planning/2026-09-08-windows-reconnect-release) | Windows 重连修复与 3.0.4 发布 |
| [2026-09-09-free-stable-macos-signing](../.planning/2026-09-09-free-stable-macos-signing) | macOS 稳定自签名与授权保持 |
| [2026-12-09-doc-consolidation](../.planning/2026-12-09-doc-consolidation) | 文档合并：完整缺陷台账与 Windows 实施计划归档 |

会话历史按 5W1H 追加到 `history/history-<会话UUID>.md`。

## 规则入口

- 强制编码与协议规则：[codingrule.md](../codingrule.md)
- Windows UI 设计系统：[DESIGN.md](../DESIGN.md)
- 安装、权限与构建说明：[README.md](../README.md)
