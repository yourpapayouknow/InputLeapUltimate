# InputLeap Windows 11 原生端实施计划

> 基线日期：2026-07-30
> 目标：以 WinUI 3 构建 Windows 11 原生客户端/服务端，并与当前 macOS 原生端保持协议、功能、操作逻辑和文件延迟粘贴对称。

## 1. macOS 基线与 Windows 开工门槛

当前 macOS 基线已经满足 Windows 端开工条件：

- `bugunfix.md` 已更新至 BUG-21；本轮 BUG-20/21 的协议、所有权与事务寿命修复均已闭环。
- Swift 全量测试 65/65 通过，Debug App 与 Release 均可构建。
- 控制通道、TLS 指纹信任、客户端恢复、多客户端、屏幕网格、输入捕获/注入、文本剪贴板、传统文件发送和延迟文件粘贴均已有回归。
- 文件夹延迟粘贴已经完成：复制时只发布元数据；目标粘贴后才请求；源端此时创建 ZIP；目标端写入应用缓存、校验、解压，再向 Finder 提供文件夹 URL。
- 剪贴板协议已升级到 1.8：DCLP 使用原版格式 `0` 文本和私有格式 `ILFC` 文件 offer 组成一个原子快照；1.7 保留旧 DFCB offer，1.6 及以下退化为原版文件名文本。
- macOS 已由一个所有者统一读取/写入文本与文件剪贴板，并通过 AppKit provider 完成信号保留已经请求的粘贴事务。对应提交为 `914830c`、`7383731`、`bf9bce7`、`a1f0994`。

这表示“当前已知问题关闭”，不等于免除 Windows/macOS 真机互通验收。Windows 端每个里程碑仍必须通过本计划第 8 节的双向矩阵。

## 2. 技术基线

### 2.1 推荐栈

- UI：WinUI 3 + Windows App SDK 2.2 稳定通道。
- 语言/runtime：C# + .NET 10 LTS。
- 首期分发：unpackaged、self-contained；功能稳定后再增加 MSIX。
- 架构：先 x64，协议和平台测试通过后补 ARM64。
- 最低系统：Windows 11；不在首期承诺 Windows 10。

选择 C# 是为了直接使用 `System.Net.Quic`、`SslStream`、`System.IO.Compression` 和 .NET 测试工具；输入、剪贴板与托盘等缺口通过最小 Win32/COM interop 补齐。不要为了复用 Swift 源码引入跨语言桥接层。

截至基线日期，微软将 Windows App SDK 2.2 列为最新稳定版；WinUI 3 官方支持 C# 和 C++。.NET 10 是有效支持中的 LTS 版本：

- [Windows App SDK 当前稳定版本](https://learn.microsoft.com/en-us/windows/apps/whats-new/whats-new-for-developers)
- [Windows App SDK/WinUI 3 平台与语言](https://learn.microsoft.com/en-us/windows/apps/develop/platform/)
- [.NET 官方支持策略](https://dotnet.microsoft.com/en-us/platform/support/policy)

版本号必须集中固定在项目文件和 `Directory.Packages.props`，开工时再次确认稳定补丁，不跟随 preview/experimental 通道。

### 2.2 UI 开工前置

当前仓库没有获批的 Windows `DESIGN.md`。开始写 XAML 前必须：

1. 以 Windows 上正在运行的原版 InputLeap 和版本匹配源码为 UI/行为 oracle。
2. 完成 design-md 的八项固定访谈：Overview、Colors、Typography、Layout、Elevation & Depth、Shapes、Components、Do's and Don'ts。
3. 创建并 lint `DESIGN.md`。
4. 固定主窗口的紧凑竖版初始尺寸、最小尺寸、间距、菜单层级、语言切换和各状态截图。

不得从 macOS SwiftUI 的像素样式机械复制到 Windows；需要复制信息架构和操作结果，同时使用 Windows 11 原生控件、字体、焦点、快捷键和无障碍语义。

## 3. 可复用部分

这里的“复用”分为两类：

- 直接复用：线协议、常量、JSON/二进制 fixture、状态转换与验收用例。
- 对称移植：Swift 实现作为行为 oracle，在 C# 中用平台标准库重写；不共享 Swift 二进制。

| 能力 | macOS oracle | Windows 端复用方式 |
|---|---|---|
| InputLeap 线协议 | `InputLeapProtocol/Protocol.swift`、`Message.swift`、`ProtocolUtil.swift` | 保持消息 ID、字段宽度、字节序和 v1.8/1.7/1.6 协商完全一致 |
| 帧解析与上限 | `PacketStreamFilter.swift` | 移植增量解析、非法长度断线、缓冲隔离；复用畸形帧 fixture |
| 文件剪贴板契约 | `FileClipboardProtocol.swift` | 原样实现 `offer/request/cancel`、UUID、256 项限制、ZIP 目录声明和名称校验 |
| 客户端状态机 | `ClientSession.swift` | 对称实现握手、CALV、flatline、自动重连、DSOP 与剪贴板能力协商 |
| 服务端状态机 | `ServerSession.swift` | 对称实现多连接隔离、屏幕 enter/leave、输入路由与文件剪贴板 peer |
| 屏幕布局 | `ServerScreenLayout.swift` | 直接移植大小写不敏感的 5×3 邻接算法与测试向量 |
| TLS 信任模型 | `ControlTLS.swift` | 保持 PEM 身份、SHA-256 指纹格式、首次信任、TrustedServers/Clients 语义 |
| QUIC 文件协议 | `QUICFileTransfer.swift` | 保持 ALPN、manifest、64 KiB chunk、1 MiB 消息上限、30 秒 idle、流式 SHA-256 与 transfer ID |
| 原子剪贴板快照 | `ClipboardPayload.swift` | 逐字节实现格式 `0` 文本和 `ILFC` offer；未知格式跳过，格式 `3` 仅限协商 1.7 |
| 延迟粘贴协调 | `LazyFilePasteCoordinator.swift` | 移植“首次取数据只发一次请求、等待匹配 transfer ID、替换剪贴板不取消已请求事务、完成/取消/失败唤醒” |
| 线协议 oracle | `WireOracleTests.swift` 及其他 Swift tests | 导出为语言无关 fixture，C# 必须逐字节通过 |
| 设置与文案语义 | `AppModel.swift`、`Resources/*.lproj` | 复用字段、默认值、菜单动作和中英文含义，不复制 SwiftUI 代码 |

## 4. Windows 对称平台适配

### 4.1 窗口、菜单与系统集成

- 使用 WinUI 3 XAML 构建紧凑竖版主窗口。
- 使用 `AppWindow` 控制初始尺寸、最小尺寸、窗口位置、标题和图标。
- 菜单必须覆盖 macOS 已有入口：InputLeap、File、Edit、Server、Window、Help，并保留 File → Send File… 传统显式文件发送。
- 设置窗口必须覆盖常规、网络、TLS、日志、文件传输目录与启用开关。
- 托盘使用 Win32 `Shell_NotifyIcon` 最小 interop；不要为一个托盘图标引入 UI 框架。
- 本地化使用 `.resw`，至少 `en-US` 与 `zh-Hans`；切换语言后立即重建资源绑定并验证不崩溃。
- Windows 11 高 DPI、多显示器、键盘导航、AccessKey、Narrator 与高对比度必须进入 UI 回归。

官方窗口与本地化参考：

- [AppWindow 窗口管理](https://learn.microsoft.com/en-us/windows/apps/develop/ui/manage-app-windows)
- [WinUI 3 本地化](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/localize-winui3-app)

### 4.2 控制通道与 TLS

- TCP 控制通道使用 `TcpClient`/`TcpListener`。
- TLS 使用 `SslStream`，不得先明文 ready 再仅在 UI 显示锁图标。
- 从现有 PEM 读取证书和私钥并构造 `X509Certificate2`；不要静默写入系统根证书存储。
- 客户端固定校验 TrustedServers 指纹；服务端按设置校验 TrustedClients 指纹。
- 首次未知指纹只能通过主线程确认对话框进入信任库；拒绝必须 fail closed。
- 指纹比较使用固定时间比较；日志不得打印私钥或完整认证材料。

参考：[SslStream](https://learn.microsoft.com/en-us/dotnet/api/system.net.security.sslstream?view=net-10.0)

### 4.3 输入捕获与注入

服务端捕获：

- 在独立消息循环线程安装 `WH_KEYBOARD_LL` 与 `WH_MOUSE_LL`。
- hook 回调只做最小事件复制并立即 `CallNextHookEx`，协议发送放到队列。
- 正确区分本机活动屏幕与远端活动屏幕，避免把注入事件重新捕获形成回路。
- 边缘切屏必须使用虚拟桌面坐标与每显示器 DPI，验证负坐标显示器。

客户端注入：

- 使用 `SendInput` 注入键盘、移动、按键和滚轮。
- 绝对鼠标使用 `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`，坐标统一钳位到 0…65535。
- 补齐左右修饰键、Forward Delete、Home、End、PageUp、PageDown、F1～F12、标点和扩展键。
- 离开屏幕、断线或失败时释放所有按下的修饰键。
- 明确处理 UIPI：普通权限进程不能向更高完整性进程注入；UI 必须显示真实失败状态，不能继续显示“可控制”。

官方限制：

- [SetWindowsHookEx](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowshookexw)
- [SendInput 与 UIPI](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput)

### 4.4 文本剪贴板

- 使用一个 `NativeClipboardHost` 在 STA 消息循环中统一处理 `AddClipboardFormatListener`/`WM_CLIPBOARDUPDATE`、读取、写入、回声抑制与 OLE 对象寿命；WinUI 页面不得分别订阅文本和文件事件。
- 每个本地 clipboard generation 只读取一次并按文件优先分类：存在 `CF_HDROP`/Shell 文件对象时发布文件快照，否则发布文本快照。
- Windows 本地优先读取/写入 `CF_UNICODETEXT`。
- InputLeap DCLP 网络 payload 必须逐字节对齐原版：格式 `0` 是文本；格式 `1/2/3` 分别属于原版 HTML/bitmap/PNG，不得继续解释为 ASCII/UTF-16BE/UTF-8。
- 仅在协商版本恰为原生重构 1.7 时接受历史格式 `3` UTF-8；1.8 及原版 1.6 以下使用格式 `0`。
- 收到 `text + ILFC` 时必须优先安装延迟文件对象，不能先写文本再用文件覆盖。
- 所有长度、最大剪贴板尺寸、畸形 payload 与未知格式跳过均复用 macOS `ClipboardPayloadTests` 字节 fixture。

### 4.5 文件与文件夹延迟粘贴

#### Windows 作为复制源

1. 从系统剪贴板读取 `CF_HDROP`，只解析文件/目录路径和元数据。
2. 对 1.8 peer 在一个 DCLP 中发送格式 `0` 文件名文本与 `ILFC` offer；对 1.7 peer 保留 DFCB `offer`；对 1.6 及以下只发格式 `0` 文件名文本。此时不读文件内容、不压缩目录、不建立 QUIC 文件连接。
3. 收到匹配 `request` 后：
   - 普通文件直接流式发送；
   - 目录才在 `%LOCALAPPDATA%\InputLeap\Cache\Outgoing\<transferId>` 创建 ZIP；
   - ZIP 必须只含一个与 offer 名称相同的顶层目录；
   - 拒绝 reparse point/符号链接和不安全路径；
   - QUIC 成功、失败或取消后立即删除 Outgoing 临时目录。

目录压缩使用 `System.IO.Compression`，不引入第三方库。

#### Windows 作为粘贴目标

1. 1.8 从 DCLP `ILFC` 取得 offer，1.7 从 DFCB 取得 offer；两者进入同一个专用 STA 剪贴板所有者，创建 COM `IDataObject` 并调用 `OleSetClipboard`。
2. 对 Explorer 提供延迟 `CF_HDROP`；不要在收到 offer 时立即请求文件。
3. 只有 Explorer 粘贴并调用 `IDataObject.GetData(CF_HDROP)` 时才发送 DFCB `request`。
4. 普通文件接收到 `%LOCALAPPDATA%\InputLeap\Cache\Incoming\<transferId>` 后返回其完整路径。
5. 目录 ZIP 完成哈希校验后：
   - 解压前验证唯一顶层目录、拒绝绝对路径、`..`、reparse point/符号链接；
   - 解压到该 transfer ID 的缓存目录；
   - `CF_HDROP` 返回解压后目录路径；
   - Explorer 自己将该目录复制到用户实际选择的粘贴位置。
6. 系统剪贴板替换时只撤销尚未请求的旧 offer；Explorer 已调用 `GetData`/`StartOperation` 的事务必须继续到 `EndOperation`、明确 cancel、失败或断线，不能同步 dispose/join OLE STA。
7. 连接断开或 cancel 时唤醒所有等待者；不得留下永久阻塞的 STA/COM 调用。
8. Incoming 缓存至少保留到 Explorer `EndOperation`；事务完成后清理，启动时再清理陈旧残留。

`OleSetClipboard` 原生提供延迟呈现；长传输需要实现 `IDataObjectAsyncCapability` 并在首个里程碑就用 Explorer 真机验证，避免在 COM STA 上长时间假死。`CF_HDROP` 的数据必须是现存文件/目录的完整路径：

- [OleSetClipboard 延迟呈现](https://learn.microsoft.com/en-us/windows/win32/api/ole2/nf-ole2-olesetclipboard)
- [CF_HDROP 文件系统对象格式](https://learn.microsoft.com/en-us/windows/win32/shell/clipboard)
- [IDataObjectAsyncCapability](https://learn.microsoft.com/en-us/windows/win32/api/shldisp/nn-shldisp-idataobjectasynccapability)
- [.NET ZIP 安全解压边界](https://learn.microsoft.com/en-us/dotnet/api/system.io.compression.zipfileextensions.extracttodirectory?view=net-10.0)

不要用“监听 Ctrl+V”代替剪贴板延迟呈现：右键粘贴、Explorer 菜单粘贴和其他 Shell 目标同样必须触发。

### 4.6 QUIC

- 使用 .NET 10 的 `System.Net.Quic`；该 API 从 .NET 9 起已稳定，Windows 端底层使用 MsQuic。
- ALPN 固定为 `inputleap-file`。
- 同一份证书身份和 SHA-256 pinning 用于 QUIC 双向认证。
- manifest 与消息枚举必须和 Swift 编码互通。
- 单文件流式读写、64 KiB chunk、严格 offset、最大尺寸、30 秒 idle、临时文件原子提交和失败清理必须对称。
- QUIC 不可用时只禁用文件传输并给出明确状态，不影响已建立的键鼠控制通道。

参考：[.NET QUIC 支持](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/quic/quic-overview)

## 5. 建议解决方案结构

```text
InputLeap.Windows.sln
├─ src/
│  ├─ InputLeap.Protocol/       # 消息、帧、DFCB 契约，无 Win32 依赖
│  ├─ InputLeap.Core/           # client/server 状态机、TLS、QUIC、布局
│  ├─ InputLeap.Windows/        # Win32/COM 输入、剪贴板、缓存、证书适配
│  └─ InputLeap.WinUI/          # WinUI 3 页面、窗口、菜单、资源与 AppModel
└─ tests/
   ├─ InputLeap.Protocol.Tests/
   ├─ InputLeap.Core.Tests/
   ├─ InputLeap.Windows.Tests/
   └─ fixtures/                 # 与 Swift 共用的线协议 fixture
```

不要预先创建接口/工厂体系。只有 Protocol、Core、Windows adapter、WinUI 四个实际边界；每个边界先以具体实现完成，再在出现第二个真实实现时抽象。

## 6. 分阶段实施与提交规则

每个编号项是一个可独立回滚的提交；对应测试必须和实现同提交。

### Phase 0：oracle 与工程基线

1. 固定 Windows 原版 InputLeap 版本、截图、菜单、默认值和行为清单。
2. 完成 `DESIGN.md` 访谈、创建和 lint。
3. 创建 C#/.NET 10、WinUI 3、Windows App SDK 2.2 solution，固定 SDK。

验收：空应用可在 Windows 11 x64 启动，窗口/菜单壳与 oracle 的信息架构一致。

### Phase 1：协议

1. 移植数值读写、消息模型和 packet filter。
2. 导入 Swift wire fixtures。
3. 移植 DFCB offer/request/cancel 与 ZIP 目录约束。

验收：C# 生成的帧可被 Swift 解码，Swift fixture 可被 C# 逐字节解析。

### Phase 2：控制通道

1. 客户端握手、状态、CALV、flatline、重连。
2. 服务端多客户端隔离和版本能力。
3. `SslStream` 双向认证、指纹信任和首次确认。
4. DSOP、屏幕尺寸与 5×3 邻接布局。

验收：Mac server ↔ Windows client、Windows server ↔ Mac client 都达到 ready；非法帧、失联和未信任证书均 fail closed。

### Phase 3：输入

1. Windows 键码双向表。
2. `SendInput` 注入与 modifier 释放。
3. 低级键鼠 hook 与屏幕边缘切换。
4. 多显示器、负坐标、DPI 与 UIPI 状态。

验收：第 8 节输入矩阵双向通过，无重复捕获、卡键或坐标溢出。

### Phase 4：剪贴板与文件

1. 原版格式 `0` 文本、1.7 历史格式 `3` 和 1.8 `ILFC` 原子快照互通。
2. 保留传统“Send File…”单文件入口。
3. 单一 STA `NativeClipboardHost` 统一文本、文件、回声抑制和 OLE 对象寿命。
4. QUIC mTLS、流式传输和 transfer ID 缓存。
5. OLE 延迟 `CF_HDROP` 单/多文件与 `IDataObjectAsyncCapability`。
6. 请求触发的目录 ZIP、传输、验证、解压和 Explorer 粘贴。
7. 剪贴板替换保留请求中事务，以及 cancel、断线、源消失、缓存清理和异常恢复。

验收：没有粘贴动作就没有文件数据或 ZIP；Explorer 右键粘贴、菜单粘贴、Ctrl+V 均只触发一次请求。

### Phase 5：WinUI 3 完整 UI

1. 主窗口、角色选择、启动/停止和真实状态。
2. Server Configuration 网格与热键。
3. Settings、日志、About、菜单、托盘。
4. 文件传输开关/目录设置。
5. en-US/zh-Hans 运行时切换。
6. 高 DPI、键盘、Narrator、高对比度。

验收：逐窗口与 oracle 截图/操作清单比对；语言切换不退出、文本左对齐且垂直间距紧凑一致。

### Phase 6：发布与互通封板

1. x64/ARM64 self-contained 构建。
2. Windows Defender Firewall 首次监听说明和规则验证。
3. 可选 MSIX 构建，复测 hook、OLE、证书和后台行为。
4. 完成 Windows ↔ macOS 双向长时测试和故障注入。

验收：第 8 节全部通过，建立 Windows 对应 `bugunfix.md`，无未评估高风险项。

## 7. 一改动一提交约束

- 一个提交只解决一个缺陷或一个可独立验收的功能。
- 测试与其实现同提交，不使用后续“补测试”隐藏不完整改动。
- UI 布局、协议、输入、TLS、QUIC、文件夹粘贴不得混在同一提交。
- 每个提交前运行目标测试；每个 Phase 结束运行全套测试和 Release 构建。
- 不提交证书私钥、用户指纹库、缓存文件或本机路径。
- 不修改 macOS 协议行为来迁就未完成的 Windows 实现；需要协议升级时先增加跨语言 fixture 和版本协商。

## 8. 最终对称验收矩阵

| 类别 | Mac → Windows | Windows → Mac | 必须验证 |
|---|---:|---:|---|
| Client/server ready | ✓ | ✓ | TLS/非 TLS 设置结果、真实锁状态 |
| 首次证书信任/拒绝 | ✓ | ✓ | 接受持久化、拒绝 fail closed |
| 自动重连/flatline | ✓ | ✓ | 拔网、进程崩溃、静默黑洞、锁屏/睡眠恢复 |
| 鼠标移动/按键/滚轮 | ✓ | ✓ | 多显示器、负坐标、DPI |
| 修饰键拖拽 | ✓ | ✓ | Shift/Ctrl/Alt/Super，无卡键 |
| 导航/功能/标点键 | ✓ | ✓ | Delete/Home/End/Page/F1～F12 |
| 文本剪贴板 | ✓ | ✓ | 原版格式 `0`、1.7 格式 `3` 兼容、大小上限、未知格式 |
| 原子文件 offer | ✓ | ✓ | 1.8 `text + ILFC` 只产生一次系统剪贴板发布 |
| 传统 Send File | ✓ | ✓ | 不经过剪贴板，目标目录设置生效 |
| 延迟单文件 | ✓ | ✓ | 不粘贴不传；粘贴后 hash 一致 |
| 延迟多文件 | ✓ | ✓ | 顺序、同名、部分失败、cancel |
| 延迟文件夹 | ✓ | ✓ | 嵌套、Unicode、空目录、只在请求后 ZIP |
| ZIP 安全 | ✓ | ✓ | `..`、绝对路径、额外顶层、符号链接/reparse point |
| Explorer/Finder 操作 | ✓ | ✓ | 快捷键、右键菜单、菜单栏粘贴 |
| 请求中替换剪贴板 | ✓ | ✓ | A 已请求后复制 B：A 完成，B 保持当前，无 UI/桌面阻塞 |
| UI/语言 | N/A | Windows | 紧凑竖版、菜单、zh-Hans、不崩溃 |
| 长时稳定性 | ✓ | ✓ | 8 小时、重复切屏、重复剪贴板、缓存可控 |

## 9. 完成定义

Windows 原生端只有同时满足以下条件才可称为“功能全部 OK”：

1. 所有协议和安全边界都有可运行测试。
2. Debug/Release、x64/ARM64 均构建成功。
3. Windows 11 真机上完成 Explorer、输入、托盘、语言和 DPI 验收。
4. macOS ↔ Windows 双向矩阵全部通过。
5. 已知问题全部进入 Windows `bugunfix.md` 并逐项评估，没有“待核验”被当作完成。
6. 每项改动均有独立提交，可按功能逐项回滚。

## 10. 待对齐任务 WIN-10：Windows 锁屏/睡眠后的 TLS/QUIC 恢复（P0）

### 当前评估

- macOS 基线提交为 `34245be`：应用自有临时 keychain 在睡眠后会锁定，因此在每次控制 TLS 和 QUIC 握手前解锁该 keychain。
- Windows 当前通过 `X509CertificateLoader.LoadPkcs12(..., PersistKeySet | Exportable)` 导入私钥，并由页面级 `_tls` 同时供 `SslStream` 和 `System.Net.Quic` 复用。Windows 没有需要照搬的 macOS 临时 keychain 解锁 API。
- 现有自动重连实现会复用同一份 `ControlTlsConfiguration`，但尚未完成 Windows 11 锁屏和真实睡眠后的双通道真机验收，因此本项仍为“待对齐”，不能按代码形似直接关闭。

### 另一线程执行顺序

1. 先增加最小回归：同一个 `ControlTlsConfiguration` 连续完成“TLS 建连 → 断线 → TLS 重连”，随后用同一身份完成一次 QUIC mTLS 传输。
2. 在 `10.1.1.x` 直连网段分别执行两组真机测试：
   - Windows 客户端达到 Ready 后 `Win+L` 锁屏至少 5 分钟，再解锁；
   - Windows 客户端达到 Ready 后进入真实睡眠/Modern Standby，再恢复。
3. 每次恢复后验证：控制通道按现有 1 秒重试策略自动回到 Ready；Mac ↔ Windows 指针切屏、键盘、纵向/横向滚动正常；传统 Send File 和延迟文件/文件夹粘贴均能完成。
4. 同时确认：不出现系统证书/私钥密码弹窗；已信任对端不再次询问信任；Explorer、桌面、任务栏和 InputLeap UI 不阻塞。
5. 只有真机或回归失败时才修改生产代码，并修复到共享的证书生命周期或控制连接恢复边界；不得增加 UI 定时器掩盖底层失联。

### 实现边界

- 复用现有 `ControlTlsConfiguration.FromPem`、`TlsStream`、`QuicFileTransferReceiver` 和 `QuicFileTransferSender`，不新增证书管理抽象或依赖。
- 不改成 `EphemeralKeySet`：现有验证已证明它会使 Windows Schannel 客户端证书认证在 `AcquireCredentialsHandle` 返回 `0x8009030D`。
- 不预先增加 `SystemEvents.SessionSwitch`、`PowerModeChanged` 或每次握手重载 PEM；只有真机证据证明现有 socket/证书生命周期无法恢复时才采用最小根因修复。
- 若需要生产修复，测试与实现放在同一个独立提交；不得与 UI、滚动或文件协议改动混交。

### 完成证据

- 记录两组真机测试的锁屏/睡眠时间、恢复到 Ready 的耗时、双方 `10.1.1.x` 地址和 TLS/QUIC 日志。
- Windows 全量测试通过（当前基线 97/97，后续以实际新增后的总数为准），Release 构建 0 warning / 0 error。
- Mac → Windows 与 Windows → Mac 各完成一次恢复后的延迟文件和文件夹粘贴，SHA-256 一致，且键鼠流转延迟没有可感知退化。

## 11. 待对齐任务 WIN-11：Windows 原版跨屏位移生命周期（P0）

### 当前基线

- macOS 基线提交为 `53ba5ec`：已删除自造 cursor lock 状态，并按 InputLeap `v3.0.2` `OSXScreen` 恢复 `isOnScreen`、`enter/leave`、主屏绝对位移与副屏相对位移的双事件分流。
- Windows 不得照抄 Core Graphics API 或 Mac 的延迟回中时机；必须以同一版本的 `MSWindowsScreen::{enter,leave,onMouseMove,warpCursor,warpCursorNoFlush}` 为唯一平台 oracle。
- 当前仓库不含 Windows 原生实现，本节是交给 Windows 线程的待实施任务，不代表 Windows 已完成修复。

### 另一线程执行顺序

1. 审计 Windows 捕获层和会话层，删除所有不对应原版 `m_isOnScreen`、message mark 或 PRE/POST_WARP 的自造锁定、`ClipCursor`、事件节流及重复屏幕状态。
2. 在捕获边界保留两类事件：
   - 本机活动时发送绝对 `PRIMARY_SCREEN_MOTION_ON_PRIMARY`；
   - 远端活动时发送相对 `PRIMARY_SCREEN_MOTION_ON_SECONDARY`；
   会话层分别处理并拒绝方向错误的陈旧事件，不得根据当前 active screen 重新解释同一混合 payload。
3. 逐项移植原版 Windows 生命周期：
   - `canLeave()` 先用 `GetCursorPos` 验证安全桌面允许离屏；
   - `leave()` 立即通过 `warpCursor` 回到主屏中心，推进 message mark，并把低级 hook 从 jump-zone watch 切到 relay；
   - `enter()` 恢复 jump-zone watch、推进 mark，并恢复本机按键状态；
   - `warpCursorNoFlush()` 必须按 PRE_WARP → `SetCursorPos` → yield → POST_WARP 排序；
   - `warpCursor()` 清除 warp 前后的旧输入消息并保存下一次 delta 的基准位置；
   - `onMouseMove()` 先执行 mark/零位移过滤，远端状态下回中、过滤半屏伪位移，再发送真实相对 delta。
4. 屏幕几何必须与原版一致：伪位移过滤使用 `SM_X/Y/CX/CYVIRTUALSCREEN` 的虚拟桌面范围，回中使用主屏 `SM_CXSCREEN/SM_CYSCREEN` 中心；覆盖负坐标和 per-monitor DPI。
5. 先写会失败的最小回归，再实现生产修复：
   - 一次越界后连续多条真实 delta 均逐条产生 `DMMV`；
   - PRE/POST_WARP、旧 mark 和半屏伪位移均不产生远端移动；
   - 主/副屏两类陈旧事件被双向拒绝；
   - 返回本机后 Explorer、桌面、任务栏、右键和快捷键立即可用。
6. 在双方均为 `10.1.1.x` 的真机环境完成 Windows server → Mac client 与 Mac server → Windows client 两个方向的连续跨屏、快速往返、多显示器和拖拽复验。

### 实现边界

- 不使用 `ClipCursor` 或全桌面透明窗口模拟冻结；原版 Windows 依赖 hook relay、回中和 warp message 标记。
- 不把 Mac 的 HID tap、Core Graphics suppression interval 或“下一条事件才回中”复制到 Windows；两端对齐的是协议语义和状态边界，不是平台 API。
- 以安装版本对应的 `v3.0.2` 为准，不使用 reference HEAD，也不新增第三方 hook/输入依赖。
- 测试、实现和 Windows `bugunfix.md` 记录放在同一个独立提交，不与滚动、文件传输、TLS 或 UI 改动混交。

### 完成证据

- 提交中能逐项映射原版五个函数，且不存在旧自造锁定状态或混合位移 payload。
- Windows 全量测试及 Release x64/ARM64 构建通过；记录实际测试总数和提交号。
- 真机连续移动不少于 2 分钟无卡顿、无漏步、无本机指针逃逸；往返切屏后桌面和任务栏无阻塞。

## 12. 待对齐任务 WIN-12：统一剪贴板与请求中延迟粘贴事务（P0）

### macOS 已落地基线

- `914830c`：DCLP 文本逐字节恢复原版格式 `0`，格式 `3` 只作为协商 1.7 的历史兼容。
- `7383731`：协议升级到 1.8；DCLP 私有格式 `ILFC` 携带现有 `FileClipboardOffer`，DFCB 只保留 request/cancel 与 1.7 offer。
- `bf9bce7`：一个剪贴板所有者统一同一 generation 的文本/文件分类、远端安装与回声抑制。
- `a1f0994`：系统剪贴板替换只退休未请求 offer；请求中事务保留到原生 provider 完成、cancel、失败或断线。

Windows 必须对齐这些协议语义和状态边界，但继续复用现有 `NativeClipboardListener`、`WindowsTextClipboard`、`DelayedFileDropClipboard`、`LazyFilePasteCoordinator` 与 OLE STA 代码；不得重写已工作的 COM/QUIC 底层。

### 独立提交顺序

#### WIN-12.1：DCLP 1.8 字节编解码

1. 将当前协议 minor 升到 `1.8`，另设 DFCB 最低 minor `1.7`。
2. 复用现有 reader/writer，实现：
   - `0`：原版 UTF-8 文本；
   - `0x494C4643`：`ILFC`，内容为现有 `FileClipboardMessage.offer` 编码；
   - 未知格式完整跳过；
   - 格式 `3` 仅在协商 minor 恰为 `7` 时按历史 UTF-8 接受/发送。
3. 1.8 发送 `text + ILFC`；1.7 发送旧 DFCB offer；1.6 及以下只发送格式 `0` 文件名文本。
4. 直接移植 Mac 的 byte-exact、round-trip、unknown format、1.7 opt-in、malformed 和 atomic offer fixture。

验收：C# 与 Swift 对同一 payload 逐字节一致；原版 3.0.2 文本双向互通。

#### WIN-12.2：单一 STA 剪贴板所有者

1. 在现有隐藏窗口/STA 边界建立一个具体 `NativeClipboardHost`；不要先建接口、工厂或第二个消息循环。
2. 它统一拥有：
   - `WM_CLIPBOARDUPDATE`；
   - 一次 generation 的文本/文件读取与文件优先分类；
   - 本地回声 token；
   - 远端文本写入；
   - `DelayedFileDropClipboard` 的安装/替换；
   - 当前 clipboard snapshot。
3. 删除 `MainPage` 中独立 `async void` 文本/文件 fan-out；一个本地 generation 只能发布一个 DCLP 快照或一个 1.7 降级 offer。
4. 远端 `text + ILFC` 必须一次决策：启用文件传输时安装 OLE 文件对象；禁用时只写文本 fallback。禁止先 `SetText` 再 `OleSetClipboard`。

验收：Explorer 复制一个文件只产生一个逻辑 publication；纯文本继续双向同步；WinUI 页面不再直接协调两个系统剪贴板 writer。

#### WIN-12.3：`IDataObjectAsyncCapability` 请求中事务寿命

1. 分离 `CurrentClipboardSnapshot` 与 `ActivePasteTransaction`：
   - 替换系统剪贴板立即撤销未请求 offer；
   - `GetData`/`StartOperation` 已开始的 transaction 保留 resolver、缓存、QUIC task 和 OLE data object；
   - `EndOperation`、明确 cancel、失败或 peer disconnect 才终止并清理。
2. `SetAsyncMode(true)` 后，`StartOperation` 只能标记并启动一次请求；重复 `GetData` 不得重复发 DFCB request。
3. 剪贴板替换时不得同步 `Dispose` 并 `Join` 仍在 async operation 的 OLE STA；先撤销当前 ownership，transaction 自持有到 `EndOperation`。
4. Incoming 文件/解压目录保留到 `EndOperation`；Outgoing ZIP/任务在已请求后即使用户复制新内容也继续完成。

验收回归：

- offer A 未粘贴，复制 B：A 不传输，B 成为当前。
- Explorer 已请求 A，随后复制 B：A 仍完成到原粘贴目标，B 保持当前 clipboard。
- provider/OLE 完成早于 QUIC 到达：等待者最终取得 A，不返回空路径。
- cancel/失败/断线：等待者及时唤醒，STA、缓存和 task 全部释放。

#### WIN-12.4：对称文档与物理验收

1. 更新 Windows `bugunfix.md`，记录旧的双 writer、错误格式编号和同步 OLE 清理根因。
2. 全量测试与 Release x64/ARM64 构建通过，记录实际总数和提交号。
3. 双方固定在 `10.1.1.x` 直连网段，完成：
   - Mac `⌘C` 文件/文件夹 → Windows Explorer `Ctrl+V`、右键粘贴、菜单粘贴；
   - Windows Explorer 复制文件/文件夹 → Mac Finder `⌘V`；
   - 纯文本双向复制；
   - 大文件传输期间连续键鼠、滚轮和触控板输入无可感知卡顿；
   - “A 已请求后复制 B”双向场景；
   - Explorer 桌面、任务栏和右键操作始终可用。

### 强制实现边界

- Windows 本机所有命令只使用 PowerShell 7：`pwsh.exe -NoLogo -NoProfile`；不得调用 Windows PowerShell 5.1 或 CMD。
- 不新增兼容层、第二套文件元数据、第二条传输协议或 Ctrl+V hook。
- 不修改 Mac 1.8 wire contract 迁就 Windows 实现；差异必须在协商降级边界处理。
- WIN-12.1～12.4 一项一提交，每项测试与实现同提交；不得把协议、OLE 生命周期和 WinUI UI 混成一个提交。
