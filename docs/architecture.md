# 项目架构

> 快照：2026-12-10，版本 3.0.6。协议细节见 [protocol.md](protocol.md)；当前状态与缺口见 [status.md](status.md)；测试与验收见 [testing.md](testing.md)。

## 1. 组成

Windows 与 macOS 双端原生跨屏键鼠 + 剪贴板/文件共享：

- macOS：Swift 6 / SwiftUI / Network.framework。
- Windows：Rust 常驻 Agent + C++ iwmeiUI 按需 UI。
- 控制面 TCP 24800，协议版本 1.8，对低版本按 1.7 / ≤1.6 降级。
- 文件数据面 QUIC/UDP 24801，双向 mTLS + SHA-256 指纹 pinning。
- 推荐 macOS 作 Server、Windows 作 Client；角色可互换。

## 2. 仓库地图

```text
inputleapultimate/            # macOS SwiftPM 工程
├── Sources/InputLeapProtocol # 消息、帧、剪贴板/文件剪贴板编解码
├── Sources/InputLeapPlatform # 输入捕获/注入、键位、NSPasteboard、ZIP、网卡
├── Sources/InputLeapCore     # Client/Server 状态机、TLS、QUIC、屏幕布局
├── Sources/InputLeapApp      # SwiftUI 应用、AppModel、延迟粘贴协调器
├── Sources/inputleap-cli     # 无 GUI 调试 CLI
├── Tests/InputLeapTests      # XCTest
├── App/                      # Info.plist 与图标
└── build-app.sh              # 构建 + 固定身份签名 + 安装到 /Applications
crates/il-proto/              # Windows：Rust wire 协议 + 31 条 fixture 测试
crates/il-agent/              # Windows：常驻 Agent（控制/TLS/QUIC/剪贴板/输入/托盘/IPC）
ui/                           # Windows：C++ iwmeiUI 前端
clipboard-filehost/           # Windows：虚拟文件剪贴板宿主（COM IDataObject）
third_party/iwmeiUI/          # windows 分支子模块（嵌套 reference/core-ui）
accept-client/                # 独立 QUIC 接收端调试工具
build.ps1                     # Windows：Rust 测试 + CMake 构建 + 产物复制
CMakeLists.txt                # Windows：CMake 入口
toolchain/                    # Rust 工具链（gitignore）
reference/csharp/             # 旧 C# 本地参考（gitignore，不参与构建）
fixtures/control-wire.txt     # 31 条控制帧 fixture
tools/wire-oracle/            # fixture 生成/校验工具（不参与产品构建）
tools/ipc-*.ps1               # Windows IPC 调试脚本
docs/                         # 架构、协议、状态、测试
history/                      # 会话历史
.planning/<日期>-<主题>/      # 历史计划与归档
assets/                       # README 徽章与截图
```

## 3. 分层

```text
macOS: UI (SwiftUI) ──drives──> Core (会话状态机) ──uses──> Platform (系统 API)
Windows: UI (C++/iwmeiUI) ──named pipe IPC──> Agent (Rust，唯一所有者)
                                         └──uses──> Protocol (il-proto，无平台依赖)
```

| 边界 | macOS | Windows | 职责 |
|---|---|---|---|
| Protocol | `InputLeapProtocol` | `crates/il-proto` | 消息、帧过滤、剪贴板结构、上限 |
| Core | `InputLeapCore` | `crates/il-agent` | 控制连接、TLS、QUIC、屏幕路由、文件预取 |
| Platform | `InputLeapPlatform` | `crates/il-agent` | 输入、剪贴板、ZIP、证书、托盘 |
| UI | `InputLeapApp` | `ui/` (iwmeiUI) | 界面、设置、状态展示；不解析 wire |
| IPC | 进程内 | `\\.\pipe\InputLeapAgent` | 状态、设置读写、启停/重载 |

规则：Protocol 不依赖平台；Agent 可调用本平台实现；UI 不解析 wire，也不直接持有网络/剪贴板/输入。

## 4. 数据流

### 4.1 键鼠（macOS Server ↔ Windows Client）

```text
macOS CGEventTap ──> ServerSession 路由 ──> 目标 Client
  CINN / COUT / DMMV / DMRM / 按钮 / 滚轮 / DKDN / DKRP / DKUP
Windows Agent client ──> InputInjector ──> SendInput
Windows Agent server ──> low-level hook ──> ServerSession 路由 ──> client
```

- macOS 捕获：HID event tap；离屏时回屏心并隐藏光标，位移转相对量（带小数累加、伪位移过滤）；回本屏时恢复并 warp 到离开位置。
- Windows 捕获：`WH_KEYBOARD_LL` / `WH_MOUSE_LL` 独立线程；过滤注入事件；warp/mark 识别伪位移；修饰键 mask 由 Agent 自行维护。
- Windows 注入：使用不可变桌面边界/DPI 快照把协议坐标换算为虚拟桌面物理坐标；显示变化时重新发布 `Info`；修饰键按 mask 对账。
- 屏幕网格 3×5，边缘切屏按邻居方向映射入口坐标；多客户端时输入只发活动屏幕；旧版 Left/Right/Up/Down 字段会迁移到网格。

### 4.2 文本/图片剪贴板

```text
本机剪贴板变化 ──> 快照 ──> DCLP ──> 对端解码 ──> 写本机剪贴板
```

- macOS：250 ms 轮询 `NSPasteboard.changeCount`；优先级 图片 > 文件 URL（无图片时），始终附带文本；PNG 优先，其次 DIB，TIFF 转 PNG。
- Windows：`WM_CLIPBOARDUPDATE`；优先级 文件 > 图片 > 文本；文本回声抑制；远端写图片时抑制下一次文件通知。
- 接收：文件 offer > 图片 > 文本。
- 图片：macOS 写 `NSPasteboard`；Windows 收 PNG 时转 DIB 写 CF_DIB（同时保留 PNG）。

### 4.3 文件/文件夹延迟粘贴

```text
复制：只读元数据，发 offer（1.8 走 DCLP+ILFC；1.7 走 DFCB）
粘贴：系统取数据时，目标端逐 item 发 request
源端：收到 request 才读文件；目录此时才打 ZIP
QUIC：offer → accept → chunk(64 KiB) → complete(SHA-256)
目标端：临时文件 → 校验尺寸/offset/SHA → 原子改名 → 目录安全解压 → 交给系统粘贴
```

- 目录 ZIP 只允许一个与 offer 同名的顶层目录；拒绝绝对路径、`..`、符号链接/重解析点。
- 单文件与目录未压缩大小上限 256 MiB；发送限速 60 MiB/s。
- 取消/断线/替换剪贴板：未请求 offer 失效；已请求事务继续到完成/失败；临时产物必清理。

### 4.4 Windows Agent 与安全桌面

```text
InputLeapUI.exe (C++, 普通权限) ── pipe ──> il-agent.exe (用户 Session 2, Highest)
                                                ├─ 控制/TLS/QUIC/剪贴板/输入
                                                ├─ secure bridge (每 500ms 心跳)
                                                └─ supervisor
InputLeapSecure 服务 (SYSTEM) ── CreateProcessAsUser ──> il-agent --secure-worker
                                                                    │ Session 2 / WinSta0\Winlogon
                                                                    └─ SendInput
```

- 用户态 Agent 只负责正常桌面；安全桌面由服务以 SYSTEM 令牌、切到活动会话并在 `WinSta0\Winlogon` 桌面启动 worker。
- 远端输入在注入本地桌面的同时经命名管道发到 worker；worker 在 Winlogon 桌面用同一套协议/坐标换算执行 `SendInput`，因此 UAC 弹窗可被远端操作。
- 服务停止会终止 worker；Agent 侧心跳检测断管并自动重连；worker 用命名互斥量保证只有一个实例。
- 安装/卸载：`il-agent.exe --install-service` / `--uninstall-service`（需管理员）；服务二进制复制到 `%ProgramData%\InputLeap\service\il-agent.exe`，不锁构建产物。
- 日志：`%ProgramData%\InputLeap\secure.log`。
- Winlogon 指针状态不重建控制连接；桌面切换不触发 COUT/CINN。

## 5. TLS 与签名

- 身份：`InputLeap.pem`。macOS 在 `~/Library/Application Support/InputLeap/SSL/`；Windows 在 `%LOCALAPPDATA%\InputLeap\SSL\`。
- 指纹库：同目录 `Fingerprints/{Local,TrustedServers,TrustedClients}.txt`，行格式 `v2:sha256:<hex>`；固定时间比较。
- 未知对端：UI 展示 SHA-256，确认后写入信任库；拒绝即中止握手。
- macOS 把 PEM 导入进程级临时钥匙串，每次控制/QUIC 握手前解锁，退出即删。
- 控制面与 QUIC 共用身份与信任列表；QUIC 强制对端认证。
- macOS 用固定本机签名身份打包，减少重建后辅助功能授权失效；缺身份时构建脚本直接失败。

## 6. macOS 应用

| 组件 | 文件 | 说明 |
|---|---|---|
| 入口 | `InputLeapApp.swift` | WindowGroup + 日志窗口 + MenuBarExtra |
| 编排 | `AppModel.swift` | 角色/设置/服务器配置、启停、剪贴板轮询、文件任务、TLS 准备 |
| 引擎 | `ClientSession.swift` / `ServerSession.swift` | 握手、多客户端、屏幕路由、剪贴板/文件回调 |
| 延迟粘贴 | `LazyFilePasteCoordinator.swift` | item 级事务，首次 resolve 才发 request |
| UI | `MainWindowView` / `ServerConfigDialogView` / `SettingsDialogView` | 角色、3×5 网格、热键页签、设置 |
| 打包 | `build-app.sh` | 临时目录构建 → 组装 `.app` → 固定身份签名 → 安装到 `/Applications` → 清理仓库产物与旧注册 |

运行态：`stopped / starting / running`；启动前检查服务器地址与辅助功能权限，TLS 身份异步准备。

### 窗口与托盘

- 启动：`regular` 激活策略 + 主窗口可见；主窗口为单实例 `Window`。
- 关闭（左上角 X）或托盘“隐藏”：切换 `accessory` 并隐藏应用，Dock 图标消失，菜单栏图标保留，应用继续运行。
- 托盘“显示”：切换回 `regular`，激活并前置主窗口；Dock 图标与窗口恢复。
- 托盘图标使用 MingCute `mouse`（Apache-2.0，许可证随资源打包），以 template 方式适配深浅色菜单栏。

## 7. Windows 应用（Rust Agent + C++ iwmeiUI）

> 旧 C# 已移到本地 `reference/csharp/`（gitignore），不再参与构建。计划与决策见 `.planning/2026-12-09-windows-rust-rewrite/`。

- `il-agent`：单实例、隐藏窗口/托盘、控制/TLS、QUIC 文件、剪贴板、输入注入/捕获、supervisor、named pipe IPC。
- `InputLeapUI`：iwmeiUI 壳；主界面已接状态/角色/屏幕名/IP/启停/重载；设置页与服务器配置页待接线。
- IPC：`\\.\pipe\InputLeapAgent` 按行 JSON；`status`/`text_status`/`get_settings`/`save_settings`/`set_fields`/`restart`；ACL 为当前用户 + SYSTEM/Administrators。
- 文件接收：offer 到达即后台预取，全部就绪后才发布真实 `CF_HDROP`，不使用阻塞 Explorer 的 OLE `GetData`。
- 显示变化：客户端重新发布 `Info` 并使用不可变边界快照；服务端维护本地边界快照并刷新捕获位置。

## 8. 端口与路径

| 端口 | 用途 |
|---|---|
| 24800/TCP | 控制通道（可选 TLS） |
| 24801/UDP | QUIC 文件数据（固定） |
| `\\.\pipe\InputLeapAgent` | Windows Agent/UI IPC（本机命名管道，非端口） |

| 内容 | macOS | Windows |
|---|---|---|
| 设置 | UserDefaults | `%LOCALAPPDATA%\InputLeap\settings.json` |
| TLS | `~/Library/Application Support/InputLeap/SSL/` | `%LOCALAPPDATA%\InputLeap\SSL\` |
| 接收文件 | `~/Downloads/InputLeap` | `%USERPROFILE%\Downloads\InputLeap` |
| 缓存 | `~/Library/Caches/InputLeap/{Outgoing,Incoming}` | `%LOCALAPPDATA%\InputLeap\Transfers`（>7 天清理） |
| 日志 | 应用内日志窗口 | `%LOCALAPPDATA%\InputLeap\agent.log` |

构建产物：macOS 由 `build-app.sh` 直接安装到 `/Applications/InputLeap.app`，仓库内不留 `.build` 或 `.app`；Windows 为 `build/InputLeapUI.exe`、`build/InputLeapFileHost.exe` 与 `target/release/il-agent.exe`。

## 9. 维护

- 协议常量/消息/版本语义：改 [protocol.md](protocol.md)、fixture、双端实现与测试。
- 状态或缺口变化：改 [status.md](status.md)，完整历史留在 `.planning/`。
- 测试/验收变化：改 [testing.md](testing.md)。
- 长期决策进 `.planning/<日期>-<主题>/`；本文件只保留稳定架构。
