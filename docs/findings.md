# 调研发现与决定

## 阶段 8：macOS UI 对齐

- 根 CodeGraph 当前健康：27 个源码文件、294 个节点、718 条边，其中 Swift 26 个文件。
- Swift UI 入口是 `InputLeapSwiftApp → MainWindowView`；应用设置了最小窗口 700×500，主视图直接持有 `ServerSession`、`ClientSession` 和全部页面状态。
- 现有独立 UI 面包括主窗口、`ServerConfigDialogView`、`LogWindowView`、`AboutDialogView`；服务端配置使用自绘单选按钮和 SwiftUI 分段选择器，需与原版 Qt 控件逐项对比后再决定是否保留。
- 第一次以显示名 `InputLeap` 读取本机应用状态超时；下一次按 computer-use 规则从应用列表取得 bundle identifier，不能重复同一路径。
- Computer Use 应用列表确认原版正在运行，标识为 `input-leap`；改用该标识仍超时，下一步从进程和应用包元数据取得真实 bundle path/identifier，换入口而不做第三次相同调用。
- 进程/LaunchServices 确认原版主进程为 `/Applications/InputLeap.app/Contents/MacOS/input-leap`（3.0.2-release，bundle id `input-leap`），同时原版服务端子进程和 Swift `InputLeapApp` 均正在运行。
- 分别用显示名、bundle id 和应用包路径读取原版 Qt 窗口都触发同一 `timeoutReached`；按三次失败规则停止重复，改用原版 Qt `.ui` 和对应槽函数作为结构与交互 oracle。
- 原版 Qt 主窗口继承 `QMainWindow`；核心 UI 状态链集中在 `MainWindow::set_connection_state`：连接/启动中时按钮切为 `Stop` 且启用 `Reload`，断开时切回 `Start` 并禁用 `Reload`；状态文案分别为 `InputLeap is running.`、`InputLeap is starting.`、`InputLeap is not running.`。
- 原版服务端配置由模态 `ServerConfigDialog::exec()` 打开，主窗口另有 Settings、Log、About；对应 `.ui` 文件都在 `refrences/input-leap/src/gui/src/`。
- 当前 reference HEAD 是 `v3.0.3-16-g34a34fb2`，而本机安装原版是 `3.0.2-release`；视觉 oracle 应优先读取仓库中的 `v3.0.2` 标记版本 `.ui`，不能静默拿较新的 HEAD 当作完全一致。
- 已确认仓库存在精确 `v3.0.2` tag。该版本 `MainWindow.ui` 使用固定尺寸约束的垂直布局：可勾选 Server group → 可勾选 Client group → SSL fingerprint 折叠行/详情 → 底部状态、Reload、Start/Stop。
- 原版不是自绘圆形单选：Server/Client 是 checkable `QGroupBox`，其内部配置类型才是原生 `QRadioButton`。Server 默认交互配置；外部配置选中时才启用路径和 Browse。Client 包含 Screen name、Server IP、Auto config 和服务器列表。
- 原版主窗口还有默认折叠的 SSL Fingerprint 详情（SHA256 randomart/full、SHA1），以及 About、Quit、Start、Stop、Hide、Show、Save configuration、Settings、Show Log actions；快捷键含 Ctrl+S、Ctrl+T、F5、Ctrl+Alt+S、F4、F2。
- SwiftPM 当前只产出裸可执行文件 `InputLeapApp`，LaunchServices 把它识别为 `BackgroundOnly`、无 bundle id；Computer Use 因而不能把二进制路径当作 app 读取。这也是原生 UI/菜单/应用身份无法完整对齐的发布面缺口。
- Swift 主窗口存在直接的尺寸冲突：`InputLeapApp` 要求 `minWidth: 700, minHeight: 500`，`MainWindowView` 又固定 `width: 480`；这会产生原版没有的大量空白，根因应在 Scene/根 view 统一修复。
- Swift 把原版应用菜单动作塞进窗口右上角 gear toolbar，缺少原版 Start/Stop/Save/Hide 等 menu actions；应使用 SwiftUI `commands` 映射 macOS 菜单，而非继续扩展 toolbar。
- Swift 用两个布尔值模拟 Server/Client，允许两者都为 false；原版 `on_m_pGroupServer_toggled` / `on_m_pGroupClient_toggled` 负责角色互斥，应该改成单一 role 状态。
- Swift 主窗口硬编码 IP、fingerprint 和发现服务器假数据；这些不是布局占位，而会造成错误的可观察状态，应该为空/动态值，与原版默认 `.ui` 一致。
- Swift `toggleStartStop()` 在服务端 `start()` 成功前就置 `isRunning=true`，失败时仍显示 running；这是真实 UI 状态 bug。原版则先进入 starting，再由连接状态回调决定 running/not running。
- 原版 macOS 主窗口明确 `setMinimumSize(720, 0)`，随后 `resize(0, 0)` 按内容收缩；因此正确修复是 720 最小宽、内容填满可用宽、纵向按内容自适应，而不是把最小宽缩到 Swift view 的 480。
- 原版角色互斥允许通过任一 group toggle 切换，但不会进入全 false：Server toggle 会把 Client 设为反值，反之亦然。默认值来自持久化设置，首次默认为 Client。
- 原版 LogWindow 是可反复 show/hide 的独立兄弟窗口，主窗口隐藏不带走日志；Swift 当前把 Log/Settings/About/ServerConfig 全做成 sheet，窗口归属和操作逻辑不一致。
- Swift ServerConfig 的 Hotkeys、New/Edit/Remove 都是静态假数据/空 action，Settings 的 Browse/OK 也不持久化；这些不属于纯视觉差异，而是当前前端交互缺失。
- 原版 v3.0.2 Settings 固定约 400 宽，分 General / Networking / Logging：macOS 隐藏 Windows-only Elevate；General 还包含 minimize-to-tray、hide-on-startup、show-tray-icon；Networking 包含数值端口、Address、Enable SSL、Require client certificate；Logging 有 7 个 level，勾选 Log to file 才启用路径和 Browse。Swift 当前字段和启用逻辑均不完整。
- 原版 Server Configuration 是三页 tab（Screens and links / Hotkeys / Advanced），不是 Swift 的两段 segmented picker。Advanced 包含切屏延迟、双击、四角、heartbeat、relative moves、screensaver sync、drag/drop、clipboard sharing/size、ignore auto-config client 等；Swift 当前整页缺失。
- 原版 Server Configuration 固定约 816×545；screen grid 可拖入、移动、拖至垃圾桶删除、双击编辑。Hotkeys/Actions 的 Edit/Remove 按选择状态启用；Advanced 的三个数值控件分别受 Switch delay、Double tap、Heartbeat 勾选控制，clipboard size 受 Enable clipboard 控制。
- 原版 ServerConfig 在打开时复制配置，只有 OK 才回写；Cancel 必须完全丢弃本次改动。Swift 对话框若直接绑定主状态会违反这一点，应在局部 draft 中编辑、确认时提交。
- 原版 Log 是独立 800×371 窗口，最小宽 400；内容使用只读、Courier、无换行的 plain text，最多 10,000 行，按钮是右侧 `Clear Log` / `Hide`。Swift 当前是可编辑 TextEditor、540×380、按钮文案/位置均不一致。
- 原版 About 是应用模态、按内容固定尺寸，显示品牌图、完整 GPL/项目沿革文本、`Version:` 行和右下 `Ok`。Swift 当前 SF Symbol、1.6.0 假版本、2026 文案和居中按钮都不匹配。
- 将现有 Swift 二进制临时包装成 `.app` 后 Computer Use 可读；可访问性和截图实证显示窗口约 700×500，而实际内容只占左上 480 宽，右侧/下方存在大片空白，验证了双重 frame 约束根因。
- Swift 可访问性树还实证了假 IP/fingerprint、始终可见但禁用的 auto-config server picker、始终显示的锁图标、右上角 gear toolbar；这些都与 v3.0.2 `.ui`/运行逻辑不符。
- 原版 About 品牌图是仓库内 `src/gui/res/image/about.png`（166×45 RGBA）；可直接作为同项目资源复用，无需自造近似图标。
- 修复版第二次 UI 读取仍悬挂；1 秒主线程采样给出确定根因：`MainWindowView.serverGroup → AppModel.ipAddresses → NSHost.addresses → blockingResolveUntil → semaphore_wait_trap`。窗口绘制被同步 DNS 解析卡死，必须改成一次性 `getifaddrs` 数值地址枚举，不能在 SwiftUI `body` 中查询 `NSHost.addresses`。
- 替换阻塞调用后，修复版主窗口已可在 2.5 秒内读取并截图：内容填满 720 宽、纵向按内容收缩，gear toolbar/假 fingerprint/常显锁均已消失，Server/Client 与子控件 enable 状态在 AX 树中正确。
- 原版 `MainWindow::getIPAddresses()` 只展示非 loopback IPv4，无地址时显示 `Unknown`；首版 `getifaddrs` 还包含 IPv6/link-local 导致一行过长，已按原版条件收紧并扩充测试。
- 首次点击 Server checkbox 后的同调用状态刷新超时一次；不复用该状态索引，IP 修复重建后重新读取完整树再测。
- Server checkbox 的 UI 动作实际成功：`UserDefaults` 已持久化为 `server`，重启后的完整 AX 树显示 Server=1、Client=0，服务端控件启用、客户端控件禁用，互斥逻辑通过。
- 打开 816×545 Server Configuration 后，Computer Use 的 AX 抓取与 Escape 后抓取均超时；主线程采样没有 semaphore/DNS/I/O 阻塞，显示 SwiftUI 正常构建三页 TabView 和网格。结论是复杂 sheet 的辅助功能抓取超出工具时限，不是应用 hang；不为适配测试工具删减真实 UI。
- 正式 `build-app.sh` 现生成带独立 bundle id、3.0.2-release 版本、原版图标和 SwiftPM 资源的 `InputLeap.app`；Computer Use 已从该正式产物读取完整主窗口 AX 树并截图成功。
- 最终门禁：零警告构建、11/11 Swift 测试、`git diff --check`、Info.plist lint、shell syntax、CodeGraph 30 files/361 nodes/751 edges 均通过。
- 本轮源码拆为两个可回滚提交：`d93f24e`（非阻塞 IPv4 枚举）与 `753dd49`（macOS UI/状态/对话框/菜单/托盘/`.app` 对齐）。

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
- InputLeap 输入链关键符号已定位：发送入口为 `Server::onKeyDown` / `Server::onMouseMovePrimary`，远端屏幕抽象为 `ClientProxy1_6::keyDown/mouseMove`，线编码为 `ClientConnectionByStream::send_*_1_6`，客户端消息入口为 `ServerProxy::handle_data`，平台落点为 `Client/Screen/KeyState`。
- CodeGraph 全路径 trace 在虚函数调用与消息 parser 函数指针处中断；定点展开确认 `ClientProxy1_6` 与 `ServerProxy` 都以成员函数指针 `MessageParser` 保存当前解析阶段，因此握手后消息分派是运行时 hop，不能仅依赖静态 call edge 还原。
- `Server` 顶层对象除活动屏幕、客户端表和剪贴板缓存外，还直接持有 `m_expectedFileSize`、`m_receivedFileData`、拖放列表以及发送/落盘线程；`Client` 同样把 `m_stream`、`ServerProxy`、剪贴板状态和文件接收/发送线程放在一个生命周期内。新文件数据面不仅要换连接，还必须把状态、背压、取消和失败生命周期从控制面对象中拆开。
- 客户端平台落点已进一步确认：`PlatformScreen::fakeKeyDown/fakeKeyRepeat/fakeKeyUp/fakeAllKeysUp` 只做薄委托，真实键态映射与注入语义由 `KeyState` 及 macOS 子类承担；Swift 迁移应保持该“协议事件 → 屏幕抽象 → 键态机 → OS 注入”分层。
- `Server::onKeyDown` 的路由语义已取得函数体证据：默认情况只转发给 `m_active`；键盘广播启用或显式指定 screens 时，按配置的屏幕名称集合逐一转发，默认广播集合会归一为 `"*"`。
- `ServerProxy::keyDown` 的接收顺序不可简化：先 `flushCompressedMouse()` 保证鼠标/键盘事件序，再从 `kMsgDKeyDown + 4` 读取 `id/mask/button` 三个 `uint16_t`，做 `translateKey` 与 `translateModifierMask` 后才调用 `Client::keyDown`。Swift 协议测试必须覆盖字节宽度、翻译和先冲刷后按键的时序。
- 按键发送侧没有隐藏改写：`ClientProxy1_6::keyDown` 原样调用 `get_conn().send_key_down_1_6(key, mask, button)`，后者直接执行 `ProtocolUtil::writef(stream, kMsgDKeyDown, key, mask, button)`。协议常量与 `ProtocolUtil` 格式规则因此是 Swift wire compatibility 的唯一编码边界。
- `ProtocolUtil` 格式语言已确认：普通字符原样进入消息；`%1i/%2i/%4i` 分别编码 1/2/4-byte 整数，其中 2/4-byte 使用 network byte order；数组格式同理；`%s` 与 `%S` 承载字节串。`writef` 先用 `getLength` 计算 payload 长度，分配同尺寸 buffer，经 `writef_void` 填充后只调用一次 `IStream::write(buffer, size)`；这里不写外层帧长度，分帧必定位于 stream filter 装配链。
- `vreadf` 对 2/4-byte 整数按明确的大端移位组合；数组先读 4-byte 大端元素数，字符串先读 4-byte 大端字节数，并分别用 `PROTOCOL_MAX_LIST_LENGTH` / `PROTOCOL_MAX_STRING_LENGTH` 拒绝超限。底层 `read` 会循环到精确字节数，返回 0 即抛 end-of-stream；固定格式字节不匹配抛 `XIOReadMismatch`。
- 客户端 stream 装配顺序已确认：按安全选项由 socket factory 创建明文 socket 或 `ENCRYPTED_AUTHENTICATED` 的 `SecureSocket`，随后把 socket 移交给 `PacketStreamFilter`，最后才发起 connect。控制面完整层次因此是 `ProtocolUtil payload → PacketStreamFilter framing → TCP 或 TLS-over-TCP`。
- `PacketStreamFilter` 是 `StreamFilter/IStream` 子类，独立维护下一 packet 的 `m_size`、输入 `StreamBuffer`、input-shutdown 状态和互斥锁。`write` 先单独写 4-byte 大端 payload 长度，再写 payload；`readPacketSize` 缓存够 4 bytes 后按同样大端规则解析，超过 `PROTOCOL_MAX_MESSAGE_LENGTH` 会投递 `STREAM_INPUT_FORMAT_ERROR` 并拒绝该包。
- 协议 1.6 的连接侧发送矩阵集中在 `ClientConnectionByStream`，enter/leave/key/mouse/wheel/options/keep-alive/clipboard/drag/file 全部写到同一 `stream_`；文件块格式为 `kMsgDFileTransfer(mark, data)`，拖放元数据为 `kMsgDDragInfo(fileCount, data)`。
- 客户端握手解析器只在收到 `kMsgDSetOptions`、应用 options 后切换成普通 `parseMessage` 并触发 `handshakeComplete`；握手期的 keep-alive 仍会立即回显并重置 alarm。Swift 状态机不能把 TCP/TLS 建连等同于协议握手完成。
- CodeGraph 针对 `ProtocolUtilTests` / `PacketStreamFilterTests` 的 context 与 explore 没有返回协议专用测试符号，只返回实现类；需用文件名与测试字面量确认是上游确实缺少 wire golden coverage，还是宏生成的测试未进入符号索引。
- `src/test` 文件名及字面量搜索确认没有 `ProtocolUtil` / `PacketStreamFilter` 专用测试；本项目需要用固定 InputLeap reference 的实现生成 wire fixtures，而不是依赖现有 suite 间接覆盖。
- 协议上限常量为 message 4 MiB、list 1 MiB、string 1 MiB；默认 keep-alive 为 3 秒，漏过 3 次判死。
- 完整 1.6 消息格式表已写入 `docs/control-protocol.md`；例如 `DKDN` 是 ASCII `DKDN` 加三个大端 16-bit 字段，外层再加 4-byte 大端 payload 长度。
- 原版 Debug build 已生成按模块拆分的静态库，包括 `libsynlib.a`、`libio.a`、`libserver.a`、`libbase.a` 等，能够在不改 reference 的情况下链接独立 wire oracle。
- 上游 `MockStream` 依赖 gMock，oracle 不需要这层测试框架；最小实现是一个只捕获 `IStream::write` bytes、其余接口做无副作用实现的本地 `CaptureStream`，直接调用原版 `ProtocolUtil` / `PacketStreamFilter`。
- `PacketStreamFilter` 不能用空 event queue 构造：其 `StreamFilter` 基类构造器会立即移除底层 stream handlers 并注册 `EventType::UNKNOWN` 转发器。oracle 必须使用原版有效 event queue，确保执行的确为原版 filter 而不是本地重写 framing。
- `CaptureStream` 必须实现 `IStream` 的 close/read/write/flush/shutdown/get_event_target/isReady/getSize 全接口；它可持有自己的 `EventTarget` 并只在 `write` 累积 bytes。
- `TestEventQueue` 继承真实 `EventQueue`，其构造函数会通过全局 `ARCH` 注册 interrupt/terminate handlers，不能直接默认构造。上游 unit-test `Main.cpp` 的最小真实顺序是 `Arch arch; arch.init(); Log log;`；oracle 采用相同顺序后直接构造 `EventQueue`，无需 `MinimalApp`、`App` 或测试 queue。
- `tools/wire-oracle` 已直接链接固定 reference 并通过原版 `ProtocolUtil → PacketStreamFilter` 生成 `DKDN(0x0041,0x0003,0x001e)`；真实完整帧为 `00 00 00 0a 44 4b 44 4e 00 41 00 03 00 1e`，与源码推导逐字节一致。
- oracle 已扩展为 31 个完整 packet，并将实际输出固定到 `fixtures/control-wire.txt`：覆盖当前 1.6 greeting、控制/生命周期、键鼠、clipboard/info/options、原版 file/drag、全部 error code，以及 empty string/list 边界；旧 1.0 专用格式明确排除。
- `PacketStreamFilter` 以 4096-byte 读循环缓存底层输入，只有非零声明长度且整包到齐才 ready；半 header/半 payload 都不上送，消费完当前包会从缓存继续解析下一 header，重复 input-ready 会被抑制。
- 过 4 MiB header 已消费后发布 format-error；零长度因与 no-current-packet 共用 `m_size=0` 而永不 ready。input-shutdown 对已有 `m_size` 延迟到包排空，但残缺 payload 因不可读会卡住；主动 shutdown/close 则直接清 size 和 buffer。
- filter 写路径把 4-byte length 和 payload 分成两次底层 write，零长度也保留 header 与 0-byte write 调用；Swift wire 输出和错误传播测试需覆盖这个边界。
- receive oracle 已用原版 `PacketStreamFilter` 实测半 header/半 payload、分段读、多包、zero-length、shutdown 延迟和 4 MiB+1 超限，CTest 与 fixture diff 均通过。原版 `EventQueue::loop` 必须跑在 `inputleap::Thread`，普通 `std::thread` 会触发 Arch 未注册线程断言。
- 根 CodeGraph 从空仓状态增量同步时未自动纳入首个 C++ 文件；一次 `codegraph index --force` 后索引恢复为 1 file/29 nodes/44 edges。后续源码提交继续先 `sync`，若文件数不随新增源码变化则立即强制重建而不接受假阳性的 “up to date”。
- `Client::connect → Client::handshakeComplete` 的 CodeGraph trace 没有静态直达路径，断点位于 stream/event queue 回调；控制连接状态机必须按 transport callbacks 与 parser 状态转换还原，不能改写成同步 connect 后立即 ready。
- `Client::connect` 在已有 stream 时幂等返回；suspended 时仅设置 `m_connectOnResume`。每次实际尝试重新 resolve hostname，安全模式选择 `ENCRYPTED_AUTHENTICATED`，然后按 socket → `PacketStreamFilter` 装配，先 `setupConnecting/setupTimer` 再调用底层 connect。
- transport connected callback 只清理 connecting handlers、调用 `setupConnection` 进入 wait-for-hello，并把每个 clipboard 的 own/sent/time 清零；同步异常与异步 connection-failed 都会清 timer/handlers/stream 后发失败事件。
- `setupConnection` 注册 socket-disconnected、stream input-ready/output-error、input/output-shutdown 与 stop-retry 六类 handler；首次 input-ready 绑定 `handle_hello`。
- `handle_hello` 只拒绝低于本机 1.6 的 server version，高版本被接受但 client 仍回自己的 1.6/name；随后 `setupScreen` 并清 connect timer。若 stream 仍 ready，会人工追加 input-ready event 处理缓存消息；格式失败和低版本都会先发失败事件再清 timer/connection。
- server accepted socket 先进入带 timeout 的 `ClientProxyUnknown`；hello-back 受独立最大长度限制，解析 major/minor/name 并拒绝 major <= 0 或 minor < 0。解析后先移除 unknown stream handlers，再把 stream 移交 `ClientConnectionByStream` 并创建版本 proxy。
- unknown proxy 不在 hello-back 解析完成时立即成功；它等待正式 proxy 的 ready callback 才置 ready、删 timer并发 success。失败路径删除半成品 proxy、移除 handlers/timer 后发 failure。
- server 只支持恰好 protocol 1.6；incompatible 应回 `EICV(1,6)`，bad hello 回 `EBAD`，其他 `XBase` 只记录。成功 proxy 进入 listener waiting queue并在队列期监听 disconnect，失败关闭仍存在的 stream。
- 上游 `ClientProxyUnknown::handle_data` 在确认版本受支持前已 move `stream_`；unsupported 合法版本随后在 catch 中用 null `stream_` 写 `EICV`，而 `ProtocolUtil::writef` 明确 assert 非空。源码已确认 crash 路径，仍需隔离子进程黑盒记录实际退出；Swift 实现 EICV+close，不复制崩溃。
- exact 1.6 proxy 构造立即发 `QINF`；握手只收 CNOP/DINF。DINF 要求正 w/h，越界 cursor 回中心，随后发 CIAK、ready、heartbeat；unknown 直到 ready 才发布 success。
- 当前 `ClientApp` 重连不是指数退避：`RETRY_TIME=1.0` 秒，旧 1/3/5 秒逻辑已注释。connection-failed 仅在 app restartable 且 `FailInfo.retry` 时重试；disconnected 只检查 restartable；两者在 suspended 时都不排 timer，不可重启则发 QUIT。
- `scheduleClientRestart` 建一次性 timer；timer handler 先移除 handler、删除 timer，再 `startClient`。Swift 需避免 repeating timer 或重叠重连任务。
- client `ServerProxy::setKeepAliveRate` 使用 `rate * kKeepAlivesUntilDeath`，其中 missed count 为 3，并立即 reset alarm；默认 3 秒 rate 对应 9 秒死亡窗口。alarm 到期以 `server is not responding` 原因断开。
- keep-alive reset 明确删除旧 handler/timer，窗口 > 0 才新建 one-shot。`ServerProxy::handle_data` 会在一次 input-ready 中循环消费 4-byte codes，结束才 flush compressed mouse；短 code、unknown 与 `XBadClient` 分别按固定错误路径断开，`XBadClient` 还会先回 `EBAD`。
- server `ClientProxy1_6::keepAlive` 只通过 connection 发送无 payload `CALV`，不在发送函数里修改 timer/state；heartbeat rate/alarm 的变更位于独立 timer 方法。
- server `setHeartbeatRate` 仅赋 `m_keepAliveRate/m_heartbeatAlarm`，不自动重建 timer；`handle_flatline` 记录 client name 后直接 proxy disconnect。
- client mouse compression：absolute 连续事件保留最后坐标并取消/清零 relative 累积；relative 连续事件累加 delta；flush 先 absolute 后 relative。key/button/wheel 解析前及 input-ready 批次末尾 flush，`ignoreMouse` 时 move 丢弃且不进入压缩。
- mouse down/up 从 signed 1-byte 解码；absolute/relative/wheel 从 signed 16-bit pairs 解码，直接转发到 client screen（除上述压缩/忽略规则）。
- primary edge move 仅在 active==primary 时有效；server 维护两次 delta、按 jump-zone clamp，并在角落按水平后垂直尝试 `mapToNeighbor/isSwitchOkay`，首个成功者切屏。
- 原版 drag-drop 在 `onMouseMovePrimary` 热路径可启动 drag-info thread 并暂缓切屏，证明旧文件逻辑会影响键鼠流转；新文件剪贴板必须完全绕开此分支。
- secondary 锁屏 relative 模式直接转发 dx/dy且不维护绝对坐标；普通模式累积坐标、按 x 方向优先于 y 方向判边，未切屏则 clamp 并发 absolute move。
- `switchScreen` 先 stop wait/保存位置/清 delta，跨屏依次 leave → primary clipboard refresh → active 赋值 → seq++ → enter(toggle mask) → 有上限的 clipboard 同步 → switched event；同屏只 mouseMove。
- secondary 跨屏会中断原版 `m_sendFileThread`，是又一处文件/键鼠耦合；新 QUIC 文件任务明确不接受该取消源。
- `ClipboardChunk` 提供 start/data/end 与静态 `assemble`；wire 字段是 clipboard id、32-bit sequence、mark 和 bytes，类内 `CLIPBOARD_CHUNK_META_SIZE=7`。它用静态 `s_expectedSize` 跟踪当前装配期望总量，意味着原版装配状态不是 per-connection 成员。
- clipboard start chunk 的 data 是十进制 expected-size 字符串并清缓存；data 只 append；end 才校验 id 范围与累计尺寸。read/未知 mark/非法 id/size mismatch 返回 error，但原版不校验同一序列各块的 id/sequence 一致性。
- `Clipboard::marshall` 本身只是委托 `IClipboard::marshall`；实际多格式 wire layout 位于 `IClipboard`。
- clipboard payload 是大端 `formatCount:u32`，随后按 enum 升序重复 `format:u32 + byteCount:u32 + bytes`。marshall 用 `open(0)`，失败返回空串；unmarshall 用传入 time、先 clear，已知格式 add，未知格式按 size 跳过。
- 原版 `IClipboard::unmarshall` 没有剩余 buffer bounds check；Swift 对 malformed payload 做安全拒绝，但保留所有良构输入和 unknown-format skip 行为。
- server/client 两个 clipboard receiver 都用函数级 static `dataCached`，不是 per-proxy；assemble error 不向 parser 传播。Swift 改为 per-control-connection decoder state，但保持良构单连接语义。
- server→client finish：unmarshall(time=0) 到临时 clipboard 后 `Client::setClipboard`；client→server finish：写 proxy clipboard/sequence 并发布 `CLIPBOARD_CHANGED`。后者无论 assemble 结果均返回 true。
- `StreamChunker::sendClipboard` 的 `g_chunkSize` 是 32 KiB；它发 start(size)，再对每块先投递 `FILE_KEEPALIVE`、后投递 data，末尾投递 end；通过 event queue 串行写连接。size=0 仍会发一个空 data chunk。
- server→client `ClientProxy1_6::setClipboard` 只处理 dirty slot：先清 dirty、复制并 marshall，再用 sequence=0 分块发送；clean slot 完全静默。client→server `ServerProxy::onClipboardChanged` 每次回调都 marshall，并沿用当前 `m_seqNum`，不做 dirty 去重。
- `Server::onClipboardChanged` 的接受顺序是 old-sequence reject → owner assert → getClipboard → maximum-size reject → bytes unchanged reject；成功后保存 bytes、把除 sender 外所有 client 标脏，并仅触发 active screen `setClipboard`。`Client::grabClipboard` 则先让 platform screen grab，再清 own/sent 两个位。
- client 本机 clipboard-grabbed 事件在 enable/size gate 后先发 `CCLP`，再设 own=true/sent=false/time=0；非 active 立即上传，active 延迟到 leave。server 接受 grab 时 primary 不受 stale-sequence 限制，其他 client 会被限制；接受后更新 owner/sequence、清空未知内容、将 grabber 标 clean，并让所有其他 screen grab/放弃 ownership。
- CrossPaste 是 Kotlin/Compose 多模块工程；README 声明文本、颜色、URL、HTML、图片、文件、端到端加密、仅局域网和本地存储。
- CrossPaste 的 E2E `DiscoveryDriver` 使用 mDNS 服务类型 `_crosspasteService._tcp.local.`；这说明其现有发现/服务语义面向 TCP，不能直接作为本项目非 TCP 文件数据面。
- CrossPaste macOS 边界通过 `MacosApi.writeFilesToPasteboard(count, resolver)` 暴露文件延迟解析回调，值得作为 Swift/AppKit 文件剪贴板语义参考。
- CrossPaste 的 macOS 原生测试证明 `writeFilesToPasteboard` 使用延迟数据提供：写入时 `NSPasteboardItemDataProvider` 不被调用，目标应用读取 `javaFileListFlavor` 时才调用；同时写入 CrossPaste marker 以识别远端回写并避免循环。
- CrossPaste 文件 push 协议是 prepare → 按 chunk 上传 → complete；complete 返回 `missingChunks`，发送端只补传缺块且有最大轮次，chunk count 不一致被视为协议错误。
- CrossPaste 服务端对文件块校验来源 app id、目标 app id、已配对 handler、session token 与 chunk index；重复块会丢弃 body 后幂等成功，正常块从 Ktor `receiveChannel()` 流式写入。
- CrossPaste `FilesIndex` 能把单个大文件跨块切分，也能把多个小文件装入同一块；发送端构建磁盘索引，接收端另建目录/空文件槽，职责分开。
- CrossPaste 具体网络 API 使用 Ktor HTTP `POST /sync/file/push`、`/sync/paste/push/complete` 等端点，仍不符合非 TCP 约束；其 prepare/chunk/complete 状态机可映射到 QUIC stream 消息。
- CrossPaste 加密由客户端/服务端 pipeline plugin 对 ByteArray 内容透明处理；新实现应优先使用 QUIC TLS 1.3，再根据威胁模型决定是否额外做应用层端到端加密，避免无依据双重加密。
- Yank README 和架构图明确使用 `TCP` 端口 `9876`，因此其传输层不符合新增功能约束。
- Yank 可借鉴的已证实产品语义包括：10 MB 以上只先发送元数据、粘贴时按需下载；传输状态包含 pending/in-progress/paused/completed/failed/cancelled；PIN 配对和 AES-256-GCM。
- Yank 默认文件块为 1 MiB，块记录 offset/checksum/is-last；接收端在目标同目录写隐藏临时文件并在完成后原子移动，支持从 offset 继续。
- Yank 使用 MD5 做分块和全文件 checksum；本项目只借鉴流程，不采用 MD5 作为安全完整性算法。QUIC 自带 AEAD，若还需端到端内容摘要，应使用本机 CryptoKit 的 SHA-256。
- 本机环境：macOS 26.5、Apple Silicon；Xcode 16.3；Swift 6.1；当前 Xcode SDK 为 macOS 15.4。
- 本地 Network.framework Swift interface 证明 `NWProtocolQUIC` 自 macOS 12.0 可用；提供 ALPN、TLS security options、idle timeout、UDP payload、连接/stream 流量窗口、双向/单向 stream 限额和 keep-alive。macOS 13.0 额外提供 QUIC datagram，但可靠文件传输不需要 datagram。
- 三仓许可：InputLeap 为 GPLv2 并带 OpenSSL 链接例外；CrossPaste 为 AGPLv3；Yank 为 MIT。
- InputLeap CMake 默认 `INPUTLEAP_BUILD_GUI=ON`、`INPUTLEAP_BUILD_TESTS=ON`，要求 CMake 3.21+、Qt 6.2+（GUI）与 OpenSSL 1.1.1+；macOS 链接 ScreenSaver、IOKit、ApplicationServices、Foundation、Carbon。
- InputLeap macOS integration tests 包含 `OSXClipboardTests`、`OSXKeyStateTests`、`OSXScreenTests`；unit tests 也收集 `platform/OSX*.cpp`，可作为移植 oracle。
- 当前本机没有 `cmake`/`ninja`，InputLeap 的 `ext/gtest` 与 `ext/gulrak-filesystem` 子模块未初始化，原版构建基线因此尚未开始。
- 已按 InputLeap CMake 需求安装 Homebrew CMake 4.4.0 与 Qt 6.11.1；沿用已有 OpenSSL 3.6.3。没有安装非必要的 Ninja。
- 已按 `.gitmodules` 锁定版本初始化 `ext/gtest@15460959` 和 `ext/gulrak-filesystem@614bbe87`；父 reference 的受控文件未变。
- InputLeap 标准 Debug configure 成功，识别版本 `3.0.3-git-2025-11-28-34a34fb2`、Qt 6 与静态 OpenSSL 3.6.3。
- 第一轮完整 build 在 71% 链接 GUI/GUI tests 时失败：`ld: library 'c++' not found`。根因是上游 CMake 拼出空值 `--sysroot ${CMAKE_OSX_SYSROOT}`，实际 link line 为 `/usr/bin/c++ --sysroot -Wformat ...`；SDK 内 `usr/lib/libc++.tbd` 存在。
- 下一轮只需显式传 `CMAKE_OSX_SYSROOT=$(xcrun --show-sdk-path)` 重新 configure；不需要修改 InputLeap 源码。
- 第一轮 build 未改变 reference 受控文件；生成的翻译 `.qm` 为上游已忽略产物。
- 显式传入 Xcode SDK 后，InputLeap 的 GUI、`input-leapc`、`input-leaps`、unit/integration/gui test 二进制全部成功编译链接；`unittests` target 达到 100%。
- 完整 `all` target 最终只在 `InputLeap_MacOS` 打包步骤失败：`macdeployqt` 无法解析 Homebrew Qt 6.11 的 QtPdf/QtSvg/QtVirtualKeyboard 与若干 webp/brotli rpath。核心二进制与测试不依赖这个 bundle 成功状态。
- 当前 Homebrew OpenSSL 3.6 静态库按 macOS 26 构建，而 Xcode 16.3 SDK 标称 15.4，链接产生大量“newer macOS version”警告；本机运行成功，但不能据此声称低版本部署兼容。
- 初次 CTest：`guiunittests` 通过；`integrationtests` 失败 5 项，分别为 `OSXClipboardTests` 两项 add/get 和 `OSXKeyStateTests` 三项 fake-and-poll；`unittests` 也失败，具体用例待单独 brief 运行定位。
- macOS HID fake-and-poll 测试在当前执行环境未观察到注入按键；这可能涉及 IOHIDPostEvent 已弃用、辅助功能/Input Monitoring 授权或当前 macOS 行为，必须通过原版 GUI 权限状态和真机事件验证后才能定性。
- 单独运行 unit brief：128 项中 126 通过，只有 `SecureUtilsTest.FormatSslFingerprintHexWithSeparators` 和 `SecureUtilsTest.CreateFingerprintRandomArt` 失败。实际 fingerprint 仍为格式正确的 32-byte SHA-256 表示，但固定伪随机向量与期望不同，需按当前 OpenSSL 3.6 行为标注基线漂移。
- 直接调用 macOS TCC preflight：`CGPreflightListenEventAccess=false`、`CGPreflightPostEventAccess=false`，足以解释当前 3 个 `OSXKeyStateTests.fakeAndPoll_*` 失败；不能通过修改代码绕过权限门禁。
- 单独运行 `OSXClipboardTests.*`：13 项中 11 通过，仅 add-new 与 add-replace 的值比较失败，真实格式差异待读取日志。
- 两个 clipboard 失败的实际值均为空串；运行日志先报告 `PasteboardSynchronize ... error 2`，写入 12 bytes 后读取报告 `Unable to find converter for data`。
- `OSXClipboard` 使用旧 Carbon Pasteboard Services；converter 依次覆盖 HTML、BMP、`public.utf16-plain-text` 和 locale text。当前 macOS 上旧 API 写后读失败，Swift 实现应以相同格式/编码/换行语义为契约，使用当前 `NSPasteboard`/UTType 原生 API，而不是照搬已退化的 Carbon 调用。
- 原版 macOS 底层还使用在新 SDK 中已弃用的 `IOHIDPostEvent`、`IOMasterPort`、`NSDragPboard`、`NSFilenamesPboardType` 与 promised-files API；“底层一致”需要逐项选择行为等价的现代 API并以差分测试证明，字面 API 一致在当前系统不可行。
- `OSXKeyState::fakeKey` 把 `KeyButton` 映射为 virtual key；group keystroke 走输入源切换。`postHIDVirtualKey` 对左右 Shift/Command/Option/Control 与 Caps Lock 维护 NX mask 和本地 pressed 状态，用 `NX_FLAGSCHANGED` 注入 modifier；普通键用 `NX_KEYDOWN/NX_KEYUP`、repeat=false、ASCII char=0。两路都调用并断言 `IOHIDPostEvent` 成功。
- primary macOS capture 使用 HID/head-insert/default/all-events Quartz tap；timeout 会自动 re-enable。flags-changed 先更新 modifiers 并处理 modifiers-only hotkey；普通 hotkey 截断一般路径；普通键解析 down/up/repeat、丢弃 button=0 与未按下 dead-key release，并按映射出的 KeyID 顺序发送 count=1 事件。
- AltGr 在 wire mask 中被移除，且有 AltGr 时一并移除 Super；本机 state mask 也移除 AltGr。离开 primary 后 tap 返回 null 截获键/button/wheel，mouse move/drag 为 cursor-centering 例外仍返回原 event。
- `KeyState::sendKeyEvent` 对 half-duplex 非重复键合成 down+up、忽略其 repeat；普通键发布 repeat/down/up。`InputFilter` clone data、改 target、加 immediate flag并执行 first-match rule，未命中才传给 `Server`；server handler 解包后进入已固化的 active/broadcast wire 路由。
- client `ServerProxy::parseMessage` 成功处理每条普通 server message 后都发 `CNOP` 规避 delayed ACK；`CALV` 是 echo/reset 后再发 `CNOP`。`CBYE`、`EBAD` 与 unknown 不走该尾随回复。
- client key down/repeat/up 均先 flush compressed mouse，再 decode u16、翻译 id/mask 并透传 button/count。`Client` 薄委托到 `Screen`；down 对 Ctrl+Alt+Delete 优先 fakeCtrlAltDel，repeat 断言 secondary，up 刻意忽略 id/mask 只按 physical button 释放 shadow state。
- modifier translation 对 key id 与 mask 共用配置表，保持左右 side，AltGr 固定 right，并保留 mask 中非六类 modifier bits。`KeyState` 维护 server→local button、普通/合成计数和 client data：重复 down 转 count=1 repeat；无 down 的 repeat/up 忽略；dead-key repeat 可迁移 local button；up 按保存映射释放并清非 lock modifier。
- macOS `mapKeyFromEvent` 的 key-up 不改 dead-key；special key 清 dead-key；普通键用当前 TIS Unicode layout + `UCKeyTranslate`（最多 2 chars）。Command/Control 与实际无条件移除的 Option 不参与 glyph，结果再判 AltGr；标准 autorepeat 因分支顺序仍用 Down action。group 缺失回退 0，layout 变化重建 key map/state，原版 property/group bounds 缺少安全检查。
- TIS key map 按 group→special keys→Unicode layout 的每个 button/table 枚举，去重 KeyID，标记 dead/client 与 lock half-duplex，再通过 modifier-combination 差异求 sensitive/required masks；Command/Control 排除。hotkey 反向映射保留原版 Alt→Command、Super→Option 对换。
- macOS mouse capture 屏内发 absolute，离屏 warp center 后发 relative；warp 伪事件过滤和函数级 static fractional accumulator 是原版边界。button 2/3 对换，wheel capture 使用用户 scaling，注入 line-scroll 采用 y/-x 与 `3/120` 换算。
- mouse 注入会夹紧到最后有效 display，按 pressed button 选 moved/dragged，写 clickState、modifier、integer/double deltas后发 HID event。double-click 由系统 interval+约 1 px 距离累加；relative 通过 current+delta 的 absolute event 模拟。`fakeInputBegin/End` 是 no-op，左键 release 仍耦合旧文件线程。
- macOS clipboard converters 顺序为 HTML/BMP/UTF16/locale text；UTI 是 `public.html`、`com.microsoft.bmp`、`public.utf16-plain-text`、`public.plain-text`。HTML/plain 在 UTF-8 与 system encoding 间转换，UTF16 用原版 Unicode helper；BMP 协议为无 14-byte file header 的 DIB，pasteboard 补/去 `BM` header，原版 offset 缺 bounds check。
- `OSXClipboard` open 只存 time、close no-op；clear 看 OSStatus，synchronize 只看 modified flag。add 把 text 同时写 UTF16/plain 到 item0；has/get 只看第1 item，get 按 converter 顺序取首个 flavor。所有 text/HTML 写前 LF→CR、读后 CR→LF，是逐 byte 替换而非 CRLF normalization。
- `OSXScreen` 每秒 poll pasteboard；一次 modified 按 clipboard→selection 顺序发布两个 grabbed 事件并携带当前 sequence，leave 还强制检查。macOS setClipboard(non-null) copy，null no-op；get 忽略逻辑 id，两个协议 ID 共用一个系统 pasteboard。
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
| 文件服务拥有独立连接和独立生命周期状态 | 仅增加第二条 socket 不够；原版两端顶层对象还共同持有文件缓存与线程，必须避免文件阻塞、失败或取消改变控制面状态。 |
| 控制面先建立协议黄金向量再迁移 | 已确认接收端存在鼠标压缩冲刷与键位翻译等隐藏顺序语义，只有连接成功测试无法证明兼容。 |
| 协议连接状态区分 transport connected 与 handshake complete | 原版以收到并应用 `DSetOptions` 为状态切换点，期间仍处理 keep-alive 与错误消息。 |
| macOS 键盘迁移必须保留 TIS/Carbon 映射和 HID 注入语义 | 只换成高层 AppKit 事件会破坏布局、修饰键和底层行为一致性。 |
| 文件剪贴板采用原生 lazy provider 语义 | CrossPaste 测试证明写入阶段不解析文件、真正粘贴读取时才提供数据，可避免复制大文件时阻塞。 |
| QUIC 文件协议复用 prepare/chunk/complete 状态机 | 它覆盖容量协商、幂等块、缺块补传和有界失败，不需要移植 Ktor/HTTP。 |
| QUIC 首选 Apple Network.framework | 本机 SDK 已原生提供所需可靠 stream/TLS/流量窗口，避免第三方 QUIC 依赖。 |
| CrossPaste 仅作洁净室行为参考，不复制其实现 | AGPLv3 与 InputLeap GPLv2 许可不同；直接混入代码会扩大许可义务与溯源风险。 |
| 原版已失效/弃用 macOS API 采用现代行为等价项 | 旧 Carbon pasteboard 已在本机真实失败；保留它会违反“基础功能一致”，所以以格式、时序和可观察行为为验收。 |

## 2026-07-21 `bugunfix.md` 当前实现核验

- BUG-01 已证实：`QUICFileTransferReceiver.processIncomingTransfer` 完成阶段用 `Data(contentsOf:)` 全量读取临时文件后再 SHA-256，峰值内存随文件大小线性增长。
- BUG-02 已证实：QUIC sender 和 listener 均关闭 peer authentication，verify block 无条件成功；应用消息也没有配对身份字段。
- BUG-03 已证实：`ClientSession` 只有 `CALV` 回包，没有 keep-alive rate、flatline timer 或超时断开/重连状态。
- BUG-04 已证实：`ServerSession.handleNewConnection` 直接覆盖单个 `activeConnection`，未取消旧连接；后续 send/receive 又按共享 active connection 解析。
- BUG-05 的文字现象不准确但边界缺陷成立：本机 Swift 对奇数 UTF-16BE `00 41 00` 返回 `"A"`，即静默丢弃尾字节而非 `nil`；应显式拒绝奇数字节，不应截断。
- BUG-06 已证实但修复重点应先对齐原版启动门禁：输入注入层不检查权限；唯一 `AXIsProcessTrusted()` 调用只在 CLI `--check-permission` 路径，App UI 未消费。原版 GUI 启动时会检查并提示，未证明原版持续轮询运行时撤权。
- BUG-07 不建议按清单修：AppModel 初始化确在 main actor 同步调用，但 `NI_NUMERICHOST` 不做 DNS，本机测试函数体约 1 ms；原版 `MainWindow` 也只在构造时同步调用一次 `QNetworkInterface::allAddresses()`。动态刷新属于额外增强，不是当前 parity bug。
- BUG-08 已证实：协议层已解析 `DSOP` 的全部 UInt32 值，但 `ClientSession` 模式匹配丢弃 options，只切换 `.ready`。
- BUG-03 与 BUG-08 是同一兼容链：原版 `DSOP` 以 id/value 对传入，`kOptionHeartbeat` 值决定 `rate * 3` 的死亡窗口；当前忽略 options 后也无法建立该计时器。
- 现有 11 项 Swift tests 全通过，但没有覆盖大文件流式哈希、QUIC 身份、flatline、第二客户端、奇数 UTF-16、GUI 权限门禁或非空 DSOP。
- 清单遗漏的高风险项：主控制通道的 Client/Server 固定使用明文 `.tcp`，AppModel 未把 `enableTLS` 传入 session，但 UI 会仅依据该设置显示锁图标，形成安全状态误报。
- 清单遗漏的 QUIC 边界：sender 同样用 `Data(contentsOf:)` 全量载入文件；消息长度未设上限；receiver 不约束 manifest size/chunk offset，异常断线时临时文件也不会清理。当前 QUIC sender/receiver 尚未被 App/CLI 实例化，因此这些是启用前发布阻断，不是当前可达崩溃路径。
- Apple Network.framework 的 QUIC 安全模式只支持 TLS-PKI，不支持 TLS-PSK；PSK 仅适用于 TLS over TCP/UDP 等路径。因此 BUG-02 不能只把配对 PIN 填进 `sec_protocol_options_add_pre_shared_key`，必须使用数字身份和证书校验（来源：[Apple Developer Forums](https://developer.apple.com/forums/tags/multipeerconnectivity)）。
- BUG-02 已按不可绕过的双向认证边界修复：sender/receiver API 均要求本机 `SecIdentity` 和 32-byte 对端证书 SHA-256 指纹，双方都启用 peer authentication，并只接受叶证书指纹常量时间匹配的连接。QUIC 尚无 App/CLI 调用方，因此不存在需迁移的旧无认证调用路径。
- EXTRA-02 的根因是 UI 把可持久化的 `enableTLS` 偏好误当作实时连接事实，而两种 session 均固定构造 `.tcp`。实际修复复用原版 `InputLeap.pem` 和 `FingerprintDatabase` 的 `v2:sha256:<hex>` 文件，通过 Network.framework 建立 TLS-over-TCP；客户端始终固定 server 指纹，服务端仅在 “Require client certificate” 开启时固定 client 指纹。身份存放在进程级临时钥匙串，避免把原版私钥写进默认钥匙串。
- 原版当前运行命令包含 `--disable-crypto --disable-client-cert-checking`，因此未重启或改动正在使用的原版网络状态；真实互操作本轮只做 Swift TLS loopback，原版 TLS 进程级互操作留给用户主动开启原版 SSL 后验证。
- 原版遇到未知证书时由 GUI 解析 fingerprint log、提示用户并写入对应 trust database 后重连。Swift 版在 Network.framework verify block 中同步转交主线程显示指纹确认；接受后写入相同 `v2:sha256:<hex>` 格式并继续本次握手，拒绝则 verify 失败，不需要先借助原版建立信任。

## 待补证据

- 用户新增 BUG-09 至 BUG-13 尚处于核验阶段；当前只确认清单文字已加入 `bugunfix.md`，尚未把建议直接视为实现事实。
- 本轮首先需要确认 packet format error 后连接是否终止、鼠标修饰键状态来源、完整 KeyID 表、Network.framework QUIC 断线回调语义，以及 Server 网格是否存在真实输入捕获入口。
- CodeGraph 初步确认：`MacOSInputInjector` 的鼠标 move/down/up 只构造并投递 `CGEvent`，当前类只保存鼠标位置，没有显式保存或设置修饰键 flags；BUG-10 需要继续追踪键盘消息是否能提供可靠的当前 mask。
- CodeGraph 初步确认：`ServerSession` 当前入口只建立 listener、管理 client 连接与 packet filter；是否存在独立捕获组件或 AppModel 侧联动仍需展开源码，不能仅凭该入口判定 BUG-13 的修复边界。
- CodeGraph 初步确认：QUIC receiver 的 `processIncomingTransfer` 是核心接收入口，但摘要不足以证明异常断线会永久悬挂；需查看其 receive continuation、state handler 和 `defer` 清理的完整实现。
- BUG-09 成立，但清单建议只 reset/丢头部不足以对齐原版。原版 `PacketStreamFilter` 发出 `STREAM_INPUT_FORMAT_ERROR` 后，client proxy 立即关闭连接；Swift 的 Client/Server 只记录错误并继续 receive，因此应把任何协议解析错误作为连接级致命错误并取消对应连接。
- BUG-10 成立。原版 `OSXKeyState` 保存 Shift/Control/Alt/Super/Caps 状态，`OSXScreen` 对鼠标移动、点击和滚轮事件统一调用 `CGEventSetFlags`；Swift injector 只在键盘事件上设置 flags，且未保存当前修饰状态。
- BUG-11 成立。当前静态键表确实缺少 `0xEFBE...0xEFC9` 的 F1-F12，也缺少 ANSI 标点键；原版 macOS key state 明确提供 F1-F12 映射，普通标点由系统键盘资源映射。
- BUG-12 的“断网回调永不返回”描述不准确：`NWConnection.receive` 的 error/nil data 会让 continuation 抛错，且临时文件已有 `defer` 删除。但本机 SDK 实测 `NWProtocolQUIC.Options.idleTimeout` 默认值为 `4294967295` ms（约 49.7 天），黑洞连接会实际长期占用任务；同时 receiver task 结束后未主动 cancel connection。需要设置有限 idle timeout 并在 task 退出时关闭连接。
- BUG-13 成立且范围大于局部绑定：`ServerConfiguration` 只持久化并导出文本，`AppModel.start()` 构造 `ServerSession` 时完全未传布局；源码树也没有服务端 macOS 输入捕获组件。原版完整路径包含本机事件捕获、邻居映射、活动屏幕状态、边缘坐标变换、当前 client 的 `leave`/目标 client 的 `enter`，因此必须作为纵向功能切片实现，不能用硬编码 client 广播冒充修复。
- BUG-13 修复后的实际路径为：AppModel 当前配置 → `ServerScreenLayout` → `MacOSInputCapture` CGEventTap → `ServerSession.routeCapturedInput` → 按 client hello/info 记录的名称与尺寸选择目标 → `CINN`/输入消息/`COUT`。本机到远端、远端到本机及远端到远端都使用同一邻接与坐标映射逻辑；没有 connected neighbor 时保持并钳制在当前屏幕。

- 主源码目录类型、当前 Swift 完成度、构建入口与测试状态。
- 三个 reference 的 commit、license、核心架构、文件/剪贴板实现和协议细节。
- 原版 macOS 输入捕获/注入、剪贴板与网络的真实调用链。
- 本机 Xcode/Swift/macOS SDK/部署目标及 Network.framework QUIC 可用性。
- Swift 新实现最低部署目标初步不能低于 macOS 12（受 `NWProtocolQUIC` 限制）；是否提高到当前支持范围需结合用户对旧 macOS 的要求。
- InputLeap `send_drag_info_1_6` 与 `file_chunk_sending` 的精确线格式、分块上限、完成/失败语义和现有实现完整度。
- `PROTOCOL_MAX_MESSAGE_LENGTH` 的精确常量值，以及 packet filter 对半包、多包、shutdown 与 format-error 后续状态的行为。
- 补齐 leave/no-op/close/reset/info/ack 等无参数消息与最大/超限接收边界 fixtures。
- CrossPaste 的实际文件内容协议、连接复用/隔离、分块、校验与加密调用链。
- CrossPaste 的 chunk size、接收端落盘/清理和 push 与 pull 选择条件仍需补证据。
- Yank 的延迟文件请求消息与临时落盘细节，仅作为 UX/状态机对照。

## 问题与处理

| 问题 | 处理 |
|---|---|
| CodeGraph 初始未初始化 | 用户授权后已对主仓及三个 reference 完成初始化；后续提交后检查同步状态。 |
| 根目录不是 Git 仓库 | 后续分别记录各子项目状态，避免假设统一版本边界。 |
| 原版构建工具/子模块初始缺失 | 已安装 CMake/Qt 并初始化两个锁定子模块；下一步执行标准 Debug configure/build/test。 |
| 原版第一次链接找不到 libc++ | CMake 的 `CMAKE_OSX_SYSROOT` 为空但上游仍写出 `--sysroot`；下一次显式传本地 SDK path。 |
| 原版 bundle 打包失败 | `macdeployqt` 与当前 Homebrew Qt 6.11 rpath 不匹配；与已构建核心/测试分开跟踪，不改源码掩盖。 |
| 原版 CTest 非全绿 | GUI 全过；unit 126/128；clipboard 11/13；HID 失败确认当前 TCC listen/post 均未授权。 |

## 资源

- `/Users/mac/codexproj/InputleapUltimate/inputleapultimate`
- `/Users/mac/codexproj/InputleapUltimate/refrences/input-leap`
- `/Users/mac/codexproj/InputleapUltimate/refrences/crosspaste-desktop`
- `/Users/mac/codexproj/InputleapUltimate/refrences/yank`
