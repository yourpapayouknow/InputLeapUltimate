# 项目架构

> 快照：2026-12-09，版本 3.0.6。协议细节见 [protocol.md](protocol.md)；当前状态与缺口见 [status.md](status.md)；测试与验收见 [testing.md](testing.md)。

## 1. 组成

Windows 与 macOS 双端原生跨屏键鼠 + 剪贴板/文件共享：

- macOS：Swift 6 / SwiftUI / Network.framework。
- Windows：C# / .NET 10 / WinUI 3。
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
src/
├── InputLeap.Protocol        # C# wire 协议
├── InputLeap.Core            # 控制会话、TLS、QUIC、屏幕路由、服务桥
├── InputLeap.Windows         # Win32 输入、剪贴板、OLE 延迟拖放、托盘
├── InputLeap.WinUI           # WinUI 3 应用（MainPage 编排）
└── InputLeap.Service         # SCM 服务/守护进程
tests/                        # MSTest：Protocol/Core/Windows
fixtures/control-wire.txt     # 31 条控制帧 fixture
tools/wire-oracle/            # fixture 生成/校验工具（不参与产品构建）
docs/                         # 架构、协议、状态、测试
history/                      # 会话历史
.planning/<日期>-<主题>/      # 历史计划与归档
assets/                       # README 徽章与截图
```

## 3. 分层

```text
UI (SwiftUI / WinUI) ──drives──> Core (会话状态机) ──uses──> Platform (系统 API)
                                     └──uses──> Protocol (wire，无平台依赖)
```

| 边界 | macOS | Windows | 职责 |
|---|---|---|---|
| Protocol | `InputLeapProtocol` | `InputLeap.Protocol` | 消息、帧过滤、剪贴板结构、上限 |
| Core | `InputLeapCore` | `InputLeap.Core` | 控制连接、TLS、QUIC、屏幕路由 |
| Platform | `InputLeapPlatform` | `InputLeap.Windows` | 输入、剪贴板、ZIP、证书、托盘 |
| UI | `InputLeapApp` | `InputLeap.WinUI` | 界面、设置、编排 |

规则：Protocol 不依赖平台；Core 可调用本平台实现；UI 不解析 wire。

## 4. 数据流

### 4.1 键鼠（macOS Server ↔ Windows Client）

```text
macOS CGEventTap ──> ServerSession 路由 ──> 目标 Client
  CINN / COUT / DMMV / DMRM / 按钮 / 滚轮 / DKDN / DKRP / DKUP
Windows ControlClient ──> RemoteInputApplier ──> SendInput
```

- macOS 捕获：HID event tap；离屏时回屏心并隐藏光标，位移转相对量（带小数累加、伪位移过滤）；回本屏时恢复并 warp 到离开位置。
- Windows 捕获：`WH_KEYBOARD_LL` / `WH_MOUSE_LL` 独立线程；过滤注入事件；PRE/POST warp + mark 识别伪位移。
- Windows 注入：协议坐标按 DPI 换算为虚拟桌面物理坐标；修饰键按 mask 对账；`COUT` 释放全部修饰键。
- 屏幕网格 3×5，边缘切屏按邻居方向映射入口坐标；多客户端时输入只发活动屏幕。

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

### 4.4 Windows 服务模式

```text
WinUI 进程                                Service worker
├─ 剪贴板监听 / OLE 延迟对象               ├─ ControlServer / ControlClient (24800)
├─ QUIC 接收/发送 (24801)                  ├─ 输入捕获 / 注入
├─ 官方 IPC 客户端 (loopback 24803) ──>     └─ 官方 IPC 监听 (24803)
└─ DesktopBridge (loopback 24802) <──剪贴板/文件元数据──> DesktopBridge
```

- worker 只跑控制面与输入，不碰文件字节；剪贴板与 QUIC 始终在 WinUI 进程。
- 24803 的命令内容只作为“启用/停用 worker”的信号；角色、端口、TLS 从 `settings.json` 读取。
- worker 检测 Default ↔ Winlogon 桌面切换，以退出码 20/21 请求服务在目标桌面重启，保持 UAC 安全桌面期间连接。
- 服务可按登录会话拉起一次带 `--service` 的 WinUI；开机启动为启动目录 `InputLeap.lnk --service`。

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

## 7. Windows 应用

| 组件 | 文件 | 说明 |
|---|---|---|
| UI 编排 | `MainPage.xaml.cs` | 设置、启停、剪贴板、文件 offer/request、QUIC、服务桥 |
| 窗口 | `MainWindow.xaml.cs` | 自绘标题栏、亚克力背景、托盘、`--service` 自动启动 |
| 网格编辑器 | `ScreenGridEditor.cs` | 3×5 拖拽增删/移动/重命名 |
| 服务控制 | `WindowsSecureDesktopService.cs` | UAC 安装/卸载/配置服务 |
| 开机启动 | `WindowsStartupShortcut.cs` | 启动目录快捷方式 |
| 控制会话 | `ControlSessions.cs` | `ControlClient` / `ControlServer` |
| 输入 | `WindowsInputCapture.cs` / `ServerInputCaptureSession.cs` / `RemoteInputApplier.cs` | 钩子、路由、注入、DPI |
| 剪贴板 | `NativeClipboardListener.cs` / `WindowsImageClipboard.cs` / `DelayedFileDrop*.cs` | 监听、DIB/PNG、OLE 延迟拖放 |
| 文件 | `QuicFileTransfer.cs` / `Outgoing*` / `Incoming*` / `SafeDirectoryArchive.cs` | QUIC、ZIP 安全、缓存清理 |
| 服务 | `InputLeap.Service/Program.cs` | SCM、worker 令牌/桌面、IPC、UI 拉起 |

`InputLeap.WinUI.csproj` 在构建/发布时自动构建并复制 `InputLeap.Service.exe`。

## 8. 端口与路径

| 端口 | 用途 |
|---|---|
| 24800/TCP | 控制通道（可选 TLS） |
| 24801/UDP | QUIC 文件数据（固定） |
| 24802/TCP loopback | Windows DesktopBridge |
| 24803/TCP loopback | Windows 官方风格 IPC |

| 内容 | macOS | Windows |
|---|---|---|
| 设置 | UserDefaults | `%LOCALAPPDATA%\InputLeap\settings.json` |
| TLS | `~/Library/Application Support/InputLeap/SSL/` | `%LOCALAPPDATA%\InputLeap\SSL\` |
| 接收文件 | `~/Downloads/InputLeap` | `%USERPROFILE%\Downloads\InputLeap` |
| 缓存 | `~/Library/Caches/InputLeap/{Outgoing,Incoming}` | `%LOCALAPPDATA%\InputLeap\Transfers`（>7 天清理） |
| 日志 | 应用内日志窗口 | `%LOCALAPPDATA%\InputLeap\debug.log`、`%ProgramData%\InputLeapUltimate\service.log` |

构建产物：macOS 由 `build-app.sh` 直接安装到 `/Applications/InputLeap.app`，仓库内不留 `.build` 或 `.app`；Windows `publish/`（win-x64 自包含）。

## 9. 维护

- 协议常量/消息/版本语义：改 [protocol.md](protocol.md)、fixture、双端实现与测试。
- 状态或缺口变化：改 [status.md](status.md)，完整历史留在 `.planning/`。
- 测试/验收变化：改 [testing.md](testing.md)。
- 长期决策进 `.planning/<日期>-<主题>/`；本文件只保留稳定架构。
