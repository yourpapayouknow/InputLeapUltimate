# InputLeap macOS 大文件传输响应性对齐修复计划

> 基线日期：2026-07-28  
> Windows 行为 oracle：`f7a303e fix: keep large file work off input path`  
> 目标：在不改变 DFCB/QUIC 线协议、不牺牲安全校验的前提下，确保 7–8 GiB 文件传输不会因同步哈希、文件 IO、目录压缩或任务取消不及时而阻塞 macOS UI、键鼠控制与连接状态机。

## 1. 范围与完成边界

本计划只处理 macOS 大文件传输的执行线程、取消、清理和键鼠响应性，不重构无关 UI、协议、状态机或平台适配。

必须修复：

- 发送前完整 SHA-256 的同步扫描。
- 接收后完整 SHA-256 的同步复核。
- 发送端 64 KiB 文件读取和接收端文件写入对 Swift 协作执行器的占用。
- 显式发送、延迟文件粘贴、目录 ZIP 在取消或断线时的任务结束与临时产物清理。
- 大文件传输期间键鼠、控制心跳、剪贴板和 UI 主循环的可测响应性。

不在本轮修改：

- DFCB `offer/request/cancel` JSON。
- QUIC ALPN、端口、4-byte 长度帧、manifest、64 KiB chunk、1 MiB 消息上限、30 秒 idle timeout。
- TLS 身份、mTLS、SHA-256 pinning 和固定时间比较。
- Finder 延迟呈现触发顺序。
- ZIP 顶层目录、路径穿越和符号链接安全规则。
- 未经实测依据的固定限速、第三方异步 IO/压缩库或新服务层。

物理网卡、交换机或路由器造成的 bufferbloat 不能只靠线程改造证明消失。代码修复完成后仍必须执行第 8 节的真实 7–8 GiB 双机矩阵。

## 2. 强制契约

实施过程必须继续遵守 `codingrule.md`：

- Protocol / Core / Platform / UI 边界不倒置。
- 网络、压缩、哈希和文件 IO 不得阻塞 UI 线程。
- 文件 bytes 只走独立 QUIC mTLS 连接，控制 TCP 不承载文件数据。
- 普通文件只在收到匹配 request 后读取；目录只在 request 后创建 ZIP。
- 尺寸、offset、SHA-256、证书和 ZIP 安全校验不得为性能让路。
- 取消、断线和失败必须结束等待者并清理未提交临时文件。
- 一个提交只改变一个可描述、可回滚的行为，测试与实现同提交。

Windows `f7a303e` 只作为行为 oracle，不复制 C# 结构：

| Windows 已验证行为 | macOS 对齐结果 |
|---|---|
| 发送前 SHA-256 后台、异步、可取消 | MainActor 和控制任务不执行完整文件扫描 |
| 接收后 SHA-256 后台、异步、可取消 | QUIC 接收任务不进行长时间同步复核 |
| 后续分块循环不恢复到 WinUI 上下文 | 分块读取、写入和编码不继承 MainActor |
| 延迟目录 ZIP 不占用 UI caller | 只在 request 后于后台创建 ZIP |
| wire、TLS、chunk、hash 结果不变 | Swift/C# fixture 与互通结果完全不变 |

## 3. 当前实现与风险

### 3.1 发送端

文件：`inputleapultimate/Sources/InputLeapCore/QUICFileTransfer.swift`

- `sha256Hex(ofFileAt:)` 使用同步 `FileHandle.read(upToCount:)` 扫描完整文件。
- `performFileTransfer` 在发送 offer 前调用同步哈希。
- offer 被接受后，64 KiB 分块仍通过同步 `FileHandle.read(upToCount:)` 获取。
- `sendQUICMessage` 是异步的，但每次 await 之间仍包含同步文件读取、JSON 编码和 Data 分配。

Swift 6 会让非 actor-isolated async 方法运行在通用执行器上，因此当前实现通常不会像修复前的 Windows 那样直接卡住 MainActor；但 7–8 GiB 哈希和持续同步读仍会占用协作线程、磁盘与 CPU，并可能放大控制任务延迟。

### 3.2 接收端

同一文件中的接收逻辑：

- 每个 chunk 使用同步 `FileHandle.write(contentsOf:)`。
- complete 后调用 `synchronize()`，再同步扫描完整临时文件计算 SHA-256。
- 哈希完成前不会原子提交，也不会回复 complete。

这保证了安全性，但大文件会让接收任务长时间执行阻塞式 Foundation IO。

### 3.3 AppModel 与目录

文件：

- `inputleapultimate/Sources/InputLeapApp/AppModel.swift`
- `inputleapultimate/Sources/InputLeapPlatform/MacOSFolderArchive.swift`

现状：

- `AppModel` 是 `@MainActor`。
- 显式 Send File 从 MainActor 创建 Task 后调用非 actor-isolated sender。
- 延迟目录发送已经用 `Task.detached` 创建 ZIP，这是正确方向。
- `MacOSFolderArchive.run` 仍以同步 `Process`、`readDataToEndOfFile()` 和 `waitUntilExit()` 等待 `ditto/zipinfo`。
- 外层 Task 取消不会自动终止 detached ZIP 或已启动的子进程。

## 4. 目标执行模型

只增加一个最小的后台文件 IO 机制，不创建 protocol、service、factory 或 actor 层。

### 4.1 哈希

在 `QUICFileTransfer.swift` 中：

1. 将现有同步实现收窄为私有 `sha256HexBlocking`。
2. 循环每读取一个 1 MiB chunk 后检查取消。
3. 增加内部 `sha256HexAsync`：
   - 使用 `Task.detached(priority: .utility)` 执行 blocking helper；
   - 使用 `withTaskCancellationHandler` 把父任务取消传播给 worker；
   - 返回与当前实现完全一致的小写 64 字符 SHA-256。
4. sender manifest 和 receiver complete 校验都只调用 async 入口。
5. 测试代码也改用 async 入口，避免同步 helper 继续成为可误用的模块 API。

推荐结构：

```swift
private func sha256HexBlocking(...) throws -> String {
    // 保留当前 1 MiB 增量 SHA-256，每轮检查 Task cancellation。
}

func sha256HexAsync(...) async throws -> String {
    // utility detached worker + cancellation propagation。
}
```

不要把整个文件读入 `Data`，不要用 `Data(contentsOf:)`。

### 4.2 分块读写

继续保持 64 KiB wire chunk，但将 blocking `FileHandle` 操作放到 native utility GCD queue：

- sender 每次异步请求下一个 64 KiB chunk。
- receiver 每次异步写入一个已验证 chunk。
- `synchronize()`、close 和最终哈希的前置文件操作也在文件 IO 路径执行。
- 每次操作 await 后再处理下一块，保持 offset 顺序，不增加并行预读或乱序写入。
- 单个 64 KiB 操作不可中断是可接受边界；任务必须在相邻 chunk 之间检查取消。

优先使用两个文件内私有函数，例如 `readFileChunk`、`writeFileChunk`；不要为两个调用点创建公开 `FileIOService`。

### 4.3 Network.framework 队列

- `NWConnection` 和 `NWListener` 继续使用现有 sender/receiver queue。
- 文件 IO 不得直接占用 Network.framework 的状态回调 queue。
- `sendQUICMessage`、`receiveQUICMessageData` 和 TLS validation 不移入文件 IO queue。
- 每个 transfer 继续独立持有 connection、offset、manifest 和临时文件状态。

### 4.4 MainActor

- `AppModel` 只负责选择文件、读取设置、更新日志和错误提示。
- 哈希、ZIP、文件读写和等待 QUIC completion 不在 MainActor 上执行。
- 任务完成后仅 UI 状态更新恢复到 MainActor。
- 不使用 `DispatchQueue.main.sync`，不在 Core 引用 AppKit/SwiftUI。

## 5. 分阶段实施与提交

### Phase 0：冻结基线

工作：

1. 记录当前 `swift test`、Debug App 和 Release 构建结果。
2. 保存当前 QUIC JSON fixture、SHA-256 示例值和小文件 loopback 结果。
3. 记录当前显式发送、延迟单文件和目录延迟粘贴的缓存目录边界。
4. 确认 Windows 对称提交仍为 `f7a303e`。

验收：

- 基线测试全绿。
- 没有修改协议 fixture。
- 当前已知本机配置、证书和缓存路径不进入提交。

提交：无；基线失败先修复或登记，不把已有失败归因于本计划。

### Phase 1：异步且可取消的流式 SHA-256

改动：

- `QUICFileTransfer.swift`
- `QUICTests.swift`

实施：

1. 创建私有 blocking hash 与内部 async wrapper。
2. sender 在构造 manifest 前 await async hash。
3. receiver 在原子提交前 await async hash。
4. 保留 1 MiB hash read size、CryptoKit SHA256 和小写 hex。
5. 父任务取消时取消 hash worker；临时文件仍由现有 defer 清理。

新增/更新测试：

- 原 17-byte incremental-read checksum 测试改为 async，结果不变。
- 创建 512 MiB sparse 临时文件，启动哈希后验证 MainActor marker 能执行。
- 立即取消哈希，限定时间内得到 `CancellationError`。
- 取消后不遗留打开句柄，临时文件可删除。

验收：

- 新测试在同步旧实现上失败，在新实现上通过。
- QUIC 编码 fixture 无 diff。
- 小文件 loopback hash 与内容一致。

提交建议：

```text
fix(mac): hash file transfers off interactive executors
```

提交说明引用 Windows `f7a303e`。

### Phase 2：隔离发送与接收分块 IO

改动：

- `QUICFileTransfer.swift`
- `QUICTests.swift`

实施：

1. 增加文件内私有 async chunk read/write helper。
2. helper 使用 native utility GCD queue 承载同步 Foundation 文件操作。
3. sender 仍严格按 0、64 KiB、128 KiB……顺序发送。
4. receiver 先验证 offset/size，再写入；验证失败不得写文件。
5. 每个 chunk 之间检查取消。
6. 不增加并发窗口、预读缓存池或新依赖。

测试：

- 0 byte、1 byte、64 KiB、64 KiB + 1 byte 文件。
- 多 chunk offset 与最终 hash 一致。
- 非法 offset、超长 chunk、超出 manifest size 继续 fail closed。
- 慢速 chunk fixture 运行期间 MainActor marker 和控制任务能够推进。
- 接收取消后 `.inputleap_tmp_*` 被删除。

验收：

- 现有 wire、TLS、QUIC bounds 和 loopback 测试全部通过。
- Instruments/采样栈中 MainActor 与 Network state queue 不出现长时间 `FileHandle.read/write`。

提交建议：

```text
fix(mac): isolate QUIC file chunk IO
```

### Phase 3：取消、断线与目录子进程

改动候选：

- `QUICFileTransfer.swift`
- `AppModel.swift`
- `MacOSFolderArchive.swift`
- `LazyFilePasteCoordinatorTests.swift`
- `PlatformTests.swift`

实施：

1. sender 顶层使用 cancellation handler：
   - 取消时关闭当前 `NWConnection`；
   - 停止 hash/chunk worker；
   - completion 只结束一次。
2. receiver stop/连接断开时：
   - 取消对应 transfer task；
   - 关闭句柄；
   - 删除未提交临时文件；
   - 不影响 listener 接受后续连接。
3. 目录 ZIP：
   - 保持“收到 request 才创建”；
   - 把父任务取消传播给 ZIP worker；
   - 若 `ditto` 已启动，终止对应 `Process`；
   - 无论成功、失败、取消都清理 outgoing staging directory。
4. ZIP 解压取消时删除未提交 expanded 目录，但不得删除已经交给 Finder 的有效缓存。
5. 不吞掉证书、manifest、hash 或 ZIP 安全错误。

测试：

- 发送前哈希阶段取消。
- 发送中途取消。
- 接收中断后临时文件清理。
- 目录 ZIP 运行中取消，`ditto` 退出且 staging 清理。
- 一个 peer 取消/失败后 receiver 仍接受下一个 trusted peer。
- Lazy coordinator 的等待者在 cancel/断线时全部唤醒。

验收：

- 没有 pending continuation、双重 resume 或悬挂 `Process`。
- 文件 descriptor、connection、临时目录数量回到基线。

提交建议：

```text
fix(mac): cancel file transfer work and temporary artifacts
```

### Phase 4：完整自动验证

每个前置提交先跑目标测试；Phase 结束运行：

```bash
cd inputleapultimate
swift test
swift build
swift build -c release
```

另行验证：

- Debug App 构建并启动。
- Release App 构建并启动。
- `git diff --check`。
- fixtures 与 Windows 当前版本逐字节比较。
- 检查未提交内容中不存在证书、指纹库、缓存和本机绝对路径。

验收：

- 所有测试通过。
- Debug/Release 构建通过。
- 0 个新增 concurrency warning。
- wire、安全和缓存语义没有变化。

### Phase 5：真实 7–8 GiB 双机验收

前置条件：

- 不占用用户正在工作的原版 24800 连接。
- 使用隔离端口、独立测试身份和明确维护窗口。
- 不在正在进行的稳定性 soak 上叠加大文件负载。
- 双方磁盘至少保留源文件、临时文件和目标文件所需空间。

矩阵：

| 场景 | Mac → Windows | Windows → Mac |
|---|---:|---:|
| 传统 Send File，7–8 GiB 单文件 | 必测 | 必测 |
| 延迟粘贴，7–8 GiB 单文件 | 必测 | 必测 |
| 传输中连续鼠标移动、按键、滚轮 | 必测 | 必测 |
| Shift/Ctrl/Alt/Super 按下与释放 | 必测 | 必测 |
| 传输中文本剪贴板往返 | 必测 | 必测 |
| 传输中取消 | 必测 | 必测 |
| 传输中断网/对端退出 | 必测 | 必测 |
| 完成后的 SHA-256、大小、缓存清理 | 必测 | 必测 |

记录：

- 输入事件发送时间、接收/注入时间和延迟分位数。
- MainActor heartbeat 最大停顿。
- 控制连接 Ready/Connecting/Failed 转换。
- CPU、内存、文件 descriptor、磁盘读写和网络吞吐趋势。
- outgoing staging、incoming temp、Finder 缓存的生命周期。
- 双方最终 SHA-256、退出码和错误日志。

建议门槛：

- 传输期间无键鼠事件丢失、重复或卡住修饰键。
- 输入延迟 p95 相对空闲基线增加不超过 10 ms。
- 不出现超过 100 ms 的应用代码主线程停顿。
- 控制连接不因文件传输错误进入 Failed。
- 内存不随文件大小线性增长。
- 取消后等待者及时结束，未提交临时文件全部清理。

这些门槛必须用真实数据记录；不能以“视觉上似乎流畅”代替。

提交建议：仅更新计划、验收证据和 `bugunfix.md`，不与代码提交混合。

## 6. 条件性网络整形

线程和文件 IO 修复完成后，若真实双机测试仍因链路 bufferbloat 超过第 5 阶段门槛，再单独设计速率控制。

允许的最小后续方案：

- sender 侧 token-bucket pacing，作用于 QUIC 文件 chunk，不作用于控制 TCP。
- Mac 与 Windows 使用相同默认语义和设置含义。
- 不改变 QUIC wire；只改变 chunk 发送时间。
- 速率默认值必须来自实测，不使用拍脑袋常量。

加入速率控制前必须先回答：

1. 延迟问题是否只发生在特定网卡/路由器？
2. Windows → Mac 与 Mac → Windows 是否都复现？
3. 限速多少能够恢复输入延迟，同时保持合理吞吐？
4. 是否需要用户设置，还是仅需内部默认 pacing？

未复现链路级延迟时不实现此阶段。

## 7. 测试清单

### 单元与 loopback

- [ ] async SHA-256 与当前输出一致
- [ ] hash worker 让出 MainActor
- [ ] hash cancellation 有界完成
- [ ] 0/1/65536/65537 byte 传输
- [ ] sender chunk offset 连续
- [ ] receiver 非法 offset/size fail closed
- [ ] receiver checksum mismatch 不提交目标文件
- [ ] sender/receiver cancel 清理
- [ ] rejected peer 不终止 listener
- [ ] directory ZIP 只在 request 后创建
- [ ] ZIP/解压取消清理
- [ ] lazy paste 只发送一次 request
- [ ] Swift/C# fixture 无变化

### 构建

- [ ] `swift test`
- [ ] `swift build`
- [ ] `swift build -c release`
- [ ] Debug App 启动
- [ ] Release App 启动
- [ ] concurrency warnings 为 0
- [ ] `git diff --check`

### 双机

- [ ] Mac → Windows 7–8 GiB
- [ ] Windows → Mac 7–8 GiB
- [ ] 传输中全键鼠
- [ ] 传输中文本剪贴板
- [ ] 取消、断网、对端退出
- [ ] 双方 SHA-256 一致
- [ ] 内存与缓存有界
- [ ] Finder/Explorer 延迟粘贴真实触发

## 8. 评审与提交检查

每个提交评审时逐项回答：

| 问题 | 预期答案 |
|---|---|
| wire 是否变化？ | 否 |
| 协议版本是否变化？ | 否 |
| TLS/pinning 是否弱化？ | 否 |
| SHA-256 输出是否变化？ | 否 |
| 目录是否仍只在 request 后 ZIP？ | 是 |
| Finder 延迟提供逻辑是否变化？ | 否 |
| MainActor 是否执行文件 hash/read/write？ | 否 |
| 取消是否结束 connection/task/waiter？ | 是 |
| 临时产物是否在失败/取消后清理？ | 是 |
| Windows 是否需要对称提交？ | Phase 1–3 不需要；若增加限速则需要 |

提交不得包含：

- 无关格式化或命名重构。
- 新依赖。
- 本机证书、私钥、指纹库。
- 测试产生的 ZIP、缓存和 7–8 GiB 文件。
- 为性能跳过的尺寸、hash、TLS 或 ZIP 安全校验。

## 9. 完成定义

只有同时满足以下条件，macOS 大文件响应性修复才可标记完成：

1. Phase 1–4 的实现、测试和构建全部通过。
2. Mac → Windows 与 Windows → Mac 的 7–8 GiB 矩阵均有真实证据。
3. 传输期间键鼠无丢失、重复、卡键或不可接受延迟。
4. MainActor、控制状态机和 Network.framework 回调队列无长时间文件 IO。
5. 取消、断线、失败都能结束等待并清理未提交产物。
6. wire、TLS、hash、延迟 request 和 ZIP 安全行为保持兼容。
7. `bugunfix.md` 中没有未评估的大文件高风险项。
8. 每项行为均为独立、可回滚提交，并引用 Windows 对称基线 `f7a303e`。

在真实双机 7–8 GiB 矩阵完成前，只能确认“代码级风险已修复”，不能确认“链路级发布验收完成”。
