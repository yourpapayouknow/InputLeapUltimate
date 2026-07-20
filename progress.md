# 进度日志

## 2026-07-21

### 阶段 1：仓库、构建与行为基线审计

- **状态：** 已完成
- **已执行：**
  - 激活并确认当前 `/goal`。
  - 完整读取 `planning-with-files` 与 `ponytail` 技能说明。
  - 确认根目录、四个主要子目录和 reference Git 状态。
  - 检查 CodeGraph：项目根目录尚未初始化，已向用户询问。
  - 建立详细阶段计划、一致性门禁、初始发现与错误日志。
  - 用户新增 Git/提交纪律与 CodeGraph 持续同步约束；已写入计划。
  - 确认 `inputleapultimate` 当前为空目录，尚无业务源码可提交。
  - 初始化根 Git `main` 分支并提交初始快照 `de10cc1`。
  - 初始化主仓及三个 reference 的 CodeGraph；三个 reference 索引均健康，主仓因无源码当前为 0 节点。
  - 完成三仓首轮架构/README 审计：确认 InputLeap 1.6 输入消息面；确认 CrossPaste 与 Yank 当前传输语义均指向 TCP；确认两者仅可作为文件剪贴板和状态机参考。
  - 追踪 InputLeap 核心符号：确认键鼠为 TCP/TLS，现有 drag/file chunk 与键鼠共用 `IStream`，确认 macOS 键位映射与 HID 注入底层要求。
  - 追踪 Yank 文件路径：确认 1 MiB 分块、offset 续传、临时文件与原子落盘；排除 MD5 作为新实现安全校验。
  - 追踪 CrossPaste push 与 macOS pasteboard：确认 lazy provider、远端 marker、prepare/chunk/complete、缺块补传、幂等块和流式落盘；确认具体网络仍是 Ktor/HTTP。
  - 审计本机 Swift/Xcode/SDK：确认 Network.framework 原生 QUIC 自 macOS 12 可用。
  - 审计三仓许可与 InputLeap CMake/test 配置；发现本机缺 CMake 且两个测试依赖子模块未初始化。
  - 安装 CMake 4.4.0、Qt 6.11.1；初始化 InputLeap 锁定的 gtest/gulrak 子模块，未改 reference 受控源码。
  - 原版标准 Debug configure 通过；build 至 71% 因空 `--sysroot` 导致 GUI 链接找不到 libc++。
  - 检查真实 link line、CMake cache、SDK libc++ 和 reference 状态，确认是构建参数问题且受控源码未变。
  - 显式传 SDK 后完成所有核心和测试 target；最终仅 macOS bundle 的 Qt rpath 打包失败。
  - 运行 CTest：GUI suite 通过；integration 失败 5 个 macOS clipboard/HID 用例；unit suite 也失败，待单独定位。
  - 将 unit 缩小为 126/128，通过之外仅两个 SSL fingerprint 固定向量失败。
  - 检查 macOS TCC：当前 event listen/post 均未授权，确认 HID integration 不具备运行前置。
  - 将 macOS clipboard integration 缩小为 11/13 通过，仅两项值比较待解析。
  - 定位两项 clipboard 失败：旧 Carbon Pasteboard 同步 error 2，写入后读取无 converter；确定现代 NSPasteboard 行为等价迁移策略。
  - 定位 InputLeap 键盘/鼠标发送、协议编码、客户端消息入口和平台注入符号；静态 trace 在虚分派/解析函数指针边界中断，待定点展开。
  - 定点展开控制面对象与解析边界：确认两端文件状态/线程与键鼠生命周期耦合，确认 `MessageParser` 运行时分派，并确认平台键盘注入由 `PlatformScreen` 薄委托到 `KeyState`。
  - 展开 `Server::onKeyDown` 与 `ServerProxy::keyDown`：固化活动屏幕/广播路由、按键前冲刷压缩鼠标、三个 16-bit 字段解码及键位/修饰键翻译顺序。
  - 展开 `ClientProxy1_6::keyDown` 与 `ClientConnectionByStream::send_key_down_1_6`：确认发送代理不改写参数，wire 编码直接落在 `ProtocolUtil::writef(kMsgDKeyDown, ...)`。
  - 审计 `ProtocolUtil` 与握手解析状态：记录格式语言/network byte order、长度预计算、`DSetOptions` 完成握手以及同一控制流承载全部 1.6 消息的事实。
  - 展开 `vwritef/vreadf`：确认 `ProtocolUtil` 只写完整 payload，不负责外层长度帧；记录大端数值、4-byte 数组/字符串长度、超限保护、精确短读循环与格式不匹配行为。
  - 追踪控制 stream 装配：确认 `ProtocolUtil` payload 经 `PacketStreamFilter` 分帧后落到明文 TCP 或认证 TLS-over-TCP socket。
  - 展开 packet filter 写入与帧头解析：固化 4-byte 大端 payload 长度、分两次写入和超最大消息长度触发格式错误的契约。
  - 生成 `docs/reference-audit.md`，汇总三仓固定快照、许可/使用边界、原版构建测试基线、macOS 权限、基础功能矩阵、文件功能映射与明确未知项。
  - 查询原版协议测试资产：CodeGraph 未返回协议专用测试符号，记录为需用字面文件搜索确认的 coverage 缺口。
  - 用文件名/字面搜索确认上游没有协议专用测试；提取完整 1.6 消息格式和 4 MiB/1 MiB 上限，建立 `docs/control-protocol.md` 与待 oracle 验证的首个 `DKDN` fixture。
  - 检查原版构建产物与 `MockStream`：确认可链接静态库齐全，决定用最小本地 `CaptureStream` 构建真实原版 wire oracle，避免引入 gMock。
  - 展开 packet/stream filter 构造函数：确认必须提供有效 event queue。
  - 核对 `IStream` 与 `TestEventQueue/EventQueue` 构造依赖：确定最小 capture 实现的完整虚接口及 `Arch` 初始化前置。
  - 核对上游 unit-test `Main.cpp`：oracle 最终采用完全相同的 `Arch.init → Log` 前置，再直接建立 `EventQueue`；无需 `MinimalApp` 或 `TestEventQueue`。
  - 建立并运行 `tools/wire-oracle`：直接调用固定 reference 生成完整 `DKDN` packet，内置断言通过，首个 wire golden 已由原版可执行代码确认。
  - oracle 提交后的根 CodeGraph 增量同步仍显示 0 files；执行 `codegraph index --force` 后恢复为 1 C++ file、29 nodes、44 edges，建立首个源码索引基线。
  - 首轮扩展原版 oracle 为 16 个代表性控制 packet，注册 CTest，并把真实输出保存到 `fixtures/control-wire.txt` 供后续 Swift tests 消费。
  - 开始连接状态机追踪；CodeGraph 确认 `Client::connect` 到 `handshakeComplete` 由异步 stream 回调桥接，静态 direct trace 在此断开。
  - 展开 client connect/connected/failed：固化 suspended/幂等、每次 resolve、安全级别、handler/timer 注册顺序、wait-for-hello 与 clipboard reset/失败清理语义。
  - 展开 `setupConnection/handle_hello`：固化六类 handler、版本兼容条件、hello-back/self-version、screen/timeout 顺序以及缓存消息补发 input-ready 的边沿语义。
  - 追踪 server accept/unknown proxy：固化 hello-back 长度/版本校验、stream 所有权移交、正式 1.6 proxy 升级，以及 ready 前不发布成功的两阶段语义。
  - 展开 unknown handler/listener：确认 server 仅支持恰好 1.6、EICV/EBAD 分支、waiting queue/disconnect 处理，并记录 unsupported version 的 moved-stream 潜在缺陷待黑盒验证。
  - 展开 client restart timeout/failed：纠正为固定间隔重试，并固化 restartable、retry flag、suspended 与 QUIT 分支。
  - 确认 `RETRY_TIME=1.0s` 及 disconnected 分支：已连接断开不检查 retry flag，与首次 connection-failed 策略分离。
  - 展开重连 timer：确认 one-shot、触发时先移除/删除 timer 再启动 client 的顺序。
  - 展开 client keep-alive alarm：确认 rate×3、默认 9 秒死亡窗口与固定 disconnect 原因。
  - 展开消息循环与 alarm reset：固化 drain-all 后冲刷鼠标、短/未知/bad message 处理，以及 one-shot timer 替换规则。
  - 确认 server keep-alive tick 的 wire 边界：只发送 `CALV`，timer/state 由独立 heartbeat 方法负责。
  - 展开 server heartbeat rate/flatline：确认数值赋值与 timer reset 分离，flatline 直接断开 client proxy。
  - 完成鼠标接收/压缩契约：固化 absolute last-value、relative accumulation、absolute-before-relative flush，以及 key/button/wheel/批次末尾的顺序屏障。
  - 展开 primary 边缘切换：固化 stale event、两次 delta、jump-zone clamp、角落方向优先级，并定位原版 drag-info thread 对切屏热路径的耦合。
  - 完成 secondary move 与 `switchScreen` 契约：固化 relative lock、方向优先、leave/enter/seq/clipboard/event 顺序，并定位跨屏中断旧文件线程的耦合。
  - 开始 clipboard chunk 审计：确认 start/data/end API、id/sequence/mark/data wire 字段与静态 expected-size 装配状态。
  - 展开 chunk assemble：固化十进制 size start、append、end 校验及 error 条件，并记录跨块 id/sequence 不校验与静态状态风险。
  - 展开 clipboard marshall/unmarshall：固化多格式大端 layout、enum 顺序、open/clear/close、未知格式跳过，并标记原版缺少 buffer bounds check。
  - 展开两端 clipboard receiver：确认函数级 static cache、error 静默、client set 与 server slot/sequence/event 完成路径；决定 Swift 用连接级 decoder 隔离状态。
  - 展开 clipboard sender chunk loop：固化 start/keepalive/data/end event 顺序、末块截断和 0-byte 空 data chunk 边界。
  - 定点核对两端 clipboard 发送入口：确认 32 KiB 分块、server→client dirty 抑制/sequence=0，以及 client→server 每次回调使用当前 enter sequence 的差异。
  - 展开 server clipboard 去重/传播与 client grab：固化 sequence/owner/size/content 四层门禁、非来源端 dirty 标记、active-only 推送和 own/sent 清零顺序。
  - 完成 clipboard ownership 事件链：固化本地 grab 的 enable/size gate、`CCLP` 先行、active 延迟上传，以及 server 对 primary/stale sequence 的非对称规则和全屏 ownership 传播。
  - 展开 `PacketStreamFilter`：固化 4096-byte 缓冲、半包/多包 ready 规则、超限/零长度缺陷、shutdown 延迟与两段式 write 语义。
  - 扩展原版 wire oracle 为双向 filter 测试：覆盖半包、分段消费、多包、零长度、deferred shutdown 与超限 format-error；CTest 和 fixture diff 全绿，根 CodeGraph 同步到 42 nodes/41 edges。
  - 补齐当前协议 1.6 的 31-frame golden 集：覆盖全部现行 message family 与 empty string/list 边界，明确排除只供旧 proxy 使用的 1.0 专用格式；CTest 与 fixture diff 全绿。
  - 开始 macOS 平台端到端契约：先固化 `OSXKeyState` group/button 分流、左右 modifier NX masks、pressed state 与 `IOHIDPostEvent` 注入参数。
  - 固化 primary Quartz capture：确认 tap 位置/mask/lifecycle、timeout 恢复、modifier/hotkey/regular/media 分流、repeat/dead-key/AltGr 规则和离屏事件截获。
  - 贯通 capture 到 server：确认 half-duplex 合成/重复抑制、InputFilter immediate retarget/first-match 规则和 Server key event 解包路由。
  - 开始 client receive 链：确认 4-byte code 分派与每条成功消息后的 `CNOP` delayed-ACK workaround，包括 `CALV → CALV echo → CNOP` 顺序及 close/bad/unknown 例外。
  - 贯通 client key receive 到平台入口：固化 mouse flush 屏障、id/mask 翻译、Ctrl+Alt+Delete 特例、secondary repeat 约束及 key-up 仅按 physical button 释放。
  - 展开 modifier translation 与 `KeyState` shadow state：确认左右 side/AltGr、重复 down 修正、ignored/media key、dead-key repeat 重映射和 key-up 引用计数清理。
  - 展开 TIS 事件映射：固化 key-up/special/dead-key 分支、UCKeyTranslate 参数与 2-char 输出、Option/Command/AltGr 规则、repeat action 实际分支和 group 回退/切换。
  - 完成 TIS key-map 生成契约：固化 group/special/regular 枚举、dead/half-duplex、modifier sensitivity/required 计算和 Alt/Super hotkey 对换。
  - 完成 macOS mouse 平台契约：固化 button 对换、屏内 absolute/离屏 warp-relative、bogus/fractional 处理、display clamp、drag/click/modifier/delta 注入与 wheel 缩放。
  - 开始 macOS clipboard 平台契约：先固化 converter 顺序、HTML/plain/UTF16 UTI 与编码，以及 BMP file-header/DIB 双向布局和原版 bounds 缺口。
  - 展开 pasteboard access：固化 open/time/close、clear/synchronize、first-item/first-converter、text 双 flavor 与逐 byte LF/CR 规则，并确定 `NSPasteboard.changeCount` 等价边界。
  - 完成 macOS clipboard ownership：固化 1 秒 poll、leave 强制检查、clipboard/selection 双事件顺序与 sequence、null grab no-op 和单系统 pasteboard 投影。
  - 为握手黑盒展开真实类：确认 unsupported 合法版本的 moved-stream→null assert 源码路径，以及 exact 1.6 的 QINF→DINF validation/center clamp→CIAK→ready→success 两阶段序列。
- **创建/修改：**
  - `task_plan.md`（新建）
  - `findings.md`（新建）
  - `progress.md`（新建）
  - `docs/macos-platform-contract.md`（新建）
  - `.gitignore`（新建，排除 reference、CodeGraph 与本机构建产物）

## 测试结果

| 检查 | 预期 | 实际 | 状态 |
|---|---|---|---|
| 当前 goal | 目标处于 active | 已存在且 active | 通过 |
| CodeGraph 状态 | 可查询或明确未初始化 | 返回未初始化 | 已记录，等待授权 |
| 根 Git 边界 | 明确仓库边界 | 根非 Git；三个 reference 为独立 Git 仓库 | 通过 |
| 本地回滚基线 | 根仓存在已提交快照 | `de10cc1`，工作树在提交后干净 | 通过 |
| reference CodeGraph | 三仓均可结构化查询 | InputLeap/CrossPaste/Yank 均完成索引 | 通过 |
| 新文件通道候选筛查 | 不复用 TCP 传输 | Yank 明确 TCP/9876；CrossPaste mDNS 服务为 `_tcp` | 通过，排除直接复用 |
| InputLeap 连接隔离审计 | 判断现有文件流是否独立 | `ClientProxy1_6` 在同一 `IStream` 处理输入、心跳和文件块 | 不满足新增要求，已定位切分点 |
| CrossPaste 可移植边界 | 分离可借鉴状态机与禁用传输层 | 保留 lazy pasteboard 与 push 状态机；排除 Ktor HTTP/TCP | 通过 |
| 本机 QUIC 可行性 | 无第三方库即可建立可靠非 TCP stream | SDK 存在 `NWProtocolQUIC`，macOS 12+ | 通过 |
| 原版构建前置 | CMake/Qt/OpenSSL 与测试依赖可用 | CMake 4.4、Qt 6.11、OpenSSL 3.6；两个 submodule 已锁定检出 | 通过 |
| 原版第一轮完整 build | 未改源码完成编译链接 | configure 通过；71% 链接因空 sysroot 失败 | 未通过，根因已定位 |
| 原版第二轮代码 build | 核心、GUI、client/server、测试二进制生成 | 全部生成；仅最终 bundle packaging 失败 | 核心通过，打包未通过 |
| 原版 CTest | 三个 suite 全通过或列出真实基线 | GUI 通过；unit/integration 失败 | 未通过，继续定位 |
| 原版 unit brief | 定位所有失败项 | 126/128；仅 SSL fingerprint 固定向量 2 项 | 已定位 |
| macOS input TCC | 具备 listen/post 权限 | listen=false，post=false | 阻止 HID 真机验收 |
| macOS clipboard integration | 写后读与覆盖读返回原文本 | 11/13；两项因旧 Carbon pasteboard 返回空串 | 已定位系统 API 退化 |
| 原版 `DKDN` wire oracle | 真实输出匹配协议推导 | `00 00 00 0a 44 4b 44 4e 00 41 00 03 00 1e` | 通过 |
| 原版控制 wire fixture 集 | 覆盖全部当前 1.6 message family 且内置断言通过 | 31 个 packet；fixture 文件与 stdout 完全一致 | 通过 |

## 错误日志

| 时间 | 错误 | 次数 | 处理 |
|---|---|---:|---|
| 2026-07-21 | 重复创建 goal 被拒绝 | 1 | 查询后确认相同目标已 active，不再重复创建。 |
| 2026-07-21 | CodeGraph not initialized | 1 | 遵循项目规则询问是否执行初始化。 |
| 2026-07-21 | 根目录执行 `git status` 失败 | 1 | 改为分别检查子目录。 |
| 2026-07-21 | `cmake` / `ninja` command not found | 1 | 记录最小工具链要求；下一步安装 CMake（可用默认 Makefiles，不强制 Ninja）。 |
| 2026-07-21 | `ld: library 'c++' not found` | 1 | link line 的空 `--sysroot` 吞掉后续参数；下一轮显式传 Xcode SDK path。 |
| 2026-07-21 | `macdeployqt` cannot resolve rpath | 1 | 核心/测试已构建；隔离为当前 Qt 打包问题，不修改 reference。 |
| 2026-07-21 | CTest unit/integration failed | 1 | integration 已列 5 个 clipboard/HID 用例；单独运行 unit brief 并核对 macOS 权限。 |
| 2026-07-21 | receive oracle 的 EventQueue 跑在 `std::thread` 时 Arch 断言未注册线程 | 1 | 改用原版 `inputleap::Thread`，随后 CTest 与 fixture diff 通过。 |
| 2026-07-21 | wire oracle 首次编译缺平台宏 | 1 | 从原版 `flags.make` 提取最小 `SYSAPI_UNIX/WINAPI_CARBON/_THREAD_SAFE` 定义和 gulrak include；重建及内置断言通过。 |
| 2026-07-21 | 空仓 CodeGraph `sync` 未发现首个源码文件 | 1 | 执行 `codegraph index --force` 全量重建；根索引恢复为 1 file/29 nodes/44 edges。 |

## 5 问恢复检查

| 问题 | 答案 |
|---|---|
| 当前在哪里？ | 阶段 2，原版端到端流与协议契约固化。 |
| 下一步去哪里？ | 扩展原版 wire oracle，固化握手、输入、剪贴板和连接状态 fixtures。 |
| 最终目标？ | Swift 原生重构且原版兼容，之后增加隔离的非 TCP QUIC 文件通道。 |
| 已学到什么？ | 见 `findings.md`。 |
| 已做什么？ | 见本日志。 |
