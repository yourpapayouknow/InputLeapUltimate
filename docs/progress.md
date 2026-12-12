# 进度日志

## 2026-07-21：UI 对齐与 debug

- **状态：** 进行中
- **范围：** 以本机正在运行的原版 InputLeap 为视觉与交互 oracle，对齐 Swift 原生版本的 macOS 前端；仅在 UI 操作证据要求时触及直接关联逻辑。
- **已执行：** CodeGraph 索引健康；定位 `InputLeapSwiftApp → MainWindowView` 及主窗口、服务端配置、日志、关于四个 UI 面。
- **错误：** 以显示名读取 `InputLeap` 的 Computer Use 状态超时一次；将改用应用列表返回的 bundle identifier。
- **错误：** 应用列表确认 `input-leap` 正在运行，但以该标识读取仍超时；下一次改从进程路径和 `Info.plist` 解析真实应用标识。
- **错误：** 用应用包路径第三次读取仍 `timeoutReached`；已停止该路线，改走原版 `.ui`/槽函数静态 oracle，后续仅对能被读取的 Swift 目标做视觉复核。
- **下一步：** 获取原版与 Swift 版本的窗口状态并做逐项差分。
- **已执行：** 已定位原版 `MainWindow`、`ServerConfigDialog` 状态处理及所有关键 `.ui` 文件；发现 reference HEAD 比本机原版新一个开发周期，下一步改用对应 `v3.0.2` 历史版本文件。
- **已执行：** 已读取 `v3.0.2` 主窗口完整 `.ui`，固化主窗口层级、默认启用状态、状态文案、fingerprint 折叠区和菜单动作。
- **错误：** 目标仅为 SwiftPM 裸二进制，Computer Use 返回 `Invalid app`；下一步先用最小 `.app` 包装现有二进制作为可视化测试载体，再决定是否把正式打包纳入修复。
- **已执行：** 已完整读取 Swift 主窗口；定位窗口宽高约束冲突、toolbar 误代菜单、角色状态建模错误、硬编码假数据和启动失败仍显示 running 五类根因。
- **已执行：** 已核对原版 macOS 720 最小宽、按内容收缩、角色互斥、菜单和独立日志窗口行为；已确认 Swift 四个对话框有未实现按钮和静态假数据。
- **已执行：** 已读取原版 Settings 全部字段/启用逻辑，并盘点 Server Configuration 三页结构；确认 Swift Settings 缺多项、ServerConfig 缺整个 Advanced 页。
- **已执行：** 已读完原版 Server Configuration 布局与接受/取消逻辑，记录 816×545、三页 tab、控件联动和 draft-on-OK 语义。
- **已执行：** 已读完原版 Log/About 布局与逻辑；确认 Swift 日志可编辑且尺寸/按钮错误，About 图标/版本/版权/按钮布局错误。
- **基线验证：** 修改源码前 `swift test` 全绿，7 个 Swift Testing 用例通过；后续以此防止 UI 重构破坏协议/平台/QUIC 核心。
- **可视基线：** 已把 SwiftPM 裸二进制临时包装为 `.app` 并用 Computer Use 成功读取；截图确认 700×500 窗口套 480 宽内容造成大面积空白，AX 树确认假数据/toolbar/锁图标/auto-config 显示差异。
- **已修改：** 新增共享 `AppModel`，把角色改成单一枚举、接入 session 状态回调、修复启动失败仍 running、补设置/服务配置草稿与持久化、原生文件面板、日志/保存/托盘动作；主窗口改为 720 宽原生布局和 AppKit radio，移除 gear toolbar/假 IP/fingerprint/常显锁。
- **构建：** 第一轮 `swift build` 按预期暴露尚未同步的旧对话框 initializer；同时发现 radio coordinator actor 隔离错误和 `.function` 弃用警告，均已记录，下一次改法不重复。
- **已修改：** Settings 已补齐原版 General/Networking/Logging 字段与联动并仅在 OK 提交；Server Configuration 已恢复 816×545 三页 tab、5×3 拖放网格、选择驱动按钮、Advanced 控件与 draft 语义；Log 改为独立只读无换行窗口；About 改用原版品牌图/3.0.2 文案。
- **构建：** 第二轮 `swift build` 成功且无警告；第一轮的 initializer、actor 隔离和 function-key 弃用问题均已消除。
- **测试：** 修改后 `swift test` 全绿，7/7 通过。
- **错误：** 修复版首次 Computer Use 状态读取超过 60 秒；已终止调用。进程/LaunchServices 证明新 bundle `org.input-leap.native.debug.fixed` 正常运行且无 crash，下一次按 bundle id 读取增量状态。
- **根因定位：** 第二次 UI 读取仍悬挂；进程采样直接命中 `AppModel.ipAddresses → NSHost.addresses → blockingResolveUntil`，确认同步 DNS 卡住 SwiftUI 主线程。下一步用 `getifaddrs` 替换并测试。
- **已修复：** 用 `MacOSNetworkInterfaces.ipAddresses()` 的 `getifaddrs` 数值枚举替换主线程 `NSHost.addresses`，并加入排序、去重、排除 loopback 的平台测试；8/8 测试通过。首次编译提示 `String(cString:)` 弃用，已改为显式 UTF-8 解码以恢复零警告目标。
- **错误：** 尝试原地刷新临时 `.app` 时命令因含 `rm -rf` 被安全策略整体拒绝，未产生部分修改；改为创建全新唯一 bundle，不重复该清理方法。
- **视觉复核：** 替换阻塞 DNS 后，修复版主窗口已成功出图；720 宽内容填满且无旧版大空白，菜单 toolbar/假数据/常显锁已修正。按原版源码进一步把 IP 列表收紧到非 loopback IPv4/Unknown。
- **错误：** 第一次点击 Server 后的同调用状态刷新超时；停止复用旧 AX 索引，下一轮新 bundle 获取完整树后重测。
- **交互复核：** 重启完整树确认 Server/Client 互斥动作成功且启用状态正确。Server Configuration 已打开；复杂三页 sheet 的 AX 抓取超时，但进程采样无阻塞，判定为工具树遍历时限而非应用卡死。
- **测试：** 新增 AppModel 持久化与缺失 Server IP 保持 stopped 的最小测试；当前零警告构建，10/10 测试通过，`git diff --check` 通过。
- **错误：** 一次 `swift package describe` 误在根目录执行；manifest 实际位于 `inputleapultimate/`，下一次切换到正确目录。
- **错误：** 修正 cwd 后的自定义 `jq` 过滤仍因依赖字段含字符串而失败；辅助展示非验收项，停止解析 schema，沿用已通过的 build/test 和 manifest diff。
- **交互修复：** 核对原版 `ScreenSetupModel::dropMimeData` 后，将占用目标格的拖放从“覆盖删除”改为原版的交换语义，并加入最小测试；设置变更后 ClientSession 也会用新 screen name 重建。
- **打包：** 新增最小 `build-app.sh`、Info.plist 和原版图标，正式生成 `.build/arm64-apple-macosx/debug/InputLeap.app`；bundle metadata、Mach-O 和资源验证通过，正式产物主窗口截图成功。
- **提交：** `d93f24e fix: avoid blocking UI during address lookup`；`753dd49 fix: align native macOS UI with InputLeap`。两次提交后 CodeGraph 均为 30 files / 361 nodes / 751 edges。
- **最终状态：** 阶段 8 已完成；零警告构建，11/11 测试通过，主窗口与核心交互已复核。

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
| 当前在哪里？ | 阶段 7，发布级验证与交付。 |
| 下一步去哪里？ | 项目重构与全部验收门禁已 100% 完成。 |
| 最终目标？ | Swift 原生重构且原版兼容，包含隔离的非 TCP QUIC 文件传输通道。 |
| 已学到什么？ | 见 `findings.md`。 |
| 已做什么？ | 见本日志。 |

## 2026-07-21 `bugunfix.md` 实现核验

- 用户新增未跟踪文件 `bugunfix.md`，列出 BUG-01 至 BUG-08；本轮只评估，不修改产品源码。
- 已确认此前 UI 修复提交后仅该清单为未跟踪文件，并完成 planning session catchup。
- 已用主仓和原版 reference 的 CodeGraph 核对调用链；BUG-01/02/03/04/05/06/08 需要不同优先级修复，BUG-07 不属于当前 parity bug。
- `swift test` 11/11 通过；现有测试未覆盖上述缺口。独立 Swift 运行证明奇数 UTF-16BE 会被静默截断；网络接口测试函数体约 1 ms。
- 未修改产品源码；另发现控制通道 TLS 锁图标与实际明文 TCP 不一致，以及 QUIC 长度/offset/临时文件清理边界。
- planning 完成检查脚本因中文阶段标题报告 0/0；阶段 9 的四项清单与“已完成”状态已人工核对。

## 2026-07-21 缺陷逐项修复

- 用户要求修复当前全部已确认缺陷，并严格执行一个根因改动一个提交。
- 修复范围为 BUG-01/02/03/04/05/06/08、QUIC 边界与控制通道 TLS 状态误报；BUG-07 记录为与原版一致，不制造无依据改动。
- 每个提交必须包含最小回归测试和 `bugunfix.md` 状态更新，提交前运行相关测试与全量 `swift test`。
- 审计基线已提交为 `58cfe8a`。
- BUG-05 已在 UTF-16BE 解码入口拒绝奇数字节；新增回归通过，全量 12/12 tests 通过，待提交。
- BUG-05 已提交为 `29148df`。
- BUG-08 已实现 DSOP id/value 对校验和持久状态；clipboard sharing/size 已接入消息门禁，heartbeat 原值供下一提交消费；全量 13/13 tests 通过，待提交。
- BUG-08 已提交为 `62683c3`。
- BUG-03 已按 DSOP heartbeat 建立 rate×3 one-shot 死亡窗口，任意入站数据重置；异常断开按 1 秒默认间隔重连，显式 Stop 会取消 timer/retry；全量 14/14 tests 通过，待提交。
- BUG-03 已提交为 `394f178`。
- BUG-04 已改为每个 NWConnection 独立持有 PacketStreamFilter 和握手/接收路径；广播 API 保留，断开单个 client 不影响其他 client；双客户端回归及全量 15/15 tests 通过，待提交。
- BUG-04 已提交为 `518aeca`。
- BUG-06 已接入原版式启动权限提示，并在 ready client 上每秒复核 Accessibility；撤权后停止重连、断开连接并把失败传播给 UI。首次构建遇到旧 C 全局并发标注问题，使用 `@preconcurrency` 正确桥接；全量 17/17 tests 通过，待提交。
- BUG-06 已提交为 `7e4209c`。
- BUG-01 已用共用 FileHandle/CryptoKit 增量 SHA-256 覆盖收发两端，sender 也改为 64 KiB 分块磁盘读取；多次增量更新回归及全量 18/18 tests 通过，待提交。
- BUG-01 已提交为 `9c3faeb`。
- EXTRA-01 已限制 QUIC JSON frame 为 1 MiB、chunk 为 64 KiB、默认单文件为 10 GiB；严格验证连续 offset、累计大小、manifest/hash 一致性，并用 defer 清理所有未提交临时文件；全量 19/19 tests 通过，待提交。
- EXTRA-01 已提交为 `8708d62`。
- BUG-02 首次尝试 TLS-PSK 时回环连接未进入 ready；核对平台能力后确认 Network.framework QUIC 只支持 TLS-PKI，已撤销该未提交方案，未把无效实现写入历史。
- BUG-02 已改为强制双向 PKI：sender/receiver 都必须提供本机证书身份及固定的对端叶证书 SHA-256 指纹，且不存在关闭 peer authentication 或无条件信任路径；定向 6/6 QUIC tests 与全量 20/20 tests 通过，待提交。
- BUG-02 已提交为 `2d5e274`。
- EXTRA-02 先新增回归复现：原实现会在 TLS 设置开启时继续启动明文 listener，测试按预期失败。修复后该配置会明确阻止启动，锁图标改为读取实际安全状态而非设置偏好；AppModel 定向 5/5 与全量 21/21 tests 通过，待提交。
- EXTRA-02 已提交为 `807e33a`。
- 最终门禁通过：Release 构建无警告完成；全量 Swift Testing 21/21 通过；CodeGraph 已同步至 30 files / 399 nodes / 695 edges；源码提交后的工作树清洁，十个本轮提交顺序已复核。
- 最终复核未把 fail-closed 误报修复当作 TLS parity 完成：继续沿用原版 `InputLeap.pem`、`Local.txt`、`TrustedServers.txt` 与 `TrustedClients.txt` 实现真实控制通道 TLS。
- 控制 TLS 已在 ClientSession/ServerSession 使用 Network.framework TLS-over-TCP；原版 PEM 通过独立临时钥匙串形成 `SecIdentity`，SHA-256 指纹固定沿用原版数据库格式。证书/信任缺失继续 fail closed，锁图标只随实际 TLS transport 状态变化。
- 新增原版指纹文件解析、TLS Client/Server 回环握手和 AppModel 加密状态测试；Core 7/7、AppModel 6/6、全量 24/24 tests 通过，Release 构建零警告，待独立提交。
- 控制通道真实 TLS 已提交为 `838a55b`。
- 补齐未知对端证书的首次信任流程：主线程显示 SHA-256 指纹与 Trust/Cancel，接受后写入原版数据库格式并继续 TLS verify；重复接受不会重复记录。Core 8/8、AppModel 7/7、全量 26/26 tests 通过，Release 构建零警告，待独立提交。
- TLS 首次信任流程已提交为 `1e39d6d`。
- 最终提交后门禁通过：全量 Swift Testing 26/26、Release 构建零警告；CodeGraph 已同步至 31 files / 430 nodes / 725 edges；工作树清洁且本轮 13 个审计、修复与记录提交顺序已复核。运行中的原版仍为 `--disable-crypto --disable-client-cert-checking`，未被重启或改写。

## 2026-07-21 新增隐患核验

- 用户在 `bugunfix.md` 新增 BUG-09 至 BUG-13，要求延续逐项评估、必要时修复、一个改动一个提交的规则。
- 当前工作树仅有用户对 `bugunfix.md` 的新增记录；先做调用链与原版行为核验，不先入为主采用清单中的建议实现。
- 原版源码检索第一次误把 macOS 实现文件写成 `OSXScreen.cpp`，该文件不存在；停止复用错误路径，改按仓库文件清单定位实际 Objective-C++ 实现文件。
- BUG-09 至 BUG-13 已完成源码与原版对照：五项均有真实缺口；其中 BUG-09 正确边界是协议错误即断开，BUG-12 已有断线回调/临时文件清理但默认 QUIC idle timeout 约 49.7 天，BUG-13 是缺少服务端输入捕获与活动屏幕状态的完整功能切片。
- 新增隐患审计基线未修改产品源码；全量 Swift Testing 26/26 通过，准备作为独立文档提交固化后再开始 BUG-09。
- BUG-09 第一次添加测试时在 Swift 包目录内仍使用了带 `inputleapultimate/` 前缀的路径，补丁未应用且过滤器运行 0 项；确认无误改后改从仓库根目录补丁、再进入包目录运行精确测试名。
- BUG-09 的 server 畸形长度回归在修复前稳定超时失败；修复后 Client/Server 都把任意协议解析错误作为连接级致命错误。两项定向测试及全量 Swift Testing 28/28 通过，待独立提交。
- BUG-09 已提交为 `8f1721c`。
- BUG-10 的 modifier 状态测试在实现前按预期编译失败；修复后 injector 持久化消息中的 modifier mask，并附加到鼠标移动、按下、释放与滚轮事件。定向测试及全量 Swift Testing 29/29 通过，待独立提交。
- BUG-10 已提交为 `2b9296b`。
- BUG-11 的 34 项表驱动映射断言在修复前全部返回 nil；补齐 F1-F12 与 ANSI 标点/Shift 字符后定向测试及全量 Swift Testing 30/30 通过，待独立提交。
- BUG-11 已提交为 `f631c8b`。
- BUG-12 的有限 idle timeout 测试在实现前按预期无法编译；收发端现统一设置 30 秒 Network.framework QUIC timeout，receiver task 退出主动 cancel connection。定向测试及全量 Swift Testing 31/31 通过，待独立提交。
- BUG-12 已提交为 `e1da4e3`。
- BUG-13 第一切片已建立大小写不敏感的 5×3 直接邻接模型；左右上下及无邻居回归通过，全量 Swift Testing 32/32 通过，待独立提交。
- BUG-13 第一切片已提交为 `dab5747`。
- BUG-13 第二切片新增原生 `CGEventTap` 捕获键盘、修饰键、移动/拖动、点击与滚轮，并提供桌面 bounds 与 cursor warp；同时补齐 server 发送所需的 CGKeyCode 反向 KeyID 映射。定向测试及全量 Swift Testing 33/33 通过，待独立提交。
- BUG-13 第二切片已提交为 `4f96639`。
- BUG-13 最终切片的首个测试编译除预期缺少 session API 外，还发现测试错误地使用不存在的 `CocoaError.networkConnectionLost`；改用测试域 NSError 后未重复该错误。
- BUG-13 已把 App 网格/本机名/捕获器注入 ServerSession，握手记录 client 名称与真实尺寸，并实现 active screen、坐标映射、CINN/COUT 及远端输入转发；Client 补齐 enter/leave/repeat 与真实桌面 info。真实 TCP 回环切屏测试、全量 Swift Testing 34/34 和 Release 构建均通过，待独立提交。
- BUG-13 最终切片已提交为 `cdb1155`。
- 提交后最终门禁再次通过：全量 Swift Testing 34/34、Release 构建完成且无警告；CodeGraph 已同步至 33 files / 497 nodes / 770 edges；工作树清洁，新增隐患审计与七个修复/功能切片提交顺序已复核。运行中的原版 InputLeap 未启动、重启或改写。
