# 当前状态与开放缺口

> 快照：2026-12-10，版本 3.0.6。命令与测试范围见 [testing.md](testing.md)。

## 1. 已验证基线

- macOS：`swift test` 76/76 通过（2026-12-09）；`CONFIGURATION=release ./build-app.sh` 使用固定本机身份签名通过（v3.0.6）。
- macOS 窗口/托盘：X/隐藏后 Dock 图标消失、应用保持运行、菜单栏图标保留；托盘“显示”恢复 Dock 图标与窗口。构建安装到 `/Applications/InputLeap.app`，仓库无 `.build`/`.app`，LaunchServices 仅注册该路径；签名 designated requirement 与替换前一致。
- Windows：`win32/build.ps1` 全量通过（Rust 28 项测试：协议 17 + Agent 11 + C++ UI/Agent 构建）；Windows 客户端连 mac Server ready，文件预取/回传与在线角色切换实机验证。
- 双端共享 `fixtures/control-wire.txt` 31 条 wire fixture，Swift 与 Rust 测试逐字节一致。
- 真机验收矩阵尚未全部闭环，见 §4。

## 2. 已关闭缺陷索引

完整现象、根因与修复过程见 `.planning/2026-12-09-doc-consolidation/bugunfix-full.md`。

| ID | 问题 | 结论 |
|---|---|---|
| BUG-01 | QUIC 整文件读入内存 | 已修复：流式读取与增量 SHA-256 |
| BUG-02 | QUIC 无对端认证 | 已修复：mTLS + 指纹 pinning |
| BUG-03 | 客户端无保活/不重连 | 已修复：3× 心跳死亡窗口 + 1 秒重连 |
| BUG-04 | 服务端新连接覆盖旧连接 | 已修复：连接级 decoder/peer 隔离 |
| BUG-05 | UTF-16 奇数字节被截断 | 已修复：拒绝奇数字节 |
| BUG-06 | 运行时被撤销辅助功能权限 | 已修复：周期检测并终止会话 |
| BUG-07 | 本机地址读取同步阻塞 | 无需修复：一次性读取约 1 ms |
| BUG-08 | DSOP 解析后未应用 | 已修复 |
| BUG-09 | 非法包长后继续使用坏帧流 | 已修复：连接级格式错误直接断开 |
| BUG-10 | 注入鼠标事件丢失修饰键 | 已修复 |
| BUG-11 | 缺 F1–F12 与标点映射 | 已修复 |
| BUG-12 | QUIC 无 idle 上限/任务悬挂 | 已修复：30 秒 idle + 取消清理 |
| BUG-13 | 屏幕网格未接入输入捕获 | 已修复：捕获、路由、边缘切屏 |
| BUG-14 | 相对坐标越界导致崩溃 | 已修复：钳位 |
| BUG-15 | 缺导航键映射 | 已修复 |
| BUG-16 | 缺历史 ASCII 剪贴板格式 | 已修复 |
| BUG-17 | 临时钥匙串反复索要密码 | 已修复：每次握手前解锁 |
| BUG-18 | 离开 macOS 后本机光标未锁定 | 已修复；待双机连续跨屏复验 |
| BUG-19 | 包目录内部链接导致 Windows 粘贴失败 | 已修复；待双机粘贴复验 |
| BUG-20 | DCLP 文本格式编号不兼容 | 已修复：统一 format `0`，仅 1.7 兼容 `3` |
| BUG-21 | 文本与文件 offer 双通道互相覆盖 | 已修复：1.8 原子 DCLP + 单剪贴板所有者 + 事务寿命 |
| BUG-22 | 已结束 provider 被迟到回调再次触发 | 已修复：写入前退役旧 provider；待复验 |
| EXTRA-01 | QUIC 边界约束缺失 | 已修复：长度/offset/manifest/临时文件 |
| EXTRA-02 | TLS 状态误报 | 已修复：按实际 transport 状态显示 |

## 3. 开放缺口

| 优先级 | 缺口 | 影响 |
|---|---|---|
| P0 | Winlogon 安全桌面已验收 | `consent.exe` 出现后，Winlogon worker 收到远端 Escape 并取消 UAC；worker 确认 `desktop=Winlogon`；服务停止/重启与 Agent 重连正常（WIN-13） |
| P0 | Windows 显示器混合 DPI 仍按单 DPI 快照换算 | 分辨率/排布变化已重建快照并发布 Info；混合 DPI 的多屏仍需逐屏映射（WIN-14 剩余部分） |
| P1 | macOS Client/Server 对 hello `major != 1` 未 fail closed（仅清空 minor，之后仍可进入 ready） | 违反版本不兼容必须拒绝的规则 |
| P1 | 高级设置只存不用 | hotkeys、dead corners、switch delay/double tap、check clients、屏保同步、macOS 剪贴板上限、`heartbeat` 设置均未接入引擎；ClipboardSharingEnabled 已生效 |
| P1 | `CCLP`/`CSEC`/`DFTR`/`DDRG` 只有解码 | 剪贴板所有权、屏保同步、旧文件流未实现；新功能不得依赖 |
| P2 | 自动发现未实现 | macOS `discoveredServers` 恒为空，Windows 无发现逻辑；只能手填 IP |
| P2 | macOS 接收缓存无清理 | `~/Library/Caches/InputLeap/Incoming` 持续累积 |
| P2 | TLS 策略不对称 | Windows 禁止“无 TLS + 文件传输”；macOS 允许明文控制，但 QUIC 仍要求 PEM 身份与对端指纹 |

## 4. 待实机验收（代码已完成）

| 项 | 场景 | 通过标准 |
|---|---|---|
| WIN-10 | Windows 客户端 Ready 后锁屏 ≥5 分钟、真实睡眠后恢复 | 自动回 Ready；键鼠/滚动/收发文件正常；无证书密码弹窗；Explorer/UI 不阻塞 |
| WIN-11 | 双机连续跨屏 ≥2 分钟、快速往返、多显示器、拖拽 | 无卡顿/漏步/本机指针逃逸；返回后桌面与任务栏立即可用 |
| WIN-12 | 双向文件/文件夹：Finder→Explorer 与 Explorer→Finder，含右键/菜单粘贴 | 只请求一次、SHA-256 一致、取消不阻塞；A 已请求后复制 B，A 仍完成 |
| BUG-18/19/22 | 文件夹粘贴后立即复制图片、包目录粘贴、连续混合操作 | 无卡死、无旧 URL 复现、内部链接正常解引用 |

验收用例与勾选方式见 [testing.md](testing.md) 的手工用例表。Windows 实施计划的完整历史见 `.planning/2026-12-09-doc-consolidation/windows-implementation-plan.md`。

## 5. Windows 原生重构（进行中）

- 目标：常驻 Rust Agent（控制/QUIC/剪贴板/输入/托盘）+ C++ iwmeiUI 按需 UI，替代 C#/WinUI。
- 已完成：Rust 单实例/托盘/隐藏窗口/命名管道 IPC（状态、设置读写、在线角色切换）；客户端 TLS 控制面、心跳重连、双向文本/图片/文件剪贴板；QUIC 双向传输与 mac→Windows 后台预取 CF_HDROP；客户端显示边界快照（WIN-14 侧）；Windows Server 控制/网格/低层输入捕获骨架。
- 实机验证：Windows 客户端连 mac Server ready；mac 复制文件后 Windows 无 UI 完成下载并发布，Explorer 不阻塞；Windows→mac 文件在 mac 请求后经 QUIC 发送并被接收。Windows Server 本机 test-control 完成 TLS/握手/ready，24800/24801 监听与 hook 安装确认；尚未做 mac Client 跨屏真机验收。
- WIN-13：控制连接常驻 + `InputLeapSecure` 服务在 Winlogon 桌面拉起 SYSTEM worker；UAC 安全桌面已通过“远端 Escape 取消 consent.exe”实机验收。WIN-14 客户端侧已修复，服务端侧已改为不可变边界快照。
- UI：主界面已接 Agent IPC（状态灯、角色/屏幕名/IP 回填、开始/停止/重新加载）；设置页与服务器配置页仍未接线，标题栏菜单仍是占位。
- Rust 状态审查：输入释放、服务端 peer 生命周期、IPC 重建、文件信任列表/ZIP 安全、secure worker 断连清理、缓存清理/过期已收口；`cargo fmt`/`clippy` 无代码告警，28 项测试通过。
- 待补：UAC 弹窗真机点击验收、服务端真机跨屏验收、设置页/服务器配置页/标题栏菜单与视觉最终复刻。
- 旧 C# 已移入本地 `reference/csharp/`（gitignore），仓库只跟踪新代码。
- 计划与决策：`.planning/2026-12-09-windows-rust-rewrite/task_plan.md`。
