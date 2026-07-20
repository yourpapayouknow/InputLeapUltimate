# InputLeap 控制面协议契约

基准：InputLeap `34a34fb20b93113a6b26052cb5a54f9be2327775`，协议 1.6。  
状态：正在固化；本文件中的“已验证”只表示有原版函数体或原版可执行输出证据。

## 传输层边界

- 控制面保持原版 TCP 或 TLS-over-TCP，不受新增文件数据面“禁止 TCP”约束影响。
- client 的有效 stream 装配为 `socket → PacketStreamFilter → ProtocolUtil/connection proxy`。
- `PacketStreamFilter` 每包先写 4-byte unsigned big-endian payload length，再写完整 payload。
- payload length 大于 4 MiB (`4 * 1024 * 1024`) 时接收端发 `STREAM_INPUT_FORMAT_ERROR` 并拒绝。
- `ProtocolUtil` 字符串和列表长度分别不得超过 1 MiB；长度字段均为 4-byte unsigned big-endian。

### `PacketStreamFilter` 接收状态机

- filter 先把底层 stream 当前可读内容按 4096 bytes 循环搬入内部 buffer。少于 4 bytes 的 header 只缓存、不 ready；读出 header 后，少于声明长度的 payload 也只缓存、不 ready。
- `isReady/getSize` 只有在 `m_size != 0` 且 buffer 已含完整当前 payload 时才报告 ready/size；因此上层不会看到半包。`read(n)` 只在整包已到齐后工作，但允许分多次消费当前包，单次最多返回剩余 payload 字节。
- 当前 payload 消费完会立即从已缓存字节解析下一包 header，所以一次底层读取携带的多个完整 packet 可由上层 `while (isReady)` 连续排空；已有 ready 包时收到重复 input-ready 不再向上重复转发事件。
- 长度大于 4 MiB 时 header 已被消费，filter 发布 `STREAM_INPUT_FORMAT_ERROR` 并停止本轮读取；该层本身不 close stream。
- 长度 0 与“尚未读到 packet header”共用 `m_size == 0` 哨兵，因此零长度 frame 不会被报告 ready。协议 1.6 的良构消息都至少含 4-byte code；Swift differential test 仍需固定这个畸形输入行为，不能误把它当成普通空消息。
- 底层 input-shutdown 到达时设置 pending 标志。若当前 `m_size != 0`，shutdown 事件被延迟，最后一个完整缓存包消费完才重新投递；只有残缺 payload 时原版会一直无法排空。若只有残缺 header（`m_size == 0`），shutdown 会立即上送。
- 显式 `shutdownInput()` 与 `close()` 都先清空当前 size 和全部 buffer，再调用底层 stream；`close()` 不额外合成 packet 级事件。
- 写入不是一次原子 write：先向底层写 4-byte length，再单独写 payload；count=0 仍写 header，并调用一次 0-byte payload write。write/shutdown/error 传播继续由底层 stream 与 `StreamFilter` 负责。
- `tools/wire-oracle` 已直接驱动固定 reference 的真实 filter 验证 partial header、partial payload、分段 read、同批多 packet、zero-length、deferred shutdown 与 4 MiB+1 format-error；该测试与 31 条发送 fixture 同属 CTest，且不会改变 fixture 标准输出。

## `ProtocolUtil` 格式语言

| 格式 | wire 表示 |
|---|---|
| 普通字符 | 原字节，协议 message code 通常为 4 ASCII bytes |
| `%%` | 单个 `%` 字节 |
| `%1i` | 1-byte integer |
| `%2i` | 2-byte big-endian integer |
| `%4i` | 4-byte big-endian integer |
| `%1I/%2I/%4I` | 4-byte big-endian 元素数量，随后为对应宽度的整数序列 |
| `%s` | 4-byte big-endian 字节数，随后为原始 bytes |
| `%S` | 调用方给定长度的原始 bytes，仅用于写入 |

接收必须循环直到取得请求的精确字节数；底层 read 返回 0 视为 end-of-stream。普通格式字节不匹配视为 `XIOReadMismatch`。2/4-byte 数值通过显式大端移位组合，不依赖主机字节序。

## 1.6 消息格式

### Greeting

| 常量 | 格式 | 方向/用途 |
|---|---|---|
| `kMsgHello` | `Barrier%2i%2i` | server → client，协议 major/minor |
| `kMsgHelloBack` | `Barrier%2i%2i%s` | client → server，major/minor/name |

Greeting 使用 `Barrier` 前缀，不遵循普通消息固定 4-byte code 的规则；它仍作为 `PacketStreamFilter` payload 传输。

### 控制与生命周期

| code | 格式 | 用途 |
|---|---|---|
| `CNOP` | `CNOP` | no-op |
| `CBYE` | `CBYE` | close |
| `CINN` | `CINN%2i%2i%4i%2i` | enter: x, y, sequence, modifier mask |
| `COUT` | `COUT` | leave |
| `CCLP` | `CCLP%1i%4i` | clipboard grabbed: id, sequence |
| `CSEC` | `CSEC%1i` | screensaver on/off |
| `CROP` | `CROP` | reset options |
| `CIAK` | `CIAK` | client info acknowledgement |
| `CALV` | `CALV` | keep-alive |
| `QINF` | `QINF` | query client info |

默认 keep-alive 周期为 3.0 秒；连续漏过 3 个周期判定连接异常。握手阶段也接受并回显 `CALV`。
client 的 `ServerProxy` 把 keep-alive alarm 设置为 `rate × 3` 并立即重建 timer；默认死亡窗口为 9 秒。alarm 到期记录 server dead，并以 `server is not responding` 原因调用 client disconnect。
alarm reset 先移除旧 timer handler、删除旧 timer并清空指针；只有窗口大于 0 才创建新的 one-shot timer。
server proxy 的主动 keep-alive tick 仅调用 `send_keep_alive_1_6()`，即发送无 payload 的 `CALV`；发送函数本身不改 heartbeat 状态。
server 的 `setHeartbeatRate(rate, alarm)` 只保存发送周期和 flatline 窗口，不自动重建 timer；调用方必须显式 reset。flatline 到期记录 client name 后直接断开该 proxy。

client 每次 input-ready 持续读取 4-byte message code 直到当前 stream 返回 0，之后才统一冲刷压缩鼠标移动。code 短于 4 bytes 以 `incomplete message from server` 断开；unknown code 以 `invalid message from server` 断开；解析抛 `XBadClient` 时先回 `EBAD`，再以同一 invalid 原因断开。

client `ServerProxy::parseMessage` 对每条成功处理的普通消息在末尾额外发送一次 `CNOP`，用于规避 Linux server 与 macOS/BSD client 的 delayed-ACK 延迟；收到 `CALV` 时顺序是先 echo `CALV`、reset alarm，随后同样发送 `CNOP`。收到 `CBYE` 或 `EBAD` 时直接断开并返回，不发送该尾随 `CNOP`；unknown code 也不发送。

### 输入

| code | 格式 | 字段 |
|---|---|---|
| `DKDN` | `DKDN%2i%2i%2i` | key id, modifier mask, key button |
| `DKRP` | `DKRP%2i%2i%2i%2i` | key id, modifier mask, repeat count, key button |
| `DKUP` | `DKUP%2i%2i%2i` | key id, modifier mask, key button |
| `DMDN` | `DMDN%1i` | mouse button |
| `DMUP` | `DMUP%1i` | mouse button |
| `DMMV` | `DMMV%2i%2i` | absolute x, y |
| `DMRM` | `DMRM%2i%2i` | relative dx, dy |
| `DMWM` | `DMWM%2i%2i` | horizontal, vertical wheel delta |

接收 `DKDN` 前必须先冲刷压缩中的鼠标移动，再做 key/modifier translation，最后调用 client key-down。服务端默认只向 active client 转发，也支持按屏幕名集合或 `*` 广播。

### 鼠标接收与压缩顺序

- absolute move 读取 signed 16-bit x/y。仅在未忽略、尚未压缩且 stream 还有输入时进入压缩；压缩期间只保留最后一组 x/y，同时取消 relative 压缩并把 relative 累积清零。
- relative move 读取 signed 16-bit dx/dy。仅在未忽略、尚未 relative-compress 且 stream 还有输入时进入压缩；压缩期间累加 dx/dy。
- `flushCompressedMouse` 先发送保存的 absolute move，再发送累计的 relative move；随后清标志并把 relative 累积归零。
- key down/repeat/up、mouse down/up、wheel 在解析和转发自身之前先 flush；一次 input-ready 消息批次耗尽后也 flush。
- `ignoreMouse` 生效时移动被丢弃且不启动新的压缩；button/wheel 不走这条忽略分支。
- mouse button 是 signed 1-byte 字段；absolute/relative/wheel 均为两组 signed 16-bit 字段。

### 主屏边缘切换

- primary move 只有在当前 active 仍是 primary client 时处理；否则视为 stale event 并返回 false。
- server 依次保存上一次与当前 x/y delta，再更新当前位置。
- 根据 active screen shape 与 jump-zone，把判定用坐标夹到屏幕真实边缘；不在边缘时调用 `noSwitch` 并返回 false。
- 位于角落时同时生成水平与垂直候选，按水平后垂直顺序执行 `mapToNeighbor` 与 `isSwitchOkay`；首个通过者调用 `switchScreen` 并返回 true。
- 原版 drag-drop 可在切换前启动 drag-info thread并暂时返回 false；这是现有文件逻辑进入鼠标热路径的耦合点。阶段 6 的文件复制粘贴不得复用或扩展该路径。

### Secondary 移动与切屏提交

- secondary move 在 active 已回到 primary 时视为 stale 并丢弃。
- 启用 relative moves 且 server 锁屏时，dx/dy 直接发送给 active client，不更新 server 绝对坐标。
- 普通模式维护两次 delta并累加绝对坐标；离开边界方向按 left/right 优先于 top/bottom 判定，经 `mapToNeighbor/isSwitchOkay` 决定是否跳转。未跳转则夹到当前屏幕边缘，仅在坐标变化时发 absolute move。
- 原版在 secondary 真正跨屏前会中断 `m_sendFileThread`；新 QUIC 文件复制必须与指针切屏解耦，跨屏不取消文件任务。
- `switchScreen` 先停止等待、保存目标坐标并把两代 delta 清零。跨到不同屏幕时先要求当前 active `leave()` 成功；随后处理离开 primary 时的 clipboard refresh，切换 active、递增 enter sequence，并用 primary toggle mask enter 新屏。
- enter 后按 maximum clipboard size 把每个 clipboard 发给新 active screen，最后发布 screen-switched event；超过上限的 clipboard 跳过。同屏 wrap 不 leave/enter，只发 mouse move。

### 状态、剪贴板与原版文件消息

| code | 格式 | 字段 |
|---|---|---|
| `DCLP` | `DCLP%1i%4i%1i%s` | clipboard id, sequence, chunk mark, bytes |
| `DINF` | `DINF%2i%2i%2i%2i%2i%2i%2i` | shape/cursor info |
| `DSOP` | `DSOP%4I` | options list |
| `DFTR` | `DFTR%1i%s` | file chunk mark, bytes |
| `DDRG` | `DDRG%2i%s` | file count, drag metadata bytes |

原版 `DFTR/DDRG` 与键鼠共享同一 `PacketStreamFilter/IStream`，并且文件缓存/线程与 client/server 顶层对象同生命周期。Swift 基础兼容阶段保留识别能力；阶段 6 的新文件复制粘贴内容不得复用这些控制面消息，必须走独立 QUIC 连接。

### Clipboard chunk 装配

- start chunk 的 data 是总字节数的十进制字符串；接收端解析为静态 expected size，清空当前缓存并返回 start。
- data chunk 直接 append bytes 并返回 not-finished。
- end chunk 才校验 clipboard id `< kClipboardEnd`，并要求 expected size 与缓存字节数完全相等；成功返回 finished。
- read 失败、未知 mark、非法 id 或尺寸不一致返回 error。
- 每块解析都会覆盖输出 id/sequence，原版不检查它们在同一 start/data/end 序列内是否一致；Swift 控制面兼容层不得无提示收紧 wire 接受范围，额外安全策略需在上层显式决定。
- `s_expectedSize` 是 `ClipboardChunk` 静态状态而非 per-connection 成员；迁移测试必须覆盖并发/交错风险，Swift 实现应在保持单连接可观察行为的前提下把状态限定到具体 decoder。

### Clipboard payload

marshall layout：

```text
formatCount: u32 big-endian
repeat formatCount times:
  format: u32 big-endian
  byteCount: u32 big-endian
  bytes: byteCount bytes
```

- marshall 以 `open(0)` 读取 clipboard；open 失败返回空 bytes。格式按 enum 从 0 到 `kNumFormats-1` 升序输出，只包含 `has(format)` 的项，读取完必须 close。
- unmarshall 以调用方 time 打开目标 clipboard，成功后先 clear。已知 format 被 add；`format >= kNumFormats` 时不 add，但仍按 byteCount 跳过，以支持双方格式集合不同。
- 原版 unmarshall 没有在每次 read/skip 前校验剩余 buffer 长度。Swift decoder 对 malformed bytes 做显式 bounds check，避免越界；对所有良构 payload 保持相同布局、顺序和未知格式跳过行为。
- 两端 chunk receiver 都使用函数级 static data cache，跨所有 proxy/connection 共享；assemble error 被忽略。Swift 将 cache/expected/id/sequence 限定到每条控制连接 decoder，消除并发串扰，但保持良构单连接的 start/data/end 完成时机。
- server → client 完成时以 time=0 unmarshall 到临时 clipboard，然后调用 `Client::setClipboard(id, clipboard)`。
- client → server 完成时 unmarshall 到该 proxy 的 clipboard slot，保存最后一块携带的 sequence，并发布 `CLIPBOARD_CHANGED(id, sequence)`；`recvClipboard` 无论 start/data/end/error 都返回 true。
- sender 先向 event queue 投递 start(size)，再按固定 `g_chunkSize = 32 * 1024`（32 KiB）分块；每个 data chunk 前先投递 `FILE_KEEPALIVE`，最后一块缩短到剩余字节，全部 data 后投递 end。连接写入由 `CLIPBOARD_SENDING` handler 串行执行，worker 不直接写 stream。
- size=0 时原版仍投递一个 0-byte data chunk，然后 end；Swift golden test 必须覆盖该边界。
- server → client 发送只在对应 `ClientProxy1_6` clipboard slot 为 dirty 时发生；发送前先把 dirty 清零、把源 clipboard 复制到该 slot 并 marshall，随后以 sequence=0 交给 `StreamChunker`。已经 clean 的 slot 不产生任何 wire 消息。
- client → server 的 `ServerProxy::onClipboardChanged` 不做 dirty 抑制；每次回调都 marshall 当前 clipboard，并使用当时的 `m_seqNum` 发送 start/data/end 序列。
- server 接受 client clipboard update 时，依次拒绝旧 sequence、核对 sender 是记录中的 owner、读取 clipboard、执行 maximum-size 限制与 marshall bytes 去重。通过后保存新 bytes，把除 sender 外的所有 client slot 标记为 dirty，再调用当前 active screen 的 `setClipboard`；因此只有 active 且 dirty 的目标会立刻产生下行 wire 流量。
- client 收到 clipboard grab 时，先调用本机 screen 的 `grabClipboard(id)`，再把该 id 的 `own=false`、`sent=false`；后续本机 clipboard 事件决定何时重新上报内容。
- client 本机产生 clipboard-grabbed 事件时，clipboard disabled 或 maximum-size=0 会直接忽略；否则先向 server 发 `CCLP`，再设 `own=true`、`sent=false`、`time=0`。非 active client 立即调用 `sendClipboard`，active client 延迟到 leave 时发送。
- server 收到 grab 后也先检查 enable/maximum-size，并忽略已经移出 client set 的来源。非 primary 来源的 sequence 小于当前记录时拒绝；primary 永远允许覆盖。接受后更新 owner/sequence、清空未知内容缓存，把 grabber slot 设为 clean，并向所有其他 screen 发送 grab 指令，使它们放弃 ownership。

### 错误

| code | 格式 | 用途 |
|---|---|---|
| `EICV` | `EICV%2i%2i` | incompatible protocol version |
| `EBSY` | `EBSY` | duplicate/busy client |
| `EUNK` | `EUNK` | unknown client |
| `EBAD` | `EBAD` | protocol error |

## 握手状态边界

1. client 已有 stream 时 `connect` 幂等返回；suspended 时不建连接，只置 `connectOnResume`。
2. 每次实际连接都重新解析 server hostname；安全模式使用 `ENCRYPTED_AUTHENTICATED`，明文模式使用 `PLAINTEXT`。
3. client 创建 socket 和 `PacketStreamFilter`，注册 connected/failed handlers 与 connect timeout 后才调用 socket connect。
4. transport/TLS connected callback 清理 connecting handlers，注册 socket-disconnected、input-ready、output-error、input/output-shutdown、stop-retry 六类 handler，进入“等待 hello”，并重置所有 clipboard ownership/sent/time 状态；此时不等于协议 ready。
5. server 发送 `Barrier(major, minor)`；client 拒绝低于自身 1.6 的版本，但接受更高版本。
6. client 始终回自己的 `Barrier(1, 6, name)`，随后建立本地 screen 并取消 connect timeout。
7. 若处理 hello 后 packet stream 已有剩余数据，client 人工投递一次 input-ready，避免边沿触发模型遗漏已缓存的下一条握手消息。
8. client handshake parser 处理 query/info/options/reset/keep-alive/close/error。
9. 只有收到并应用 `DSOP` 后，parser 才切到普通消息状态并触发 `handshakeComplete`。

同步 connect 异常和异步 connection-failed callback 都清理 timeout、connecting handlers 与 stream，再发 client connection-failed event；不得保留半初始化 stream。
hello 格式不匹配时错误文本为 `Protocol error from server, check encryption settings`，随后清 timeout 与整个 connection；版本过低则发送 incompatible-client 失败原因并执行同样清理。

server accept 后先建立带 handshake timeout 的 `ClientProxyUnknown`，不是直接建立 1.6 proxy。它限制 hello-back 最大长度，解析 `Barrier(major, minor,name)` 并拒绝 `major <= 0` 或 `minor < 0`；解析成功后先卸载 unknown stream handlers，再把 stream 所有权移交给 `ClientConnectionByStream`。server 当前只为恰好 1.6 创建正式 proxy，这与 client 接受更高 server version 的规则不对称。unknown proxy 只有收到新 proxy 的 ready callback 才发布 success；失败会删除半成品 proxy、移除 handlers/timer 并发布 failure。

server 对 incompatible client 应回 `EICV(1,6)`，对 bad hello 应回 `EBAD`，其他通信异常只记录后失败。成功 proxy 进入 listener waiting queue、触发 connected event，并在被 server 取走前监听 disconnect；失败时关闭仍存在的 stream。

源码已确认的上游缺陷：`ClientProxyUnknown::handle_data` 在判断版本是否支持之前已经 move `stream_` 到局部 connection；unsupported 合法版本导致局部 connection 析构，随后 catch 又通过已移走的 `stream_` 尝试发送 `EICV`。由于 `ProtocolUtil::writef` 首先断言 stream 非空，该路径预期中止进程；仍以隔离子进程黑盒固定实际退出结果。Swift 实现采用协议意图“发送 EICV 后关闭”，不复制崩溃。

exact 1.6 hello-back 创建正式 proxy 后会立即发送 `QINF`，但 unknown proxy 仍未成功。正式 proxy 只接受 handshake `CNOP` 或 `DINF`；`DINF` 解码 x/y/w/h/dummy/mx/my，w/h 非正则失败，cursor 越界则夹到 screen center。成功保存 shape/cursor、回 `CIAK`、发布 ready 并启动 heartbeat；unknown 收到 ready 后才删 handshake timer、发布 success。

## 重连规则

- 当前 `ClientApp::nextRestartTimeout()` 使用固定 `RETRY_TIME = 1.0` 秒；旧的 1 → 3 → 5 秒退避逻辑已经注释，不属于当前行为。
- connection-failed 只有同时满足 app 可重启和 `FailInfo.retry=true` 才安排重连；任一不满足则记录错误并发布 QUIT。
- 已连接后的 disconnected 不检查 retry flag：不可重启则 QUIT，可重启且非 suspended 则安排 1 秒后的重启，最后总是刷新状态。
- suspended 状态下不安排重连 timer；恢复路径另行处理 `connectOnResume`/restart。
- 重连使用一次性 timer；触发 handler 先移除自身 handler 并删除 timer，再调用 `startClient()`。不得用常驻 repeating timer 或在旧 timer 未清理时再次启动 client。

## Golden fixtures

### `DKDN` 示例（原版可执行 oracle 已验证）

输入：

- key id `0x0041`
- modifier mask `0x0003`
- key button `0x001e`

已验证 payload：

```text
44 4b 44 4e 00 41 00 03 00 1e
```

已验证完整 packet：

```text
00 00 00 0a 44 4b 44 4e 00 41 00 03 00 1e
```

`tools/wire-oracle` 直接链接固定 reference 的 `ProtocolUtil`、`PacketStreamFilter` 及其依赖；2026-07-21 在本机运行输出与上述完整 packet 逐字节一致，且工具内置断言不一致时非零退出。

机器可读输出保存在 `fixtures/control-wire.txt`。同一 oracle 生成 31 个完整 packet，覆盖当前协议 1.6 的 greeting、控制/生命周期、键鼠、clipboard/info/options、原版 file/drag 与全部 error message 常量，并额外固定 empty `%s` 和 empty `%4I` 边界。仅供旧版本 proxy 使用的 1.0 键鼠常量不属于当前 1.6 兼容目标。

复现：

```sh
cmake -S tools/wire-oracle \
  -B /tmp/inputleap-wire-oracle-build \
  -DCMAKE_BUILD_TYPE=Debug \
  -DCMAKE_OSX_SYSROOT="$(xcrun --show-sdk-path)"
cmake --build /tmp/inputleap-wire-oracle-build --parallel 4
/tmp/inputleap-wire-oracle-build/inputleap-wire-oracle
ctest --test-dir /tmp/inputleap-wire-oracle-build --output-on-failure
```

## 上游测试缺口

`src/test` 的文件名和字面搜索均未发现 `ProtocolUtil` 或 `PacketStreamFilter` 专用测试。现有 unit/integration suite 不能证明 wire bytes 未漂移，因此本项目必须从固定 reference 构建一个最小 oracle，并把 oracle 输出保存为 fixtures，再由 Swift tests 消费。
