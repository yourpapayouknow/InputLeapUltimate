# Windows 原生重构：Rust Agent + C++ iwmeiUI

状态：M0 基础工程（进行中）
日期：2026-12-09

## 决策

- 只更换实现与 UI 框架，**Windows 界面布局保持现有版本原貌**（标题栏、Server/Client、IP/屏幕名、SSL 指纹、状态栏、Settings、Server Config 3×5 网格）。
- Rust 后台 Agent 是唯一所有者：控制连接、QUIC、剪贴板、输入捕获/注入、托盘、缓存。C++ iwmeiUI 只是按需 UI 进程，关闭 UI 不影响任何高级功能。
- mac→Windows 文件接收改为**收到 offer 后后台预取**，文件/目录就绪后才发布真实 `CF_HDROP`。Explorer 永不等待网络；不使用会阻塞 `IDataObject::GetData` 的 OLE 惰性对象。
- 单实例 Agent：普通/管理员只保留一个输入所有者。启动高权限实例时低权限实例退出并交接；禁止两个 hook owner 并存。
- 旧 C# 移到本地 `reference/csharp/`（gitignore），仓库跟踪新代码。服务/UAC 安全桌面作为后续里程碑，先复现和验证，不靠猜测。
- UI 使用 `iwmeiUI` 的 `windows` 分支；不引入 WinUI / .NET / WebView。

## 四个问题的根因与对应修复

1. **管理员/普通模式抖动**
   - 现状：独立 UI 模式与服务 worker 都可能安装低级 hook/剪贴板监听；admin 与 normal 两个实例同时运行时只有一个能收到输入，UIPI 又阻止低权限 `SendInput` 进入高权限窗口，表现为“有时只有某个窗口能操控”。
   - 修复：命名互斥量 + 单实例交接；Agent 独占 hook；提升权限时旧实例退出，新实例接管控制连接与托盘；普通 Agent 只能控制普通窗口，提升 Agent 可控制普通+提升窗口；安全桌面由服务里程碑负责。
2. **文件复制依赖窗口句柄**
   - 现状：`NativeClipboardListener` 绑定 WinUI 窗口；`MainPage` 关闭时剪贴板监听、延迟 OLE 对象、QUIC receiver 全部销毁。
   - 修复：Agent 使用 message-only 窗口持有剪贴板监听与 QUIC；UI 只是 IPC 客户端。
3. **mac→Windows 粘贴卡死 Explorer**
   - 现状：`DelayedFileDropDataObject.GetData` 同步等待 QUIC 完成；Explorer 的粘贴线程被网络时长/死锁拖住，只能重启 Explorer。
   - 修复：offer 到达即后台下载/校验/解压；全部就绪后发布真实 `CF_HDROP`。未就绪时剪贴板保留文本/提示，不发可阻塞的文件对象。缓存按 generation/TTL 清理。
4. **常驻前台与高内存**
   - 现状：WinUI 3 + .NET + Windows App SDK 常驻，窗口/剪贴板/文件逻辑耦合。
   - 修复：无窗口 Rust Agent + 托盘；UI 按需启动、关闭即退出；目标空闲内存 < 50 MB。

## 目标架构

```text
InputLeapAgent.exe (Rust, 常驻)
├─ control: TCP/TLS 24800, protocol 1.8, keepalive/reconnect
├─ data: QUIC 24801, mTLS, SHA-256, 256 MiB
├─ clipboard: message-only HWND, text/image/CF_HDROP, prefetch cache
├─ input: WH_KEYBOARD_LL / WH_MOUSE_LL, SendInput, DPI/screen routing
├─ tray + named pipe IPC + log/settings
└─ single-instance mutex / elevation handoff

InputLeapUI.exe (C++ / iwmeiUI, 按需)
└─ 复刻现有布局，连接 Agent 的 named pipe；不碰网络/剪贴板/输入
```

## 仓库结构

```text
win32/
├── Cargo.toml                 # Rust workspace
├── crates/il-proto/           # wire codec + fixture tests
├── crates/il-agent/           # 常驻 Agent（后续里程碑）
├── ui/                        # C++ iwmeiUI 前端
├── third_party/iwmeiUI/       # git submodule（windows 分支）
├── CMakeLists.txt
├── build.ps1
└── README.md
reference/csharp/              # 旧 C# 本地参考（gitignore）
```

## 里程碑

| 阶段 | 内容 | 完成标准 |
|---|---|---|
| M0 | Rust workspace、il-proto、iwmeiUI 子模块、UI 壳、构建脚本 | Windows 实机构建通过；fixture 测试通过 |
| M1 | Agent 常驻：单实例、message-only 窗口、托盘、named pipe、设置/日志 | 关闭 UI 后 Agent 仍运行 |
| M2 | 控制面：TLS、握手、DSOP、keepalive、重连；Windows Server 补 CALV | 双端 ready/保活/重连测试 |
| M3 | 输入：hook/inject、DPI、屏幕路由、修饰键；admin/normal 接管 | normal/elevated/安全桌面矩阵 |
| M4 | 剪贴板与文件：文本/图片、预取 CF_HDROP、QUIC、缓存清理 | Explorer 不阻塞；双向粘贴通过 |
| M5 | UI 完整复刻现有布局、设置、3×5 网格、指纹、日志 | 布局对照旧版无信息架构差异 |
| M6 | 服务/UAC 安全桌面、安装、真机验收、替换 Release | 四项问题与奇偶验收全过 |

## 验收重点

- 普通 Agent 控制普通应用；提升 Agent 同时控制普通/提升应用；任何时刻只有一个 Agent/hook owner。
- UI 关闭、Explorer 重启、剪贴板替换、断线/重连后，文本/图片/文件粘贴仍可用。
- mac↔Windows 双向文件/文件夹：只请求一次、SHA-256 一致、取消不阻塞、Explorer 持续响应。
- Agent 空闲内存目标 < 50 MB；UI 关闭后进程退出。
- LaunchServices/Dock 不再出现重复 app；Windows 只注册一个安装路径。

## 环境与已知限制

- Windows：`F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate`，PowerShell 7.6.9、MSVC 14.44、CMake 3.31、Ninja、Rust 1.99.1。
- `C:\Users\yourp\.cargo\bin\cargo.exe`/`rustc.exe` 是 0 字节 shim；构建脚本必须显式设置 `RUSTC`/`RUSTDOC` 到 stable toolchain 的真实路径。
- iwmeiUI windows 分支需要 `reference/core-ui` 子模块；已在 Windows 实机构建并通过 smoke test。
- 预取策略意味着 mac→Windows 复制后需要等待准备完成；未就绪时粘贴不会挂起 Explorer。该取舍优先稳定性。
- UAC 安全桌面需要服务/winlogon 桌面 worker；在 M6 单独验证，不用普通 Agent 猜测实现。

## 新增已知问题（2026-12-09）

### WIN-13：UAC 安全桌面切换重置指针（P0）

- 现象：启动管理员程序弹出 UAC 安全桌面时，mac 侧指针被重置/收回；用户必须重新把指针移入 Windows 才能点击“是/否”，返回用户桌面后再次被重置。
- 根因方向：旧实现切换桌面时 worker 退出并重启，控制连接断开/重连；mac ServerSession 丢失活动客户端，`activeScreen` 回本机，重连后以默认入口坐标发送 `CINN`，导致指针跳回。
- 目标：无论 Default/Winlogon 安全桌面如何切换，远端活动屏幕与指针坐标保持不变；不发送 `COUT`/重新 `CINN`，不触发 mac 侧重置。
- 修复边界：控制连接与屏幕/指针状态必须由跨越桌面切换仍存活的 owner 持有（服务或常驻 Agent）；仅输入捕获/注入 worker 随桌面切换，状态通过共享内存/IPC 交接；重连兜底时必须携带“恢复最后屏幕/坐标”的语义，mac 侧不得无条件把输入收回本机。
- 验收：Windows 指针在远端时触发 UAC、点 Yes/No、取消、连续多次 UAC；每次安全桌面和返回用户桌面后指针位置不跳回 mac；控制连接不重连；键鼠仍作用于正确的 Windows 桌面。

### WIN-14：显示布局/状态变化导致坐标错位（P0）

- 现象：Windows 修改分辨率、DPI、显示器增删或排列后，跨屏指针跳变，出现看不见的移动边界。
- 根因方向：`VirtualDesktopBounds`/DPI 每次事件重新读取，但 mac 侧缓存的是旧 `DINF` 宽高和旧活动坐标；warp mark/边缘判定仍使用旧边界，导致协议坐标与物理坐标错位。
- 目标：显示变化时生成新的不可变边界/DPI 快照，重新发布 `DINF`，在保持逻辑指针位置的前提下重建映射；清空 warp mark 和陈旧注入；服务端接受运行期 `DINF` 更新而不是只依赖握手。
- 验收：远端控制期间修改分辨率/缩放、增加/移除/重排显示器、切换主屏；无跳变、无隐形边界；切屏与绝对/相对移动使用同一快照；多显示器负坐标和混合 DPI 均正确。
