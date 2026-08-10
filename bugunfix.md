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
| BUG-09 | 成立；原版把非法帧视为连接级格式错误并立即断开 | 已修复，28/28 tests | `fix: disconnect malformed packet streams` |
| BUG-10 | 成立；原版把维护的 modifier state 附加到鼠标/滚轮事件 | 已修复，29/29 tests | `fix: preserve modifiers on injected mouse events` |
| BUG-11 | 成立；当前缺少 F1-F12 与 ANSI 标点物理键映射 | 已修复，30/30 tests | `fix: complete macOS function and punctuation keys` |
| BUG-12 | 部分描述修正：断线会回调且临时文件已有 defer；默认 idle timeout 约 49.7 天且 task 退出未关连接 | 已修复，31/31 tests | `fix: bound QUIC transfer idle time` |
| BUG-13 | 成立；不仅未注入网格，服务端输入捕获与活动屏幕切换状态也尚未实现 | 已修复，34/34 tests | `feat: model server screen grid neighbors` + `feat: capture native macOS server input` + `fix: wire server grid edge switching` |
| BUG-14 | `postMouseRelative` 增量坐标超出 65535 时强转 UInt16 导致 Fatal Error 崩溃 | 已修复，50/50 tests | `fix: clamp relative mouse coordinates` |
| BUG-15 | `MacOSKeyMap` 缺失 Forward Delete、Home、End、PageUp、PageDown 按键映射 | 已修复，50/50 tests | `fix: complete macOS navigation key mapping` |
| BUG-16 | `MacOSPasteboardManager` 缺少对 Legacy Standard ASCII (`fmt == 1`) 剪贴板格式解包支持 | 已修复，50/50 tests | `fix: decode legacy ASCII clipboard payloads` |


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

### [BUG-09] `PacketStreamFilter` 遇到非法长度数据包时未从缓冲区移除头部字节
- **文件与行号**: `Sources/InputLeapProtocol/PacketStreamFilter.swift` (`popNextPacket`)
- **现象**: 当解出数据包长度 `length > maxMessageLength` 时抛出 `invalidMessageLength` 异常，但 `buffer` 并未清空头部 4 字节或整体 `reset()`。
- **风险**: 上层捕获异常后若连接未立即销毁，再次调用 `popNextPacket()` 会在同一位置重复读出非法长度并反复抛错，导致该 Filter 卡死在破坏帧处无法排空后续字节。
- **建议修复方向**: 抛出 `invalidMessageLength` 时清空缓冲区 `reset()` 或丢弃非法帧的 length 4 字节。
- **核验记录**: 原版在读取非法长度后发布 `STREAM_INPUT_FORMAT_ERROR`，Client proxy 将其直接映射为 disconnect。Swift Client/Server 当前只打印错误并继续读取；正确修复应关闭发生协议错误的连接，而不是清空若干字节后继续信任已失去帧边界的字节流。
- **修复记录**: Client 遇到长度或消息解码错误时立即取消当前连接、清空 filter 并进入既有重连流程；Server 只移除发生错误的对应 client。新增两端畸形长度回环测试，确认连接不会停留在破坏帧上。

### [BUG-12] QUIC 接收端在发送端异常中断时缺乏超时与悬挂连接清理
- **文件与行号**: `Sources/InputLeapCore/QUICFileTransfer.swift` (`processIncomingTransfer`)
- **现象**: 接收端在 `while true` 中流式读取分块，若发送端中途网络断开且未发 `complete`/`cancel` 消息，`receiveMessageData` 会持续挂起 await。
- **风险**: 悬挂的传输协程和临时文件无法被及时释放。
- **建议修复方向**: 增加传输超时定时器或监听 connection cancel 状态，超时未收到 chunk 自动触发取消并清理临时文件。
- **核验记录**: `NWConnection.receive` 在错误或 EOF 时会恢复 continuation，临时文件也已有 `defer` 清理；但本机 SDK 的 QUIC 默认 `idleTimeout` 为 `4294967295` ms，黑洞连接会长期挂起，且接收 task 完成/失败后没有主动取消连接。修复应使用 Network.framework 原生 idle timeout 并保证 task 退出关闭连接。
- **修复记录**: 收发端统一使用 30 秒 QUIC idle timeout；receiver task 无论完成、取消或抛错都会主动取消 `NWConnection`，随后由既有 `defer` 关闭文件并删除未提交临时文件。新增 Network.framework option 回归防止恢复为系统超长默认值。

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

### [BUG-10] 鼠标事件注入时未传递当前键盘修饰键状态 (Shift/Cmd 组合拖拽失灵)
- **文件与行号**: `Sources/InputLeapPlatform/MacOSInputInjector.swift` (`postMouseMove`, `postMouseDown`, `postMouseUp`)
- **现象**: 注入鼠标移动/点击事件时生成的 `CGEvent` 未附带当前的 `CGEventFlags` (如 Cmd, Shift, Control, Option)。
- **风险**: 用户在远端屏幕按住 Command 拖选多个文件或 Shift+Click 区域选择时，发出的鼠标事件丢失了修饰键状态，导致组合操作变为普通单击/拖动。
- **建议修复方向**: 在鼠标事件注入时传入当前修饰键 `mask: UInt16`，并设置 `event.flags = MacOSKeyMap.maskToCGEventFlags(mask)`。
- **核验记录**: 原版 `OSXKeyState` 保存当前 Shift/Control/Alt/Super/Caps 状态，并在鼠标移动、点击和滚轮事件上统一设置 flags；Swift 版没有等价状态。
- **修复记录**: injector 在每条 key down/up 消息上更新当前 `CGEventFlags`，键盘及后续鼠标移动、点击、释放和滚轮事件统一使用该状态。新增状态回归覆盖 Shift+Option+Command 及释放清空。

### [BUG-11] `MacOSKeyMap` 缺失 F1-F12 及标准标点符号键 KeyID 映射
- **文件与行号**: `Sources/InputLeapPlatform/MacOSKeyMap.swift` (`keyIDToCGKeyCode`)
- **现象**: 静态 switch 表仅包含字母 A-Z、数字 0-9 和少量修饰/方向键，缺少 F1-F12 功能键（`0xEFBE...0xEFC9`）以及标准标点符号键（`;, - . / [ \ ] ' `）。
- **风险**: 用户在远端键盘按下功能键或标点符号时，映射返回 `nil`，按键事件被丢弃。
- **建议修复方向**: 在 `keyIDToCGKeyCode` switch 中补全 macOS 对应的虚拟键码 (CGKeyCode)，例如 F1 -> `0x7A`、Comma -> `0x2B` 等。
- **核验记录**: 本机 Carbon keycode 与原版 `OSXKeyState` 均确认 F1-F12 映射存在；当前 Swift switch 对这些 KeyID 和 ANSI 标点返回 `nil`。
- **修复记录**: 补齐 F1-F12 KeyID 到 Carbon virtual keycode 的映射，并让 ANSI 标点的普通字符与 Shift 字符落到同一物理键；新增表驱动回归覆盖 12 个功能键与 22 个标点 KeyID。

### [BUG-13] Server 端的 5x3 屏幕网格配置未与鼠标边缘切屏逻辑完全联动
- **文件与行号**: `Sources/InputLeapCore/ServerSession.swift` / `Sources/InputLeapApp/ServerConfigDialogView.swift`
- **现象**: GUI 中已支持交互式拖拽配置 5x3 屏幕网格并持久化，但 `ServerSession` 尚未解析网格映射并捕获屏幕边缘切换触发 `CINN`/`COUT` 消息。
- **风险**: 多屏幕边缘跨屏切换依赖硬编码或单机局域网状态。
- **建议修复方向**: 将 `ServerConfiguration` 屏幕布局注入到 `ServerSession` 中，监听鼠标位置达到边缘时计算相邻屏幕并发布切屏消息。
- **核验记录**: `AppModel.start()` 当前构造 `ServerSession` 时未传入任何布局，源码也没有服务端 macOS 输入捕获类。原版切屏还维护 active screen、坐标、方向、leave/enter 顺序和目标 client；因此该项需要完整纵向实现，不能只增加一个网格参数或广播 `CINN`/`COUT`。
- **修复记录**: 新增大小写不敏感的网格邻接模型和 macOS `CGEventTap` 捕获；App 启动 server 时注入当前屏幕名、5×3 网格及捕获器。ServerSession 记录 client 名称/尺寸与 active screen，在本机边缘发送目标 `CINN`，远端越界时按网格发送当前 `COUT` 后进入本机或下一 client，并转发远端键盘、移动、点击和滚轮。Client 补齐 enter/leave、repeat、modifier 释放与真实桌面尺寸处理。回环测试验证右边缘 `CINN` 及反向 `COUT` 的真实线消息。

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

### [BUG-14] `postMouseRelative` 增量坐标超出 65535 时强转 UInt16 导致 Fatal Error 崩溃
- **文件与行号**: `Sources/InputLeapPlatform/MacOSInputInjector.swift` (`postMouseRelative`)
- **现象**: `newX` / `newY` 相对增量计算后直接使用 `UInt16(max(0, newX))`，未防护值超过 `65535.0`。
- **风险**: 当在多屏超高分辨率环境或高速移动产生较大位移增量时，传入的 `CGFloat` 超过 65535 导致 Swift 发生 `Fatal Error: Double/CGFloat value cannot be converted to UInt16` 异常崩溃。
- **建议修复方向**: 使用 `UInt16(clamping: Int(newX))` 或 `UInt16(min(CGFloat(UInt16.max), max(0, newX)))` 钳位防护。
- **修复记录**: 相对坐标在转换前统一钳位到 `0...UInt16.max`，并新增负值、正常值、超上界回归。

### [BUG-15] `MacOSKeyMap` 缺失 Forward Delete、Home、End、PageUp、PageDown 按键映射
- **文件与行号**: `Sources/InputLeapPlatform/MacOSKeyMap.swift` (`keyIDToCGKeyCode` / `cgKeyCodeToKeyID`)
- **现象**: 键码映射 switch 表缺少 Forward Delete (`0xEF9F`), Home (`0xEF50`), End (`0xEF57`), PageUp (`0xEF55`), PageDown (`0xEF56`)。
- **风险**: 远端用户按下 Fn+Delete 向前删除字符或使用 Home/End/PageUp/PageDown 进行编辑导航时，KeyID 返回 `nil` 被静默抛弃。
- **建议修复方向**: 补齐 Carbon CGKeyCode 映射：Forward Delete (`0x75`), Home (`0x73`), End (`0x77`), PageUp (`0x74`), PageDown (`0x79`)。
- **修复记录**: 五个按键的 InputLeap KeyID 与 Carbon CGKeyCode 双向映射均已补齐，并新增表驱动回归。

### [BUG-16] `MacOSPasteboardManager` 缺少对 Legacy Standard ASCII (`fmt == 1`) 剪贴板格式解包支持
- **文件与行号**: `Sources/InputLeapPlatform/MacOSPasteboardManager.swift` (`unmarshallTextPayload`)
- **现象**: 剪贴板解包只匹配 `fmt == 3` (UTF-8) 与 `fmt == 2` (UTF-16)，未匹配原版老版本客户端发出的 `fmt == 1` (Standard ASCII)。
- **风险**: 与老版本 InputLeap 节点通信时，发来的 ASCII 剪贴板会被静默忽略。
- **建议修复方向**: 解包条件放宽为 `fmt == 3 || fmt == 2 || fmt == 1`，`fmt == 1` 采用 `.ascii` 或 `.utf8` 提取。
- **修复记录**: 格式 1 现在使用 `.ascii` 解码，格式 2 的偶数字节校验和格式 3 的 UTF-8 解码保持不变。

### [BUG-17] TLS 临时钥匙串反复要求不可知的随机密码
- **文件与行号**: `Sources/InputLeapCore/ControlTLS.swift` (`ControlTLSIdentity.init`)
- **现象**: TLS 握手使用临时钥匙串中的私钥签名时，默认访问控制未将原生 InputLeap App 明确列为可信应用，系统反复要求输入临时钥匙串的随机 UUID 密码；取消后连接重试会再次弹出。
- **风险**: 用户无法得知程序内部随机密码，TLS 连接队列永久阻塞在 `SecKeyCreateSignature`，Server/Client 均无法正常工作。
- **初次修复记录**: 导入私钥前创建仅信任当前 InputLeap 可无提示访问的显式 `SecAccess`，并通过 `SecItemImportExportKeyParameters.accessRef` 应用；保留随机密码、独立临时钥匙串及私钥 ACL。TLS 定向测试、Mac 全量 58/58 与 Release 构建均通过。
- **复验纠正**: 即时 TLS loopback 掩盖了临时钥匙串默认“睡眠锁定、300 秒超时”的行为。实机经过锁屏/睡眠后再连接 Windows，服务端仍会阻塞在 `SecKeyCreateSignature` 并重新要求随机密码。
- **最终修复记录**: `ControlTLSIdentity` 仅在进程内保留临时钥匙串的随机密码，并在控制通道和 QUIC 的每次客户端建连、服务端接受连接前调用 `SecKeychainUnlock`；不改登录钥匙串、不依赖 Apple 私有 entitlement，也不改变系统锁定策略。新增“强制锁定临时钥匙串后重新解锁并完成 RSA 私钥签名”回归。

### [BUG-18] 鼠标离开 macOS 后未锁定本机光标
- **文件与行号**: `Sources/InputLeapPlatform/MacOSInputCapture.swift` / `Sources/InputLeapCore/ServerSession.swift`
- **现象**: 切换到远端屏幕后仅拦截鼠标事件，没有隐藏并持续回中本机光标；Core Graphics 还会忽略未返回事件时的光标回中请求。
- **风险**: macOS 光标仍可在本机移动或碰到本机边缘，跨屏状态与原版 InputLeap 不一致，并可能造成误操作。
- **修复记录**: 进入远端屏幕时隐藏并锁定本机光标到桌面中心；仅将被接管的位移事件返回给 Core Graphics 以使回中生效；返回本机、停止或断开时恢复光标。聚焦回归、Mac 全量 59/59 与 Release 构建均通过。
- **验收纠正**: 首版直接采用 `mouseEventDeltaX/Y`，回中生成的合成位移会反向进入远端路由，实机表现为指针锁死在 Mac。现已按原版 `OSXScreen` 改为使用上一次绝对光标位置计算增量，并在每次 warp 前同步更新记录位置、过滤中心/边缘伪位移；Windows 指针继续接收真实相对位移。
- **二次验收纠正**: 原实现仍在 `.cgSessionEventTap` 捕获，并在触发切屏的边缘事件尚未返回时立即 warp；该事件继续投递会覆盖回中位置，造成 Windows 指针多次移动才偶发响应。现已逐行对齐 `v3.0.2` `OSXScreen`：使用 HID event tap，切出本机时只隐藏光标，第一条远端位移到达后才回中；后续增量、伪位移过滤和返回事件逻辑保持原版顺序。
- **三次验收纠正**: 二次修复仍保留自造的 `cursorLocked` 状态，并把原版的主屏绝对位移与副屏相对位移合并成单一事件，导致捕获层和会话层可能重新解释为不同屏幕。现已删除全部 lock/unlock 状态与入口，直接移植 `v3.0.2` 的 `m_isOnScreen`、`leave()`、`enter()`、主/副屏双事件分流、主显示器中心回中、桌面联合范围伪位移过滤及 `0.0001/0` 抑制间隔；新增连续远端位移和双向陈旧事件回归，Mac 全量 61/61 与 Release 构建通过，等待实机跨屏复验。

### [BUG-19] macOS 包目录中的安全内部链接导致 Windows 延迟粘贴失败
- **文件与行号**: `Sources/InputLeapPlatform/MacOSFolderArchive.swift` (`createZIP` / `validateSourceDirectoryBlocking`)
- **现象**: Finder `⌘C` 复制 `.component` 等包目录后，Windows `Ctrl+V` 已成功回发 DFCB request，但 Mac 在延迟创建 ZIP 时把包内相对文件链接一律判定为危险符号链接，最终没有传输或粘贴结果。
- **风险**: 普通目录测试通过，但常见 macOS bundle/package 无法跨平台粘贴；用户侧表现与“延迟粘贴完全没有反应”相同。
- **修复记录**: 目录校验现在仅允许解析后仍位于源目录内部的普通文件链接，外部链接、目录链接和源目录链接继续拒绝；ZIP 创建改用系统 `/usr/bin/zip -r -X`，安全内部链接在归档中解引用为普通文件，确保 Windows 解压不产生 symlink。实际 `Bandwidth.component` 探针成功，内部链接红/绿回归、外部普通文件链接拒绝、Mac 全量 61/61 与 Release 构建均通过，等待 `10.1.1.x` 实机粘贴复验。

### [BUG-20] 原生重构使用了与 InputLeap 3.0.2 不兼容的 DCLP 文本格式编号
- **文件与行号**: `Sources/InputLeapProtocol/ClipboardPayload.swift` / `Sources/InputLeapCore/ClientSession.swift`
- **现象**: macOS/Windows 原生重构把 DCLP 的 UTF-8 文本格式硬编码为 `3`，但原版 InputLeap 3.0.2 的文本格式是 `0`；两端重构互通会掩盖与原版及后续统一剪贴板扩展不兼容的问题。
- **风险**: 原版节点发来的文本可能被误判为未知格式；继续占用原版 `3`（PNG）会使文本与文件元数据的原子剪贴板扩展无法保持原协议兼容。
- **修复记录**: 将纯 DCLP 编解码集中到 `InputLeapProtocol`，默认逐字节对齐原版格式 `0`，未知格式按原版安全跳过；仅在协商版本恰为原生重构 1.7 时显式接受历史格式 `3`。新增原版字节夹具、往返、未知格式、1.7 兼容及畸形负载测试，Mac 全量 63/63 与 Release 构建通过。

### [BUG-21] 文本与延迟文件 offer 使用两条独立剪贴板发布通道
- **文件与行号**: `Sources/InputLeapProtocol/ClipboardPayload.swift` / `Sources/InputLeapCore/ClientSession.swift` / `Sources/InputLeapCore/ServerSession.swift` / `Sources/InputLeapApp/AppModel.swift`
- **现象**: 文本走 DCLP，文件 offer 走独立 DFCB；Finder 的一次文件复制同时包含文件 URL 与文件名文本时，对端无法把两种表示识别为同一原子剪贴板快照。
- **风险**: 两条消息分别落入同一个系统剪贴板会产生最后写入覆盖、延迟文件 provider 被文本清空以及新旧 offer 状态交叉。
- **阶段修复记录**: 协议 1.8 在一个 DCLP payload 中同时携带原版格式 `0` 文本和私有 `ILFC` 文件 offer；接收端优先安装文件 offer，DFCB 只保留 request/cancel。滚动升级时 1.7 仍发送旧 DFCB offer；1.8 双向 DCLP offer 与 DFCB 控制回环、Mac 全量 64/64 和 Release 构建均通过。剪贴板所有权与请求中事务寿命将在后续独立提交继续收口。
- **所有权修复记录**: `AppModel` 现在是唯一剪贴板所有者：同一个 changeCount 只读取一次文本/文件快照并按文件优先分类，Client/Server Session 只上报完整 `ClipboardSnapshot`，不再直接写 AppKit pasteboard。文本监控不再依赖文件传输开关或 QUIC receiver；1.6 文件复制退化为原版格式 `0` 文件名文本的真实线回归、统一快照回环、Mac 全量 64/64 与 Release 构建均通过。请求已开始后的事务寿命仍由下一独立提交处理。
- **最终修复记录**: 剪贴板替换只退休尚未请求的旧条目并拒绝后续新请求；已经收到 DFCB request 的收发任务继续运行。每个 AppKit data provider 通过原生 `pasteboardFinishedWithDataProvider` 完成信号精确释放条目；即使完成信号早于 QUIC 到达，也会等阻塞中的 resolver 取走 URL 后再释放。新增“请求后替换剪贴板仍完成”回归，Lazy/QUIC/文件夹套件 5/5、Mac 全量 65/65 与 Release 构建通过。

### [BUG-22] 已结束的 macOS 延迟文件 provider 会被 AppKit 迟到回调再次触发
- **文件与行号**: `Sources/InputLeapPlatform/MacOSPasteboardManager.swift` (`LazyFileURLProvider` / `setImage`)
- **现象**: Windows 文件夹成功粘贴到 Mac 后立刻在 Windows 复制图片，Mac 服务端进程仍存活但界面与控制服务卡死。
- **根因证据**: 物理复现后 5 秒 `sample` 的 4,340 个主线程样本全部停在 `CFPasteboard fulfill-promise -> LazyFileURLProvider.pasteboard -> LazyFilePasteCoordinator.resolve -> _pthread_cond_wait`。替换剪贴板时 AppKit 会向旧 provider 投递已排队的 `public.file-url` 请求，而旧 provider 即使已经收到完成信号仍会再次进入无界网络等待。
- **修复记录**: 写入文本、图片或新文件 offer 前先退役旧 providers；任何迟到的 provider 回调看到退役状态后立即返回，不再进入 resolver。保留既有 DFCB/QUIC 懒传输和已请求事务寿命，不增加预取或超时兼容层。精确红测修复前会再次发布旧 URL，修复后通过；平台/lazy 定向套件 20/20、Mac 全量 69/69 与 Release 构建通过，待双机同序列复验。
