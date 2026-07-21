# 未修复隐患与边界缺陷清单 (bugunfix.md)

本文档最初记录静态审计及调试检查中发现的潜在隐患、边界异常与安全性能问题；现作为逐项核验、修复与独立提交的追踪记录保留。

## 核验与修复状态

| 项目 | 核验结论 | 状态 | 提交 |
|---|---|---|---|
| BUG-01 | 收发两端都存在整文件内存加载 | 已修复，18/18 tests | `fix: stream QUIC file hashing and reads` |
| BUG-02 | QUIC 无对端认证；当前尚未接入 App/CLI | 已修复，20/20 tests | `fix: require pinned mutual TLS for QUIC` |
| BUG-03 | 无 flatline timer，且断线后不重连 | 已修复，14/14 tests | `fix: restore client keep-alive recovery` |
| BUG-04 | 新连接覆盖旧连接并共享解析状态 | 已修复，15/15 tests | `fix: isolate server client connections` |
| BUG-05 | 现象修正：奇数字节会被静默截断而非返回 nil | 已修复，12/12 tests | `fix: reject odd-length UTF-16 clipboard data` |
| BUG-06 | GUI 未接入启动权限门禁；运行时撤权也无状态同步 | 已修复，17/17 tests | `fix: surface accessibility permission loss` |
| BUG-07 | 数值地址读取无 DNS，本机约 1 ms，且与原版一次性同步读取一致 | 无需修复 | N/A |
| BUG-08 | DSOP 已解码但 options 被丢弃 | 已修复，13/13 tests | `fix: apply client DSOP options` |
| EXTRA-01 | QUIC 消息长度、chunk offset、manifest size 和异常清理缺少约束 | 已修复，19/19 tests | `fix: enforce QUIC transfer bounds` |
| EXTRA-02 | 控制通道固定明文 TCP，但 UI 可显示 TLS 锁图标 | 已修复，26/26 tests | `fix: enable pinned TLS on the control channel` + `fix: restore TLS fingerprint trust prompt` |

---

## 1. 网络与传输层 (Networking & Security)

### [BUG-01] QUIC 文件传输大文件内存爆满 (OOM 隐患)
- **文件与行号**: `Sources/InputLeapCore/QUICFileTransfer.swift` (`processIncomingTransfer`)
- **现象**: 接收端在文件传输完成校验 SHA-256 时，使用 `try Data(contentsOf: tempURL)` 将整个临时文件一次性一次装载进 RAM 内存。
- **风险**: 当传输多 GB 级大文件（如 4GB ~ 10GB 视频或镜像）时，会导致应用内存溢出 (OOM) 崩溃。
- **建议修复方向**: 使用 `CryptoKit.SHA256` 结合 `FileHandle` 流式分块（如 64KB/1MB buffer）增量更新哈希 `hasher.update(data:)`，避免全量读入内存。

### [BUG-02] QUIC 未校验对端身份与证书 (局域网伪造风险)
- **文件与行号**: `Sources/InputLeapCore/QUICFileTransfer.swift` (`sendFile`, `start`)
- **现象**: QUIC 连接配置中显式设置 `sec_protocol_options_set_peer_authentication_required(secOptions, false)` 且验证回调直接返回 `completion(true)`。
- **风险**: 在公共 Wi-Fi 或受信任度低的局域网环境下，任意未经配对的节点均可向本机发送 QUIC 文件请求。
- **建议修复方向**: 在生产环境中引入 PIN 码配对绑定或自签名 TLS 证书指纹比对机制。
- **修复记录**: 收发端构造时均强制提供本机 `SecIdentity` 与对端证书 SHA-256 指纹；QUIC 启动时启用 peer authentication、设置本机身份，并以常量时间比较固定对端叶证书指纹。已删除关闭认证和无条件信任路径。

### [BUG-03] Client 端缺少静默断线超时定时器 (Keep-Alive Death Window)
- **文件与行号**: `Sources/InputLeapCore/ClientSession.swift`
- **现象**: Client 收到 Server 的 `CALV` 会回包，但 Client 本身未启动 `3 * keepAliveRate` (如 9 秒) 的主动平坦线检测定时器。
- **风险**: 当网络物理拔线或 Server 端异常崩溃且未发送 TCP FIN/RST 包时，Client 会一直卡在 `.ready` 状态而无法自动触发断线重连。
- **建议修复方向**: 移植原版 `ServerProxy::setKeepAliveRate` 的定时器逻辑，在超时未收到 Server 任何消息时主动断开并切入重连流程。

### [BUG-04] Server 端单连接覆盖缺陷 (Multi-Client Connection Overwrite)
- **文件与行号**: `Sources/InputLeapCore/ServerSession.swift` (`handleNewConnection`)
- **现象**: `handleNewConnection` 收到新 TCP 连接时直接执行 `activeConnection = conn` 覆盖旧连接。
- **风险**: 当有第二个 Client 误连或重连时，第一个正常连接的 Socket 引用丢失导致资源泄漏，且旧 Client 端无法收到明确的被踢下线通知。
- **建议修复方向**: 维护 `[ClientConnection]` 映射表或在覆盖前显式调用 `oldConn.cancel()`。

---

## 2. macOS 平台与 UI 层 (Platform & UI)

### [BUG-05] UTF-16 剪贴板奇数字节解码失败 (Clipboard UTF-16 Boundary)
- **文件与行号**: `Sources/InputLeapPlatform/MacOSPasteboardManager.swift` (`unmarshallTextPayload`)
- **现象**: 当 `fmt == 2` (UTF-16 Big Endian) 时直接调用 `String(data: subData, encoding: .utf16BigEndian)`。
- **风险**: 如果网络传输或对端发来的 payload 字节数由于畸形数据出现奇数字节，`.utf16BigEndian` 解码会返回 `nil`，导致剪贴板同步静默失效。
- **建议修复方向**: 解码前检查 `byteCount % 2 == 0`，若为奇数则截断末尾孤立字节或返回防护错误。

### [BUG-06] Accessibility 权限运行时被取消缺乏回调通知
- **文件与行号**: `Sources/InputLeapPlatform/MacOSInputInjector.swift`
- **现象**: 依赖 `CGEvent.post(tap: .cghidEventTap)` 注入事件，若用户在应用运行期间在“系统设置”中取消了辅助功能权限，`CGEvent.post` 会静默失败。
- **风险**: 用户界面显示 `InputLeap is running`，但按键和鼠标注入实际均无效。
- **建议修复方向**: 增加定时器或在事件注入失败时重新调用 `AXIsProcessTrusted()` 校验，并在 UI 上呈现权限丢失警告。

### [BUG-07] 网络接口 IP 获取性能与网卡状态变化 (IP Lookup)
- **文件与行号**: `Sources/InputLeapPlatform/MacOSNetworkInterfaces.swift`
- **现象**: `getifaddrs` 与 `getnameinfo` 在网卡切换（如 VPN 启动、Wi-Fi 断开）时同步调用。
- **风险**: 遇到异常虚拟网卡（如某些 VPN 驱动 `utun`）响应较慢时，可能在刷新界面 IP 时造成微小卡顿。
- **建议修复方向**: 将 `MacOSNetworkInterfaces.ipAddresses()` 放入后台队列异步执行，再将结果推回 `@MainActor` UI。

---

## 3. 协议与契约层 (Protocol & Edge Cases)

### [BUG-08] `DSOP` (SetOptions) 字段解析后未应用到 Session 配置
- **文件与行号**: `Sources/InputLeapCore/ClientSession.swift` (`handleMessage`)
- **现象**: 握手收到的 `setOptions` (`DSOP`) 消息成功切换状态为 `.ready`，但未解析保存其中的自定义键值配置（如 `halfDuplex`、`mouseScrollDelta`）。
- **风险**: 若服务端设置了特定的握手参数选项，客户端无法应用相应的控制策略。
- **建议修复方向**: 建立 `ConnectionOptions` 结构体解析保存 `options` 数组并提供给输入注入器与切屏逻辑。

---

## 补充发现

### [EXTRA-02] 控制通道 TLS 状态误报
- **现象**: Client/Server 实际固定使用明文 TCP，但主窗口曾仅依据 “Enable SSL” 设置显示锁图标。
- **修复记录**: Client/Server 已接入 Network.framework TLS，直接加载原版 `SSL/InputLeap.pem`，客户端固定校验 `TrustedServers.txt`，服务端按 “Require client certificate” 校验 `TrustedClients.txt`。首次遇到未知证书时显示原版式指纹确认，接受后按原版格式持久化；拒绝则中止握手。身份只导入进临时钥匙串，不污染用户默认钥匙串；证书缺失时 fail closed。锁图标仅在 TLS transport 实际 ready 后显示。
