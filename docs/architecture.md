# InputLeapUltimate 架构与功能全景

> 快照日期：2026-12-09（main 提交 `5099716`，版本 3.0.6）
> 本文定位：项目的“地图”，回答“有哪些部分组成、数据怎么流动、改动落在哪里、哪里容易踩坑”。
> 详细契约以 [control-protocol.md](control-protocol.md)、[macos-platform-contract.md](macos-platform-contract.md) 为准；Windows 实施与验收见 [windows-implementation-plan.md](windows-implementation-plan.md)；缺陷跟踪见 [bugunfix.md](bugunfix.md)；强制规则见 [codingrule.md](../codingrule.md)。

---

## 1. 项目是什么

InputLeapUltimate 是一套 Windows 与 macOS 双端原生的跨屏键鼠共享 + 剪贴板/文件流式传输工具：

- 两端都是原生实现：macOS 用 Swift/SwiftUI + Network.framework，Windows 用 C# / .NET 10 + WinUI 3。
- 控制面兼容 InputLeap 的 TCP 24800 协议，当前双方宣告协议 **1.8**，对端更低时自动降级（1.7 / ≤1.6）。
- 文件数据面不走控制连接，而是独立的 **QUIC over UDP 24801**，双向 mTLS + 指纹 pinning。
- 推荐部署：macOS 作 Server，Windows 作 Client；两端角色也可互换。
- 原始 InputLeap 3.0.2（`/Applications/InputLeap.app`）是行为 oracle；参考源码固定在 `refrences/input-leap` 的 `34a34fb2…`。

### 主要功能

| 能力 | 说明 |
|---|---|
| 键鼠跨屏 | 屏幕网格（3×5）边缘切换、绝对/相对鼠标运动、滚轮、修饰键同步、离开时释放按键 |
| 文本剪贴板 | 双向同步，带回声抑制与大小/开关过滤 |
| 图片剪贴板 | PNG / BMP(DIB) 双向；macOS→Windows 时 PNG 转 CF_DIB |
| 文件/文件夹延迟粘贴 | 复制时只发元数据；在 Finder/Explorer 粘贴时才经 QUIC 取数据 |
| TLS | 控制面与 QUIC 共用身份与 SHA-256 指纹信任库；未知证书需用户确认后固化 |
| 多客户端 | 服务端可同时接受多个客户端，输入同一时刻只路由到一个活动屏幕 |
| Windows 服务模式 | 随系统启动、UAC 安全桌面切换不断连（可选） |
| 双端 GUI | macOS 菜单栏 + 主窗口；Windows WinUI 3 亚克力窗口 + 托盘 |

---

## 2. 仓库地图

```text
InputLeapUltimate/
├── inputleapultimate/            # macOS Swift 工程（SwiftPM）
│   ├── Package.swift             # 5 个 target：Protocol/Platform/Core/App/CLI + Tests
│   ├── Sources/InputLeapProtocol # wire 编解码、消息、剪贴板/文件剪贴板格式
│   ├── Sources/InputLeapPlatform # macOS 输入捕获/注入、键位映射、NSPasteboard、ZIP、网卡
│   ├── Sources/InputLeapCore     # ClientSession / ServerSession / TLS / QUIC / 屏幕布局
│   ├── Sources/InputLeapApp      # SwiftUI 应用、AppModel 编排、延迟粘贴协调器
│   ├── Sources/inputleap-cli     # 无 GUI 调试 CLI（--server/--client/--check-permission）
│   ├── Tests/InputLeapTests      # XCTest
│   ├── App/                      # Info.plist、图标（打包素材）
│   └── build-app.sh              # 组装 .app 并用固定本机身份签名
├── src/                          # Windows .NET 工程
│   ├── InputLeap.Protocol        # C# wire 协议（与 Swift 对称）
│   ├── InputLeap.Core            # 控制会话、TLS、QUIC、屏幕路由、服务桥
│   ├── InputLeap.Windows         # Win32 输入钩子/注入、剪贴板、OLE 延迟拖放、托盘
│   ├── InputLeap.WinUI           # WinUI 3 应用（MainPage 负责编排）
│   └── InputLeap.Service         # SCM 服务/守护进程，管理交互会话 worker
├── tests/                        # C# MSTest（Protocol/Core/Windows 三个测试工程）
├── fixtures/control-wire.txt     # 31 条 wire golden fixture（C++ oracle 生成）
├── tools/wire-oracle/            # 直接驱动上游 ProtocolUtil/PacketStreamFilter 的 oracle
├── docs/                         # 活跃文档（本文件、协议契约、实施计划、缺陷台账、测试用例）
├── history/                      # 会话历史（5W1H）
├── .planning/<日期>-<主题>/      # 历史计划归档（不再维护）
├── assets/                       # README 徽章与界面截图
└── refrences/                    # 本地上游参考仓库（gitignore，不入库）
```

---

## 3. 分层架构与依赖方向

两端刻意保持同构的四个边界，便于逐层对照：

```text
UI (SwiftUI / WinUI) ──drives──> Core (会话状态机) ──uses──> Platform (系统 API)
                                     │
                                     └──uses──> Protocol (wire 编解码，无平台依赖)
```

| 边界 | macOS | Windows | 职责 |
|---|---|---|---|
| Protocol | `InputLeapProtocol` | `InputLeap.Protocol` | 消息编解码、帧过滤、剪贴板/文件剪贴板结构、上限校验 |
| Core | `InputLeapCore` | `InputLeap.Core` | 控制连接状态机、TLS 配置、QUIC 传输、屏幕路由/布局 |
| Platform | `InputLeapPlatform` | `InputLeap.Windows` | 输入捕获与注入、系统剪贴板、ZIP、证书/指纹、托盘 |
| UI | `InputLeapApp` | `InputLeap.WinUI` | 界面、设置持久化、编排、用户确认 |

约定：Protocol 不依赖 Platform；Core 可以调用当前平台实现；UI 只驱动模型，不解析 wire 数据。

---

## 4. 共享协议与兼容矩阵

### 4.1 传输与上限

| 项目 | 值 |
|---|---|
| 控制端口 | TCP **24800**（可选 TLS，默认开） |
| 帧格式 | 4-byte unsigned big-endian payload 长度 + payload |
| 控制 payload 上限 | 4 MiB |
| 字符串/列表上限 | 1 MiB |
| 文件数据端口 | QUIC/UDP **24801** |
| QUIC ALPN | `inputleap-file` |
| QUIC 帧 | 4-byte unsigned big-endian JSON 长度 |
| QUIC 单消息上限 | 1 MiB |
| 文件 chunk | ≤ 64 KiB，offset 必须连续 |
| 当前实现单文件/单目录上限 | **256 MiB**（注意与 codingrule 的 10 GiB 不一致，见 §11） |
| QUIC idle timeout | 30 s |

握手序列（两端一致）：

1. Server 发 `Barrier(1,8)`（hello）。
2. Client 回 `Barrier(min(peer,8), name)`（hello-back）。
3. Server 发 `QINF`；Client 回 `DINF(width,height)`。
4. Server 回 `CIAK`，再发 `DSOP`（macOS Server 带 `HART` 心跳项；Windows Server 当前发空列表）。
5. Client 应用 options 后进入 ready；Server 收到 `DINF` 后进入 ready。

### 4.2 消息速查

| 组 | 消息 |
|---|---|
| 生命周期 | `CNOP` `CBYE` `CINN` `COUT` `CIAK` `QINF` `CROP` `CALV` |
| 输入 | `DKDN` `DKRP` `DKUP` `DMDN` `DMUP` `DMMV` `DMRM` `DMWM` |
| 剪贴板 | `CCLP`（定义但当前不自产） `DCLP` `DINF` `DSOP` |
| 文件 | `DFCB`（JSON offer/request/cancel）；`DFTR`/`DDRG` 仅保留解码，不再产生 |
| 错误 | `EICV` `EBSY` `EUNK` `EBAD` |

### 4.3 剪贴板格式编号

DCLP 的 payload 是 `formatCount(u32) + 重复[format(u32), byteCount(u32), bytes]`：

| format | 含义 | 生效版本 |
|---|---|---|
| `0` | UTF-8 文本 | 所有版本 |
| `2` | BMP 的 DIB 像素数据（无 14-byte 文件头） | 1.8（图片） |
| `3` | **PNG**（1.8） / **Legacy 原生文本**（仅 1.7） | 语义随版本变化，易错 |
| `0x494C4643` (`ILFC`) | 文件 offer JSON | 1.8 |

### 4.4 版本降级矩阵（两端发送端一致）

| 协商 minor | 文本 | 图片 | 文件 offer |
|---|---|---|---|
| ≥ 8 | DCLP format 0 | DCLP format 2/3 | 原子 DCLP（text + ILFC 同快照） |
| = 7 | DCLP format 3（legacy） | 不发 | 独立 `DFCB` offer |
| ≤ 6 | DCLP format 0 | 不发 | 降级为文本（Windows 发路径列表；macOS 发剪贴板附带文本） |

原始 InputLeap 3.0.2 为 1.6，因此与原版互通时只有纯文本剪贴板。

### 4.5 保活与重连

- macOS Server：每秒发 `CALV`；客户端 3 秒无任何数据即被移除。
- macOS/Windows Client：按 `DSOP` 的 heartbeat 设置死亡窗口为 3× 周期；收到 `CALV` 回 `CALV` + `CNOP`。
- **Windows Server 当前没有 CALV 定时器，也不摘除静默客户端**（能力缺口，见 §11）。
- 重连：两端客户端均为固定 1 秒重试；Windows 服务模式下认证类不可恢复失败会退出 worker，由服务重启。

### 4.6 修饰键位的已知差异

原生双端内部使用同一套位定义：`0x01 Caps`、`0x02 Shift`、`0x04 Control`、`0x08 Alt`、`0x10 Command/Super`。

上游 InputLeap 的定义是：`0x01 Shift`、`0x02 Control`、`0x04 Alt`、`0x08 Meta`、`0x10 Super`、`0x20 AltGr`。

因此**原生双端之间一致，但与原版对端的 modifier 状态不一致**；键位 ID（字母/数字/功能键）本身是对齐的。若未来要求与原版混连，需要先统一这一层。

---

## 5. 数据流

### 5.1 键鼠（以 macOS Server ↔ Windows Client 为例）

```text
macOS CGEventTap ──> ServerSession.routeCapturedInput
   │  屏幕边缘? ──> 目标 ClientConnection
   │                 └─ CINN(x,y,seq,mask) / COUT / DMMV / DMRM / 按钮 / 滚轮 / 键盘
   ▼
Windows ControlClient ──> RemoteInputApplier ──> WindowsInputInjector(SendInput)
```

- macOS 捕获：`cghidEventTap`；鼠标离屏时 `CGWarpMouseCursorPosition` 回屏心、隐藏光标，事件转为相对位移（带小数累加与“伪移动”过滤）；回本屏时 `enter()` 恢复并 warp 到离开位置。
- Windows 捕获：`WH_KEYBOARD_LL` / `WH_MOUSE_LL` 跑在独立线程；通过 `LLMHF_INJECTED` 过滤自身注入；离开/进入用 `SetCursorPos` + mark 机制识别 warp 伪事件。
- Windows 注入：绝对坐标按 DPI 换算为虚拟桌面物理坐标（多显示器混合 DPI 时保留物理像素）；修饰键由 server mask 对账，`COUT` 时全部释放。
- 键位映射：`MacOSKeyMap` 与 `InputLeapKeyMap` 互为逆映射（字母、数字、F1–F12、导航、OEM 标点、左右修饰键）。

### 5.2 文本/图片剪贴板

```text
本机剪贴板变化 ──> 快照 ──> DCLP(format 0/2/3) ──> 对端解码 ──> 写入本机剪贴板
```

- macOS：`AppModel` 每 **250 ms** 轮询 `NSPasteboard.changeCount`；读取优先级：图片 > 文件 URL（仅在无图片时）并始终附带文本。图片优先 PNG，其次 `com.microsoft.bmp`（DIB），TIFF 则转 PNG。
- Windows：`WM_CLIPBOARDUPDATE` 子类化监听；读取优先级：文件路径 > 图片 > 文本；文本用 `ClipboardEchoGuard` 抑制远端写入产生的回声；远端写图片时抑制下一次文件变化通知。
- 接收侧：文件 offer 优先生效；其次图片；最后文本。
- 图片跨端：macOS 收 PNG 写 `NSPasteboard`；Windows 收 PNG 时先用 WinRT 解码转 BMP 再取 DIB，写入 CF_DIB（同时保留 PNG 格式）。

### 5.3 文件/文件夹延迟粘贴（核心卖点）

```text
复制（源端）: 只读路径/元数据 ──> offer（1.8 走 DCLP+ILFC；1.7 走 DFCB）
粘贴（目标端）: Finder/Explorer 请求文件 ──> 目标端发 request（每 item 一次）
源端: 收到 request 才读文件；目录此时才打 ZIP
      └─ QUIC 连接（mTLS，24801）: offer → accept → chunk(64KiB) → complete(sha256)
目标端: 写 per-transfer 临时文件 → 校验尺寸/offset/SHA-256 → 原子改名
        目录 ZIP 再校验 entry 并解压 → 把真实文件/目录 URL 交给系统粘贴
取消/断线/失败: 结束等待者、删除未提交临时产物、发 cancel
```

- 目录 ZIP：顶层必须且只能有一个与 offer 同名的目录；拒绝绝对路径、`..`、符号链接/重解析点；解压前先验证全部 entry。
- macOS 用 `/usr/bin/zip -r -X` 与 `/usr/bin/zipinfo` 校验；Windows 用 `System.IO.Compression` 并检查 `ExternalAttributes`。
- 大小限制：单文件 ≤ 256 MiB；目录按**未压缩总大小** ≤ 256 MiB 预检。
- 发送端限速：60 MiB/s，每 256 KiB 窗口校准一次。

### 5.4 Windows 服务模式的数据流

```text
WinUI 进程（用户会话）                          Service worker（同一用户会话）
├─ NativeClipboardListener                      ├─ ControlServer / ControlClient (24800)
├─ OLE 延迟 CF_HDROP                             ├─ ServerInputCaptureSession
├─ QUIC 接收/发送 (24801)                        ├─ RemoteInputApplier (client 角色)
├─ 官方 IPC 客户端 (loopback 24803) ──命令──>     └─ 官方 IPC 监听 (24803)
└─ DesktopBridge 客户端 (loopback 24802) <─剪贴板/文件元数据─> DesktopBridge 监听 (24802)
```

- worker 只跑控制面与输入，**不碰文件字节**；剪贴板与 QUIC 始终由 WinUI 进程负责，通过 24802 桥转发元数据。
- 24803 的 IPC 命令内容目前只作为“启用/停用 worker”的信号；worker 实际角色、端口、TLS 均从 `settings.json` 读取。
- worker 检测桌面切换（Default ↔ Winlogon），以退出码 20/21 请求服务在目标桌面重启，从而在 UAC 安全桌面期间保持连接。
- 服务还可按每个登录会话拉起一次带 `--service` 的 WinUI 作为托盘/剪贴板载体；开机启动用启动目录里的 `InputLeap.lnk`。

---

## 6. TLS、证书与信任

- 身份文件：`InputLeap.pem`。
  - macOS：`~/Library/Application Support/InputLeap/SSL/InputLeap.pem`（与原版共用）。
  - Windows：`%LOCALAPPDATA%\InputLeap\SSL\InputLeap.pem`。
- 指纹库：同目录 `Fingerprints/Local.txt`、`TrustedServers.txt`、`TrustedClients.txt`，行格式 `v2:sha256:<hex>`。
- 未知对端：UI 弹窗展示 SHA-256，确认后写入信任库；比较使用固定时间比较。
- macOS 把 PEM 导入**进程级临时钥匙串**，退出即删，避免污染登录钥匙串（BUG-17 的修复）。
- QUIC 与控制面复用同一身份/信任列表，QUIC 强制对端认证（ALPN `inputleap-file`）。
- macOS 应用用固定本机签名身份（`InputLeap Stable Local Signing`）打包，减少重建后 TCC 辅助功能授权失效；`build-app.sh` 缺身份会直接失败。

---

## 7. macOS 应用层

| 组件 | 文件 | 说明 |
|---|---|---|
| 入口 | `InputLeapApp.swift` | WindowGroup + 日志窗口 + MenuBarExtra；菜单命令（关于/设置/保存配置/发送文件/日志） |
| 编排 | `AppModel.swift` | `@MainActor` 单例式模型：角色/设置/服务器配置、启动停止、剪贴板轮询、文件任务、TLS 准备 |
| 引擎 | `ClientSession.swift` / `ServerSession.swift` | 连接状态机、握手、多客户端、屏幕路由、剪贴板/文件消息回调 |
| 延迟粘贴 | `LazyFilePasteCoordinator.swift` | item 级事务：首次 resolve 才发 request；complete/cancel 唤醒 AppKit provider |
| UI | `MainWindowView` / `ServerConfigDialogView` / `SettingsDialogView` / `LogWindowView` / `AboutDialogView` | 角色选择、3×5 屏幕网格、热键页签、设置、日志 |
| 本地化 | `Resources/{en,zh-Hans}.lproj/Localizable.strings` | 手动查表 + SwiftUI locale |
| 打包 | `build-app.sh` | `swift build` → 组装 `.app` → 复制资源包/lproj → 固定身份 codesign |

运行态：`AppRunState.stopped/starting/running`；`start()` 先检查客户端是否填了服务器地址、检查 Accessibility，再异步准备 TLS，避免阻塞按钮。

---

## 8. Windows 应用层

| 组件 | 文件 | 说明 |
|---|---|---|
| UI 编排 | `src/InputLeap.WinUI/MainPage.xaml.cs` | 角色/设置/启动停止、剪贴板监听与收发、文件 offer/request、QUIC 接收器、服务桥/官方 IPC |
| 窗口 | `MainWindow.xaml.cs` | 自绘标题栏、亚克力背景、托盘图标、`--service` 自动启动 |
| 网格编辑器 | `ScreenGridEditor.cs` | 3×5 Canvas，拖拽增删/移动/双击重命名 |
| 服务控制 | `WindowsSecureDesktopService.cs` | 以 UAC 提权安装/卸载/配置服务，查询运行状态 |
| 开机启动 | `WindowsStartupShortcut.cs` | 启动目录 `InputLeap.lnk --service` |
| 控制会话 | `src/InputLeap.Core/ControlSessions.cs` | `ControlClient` / `ControlServer`，与 Swift 对称 |
| 输入 | `WindowsInputCapture.cs` / `ServerInputCaptureSession.cs` / `RemoteInputApplier.cs` | 钩子、屏幕路由与注入、DPI 归一化 |
| 剪贴板 | `NativeClipboardListener.cs` / `WindowsImageClipboard.cs` / `WindowsTextClipboard.cs` / `ClipboardEchoGuard.cs` | 监听、DIB/PNG 读写、回声抑制 |
| 延迟拖放 | `DelayedFileDropClipboard.cs` / `DelayedFileDropDataObject.cs` | 独立 STA 线程持有 OLE `IDataObject`，Explorer 粘贴时才回调取数据 |
| 文件传输 | `QuicFileTransfer.cs` / `OutgoingFileTransferService.cs` / `IncomingFileTransferService.cs` / `SafeDirectoryArchive.cs` / `FileTransferCacheCleanup.cs` | QUIC 收发、ZIP 安全、缓存与 7 天清理 |
| 服务 | `src/InputLeap.Service/Program.cs` | SCM 服务、worker 令牌/桌面管理、官方 IPC、桌面切换重启、UI 拉起 |

发布：`dotnet publish src/InputLeap.WinUI/InputLeap.WinUI.csproj` 会自动构建并复制 `InputLeap.Service.exe` 到输出（csproj 内的 Build/Copy target），无需单独发布服务。

---

## 9. 端口、路径与产物

### 端口

| 端口 | 协议 | 用途 |
|---|---|---|
| 24800 | TCP | 控制通道（可选 TLS） |
| 24801 | UDP | QUIC 文件数据（固定，不随设置里的控制端口变化） |
| 24802 | TCP loopback | Windows UI ↔ service worker 的 DesktopBridge |
| 24803 | TCP loopback | Windows UI → service 的官方风格 IPC |

### macOS 路径

| 内容 | 路径 |
|---|---|
| 配置 | `UserDefaults`（键：`appSettings`、`serverConfiguration`、`role`、`serverIP` 等） |
| TLS | `~/Library/Application Support/InputLeap/SSL/` |
| 接收文件 | 默认 `~/Downloads/InputLeap`（可改） |
| 发送暂存 | `~/Library/Caches/InputLeap/Outgoing/<itemUUID>/`（发送后删除） |
| 接收缓存 | `~/Library/Caches/InputLeap/Incoming/<transferUUID>/`（**当前无自动清理**） |

### Windows 路径

| 内容 | 路径 |
|---|---|
| 设置 | `%LOCALAPPDATA%\InputLeap\settings.json` |
| TLS | `%LOCALAPPDATA%\InputLeap\SSL\` |
| 接收文件 | 默认 `%USERPROFILE%\Downloads\InputLeap` |
| 传输缓存 | `%LOCALAPPDATA%\InputLeap\Transfers`（启动时清理 >7 天） |
| UI 调试日志 | `%LOCALAPPDATA%\InputLeap\debug.log` |
| 服务日志 | `%ProgramData%\InputLeapUltimate\service.log` |

### 构建产物

- macOS：`inputleapultimate/.build/<config>/InputLeap.app`（`build-app.sh` 输出）。
- Windows：`publish/`（`win-x64`、自包含；内含 `InputLeap.WinUI.exe` 与 `InputLeap.Service.exe`）。

---

## 10. 构建、测试与验证

### macOS

```sh
cd inputleapultimate
swift test                              # 全量单元测试
CONFIGURATION=release ./build-app.sh    # 需要本机固定签名钥匙串身份
swift run inputleap-cli --server        # 无 GUI 调试
swift run inputleap-cli --client 10.1.1.1
swift run inputleap-cli --check-permission
```

`build-app.sh` 依赖：`~/Library/Keychains/InputLeapSigning.keychain-db`、证书名 `InputLeap Stable Local Signing`、环境变量 `INPUTLEAP_CODESIGN_KEYCHAIN_PASSWORD`（可选 `INPUTLEAP_CODESIGN_IDENTITY/KEYCHAIN` 覆盖）。

### Windows

```powershell
dotnet test InputLeap.Windows.sln -c Release
dotnet publish src/InputLeap.WinUI/InputLeap.WinUI.csproj -c Release -o ./publish
InputLeap.Service.exe --self-test        # 服务桌面路由/自愈逻辑自检
```

平台相关测试（钩子、OLE、SendInput）必须在 Windows 上跑；macOS 只能编译 net10.0 的协议/Core 子集。

### wire oracle 与手工验收

- `tools/wire-oracle` 直接链接固定 reference 的 `ProtocolUtil`/`PacketStreamFilter`，生成 `fixtures/control-wire.txt` 的 31 条 golden packet；Swift/C# 测试逐字节消费。
- 双向手工验收用例见 [cross-screen-test-cases.md](cross-screen-test-cases.md)（文本/图片/文件/文件夹/覆盖/并发/断线恢复）。
- 复现 oracle：见 [control-protocol.md](control-protocol.md) 的 “Golden fixtures” 小节。

### 测试分布

| 端 | 覆盖 |
|---|---|
| Swift | wire fixtures 往返、文件剪贴板 JSON、剪贴板 payload、客户端/服务端握手与多客户端、保活、畸形帧、TLS 指纹、QUIC 回环/完整性/边界/缓存/限速、延迟粘贴协调器、键位/滚轮/粘贴板/ZIP/IP |
| C# | 控制消息与 wire fixtures、剪贴板/文件剪贴板、TLS、重连、QUIC、屏幕路由、设置校验、输入生命周期、键位映射、回声抑制、OLE 延迟对象、文件服务与缓存清理、ZIP 安全、DPI 坐标 |

---

## 11. 已知缺口与易错点（改动前先看）

1. **文件上限口径不一致**：代码与 README 都是 256 MiB，但 [codingrule.md](../codingrule.md) §4 仍写 10 GiB；修改前先决定是否更新强制契约。
2. **修饰键位与原版不一致**：原生双端自洽，但与原版 InputLeap 对端的 modifier 语义不同（见 §4.6）。
3. **Windows Server 无保活**：不发 `CALV`、不剔除静默客户端；Windows Client / macOS Client 均有 3× heartbeat 死亡窗口。
4. **高级设置多数只存不用**：macOS 与 Windows 的 hotkeys、dead corners、switch delay/double tap、check clients、screensaver 同步、置前策略等仅持久化在设置/UI，引擎未消费；macOS 的 `enableClipboard`/`clipboardSize` 也未接入引擎（Windows 的剪贴板开关已接入）。
5. **`CCLP`/`CSEC`/`DFTR`/`DDRG` 只解不发**：所有权与屏幕保护同步未实现；文件传输走 DFCB + QUIC。
6. **Bonjour/自动发现未实现**：macOS `discoveredServers` 恒为空，Windows 无发现逻辑；目前必须手填 IP。
7. **QUIC 端口固定 24801**：设置里的端口只影响控制面。
8. **macOS 接收缓存不清理**：`~/Library/Caches/InputLeap/Incoming` 会累积；Windows 有 7 天清理。
9. **macOS 延迟 provider 在主线程解析**：`LazyFilePasteCoordinator` 通过嵌套 RunLoop 等待数据，传输期间可能影响 UI 流畅度；BUG-22 已加“迟到回调不得二次完成”保护。
10. **TLS 开关不对称**：Windows 设置校验禁止“无 TLS + 开文件传输”；macOS 允许明文控制，但 QUIC 仍要求 PEM 身份与对端指纹。
11. **多客户端剪贴板路由**：只有“活动屏幕是远端”或“仅一个客户端”时才确定剪贴板目标；多客户端且当前在本机屏幕时不共享剪贴板。
12. **服务模式命令内容不生效**：24803 IPC 的 `--role/--port` 字符串目前只当启用信号，真实参数来自 `settings.json`；UI 必须先启动 QUIC 接收器再拉起 worker。
13. **Windows 权限边界**：独立 WinUI 模式下的钩子处于当前完整性级别，无法控制提权窗口；需要该能力时启用服务/提权模式。
14. **macOS TCC**：重签名后旧授权可能失效，需在“辅助功能/输入监听”里删除旧条目再重新授权；固定签名身份可减少发生频率。
15. **协议细节以契约文档为准**：本文件只给全景；`PacketStreamFilter` 的半包/畸形帧、剪贴板 chunk 装配、secondary 切屏时序等必须查 [control-protocol.md](control-protocol.md)。

---

## 12. 维护约定

- 改协议常量、消息或版本语义：同时更新 `docs/control-protocol.md`、`fixtures/`、双端实现与 §4/§5。
- 改剪贴板或文件传输流程：更新 §5.2/§5.3 与 [bugunfix.md](bugunfix.md) 的验证证据。
- 改 Windows 服务/桌面切换：更新 §5.4/§8 与 [windows-implementation-plan.md](windows-implementation-plan.md)。
- 新的长期决策放进 `.planning/<日期>-<主题>/`，本文件只保留稳定结论。
- 本文件与 [docs/README.md](README.md) 索引同步更新；版本/提交变更时刷新顶部快照。
