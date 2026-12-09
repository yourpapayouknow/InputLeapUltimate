# InputLeap macOS / Windows 核心编码规则

状态：强制执行
适用范围：macOS 原生端、Windows 11 WinUI 3 原生端，以及双方共享的协议、状态机和文件传输行为。

## 1. “绝对对齐”的定义

两端不要求源码结构或 UI 像素相同。对同一输入，两端必须产生相同的可观察结果：

- 相同的 wire bytes 或等价 JSON 数据；
- 相同的协议协商、状态转换、超时、取消和错误结果；
- 相同的输入、剪贴板、文件与文件夹操作语义；
- 相同的边界校验、哈希校验、缓存生命周期和失败清理；
- UI 使用各自系统原生控件，但入口、默认值、启停结果和错误状态一致。

契约优先级从高到低：

1. `fixtures/` 中的跨语言 fixture；
2. 本文件列出的常量和状态规则；
3. macOS 与 Windows 对称测试；
4. 任一平台的具体实现。

发生冲突时停止合并，先修正契约和 fixture；不得让 Windows 猜 Swift 行为，也不得让 macOS 猜 C# 行为。

## 2. 边界与依赖

保持四个实际边界，不为未来需求预建接口、工厂或桥接层：

| 边界 | macOS | Windows | 规则 |
|---|---|---|---|
| Protocol | `InputLeapProtocol` | `InputLeap.Protocol` | 消息、编解码、上限；不得依赖 AppKit、WinUI 或 Win32 |
| Core | `InputLeapCore` | `InputLeap.Core` | client/server 状态机、TLS、QUIC、屏幕布局 |
| Platform | `InputLeapPlatform` | `InputLeap.Windows` | 输入、系统剪贴板、证书、文件系统和压缩 |
| UI | `InputLeapApp` | `InputLeap.WinUI` | 只驱动模型和显示状态；不得自行解析 wire 数据 |

- 共享的是契约和测试，不共享 Swift/C# 二进制。
- Core 可以调用当前平台的具体实现；只有出现第二个真实实现或测试替身确实需要替换时才抽接口。
- Platform 不复制协议状态机，UI 不复制 Core 分支。
- 一个常量、校验器或帧处理流程只能有一个平台内定义点。

## 3. 最小实现规则

- 先复用仓库现有实现，再用 Swift/.NET 标准库，再用系统原生 API；没有充分理由不得增加依赖。
- 两处完全相同的无状态逻辑放到同文件的私有函数；一次性逻辑保持内联。
- 禁止空壳 facade、未调用的“以后会用”类型、单实现工厂和重复 DTO。
- 禁止把平台路径、用户名、IP 或证书写死在代码和测试中。
- 外部数据必须在入口校验长度、数量、版本、路径、offset 和标识符；安全校验不得为减少代码而删除。
- 网络、压缩、哈希和文件 IO 不得阻塞 UI 线程；取消、断线和失败必须唤醒等待者。
- 日志不得包含私钥、完整认证材料或用户文件内容。
- 注释只解释协议来源、安全边界或非显然约束，不复述代码。

## 4. 共享常量

以下值改变即视为协议变更：

| 项目 | 固定值 |
|---|---|
| 控制端口 | TCP `24800` |
| 协议版本 | major `1`，minor `7` |
| 控制帧长度 | 4-byte unsigned big-endian |
| 控制 payload 上限 | `4 MiB` |
| 协议字符串/列表上限 | `1 MiB` |
| 文件剪贴板消息 code | `DFCB` |
| 文件剪贴板版本 | `1` |
| DFCB JSON 上限 | `256 KiB` |
| 单个 offer/request 项数 | `1...256`，ID 不得重复 |
| 文件名上限 | `1024` 个 UTF-8 bytes |
| 文件数据端口 | QUIC `24801` |
| QUIC ALPN | `inputleap-file` |
| QUIC 消息帧 | 4-byte unsigned big-endian JSON 长度 |
| QUIC 单消息上限 | `1 MiB` |
| 文件 chunk | 最大 `64 KiB`，offset 必须连续 |
| 单文件默认上限 | `10 GiB` |
| QUIC idle timeout | `30 s` |
| 客户端重连 | `1 s` |

`DFCB` 只在双方协商到协议 1.7 或更高时路由。未知版本、未知类型、超限消息和畸形帧必须 fail closed。

## 5. 文件剪贴板契约

### 5.1 元数据

- 消息只有 `offer`、`request`、`cancel`。
- UUID 使用标准带连字符格式；JSON 属性顺序不构成语义。
- 名称不得为空、`.`、`..`，不得包含 `/`、`\` 或 NUL。
- 普通文件的 `archiveFormat` 必须为空。
- 目录的 `archiveFormat` 必须为 `zip`。

### 5.2 延迟粘贴

严格保持以下顺序：

1. 源端复制文件/目录时只读取路径和元数据并发送 `offer`。
2. 目标端收到 `offer` 后注册系统原生延迟数据提供者，不请求内容。
3. Finder/Explorer 实际取数据时，目标端只发送一次匹配 offer/item ID 的 `request`。
4. 源端收到 `request` 后才读取普通文件；目录此时才创建 ZIP。
5. 数据通过独立 QUIC mTLS 连接传输，控制连接不承载文件 bytes。
6. 目标端写入 transfer-ID 专属缓存，校验尺寸和 SHA-256 后原子提交。
7. 目录 ZIP 通过安全校验后解压，系统粘贴目标获得实际文件/目录 URL。
8. `cancel`、断线、剪贴板所有权丢失和失败都必须结束等待并清理本次临时产物。

禁止用监听 `Cmd/Ctrl+V` 代替系统延迟提供者；右键、菜单和快捷键粘贴必须具有相同行为。

### 5.3 目录 ZIP

- ZIP 只能包含一个与 offer 名称相同的顶层目录。
- 拒绝绝对路径、`..` 穿越、符号链接和 Windows reparse point。
- 解压前验证全部 entry，不能边解压边发现路径逃逸。
- 源端 ZIP 和目标端未提交临时文件在成功、失败或取消后都要清理。
- 已交给 Finder/Explorer 的接收缓存不得提前删除。

## 6. 安全与状态机

- 控制 TLS 和 QUIC 都使用相同身份体系及 SHA-256 指纹 pinning。
- 未知证书只能经用户明确确认后持久化；拒绝或 UI 不可用时 fail closed。
- 指纹比较使用固定时间比较。
- `disconnected → connecting → handshaking → ready` 是唯一正常连接路径。
- 半包只缓存；非法长度、未知消息或解析失败关闭对应连接，不保留半初始化状态。
- `CALV` 按协商 heartbeat 处理，flatline 窗口为 heartbeat 的三倍。
- 重连、停止和失败必须取消旧 timer、旧 connection 和旧 pending work。
- 多客户端的 decoder、clipboard 状态、peer 和错误必须按连接隔离。
- 离开远端屏幕、断线或注入失败时释放已按下的修饰键，避免卡键。

## 7. 平台对称实现

| 能力 | macOS 原生实现 | Windows 原生实现 | 必须对齐 |
|---|---|---|---|
| 控制连接 | Network.framework | `TcpClient`/`TcpListener` + `SslStream` | wire、TLS、状态机 |
| 文件数据 | Network.framework QUIC | `System.Net.Quic` | ALPN、mTLS、帧、chunk、哈希 |
| 文本剪贴板 | `NSPasteboard` | Win32/OLE clipboard | 格式优先级、回声抑制 |
| 文件延迟呈现 | pasteboard data provider | `IDataObject`/`OleSetClipboard` | request 触发时机、取消 |
| 目录压缩 | macOS 原生 ZIP 工具 | `System.IO.Compression` | ZIP 结构和安全规则 |
| 输入捕获/注入 | CoreGraphics/AppKit | hooks/`SendInput` | 键码、modifier、坐标、释放 |
| UI | SwiftUI/AppKit | WinUI 3 | 入口、默认值、操作结果 |

Windows 不得为了“复用”引入 Swift 桥接；macOS 不得为了“统一”模拟 Win32/COM。

## 8. 测试与合并门槛

每个非平凡分支至少有一个能失败的测试。协议和跨平台行为必须满足：

- macOS `swift test` 全量通过；
- Windows 对称测试全量通过；
- `fixtures/control-wire.txt` 在 Swift/C# 中逐字节往返一致；
- DFCB 与 QUIC 在 Windows Core 合并前补齐共享 JSON fixture，并由两端消费；
- Mac server ↔ Windows client、Windows server ↔ Mac client 都完成 ready、输入、文本剪贴板和故障恢复；
- 文件、目录分别双向验证“未粘贴不传输、粘贴只请求一次、哈希一致、取消不阻塞”；
- 畸形帧、超限、错误证书、源文件消失、断线和不安全 ZIP 均 fail closed。

协议变更必须同时包含：

1. 共享 fixture/契约变更；
2. Swift 编解码与测试；
3. C# 编解码与测试；
4. 版本协商或向后兼容说明。

两端提交可以位于不同仓库，但必须在提交信息或变更记录中互相引用；任一端未完成前不得发布混合版本。

## 9. 提交规则

- 一个提交只改变一个可描述、可回滚的行为。
- 测试与对应实现放在同一提交；纯文档规则独立提交。
- 不混入无关格式化、重命名或相邻重构。
- 提交前执行目标测试、全量测试和 diff 检查。
- 评审时逐项回答：wire 是否变、状态机是否变、安全边界是否变、另一平台是否需要对称提交。

Windows 端实施顺序与验收矩阵见 `docs/windows-implementation-plan.md`；视觉规则仍由各平台获批的 `DESIGN.md` 管理，本文件不替代 UI 设计系统。
