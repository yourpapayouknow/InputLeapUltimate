# 交接文档：延迟文件剪贴板（Windows 端）与现状说明

> 面向接手开发者。本文覆盖：项目结构、构建/部署、已验收能力、**待实现的延迟文件剪贴板规格**、已知坑与测试方法。
> 最后更新：2026-12-12（Mac 服务端 ⇄ Windows 客户端，控制通道 TLS 关的配置下完成验收）

---

## 1. 仓库与构建

| 端 | 工作树 | 说明 |
|---|---|---|
| Windows | `F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate`（自有 git 仓库） | 前端 `win32/ui`（iwmeiUI，C++）、代理 `win32/crates/il-agent`（Rust）、协议 `win32/crates/il-proto` |
| macOS | `/Users/mac/codexproj/InputleapUltimate`（git 仓库，仅 Mac 代码） | `inputleapultimate/`（SPM，SwiftUI + InputLeapCore/Protocol/Platform） |
| 本机 Mac 挂载 | `/Volumes/College/...` = Windows `F:` | 从 Mac 编辑 Windows 侧源码用；构建永远在 Windows 上跑 |

**Windows 构建（在本机 Windows 上，或经 SSH 到 `windows` 主机）**
- 代理：`F:\...\win32\build\build-agent.ps1`（cargo test + release，产物复制到 `win32\build\il-agent.exe`）
- UI：`cmake --build F:\...\win32\build --target InputLeapUI`
- 框架改动：`win32/third_party/iwmeiUI` 是 git submodule；其 `cmake/core-ui-native.patch` 在配置时打入 core-ui，**框架补丁必须写进该 patch 文件**，改 worktree 不生效。

**macOS 构建**：`cd inputleapultimate && ./build-app.sh`（swift build，安装到 `/Applications/InputLeap.app`）

**Windows 安全桌面服务部署**
- 代码在 `il-agent service::install/uninstall`；把 `il-agent.exe` 复制到 `C:\ProgramData\InputLeap\service` 并以服务运行。
- 设置页“安全桌面服务”行有 **“更新服务”** 按钮（一次 UAC）；worker 每 60 秒自比对 `source.txt` 指向的应用目录二进制并自更新——**升级无需用户手动操作**。
- 卸载会删除 `C:\ProgramData\InputLeap`（service 目录 + secure.log），不留残留。

---

## 2. 运行时架构（Windows 端）

```
InputLeapUI.exe (C++/iwmeiUI)  ──创建 Job(kill-on-close)──▶ il-agent.exe (Rust, 托盘)
      │  IPC: 命名管道 \\.\pipe\InputLeapAgent（JSON 行协议）          │
      │                                                        ├─ 捕获钩子 / 注入（client）
      │                                                        ├─ 网络：控制通道 TCP 24800、QUIC 24801
      │                                                        ├─ 剪贴板：独立 I/O 线程 + 可杀辅助进程
      │                                                        └─ 安全桌面：SYSTEM worker（跟随活动输入桌面）
      └────────────── 服务 InputLeapSecure (SYSTEM, session 0) ──▶ --secure-worker（用户会话）
```

关键事实：
- **进程树**：UI 是根；UI 启动时拉起代理进 Job（UI 被杀则代理必死）；关窗（未开“最小化到托盘”）先发 `quit` 优雅退出代理；托盘“退出”后 UI 自动跟随退出。
- **输入**：玩家在 Mac（服务端）CINN/COUT/DMMV 等协议帧，Windows 客户端注入；代理声明 **PerMonitorV2**，协议坐标与注入统一按**物理绝对坐标**（`input.rs::DesktopBounds`）。
- **安全桌面 / 管理员窗口**：当 SYSTEM worker 在线时，**全部输入经 worker 注入**（worker 自己 `OpenInputDesktop`+`SetThreadDesktop` 跟随 Default/Winlogon，每 50ms 节流检查 + 300ms 空闲心跳），从而绕过 UIPI；worker 不在线时才本地注入（降级路径）。停止/断开不再重置光标位置。
- **剪贴板**：`clipboard.rs` 有常驻 I/O 线程；每次序列号变化时 **spawn `il-agent.exe --clipboard-helper <base>` 辅助进程** 读取（2.5s 超时即 kill，随线程死亡系统释放剪贴板锁）；优先级 图片 > 文件 > 文本；CF_DIB 与 .NET `Bitmap`(HBITMAP) 均转 PNG；失败不推进序列号、最多重试 5 次。
- **文件剪贴板（当前实现）**：接收端在 `handle_remote_offer` 里**立即请求全部条目**，QUIC 下载完成（`maybe_publish`）后才 `write_files`（CF_HDROP）上剪贴板；**这就是要替换为延迟剪贴板的部分**。
- **托盘反馈**：`tray_notify()`（NIF_INFO 气泡）——「正在接收 N 个文件…」「N 个文件已就绪，可直接粘贴」「文件接收超时，请重新复制」。

---

## 3. 已验收能力（可作为回归基线）

- UI：紧凑布局、拖拽屏幕网格（移动/交换/垃圾桶删除/双击重命名/新屏拖入）、Mirrorage 风格玻璃材质、无最大化按钮、进程树生命周期。
- 文本/图片剪贴板双向（含截图工具的“图片+文件列表”混合剪贴板按图片优先；.NET HBITMAP 图片）。
- 文件剪贴板双向（Finder 语义下 25 个 21MB 混合文件约 2.5s 全量到达；部分失败可 Cancel 对账发布已到部分）。
- UAC 安全桌面与管理员前台窗口的完整操控；指针位置连续。
- 控制通道可关 TLS（明文 TCP）；文件传输独立走 QUIC+TLS。
- 热键 `{key, actions[]}` 模型（switchToScreen / switchInDirection / lockCursorToScreen）；相对移动、屏保同步、定期检测、死角逐、忽略自动配置等服务器行为协议级验收通过。

**剩余物理验收**（需 Windows 作为服务端 + Mac 作为客户端）：等待后切换（快划不切/停留切）、双击切换（单撞不切/双击切）、不抢前台开关。

---

## 4. 待实现：延迟文件剪贴板（Windows 接收端）

### 4.1 目标行为（上游 InputLeap 语义）
远端（Mac）复制 25 个文件后：
1. Windows 剪贴板**立即**出现这 25 个“虚拟文件”条目（无需等待传输）。
2. 用户立刻 Ctrl+V：资源管理器开始复制，**显示自己的进度条**，每个文件按需拉流。
3. 取消粘贴/某文件失败不影响其余；用户再次粘贴仍可工作（只要 offer 未过期）。
4. 无任何“静默期”；失败有明确 HRESULT 与托盘提示。

### 4.2 推荐技术方案（COM IDataObject 延迟剪贴板）
- **格式**：
  - `FileGroupDescriptorW`（注册格式；兼容旧名 `FileGroupDescriptor`）：HGLOBAL 内存 `FILEGROUPDESCRIPTORW { UINT cItems; FILEDESCRIPTORW[ ] }`，按物品顺序写入 `cFileName`（含扩展名，无路径）、大小、时间、`FD_FILESIZE`（目录加 `FD_ATTRIBUTES`，可选）。
  - `FileContents`（`lindex = 物品序号`）：每次 `IDataObject::GetData(FORMATETC{cfFormat="FileContents", lindex=i})` 返回**该文件字节的 IStream**。最简单可靠：先从对端下载到本地临时文件，再 `SHCreateStreamOnFileEx` 返回文件流（Explorer 负责复制与进度）。追求极致可做流式 IStream，但对端 QUIC 已是流式，工程复杂度高，建议先用“按需全量下载后再返回流”。
  - 同时实现 `IDataObject::QueryGetData/EnumFormatEtc`（`TYMED_HGLOBAL` for descriptor，`TYMED_ISTREAM` for contents）。
- **进程形态（重要）**：Rust 直接手写 COM vtable 成本高，**建议新增一个小型 C++ 帮助进程** `win32/clipboard-filehost/`（CMake，STA 线程 + 消息泵）：
  - 代理收到远端文件 offer → 不立即下载；把清单（offer id、物品 id/名称/大小/是否目录）通过命名管道 `\\.\pipe\InputLeapFileHost` 交给 filehost。
  - filehost 用 `OleSetClipboard(自己的 IDataObject)` 占据剪贴板；**保持进程存活**（承诺方死亡＝粘贴失败），周期性 `GetClipboardOwner` 检查是否仍持有剪贴板，失去所有权（用户复制了别的东西）即退出。
  - `GetData(FileContents, i)` 时：filehost → 代理“下载物品 i”（复用现有 `FileClipboardRequest → QUIC` 通道与 `incoming` 状态机，建议改造为**按需单条**下载路径）→ 代理回传临时文件路径 → filehost 返回文件流。
  - 失败/超时：返回 `DV_E_FORMATETC`/`E_ABORT`；目录物品返回 ZIP 解出的目录流不可行——上游对目录用 `FD_ATTRIBUTES` + 文件列举方式，实现可先只支持单文件，目录走现有“预解压后 HDROP”回退。
- **与代理现有逻辑的衔接**：
  - `handle_remote_offer` 改为：`file_transfer` 开启时 → 启动/复用 filehost，发送清单，`monitor.mark_remote_write()` 防回播；`incoming` 仍记录 offer，但 pending 不再用于“发布前集合”，而是用于 filehost 拉取状态。
  - 90 秒 pending 超时回收逻辑保留，改为“offer 生命周期”；filehost 退出/剪贴板被抢 → 清 incoming 并对未拉取物品向对端发 Cancel。
  - 保留现有“全量预下载后 HDROP”路径作为**回退开关**（设置项或注册表），用于兼容不吃 FileContents 的应用（老式程序只认 HDROP）。
- **测试要点**：Explorer 粘贴显示进度、取消粘贴、25 文件并发拉取、粘贴大文件时取消、连续两次粘贴、粘贴到第三方应用、filehost 被剪贴板更新打断后的自愈。

### 4.3 验收标准
- 复制 25 个混合类型文件（<256MB）后，Windows 剪贴板**≤300ms** 内出现 25 个条目；
- Ctrl+V 在 1 秒内按下也成功，Explorer 显示复制进度；
- 取消/单个失败不影响其余；无卡死、无进程残留；
- 与现有文本/图片剪贴板互不干扰（文本复制会正常顶掉文件条目，filehost 自动退出）。

---

## 5. 已知问题与注意（踩坑记录）

1. **SMB 读写缓存**：从 Mac 挂载点编辑 Windows 源码时，出现过“读-改-写”把先前补丁覆盖的情况。**每次补丁前后都应在 Windows 侧核对文件内容**（`findstr`/`type`），或直接在 Windows 上编辑。
2. **QUIC 并发瞬断**：Mac 端 Network.framework 并发建连偶发 `NWError 57 Socket is not connected`。当前已做：逐项重试 3 次（250ms 间隔）+ 启动错峰 30ms/项 + 失败回 Cancel（Windows 侧 `Cancel` 已会从 pending 移除并尝试发布已到部分）。**可选加固**：Mac 端限制并发 ≤3，或改为单条 QUIC 连接多流（需同步改 Windows `quic.rs` 的 accept/read 循环）。
3. **剪贴板监控是常驻的**（Mac 与 Windows 双侧）。不要在任何断连/失败回调里停止它——历史上 Mac→Windows 剪贴板“运行一段时间后静默失效”就是被 `stopClipboardMonitoring()` 停掉所致；现由 `runState` 门控。
4. **落定去抖**：NSPasteboard 的批量写入可能是渐进的，Mac 侧读取前需要等条目数稳定（现 0.6s + 条目数稳定检测）；否则会只播报前几条。
5. **代理随 UI 退出**：`il-agent` 在 UI 的 Job 里，UI 退出（含被强杀）代理必死。排查“连不上”时先确认代理进程与 `agent.log`，不要信陈旧的 status 结果文件。
6. **测试幻觉清单**：
   - PowerShell `Set-Clipboard -Path` 可能静默不写（看 `GetClipboardSequenceNumber` 是否递增，建议用 `[Windows.Forms.Clipboard]::SetFileDropList`）。
   - 任何读结果文件的脚本，运行前先删旧文件，失败时写 FAIL（历史多次被旧文件误导）。
   - AppleScriptObjC 写文件剪贴板时若进程立刻退出，承诺条目会丢——需常驻属主（Finder 或常驻小进程）。
   - Windows 计划任务与代理可能处于不同会话（`tasklist` 看 Session 列）；跨会话剪贴板互不可见。
   - `mouse_event` 合成输入受显示器/DPI 变化影响，物理验收优于合成。
7. **日志与观测**：
   - Windows：`%LOCALAPPDATA%\InputLeap\agent.log`（带时间戳；`clipboard read/out` 探针、`notify (...)` 托盘气泡、`file offer/published/sent file item`）；服务与 worker：`C:\ProgramData\InputLeap\secure.log`（`worker desktop -> ...`）。
   - Mac：设置 `logToFile=true` 时写文件（当前测试用 `/tmp/il-mac-debug.log`）；关键行：`clipboard monitoring started`、`sharing N file(s)`、`Shared N item(s)`、`Delayed paste attempt/failed/sent`。
8. **配置现状**：Mac 服务端 + Windows 客户端，`enableTLS=false`（控制明文，文件传输 QUIC 自带 TLS），文件传输开启，安全桌面服务已安装（自更新）。

---

## 6. 交接话术（口述版）

> "这套是 InputLeap 的原生重写：Mac 是 SwiftUI 单进程；Windows 是 C++/iwmeiUI 前端 + Rust 代理，前端是进程树根、代理在 Job 里，另有 SYSTEM 安全桌面 worker（跟随活动桌面注入，绕过 UIPI）。剪贴板的文本/图片/文件双向都已验收；文件传输走 QUIC，控制通道 TLS 可关。你要做的是把 Windows 接收文件改成**延迟文件剪贴板**：收到 offer 立刻用 COM IDataObject 把 `FileGroupDescriptorW` + `FileContents(lindex)` 放上剪贴板，用户粘贴时按需向对端拉流，让资源管理器显示自己的进度——规格、进程形态（建议独立 C++ filehost）、与现有 offer/QUIC 的衔接、验收标准和全部踩坑都写在 `docs/handoff-deferred-file-clipboard.md`。构建：Windows 上 `win32/build/build-agent.ps1` 与 cmake 目标 `InputLeapUI`，Mac 上 `inputleapultimate/build-app.sh`；服务升级用设置页‘更新服务’（一次 UAC），worker 会自更新。还有一个可选项：QUIC 并发加固（Mac 侧限并发或单连接多流）。剩余物理验收三项：等待后切换、双击切换、不抢前台。"

---

## 7. 附：关键源码索引

| 功能 | 位置 |
|---|---|
| 剪贴板监控/辅助进程/序列号重试 | `win32/crates/il-agent/src/clipboard.rs` |
| 文件 offer 请求/下载/发布、Cancel 对账、超时 | `win32/crates/il-agent/src/session.rs`（`handle_remote_offer`/`handle_received_file`/`maybe_publish`/`expire_incoming`） |
| 服务器侧文件收发 | `win32/crates/il-agent/src/server.rs` |
| QUIC 收发 | `win32/crates/il-agent/src/quic.rs`（协议辅助 `win32/crates/il-proto/src/quic_wire.rs`） |
| 文件剪贴板线格式（JSON） | `win32/crates/il-proto/src/file_clipboard.rs` ↔ Mac `Sources/InputLeapProtocol/FileClipboardProtocol.swift` |
| 剪贴板线格式（TEXT/BITMAP/PNG/FILE_OFFER） | `win32/crates/il-proto/src/clipboard.rs` ↔ Mac `Sources/InputLeapProtocol/ClipboardPayload.swift` |
| 托盘气泡 | `win32/crates/il-agent/src/main.rs::tray_notify` |
| 安全桌面 worker | `win32/crates/il-agent/src/{secure.rs,service.rs}`（跟随桌面在 `follow_input_desktop`） |
| 注入/坐标 | `win32/crates/il-agent/src/input.rs`（PMv2 + 物理绝对坐标） |
| UI 进程树/生命周期 | `win32/ui/main.cpp`（`ensure_agent_started`/`request_agent_quit`/`apply_agent_status`） |
| Mac 剪贴板监控与懒文件 | `inputleapultimate/Sources/InputLeapApp/AppModel.swift`、`InputLeapPlatform/MacOSPasteboardManager.swift`、`InputLeapApp/LazyFilePasteCoordinator.swift` |

---

## 9. 2026-12-24 稳定性修复

- **QUIC 握手失败**：`quic.rs` 发送端曾硬编码 ALPN `inputleap`，与契约/TLS 配置/Mac 接收端的 `inputleap-file` 不一致，导致 Windows→Mac 文件粘贴时 `TLS alert error 46`。已改为使用 `il_proto::quic_wire::QUIC_ALPN`。
- **多显示器控制死区**：Windows 端 `input.rs` 新增 `DisplayLayout`（`EnumDisplayMonitors` 采集每一块物理显示器，按行列聚类后分别切分协议包围盒并独立拉伸映射到各屏），消除混合高度多屏下包围盒空白区成为不可达死区的问题；Mac 端 `MacOSInputInjector.swift` 增加同构的 `MacOSDisplayLayout`。
- **关闭 UI 导致 Agent 退出**：`main.cpp` 移除 `ui_run()` 结束后的 `request_agent_quit()` 与 `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`；关闭按钮改为直接读取 `settings.json` 的 `MinimizeToTray`（true 隐藏窗口，false 关闭窗口），Agent 始终独立存活；打开设置页与保存设置后都会刷新内存设置缓存，取消回滚不再回到启动时旧值。
