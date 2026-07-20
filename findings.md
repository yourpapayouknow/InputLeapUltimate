# 调研发现与决定

## 用户要求

- 详细参考 `refrences` 中三个 clone 仓库。
- 彻底重构当前 InputLeap，使用本机环境的 Swift 原生开发。
- 增加跨机器文件复制粘贴传输。
- 文件传输必须与键鼠连接隔离，不能影响正常键鼠流转。
- 新传输要求快速、可靠，可采用 QUIC，不可使用 TCP。
- 新功能实现前，先保证基础功能和底层实现方式与原版一致。
- 先制定详细计划，再按计划持续执行。
- 正式编程前建立本地 Git 仓库；每个改动单独提交以便精确回滚。
- CodeGraph 需要持续更新。

## 已确认事实

- 工作区根目录：`/Users/mac/codexproj/InputleapUltimate`。
- 当前可见主目录为 `inputleapultimate`，参考目录实际拼写为 `refrences`。
- `inputleapultimate` 当前为空目录（`du` 为 0 B），所以这不是“在现有 Swift 源码上重构”，而是需要从原版行为契约开始建立 Swift 实现；不能假称已有主源码已迁移。
- 三个参考仓库为 `refrences/input-leap`、`refrences/crosspaste-desktop`、`refrences/yank`。
- 工作区根目录本身不是 Git 仓库。
- 三个 reference 目录是独立 Git 仓库，当前分支分别显示为：crosspaste `main`、input-leap `master`、yank `master`，初查均未显示工作树改动。
- 用户已授权持续更新 CodeGraph；根目录与三个 reference 均已运行 `codegraph init -i`。
- 初始 CodeGraph 状态：主仓 0 个源码文件；InputLeap 563 文件/7,753 节点/12,148 边；CrossPaste 1,116 文件/18,969 节点/44,518 边；Yank 48 文件/1,067 节点/2,054 边。
- 本地主仓已在 `main` 建立，初始可回滚提交为 `de10cc1 chore: establish refactor baseline`。
- reference 精确提交：CrossPaste `7744cac764d0dc986a263ee42b1ab290d4a3fee9`；InputLeap `34a34fb20b93113a6b26052cb5a54f9be2327775`；Yank `56a5a73093d50dd6b81fd0735f1c8e7abd79b0ee`。
- 三仓上游分别为 `input-leap/input-leap`、`CrossPaste/crosspaste-desktop`、`nasiridrishi/yank`；CodeGraph 只生成各仓未跟踪的 `.codegraph/`，没有改动受控源码。
- InputLeap README 声明支持服务端/客户端键鼠共享、屏幕边缘切换、热键切换、Bonjour 自动配置和剪贴板共享；当前快照 README 标明 macOS 10.12+。
- InputLeap 的 `IClientConnection` 暴露协议 1.6 消息，包括 query/enter/leave、键盘、鼠标、滚轮、screensaver、options、keep-alive、close、clipboard 以及 `send_drag_info_1_6`；是否有完整文件内容通道仍需沿调用链验证。
- InputLeap 网络层符号明确包含 `TCPListenSocket`、`TCPSocket` 和 `SecureSocket`；原版键鼠控制面应按 TCP/TLS 契约保留，新增非 TCP 约束适用于独立文件数据面。
- `ClientProxy1_6` 从同一个 `IClientConnection.get_stream()` 同时处理输入、剪贴板、心跳、`sendDragInfo`、`file_chunk_sending`、`fileChunkReceived` 与 `dragInfoReceived`。原版现有文件块和键鼠共享流，不能满足用户要求的故障/背压隔离。
- InputLeap macOS 键位层 `OSXKeyState` 依赖 Carbon/TIS input source 做布局与 KeyID/修饰键映射；注释明确其注入路径会向 HID manager 发虚拟键事件，层级低于 window manager 的 Carbon `CGEventPost`。
- InputLeap 的 `ClientApp` 自带重连退避与 connected/failed/disconnected 状态处理；Swift 迁移需要以其时序为契约，而不是仅做到“能连上”。
- CrossPaste 是 Kotlin/Compose 多模块工程；README 声明文本、颜色、URL、HTML、图片、文件、端到端加密、仅局域网和本地存储。
- CrossPaste 的 E2E `DiscoveryDriver` 使用 mDNS 服务类型 `_crosspasteService._tcp.local.`；这说明其现有发现/服务语义面向 TCP，不能直接作为本项目非 TCP 文件数据面。
- CrossPaste macOS 边界通过 `MacosApi.writeFilesToPasteboard(count, resolver)` 暴露文件延迟解析回调，值得作为 Swift/AppKit 文件剪贴板语义参考。
- Yank README 和架构图明确使用 `TCP` 端口 `9876`，因此其传输层不符合新增功能约束。
- Yank 可借鉴的已证实产品语义包括：10 MB 以上只先发送元数据、粘贴时按需下载；传输状态包含 pending/in-progress/paused/completed/failed/cancelled；PIN 配对和 AES-256-GCM。
- Yank 默认文件块为 1 MiB，块记录 offset/checksum/is-last；接收端在目标同目录写隐藏临时文件并在完成后原子移动，支持从 offset 继续。
- Yank 使用 MD5 做分块和全文件 checksum；本项目只借鉴流程，不采用 MD5 作为安全完整性算法。QUIC 自带 AEAD，若还需端到端内容摘要，应使用本机 CryptoKit 的 SHA-256。
- `MEMORY.md` 未检索到本项目或三个 reference 的历史记录，本次不依赖旧记忆。

## 当前解释（待证据修正）

- “本机环境 Swift 原生”暂按 macOS 原生实现处理。
- “不使用 TCP”暂按仅约束新增文件数据面处理；否则可能与保留原版键鼠传输语义冲突。
- “底层实现一模一样”按同等 OS 事件/剪贴板语义和协议行为理解；Swift 与 C/C++ 的源码、ABI、内存布局无法字面一致。

## 技术决定

| 决定 | 理由 |
|---|---|
| 原版作为行为 oracle 保留到一致性门禁通过 | 支持同输入差分验证。 |
| 先查本地 SDK 与部署目标，再确认 QUIC API | 避免基于版本记忆设计不可编译方案。 |
| 不自造可靠 UDP | QUIC 已提供可靠流、拥塞控制和加密；自造会扩大风险。 |
| 根仓忽略 `refrences/` 与 `.codegraph/` | reference 保持各自提交历史；CodeGraph 是可再生索引。 |
| Yank/CrossPaste 只借鉴语义，不复用其 TCP 传输 | 两者当前证据均指向 TCP 服务；用户明确禁止新增文件通道使用 TCP。 |
| 不迁移 InputLeap 现有共享流文件块设计 | 它与键鼠、心跳共享 `IStream`，违反独立连接和独立背压要求。 |
| macOS 键盘迁移必须保留 TIS/Carbon 映射和 HID 注入语义 | 只换成高层 AppKit 事件会破坏布局、修饰键和底层行为一致性。 |

## 待补证据

- 主源码目录类型、当前 Swift 完成度、构建入口与测试状态。
- 三个 reference 的 commit、license、核心架构、文件/剪贴板实现和协议细节。
- 原版 macOS 输入捕获/注入、剪贴板与网络的真实调用链。
- 本机 Xcode/Swift/macOS SDK/部署目标及 Network.framework QUIC 可用性。
- InputLeap `send_drag_info_1_6` 是否仅传元数据、是否有独立内容流，以及现有实现完整度。
- CrossPaste 的实际文件内容协议、连接复用/隔离、分块、校验与加密调用链。
- Yank 的延迟文件请求消息与临时落盘细节，仅作为 UX/状态机对照。

## 问题与处理

| 问题 | 处理 |
|---|---|
| CodeGraph 初始未初始化 | 用户授权后已对主仓及三个 reference 完成初始化；后续提交后检查同步状态。 |
| 根目录不是 Git 仓库 | 后续分别记录各子项目状态，避免假设统一版本边界。 |

## 资源

- `/Users/mac/codexproj/InputleapUltimate/inputleapultimate`
- `/Users/mac/codexproj/InputleapUltimate/refrences/input-leap`
- `/Users/mac/codexproj/InputleapUltimate/refrences/crosspaste-desktop`
- `/Users/mac/codexproj/InputleapUltimate/refrences/yank`
