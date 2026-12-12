# 进度

- 2026-12-09：完成 Windows 工具链、iwmeiUI、现有 C# 根因侦察；确定 Rust Agent + C++ iwmeiUI、预取 CF_HDROP、单实例交接、布局保持原貌。
- 2026-12-09：建立 `win32/` Rust workspace 与 `il-proto` 协议核心；加入 iwmeiUI 子模块与 UI 壳；旧 C# 迁入本地 `reference/csharp/`。
- 2026-12-09：iwmeiUI demo 在 Windows 构建并通过 smoke；`win32` UI 壳在 Session 0 启动成功；Rust `il-proto` 17 项测试通过。UI 的 Session 2 可视化验证受 SSH/Session 0 隔离阻塞，等待 SYSTEM/WTS 启动通道或后置。
- 2026-12-09：Task Scheduler 交互启动方案成功；新 UI 在用户桌面截图确认布局。M0 基础工程可交付，下一步清理诊断代码/迁移旧 C# 后进入 M1 Agent 常驻。
- 2026-12-09：主界面与设置页按 MirrorageWin 模式完成视觉复刻：Acrylic 透明、原生 caption + MingCute 图标、4px 紧凑卡片/输入、左侧 InputLeap/帮助；服务器配置页与标题栏下拉菜单待补。
- 2026-12-09：M1 Agent 骨架落地：Rust 单实例互斥、隐藏窗口、MingCute 托盘图标、打开 UI/退出菜单、日志；`--self-test` 与双实例互斥在 Windows 实测通过。下一步 M2 控制/TLS。

- 2026-12-10：M2 控制面客户端完成：TLS pinning、Hello/DSOP、CALV 心跳、断线 1 秒重连；Windows 实机连 mac Server 达到 ready，双向文本剪贴板验证。
- 2026-12-10：M4 文件传输主链路完成：QUIC 24801 mTLS 接收/发送、SHA-256、临时文件、ZIP 目录；mac→Windows offer 立即预取，全部就绪后才写真实 CF_HDROP。实机复制 `docs/protocol.md` 验证成功，Explorer 不再等待网络；取消/本地覆盖会清理预取目录。
- 2026-12-10：WIN-14 客户端侧修复：输入注入改为不可变桌面边界/DPI 快照；隐藏窗口监听 WM_DISPLAYCHANGE/WM_SETTINGCHANGE，重新发布 Info，注入不再每事件重读系统边界。
- 2026-12-10：Windows Server 骨架：TLS 控制监听、Hello/QueryInfo/Info/DSOP、KeepAlive、客户端管理、屏幕网格邻接、低层键鼠 hook + warp/mark、剪贴板与文件预取复用；实机验证 24800/24801 监听与 hook 安装。未做安全桌面/服务接管与真机跨屏验收。
- 2026-12-10：旧 C# `src/`、`tests/`、solution、Directory.* 移入本地 `reference/csharp/`，仓库不再跟踪旧实现。

- 2026-12-10：实机验证 Windows 作为 Server 的控制面：本机 `--test-control` 完成 TLS、HelloBack、QueryInfo/Info、DSOP ready；`24800` TCP 与 `24801` UDP 监听、低层 hook 安装均确认。mac 作为 Client 的跨屏/剪贴板真机验收仍待做。
- 2026-12-10：实机验证 Windows→mac 文件发送：Windows 剪贴板中的文件在 mac 请求后经 QUIC 发送并被 mac 接收（transferID 对应缓存文件），SHA-256 校验通过。
- 2026-12-10：`build.ps1` 全量构建通过（Rust 17 项测试 + UI/Agent）；构建开始前自动停止运行中的 Agent，避免 exe 占用。

- 2026-12-10：单实例 Agent 改为登录时以 Highest 权限启动（开发机 Task Scheduler 验证 elevated=true），普通/提升应用由同一 owner 控制；UI 通过 Explorer 以普通权限启动，避免继承管理员。安全桌面（Winlogon）内的键鼠注入仍需后续服务/worker。
- 2026-12-10：减少工作区外残留：构建脚本先停止 Agent；不再在启动时创建空接收目录；临时验证文件与 D 盘构建残留已清理。

- 2026-12-10：M1 IPC 完成：命名管道 `\\.\pipe\InputLeapAgent` 支持 status/get_settings/save_settings/restart；设置写回保留未知字段并做原子替换；`restart`/带 restart 的保存在进程内由 supervisor 切换角色，不再退出进程或被 Task Scheduler Job 连带杀掉。实测状态、设置读取、保存+重启、重连全部通过。
- 2026-12-10：QUIC/输入捕获改为 broadcast，supervisor 常驻复用 QUIC receiver 与低层 hook，避免重启时端口/hook 冲突；服务端 accept loop 加 AbortOnDrop，角色切换会释放监听。

- 2026-12-10：IPC 增补 `tools/ipc-role-switch.ps1`；实测 client→server→client 在线切换，24800 监听、capture hook 启停、控制重连均正常。IPC 设置校验新增 3 项 Rust 测试。

- 2026-12-10：UI 主界面接线：后台线程轮询 `text_status`，状态灯/状态文案实时更新；启动时从 Agent 状态填充角色、屏幕名、服务器 IP；重新加载/开始/停止通过 `set_fields` 保存并在线重启。命名管道安全描述符限制为当前用户 SID + SYSTEM/Administrators，中等完整性 UI 可直接连接（实测截图“已就绪”）。
- 2026-12-10：设置补 `Enabled` 与 legacy Left/Right/Up/Down 屏幕名迁移；剪贴板总开关生效；`set_fields` 保留 settings.json 未识别字段。

- 2026-12-10：WIN-13 后端落地：`InputLeapSecure` Windows 服务（LocalSystem）复制 SYSTEM 令牌到活动 Console Session，并在 `WinSta0\Winlogon` 启动 secure worker；用户 Agent 通过命名管道转发 Enter/Mouse/Key/Leave，worker 在安全桌面 `SendInput`。服务停止会终止 worker；worker 单实例互斥、Agent 500ms 心跳断管重连；服务二进制安装在 ProgramData，避免锁 target/build。实机验证服务/worker/Session 2/管道重连。
- 2026-12-10：`build.ps1` 只停止非 SYSTEM 的 Agent 与 UI，不会误杀服务 worker；服务卸载/重装流程已实机验证。

- 2026-12-10：安全桌面 worker 实机验证：服务停止只映射到 worker 终止，用户 Agent 保留；重启服务后 worker 在 Session 2 启动且日志 `desktop=Winlogon`；Agent 心跳自动重连；`--secure-escape` 测试确认加密桌面 worker 收到并注入按键（`worker first input`）。UAC 弹窗实际点击仍需手工验收。

- 2026-12-10：Rust 状态机审查与收口：输入注入在断线/worker 断开时释放全部按键与鼠标按钮；服务端 peer 移除会停止读任务并维护 ready 状态；IPC 管道异常可重建、托盘“重新加载”接到 supervisor；服务端文件回传使用 TrustedClients；目录 ZIP 补顶层目录并跳过符号链接；secure bridge 断线时不堆积事件；服务升级先停旧服务再替换二进制。`cargo fmt`、`cargo clippy`、21 项测试通过。

- 2026-12-10：UAC 安全桌面实机验收：`mshta` 以普通权限触发 UAC（`consent.exe` 出现在 Session 2），停止用户 Agent 后 `--secure-escape` 连接 Winlogon worker 并发送 Escape；`consent.exe` 消失，worker 日志 `desktop=Winlogon`/`worker first input`。确认远端键鼠可进入 UAC 安全桌面。
- 2026-12-10：文件缓存清理落地：按 7 天保留期清理 UUID 命名的接收/发送缓存目录；未完成文件 offer 30 分钟过期并删除目录。`cargo fmt`/`clippy` 与 22 项测试通过（含 cleanup 单元测试）。
