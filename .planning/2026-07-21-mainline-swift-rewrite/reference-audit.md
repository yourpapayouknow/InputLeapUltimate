# Reference 审计与迁移矩阵

日期：2026-07-21  
目标环境：Apple Silicon，macOS 26.5，Xcode 16.3，Swift 6.1，macOS SDK 15.4

## 工作区基线

- 主源码目录 `inputleapultimate/` 在审计开始时为空，没有既有 Swift 工程、构建入口或未提交业务源码。
- 工作区根目录已建立独立 Git `main` 分支；`refrences/` 保持三个独立上游仓库，不纳入主仓历史。
- 根目录与三个 reference 均已初始化 CodeGraph；每个已验证改动单独提交后执行根索引同步。
- Swift 实现的初始部署下限暂定 macOS 12，因为本机 SDK 中 `NWProtocolQUIC` 从 macOS 12 可用；最终下限必须在发布门禁中以实际目标机器验证。

## 三仓快照与使用边界

| Reference | 固定提交 | 许可 | 构建/技术栈 | 本项目用途 |
|---|---|---|---|---|
| InputLeap | `34a34fb20b93113a6b26052cb5a54f9be2327775` | GPLv2，带 OpenSSL 链接例外 | C++、CMake、Qt、OpenSSL；macOS 平台层使用 Carbon/ApplicationServices/IOKit/AppKit | 唯一基础功能、协议和行为 oracle |
| CrossPaste Desktop | `7744cac764d0dc986a263ee42b1ab290d4a3fee9` | AGPLv3 | Kotlin/Compose、Ktor，少量 Swift/JNA macOS 边界 | 只借鉴 lazy 文件剪贴板、prepare/chunk/complete、缺块补传和幂等接收的行为/测试思想，不复制源码 |
| Yank | `56a5a73093d50dd6b81fd0735f1c8e7abd79b0ee` | MIT | Python，TCP/9876，AES-256-GCM | 只借鉴大文件按需获取、1 MiB 分块、offset 续传、临时文件和原子落盘语义 |

CrossPaste 与 Yank 的现有网络实现均依赖 TCP，不能用于新增文件数据面。新增文件数据面选择 Apple Network.framework QUIC over UDP；键鼠控制面继续兼容 InputLeap 的 TCP/TLS 协议 1.6。

## 原版本机构建与测试基线

构建目录：`/tmp/inputleap-baseline.3UF3xq`

可复现配置命令：

```sh
cmake -S refrences/input-leap \
  -B /tmp/inputleap-baseline.3UF3xq \
  -DCMAKE_BUILD_TYPE=Debug \
  -DCMAKE_PREFIX_PATH='/opt/homebrew/opt/qt;/opt/homebrew/opt/openssl@3' \
  -DCMAKE_OSX_SYSROOT="$(xcrun --show-sdk-path)"
```

结果：

| 项目 | 结果 | 解释 |
|---|---|---|
| configure | 通过 | 识别 InputLeap `3.0.3-git-2025-11-28-34a34fb2`、Qt 6.11.1、OpenSSL 3.6.3 |
| 核心、GUI、client/server、测试 targets | 通过 | `input-leapc`、`input-leaps`、`unittests`、`integrationtests`、`guiunittests` 均生成 |
| `InputLeap_MacOS` bundle | 失败 | `macdeployqt` 无法解析 Homebrew QtPdf/QtSvg/QtVirtualKeyboard 及 webp/brotli rpath；与核心源码编译分开记录 |
| GUI unit tests | 通过 | 全绿 |
| Core unit tests | 126/128 | 两个 OpenSSL fingerprint 固定向量与 OpenSSL 3.6 输出漂移 |
| macOS clipboard integration | 11/13 | 旧 Carbon Pasteboard 在当前系统写后读为空，并记录 converter 不可用 |
| macOS key integration | 3 项失败 | 当前进程未获 event listen/post 权限，无法观察注入事件 |

第一次未传 `CMAKE_OSX_SYSROOT` 的链接失败不是源码错误：上游 CMake 生成空 `--sysroot`，使 linker 找不到 SDK 的 libc++。显式传 SDK 后核心和测试 targets 均成功。

Homebrew OpenSSL 3.6 静态库按 macOS 26 构建，而当前 Xcode SDK 标称 15.4，因此现有链接警告不能作为低版本兼容证据。

## macOS 运行前置

| 前置 | 原版目的 | 当前状态 | Swift 迁移要求 |
|---|---|---|---|
| Accessibility / event posting | 向远端控制的本机注入键鼠 | `CGPreflightPostEventAccess=false` | 启动时检测并明确引导；不绕过 TCC |
| Input Monitoring / event listening | 捕获本机全局键鼠与验证 fake-and-poll | `CGPreflightListenEventAccess=false` | 启动时检测并明确引导；用真实授权进程完成差分测试 |
| Pasteboard | 文本/富文本/图片剪贴板共享 | Carbon 路径在当前 macOS 两项集成测试失败 | 用 `NSPasteboard`/UTType 保持格式、编码、换行和所有权语义 |
| Local Network | 局域网发现与对端连接 | 尚未做签名应用授权验证 | 控制面和 QUIC 数据面分别验证 listener/connection |
| 代码签名/沙箱能力 | TCC 身份稳定、网络与文件访问 | 尚未建立 Swift app bundle | 阶段 3 建立最小签名运行骨架后验证 |

## 基础功能矩阵

| 功能 | InputLeap 证据/基准 | Swift 原生落点 | 阶段 5 验收 |
|---|---|---|---|
| server/client 角色 | `ServerApp`、`ClientApp`、`Server`、`Client` | 单一 macOS app 中的明确角色状态机 | 两进程/两机可互换角色并保持配置语义 |
| TCP/TLS 连接 | `TCPSocket`、`SecureSocket`、`ClientListener` | Network.framework TCP/TLS 或与原 wire 等价的原生 socket 层 | 与原版 1.6 对端双向互通 |
| 认证与协议协商 | hello/hello-back、版本检查、certificate fingerprint、`DSetOptions` 完成握手 | 可测试的控制连接状态机 | 正常、低版本、证书失败、busy/unknown client 错误一致 |
| packet framing | `PacketStreamFilter` | 4-byte 大端 payload length + 原 payload | golden bytes 完全一致；超限触发格式错误 |
| 屏幕切换 | `Server` neighbor/map/switch 状态 | CoreGraphics 显示几何 + 原切换算法 | 边缘、角落、等待、双击/锁定规则一致 |
| 鼠标 | server event → active proxy → 1.6 message → client screen | CGEvent 捕获/注入 + 原压缩/顺序规则 | 绝对/相对移动、按键、滚轮、事件顺序一致 |
| 键盘 | `Server::onKeyDown` → proxy/wire → `ServerProxy` → `KeyState`/`OSXKeyState` | TIS 布局映射 + 现代可用的底层事件注入 | 键位、修饰键、repeat、广播、多布局一致 |
| 热键/广播 | `InputFilter` 与 `Server` keyboard broadcasting | 原配置语法/过滤状态机的 Swift 对应 | 切换、锁定、广播目标和键序一致 |
| 文本/富文本/图片剪贴板 | `Clipboard`、chunk、platform converters | `NSPasteboard`、UTType、原序列化格式 | 所有权、序列号、格式优先级、换行与大小限制一致 |
| sleep/resume | `ClientApp`/`ServerApp` suspend/resume handlers | `NSWorkspace` 电源通知 + 原连接状态机 | 睡眠前清理、唤醒重连、输入状态恢复一致 |
| keep-alive/reconnect | parser keep-alive、alarm、`ClientApp` backoff | 定时器与显式状态机 | 空闲、超时、拒绝、重连退避时序在容差内一致 |
| Bonjour 自动配置 | README 与 GUI 配置入口 | Network.framework/Bonjour 原生发现 | 发现、冲突和手动地址 fallback 一致 |
| 错误恢复 | stream error/shutdown、protocol mismatch、client lifecycle events | typed state/error，不引入额外恢复策略 | 错误分类、清理、UI 状态与重试条件一致 |

## 文件复制粘贴映射（阶段 5 后才实现）

| 需求 | CrossPaste 证据 | Yank 证据 | Swift/QUIC 设计边界 |
|---|---|---|---|
| 文件剪贴板 | `NSPasteboardItemDataProvider` 延迟提供文件，remote marker 防循环 | 大文件只先同步元数据、粘贴时下载 | AppKit lazy provider；offer 与内容获取分开 |
| 协议状态 | prepare → chunks → complete → missing chunks | pending/in-progress/paused/completed/failed/cancelled | 最小 offer/accept/chunk/complete/cancel/error 状态机 |
| 续传/幂等 | duplicate chunk drain-and-ack、只补缺块、有界重试 | offset 续传 | transfer id + chunk index/offset；接收端幂等写入 |
| 分块 | 可打包多个小文件并切分大文件 | 默认 1 MiB | 初始采用有界固定块；以 QUIC flow control 压测后定值，不自造拥塞控制 |
| 落盘 | 接收端建立目录/文件槽，具体清理待补证据 | 目标目录内隐藏临时文件，完成后原子移动 | 同文件系统临时文件、校验成功后原子 replace/move |
| 完整性 | pipeline 加密，chunk/session 校验 | MD5 chunk/full checksum | QUIC TLS 1.3 保证传输；需要内容摘要时使用 CryptoKit SHA-256，不采用 MD5 |
| 连接隔离 | 现有 Ktor/TCP，不可复用 | 现有 TCP/9876，不可复用 | 独立 QUIC listener/connection/task/queue/flow control；不访问控制 stream |

## 明确未知项

- 原版所有 1.6 消息常量、最大消息/字符串/list 限制、完整握手错误矩阵尚在阶段 2 固化。
- 原版鼠标压缩、相对移动、屏幕跨越、热键过滤、clipboard chunk 与 reconnect 的全部时序尚在阶段 2 逐条展开。
- 当前 TCC 未授权，原版 HID 与新 Swift HID 的真机一致性必须在授权后的签名 app 中验证。
- 文件接收时的覆盖交互、目录与符号链接策略需要在阶段 6 基于安全门禁给出最小明确规则。
- 最终是否必须保留 macOS 12 以前的兼容性未知；Network.framework QUIC 使新增文件功能最低只能从 macOS 12 起。
- 除 macOS Swift 对端外，是否要求新实现作为控制面 server/client 与 Linux/Windows 原版互通，将以协议 golden 和可获得的实际对端验证，但发布范围需要用户最终确认。

## 阶段结论

阶段 1 的仓库、版本、许可、工具链、原版构建/测试、权限和功能映射已有可复现证据。已知失败均保留为基线，没有通过改 reference 源码掩盖。下一阶段只固化 InputLeap 基础协议与端到端行为；在基础一致性门禁完成前不加入文件业务代码。
