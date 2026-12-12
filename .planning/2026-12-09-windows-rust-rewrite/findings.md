# 侦察记录

## 2026-12-09

- Windows 仓库 `F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate` 停在 `a1d2b90`，落后 mac 本地提交；工作树无 tracked 修改。
- Windows 工具链：PowerShell 7.6.9、MSVC 14.44.35207、CMake 3.31.6-msvc6、Ninja、Rust 1.99.1。
- `.cargo\bin\cargo.exe`/`rustc.exe` 为 0 字节占位；`rustup run stable cargo` 可用，cargo 调 PATH 中的 `rustc` 时触发 OS error 448。显式设置 `RUSTC`/`RUSTDOC` 指向 `C:\Users\yourp\.rustup\toolchains\stable-x86_64-pc-windows-msvc\bin` 后依赖可正常编译。
- iwmeiUI windows 分支（提交 `592fbf9`）是 C++/CMake + 自带 Core UI 子模块（`ghboke/core-ui`）；在 Windows 临时目录完成 clone、submodule、CMake/Ninja build，`iwmeiui-smoke` 通过。
- 现有 C# 问题证据：
  - `NativeClipboardListener` 绑定 WinUI 窗口；`MainPage` 关闭即销毁 clipboard/QUIC/OLE。
  - `DelayedFileDropDataObject.GetData` 执行 `Task.Run(resolvePaths).GetAwaiter().GetResult()`，同步等待 QUIC。
  - 服务 worker 与独立 UI 都可能成为输入/clipboard owner；没有全局单实例互斥。
  - WinUI 3 + .NET + Windows App SDK 常驻，UI 与后台功能耦合。
- 用户明确：只换 UI 架构，布局保持现有 Windows 版原貌。

## 2026-12-09 UI 运行时验证

- `InputLeapUI.exe` 在 Session 0（SSH 会话）直启正常：日志依次 `start → ui_init ok → window created → window shown → ui_run enter`，进程保持运行。
- `agent-desktop` 在 Session 0 无法列出/截图该窗口；Windows 平台要求交互桌面。
- 交互桌面是 Session 2（console 用户 Chiao Kuai Fwei）；SSH 在 Session 0。
- 自建 `launch-in-session.ps1`（从 explorer / InputLeap.WinUI 复制令牌 + CreateProcessAsUser）能让 notepad 进入 Session 2，但 iwmeiUI demo 与 InputLeapUI 启动即退；从 InputLeap.Service 令牌启动时 UI 实际落在 Session 0。
- 结论：阻塞点是跨会话令牌/桌面，不是 UI 代码。后续用 SYSTEM + WTSQueryUserToken（或临时 SYSTEM 计划任务）在 Session 2 启动 UI/agent-desktop；生产路径由服务 worker 负责交互会话启动。

## 2026-12-09 交互启动结论

- 按用户指示改用 Task Scheduler（`Register-ScheduledTask`，`LogonType=Interactive`）以登录用户会话直接运行 `capture-shell.ps1`；任务 `LastTaskResult=0`。
- `InputLeapUI.exe` 已在用户桌面启动，`agent-desktop` 识别到 `InputLeapUI.exe` 并成功截图（850×763，scale 1.25）。
- 之前的 explorer/InputLeap.WinUI 令牌 + `CreateProcessAsUser` 方案废弃，不再作为 UI 验证路径。
- 截图确认布局与现有 Windows 版结构一致；待打磨：`Configure Server...` 应自然宽度左对齐、标题栏 InputLeap/Help 菜单尚未加入。

## 2026-12-09 UI 框架用法

- 按 MirrorageWin 的写法直接使用 Core UI 内部接口：`ui_window_set_background_mode(win,1)` + `ui::RenderThread::RegisterWindow(..., LayeredComposition)` + DWM `backdrop=3`/`DwmExtendFrameIntoClientArea(-1)`，否则窗口始终不透明。
- 卡片/输入/按钮用内部 `ui::Widget.css.borderRadius`/`bgColor`/boxShadow（`surf`）精确控制；`crd()` 的 12px 默认皮肤不符合旧版，改为 4px 圆角、8/12px padding、32px 控件。
- 顶栏使用原生 `ui_titlebar` 的 caption 按钮，通过 `ui_titlebar_caption_button_set_svg` 换成 MingCute `kMin/kMax/kClose`；左侧 InputLeap/帮助作为 titlebar 直接自定义控件，用一个透明 filler 推到左边。
- 应用图标保留 InputLeap 品牌图标；所有可控 UI 图标（窗口按钮、后续网格工具）统一使用 MingCute `gui/src/icons.h` 同源 SVG。
- 设置页按旧版：单列 336px 居中、卡片标题在卡片外、105px 标签列、紧凑 32px 控件；主视图按旧版两卡片 + 单行指纹条 + 中性状态栏。
