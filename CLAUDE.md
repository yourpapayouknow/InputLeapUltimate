# CLAUDE.md — 本仓库强制操作规则

适用于 macOS 侧仓库 `/Users/mac/codexproj/InputleapUltimate` 与 Windows 侧仓库
`F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate`。
编码契约见 [docs/codingrule.md](docs/codingrule.md)；本文只写**环境与操作约束**。

## 1. 双仓库与访问方式

- macOS 与 Windows 各有独立 git 仓库，互不同步；改动各自提交。
- Windows 侧仅经 SSH 访问，**禁止使用 SMB 挂载点编辑源码**（`/Volumes/College/...`）。
  SMB 的“读-改-写”会覆盖已提交补丁，历史已多次踩坑。
- Windows 连接：`ssh windows`（主机 `10.1.1.2`，用户 `C:\Users\yourp`）。
- 远程执行统一走 `~/.local/lib/macwinpwrmgr/winctl.zsh`，它负责唤醒、持锁、执行。
- 需要传文件时用 `scp` 或 base64 写入；**写完必须在 Windows 侧回读哈希核对**。

## 2. Shell

- macOS 只用 `/bin/zsh -lc '<cmd>'`；禁止 bash/sh，失败也不回退。
- Windows 只用 PowerShell 7（`pwsh`）；禁止 powershell.exe / cmd。
- **任何预计超过 10 秒的命令必须放后台运行**，前台只跑短命令。

## 3. 禁止污染 C 盘

C 盘空间紧张（曾仅剩 18 GB），以下位置**不得写入**：

| 路径 | 现状 |
|---|---|
| `C:\Users\yourp\.cargo` | 已迁至 `toolchain\.cargo`（2026-12-12 完成，C 盘已清空） |
| `C:\Users\yourp\.rustup` | 已迁至 `toolchain\.rustup`（2026-12-12 完成，C 盘已清空） |
| `C:\Users\Public`、用户主目录 | 禁止放临时脚本/数据 |

- Rust 工具链已迁完：用户环境变量 `CARGO_HOME` / `RUSTUP_HOME` 指向 `toolchain\`，
  用户 PATH 首项为 `toolchain\.cargo\bin`。

### 3.1 迁移踩坑（务必记住）

`robocopy /MOVE` 迁移 `.cargo` 时，**会把 `bin` 下 rustup 生成的 shim（符号链接）
复制成 0 字节普通文件**，导致 `cargo.exe` 报 “not a valid application for this OS platform”。
`rustup self update` / `rustup default stable` 都不会自动重建它们，须手动删掉空壳后
重建为指向 `rustup.exe` 的符号链接。详见 Windows 侧 `CLAUDE.md` §3.1。

- 所有构建产物、缓存、临时文件固定在 F 盘工作目录内。
- Rust 工具链固定：`CARGO_HOME` 与 `RUSTUP_HOME` 指向 `toolchain\`，
  `CARGO_TARGET_DIR` 指向 `target`。
- `toolchain\` 已加入 `.gitignore`，不入库。
- 临时文件用 `%TEMP%`（当前为 `D:\Temp`），测试结束自行清理。

## 4. 剪贴板 / 文件传输（本仓库当前主战场）

### 4.1 目标语义（上游 InputLeap）

Mac 复制 N 个文件（<256 MB）后：

1. Windows 剪贴板在 **≤300 ms** 内出现 N 个虚拟文件条目，**不等传输完成**。
2. 用户立即 Ctrl+V，Explorer 显示自己的复制进度，逐项按需拉流。
3. 取消/单项失败不影响其余；offer 未过期前可重复粘贴。
4. 不得出现“一股脑下载完才上剪贴板”的静默回退。

### 4.2 当前实现边界

- 主机：`clipboard-filehost/main.cpp`（STA + COM `IDataObject`，
  `FileGroupDescriptorW` + `FileContents`）。
- 代理：`crates/il-agent/src/filehost.rs`（管道协议、清单编码、进程生命周期）。
- 会话衔接：`session.rs`（`handle_remote_offer` / `next_pull` / `remote_cancel` /
  `handle_received_file` / `maybe_publish` / `expire_incoming`）。
- 回退开关：`HKCU\Software\InputLeap\EagerFileClipboard=1` 时强制走全量预下载 + HDROP。

### 4.3 已修复的行为缺陷

| 缺陷 | 根因 | 修复 |
|---|---|---|
| 粘贴中途剪贴板凭空清空 | filehost 每 10 ms 判所有权，瞬时失败即 `PostQuitMessage` 自杀 | `stillOwner()` 加 500 ms 宽限，持续丢失才退出 |
| 并发取流打断整场粘贴 | 第二个索引请求返回 `E_PENDING` | 改为 `DV_E_LINDEX`（OLE 约定的“稍后重试”） |
| 两处所有权判定不一致 | 定时器与取流各写一份 | 统一调用 `stillOwner()` |

### 4.4 已知未解决

- 远端复制文本/图片时，Windows 不主动向对端取消未拉取的文件条目。
- `next_pull` 每次拉取都重置 `created_at`，长粘贴期间不会到期。
- 目录条目不支持虚拟文件，回退为预解压 + HDROP。

### 4.5 验证纪律

- `tools/test-filehost.ps1` 需在 **Session 0** 运行，会写 Rust 工具链与靶目录；
  执行前确认它已指向 F 盘（见 §3），否则不许跑。
- 真机验收优于合成：`mouse_event` / 计划任务受会话隔离影响。
- 读日志前先记下时间点，只取该时间点之后的条目；旧日志会误导。
- 主要日志：Windows `%LOCALAPPDATA%\InputLeap\agent.log`，
  Mac `/tmp/il-mac-debug.log`（`logToFile=true` 时）。

## 5. 改动纪律

- 动手前先读证据（日志、代码、交接文档），不凭印象改。
- 外科手术式修改：只改必须改的，不顺手重构邻近代码。
- 改 Windows 源码前备份为 `<file>.before-fix`，改后回读哈希核对。
- 每次改动后至少留下一个可运行的检查（编译通过 / 单测 / 隔离会话测试）。
- 交接文档：`docs/handoff-deferred-file-clipboard.md`（Windows 侧仓库），
  接手前必读，完成后必须更新。

## 6. 对话历史

- 每轮对话追加到 `history/history-<chat编号>.md`（5W1H 格式）。
- 用户说“继续上次 / 修复报错”时，必须先读 `history/`，禁止臆断上下文。

## 7. 仓库布局约定（2026-12-12 收敛到 `src/` 后）

Windows 仓库的 `win32/` 已解体，所有源码集中到 `src/`，构建入口留在仓库根：

```
src/
├── crates/                 Rust workspace
│   ├── il-proto/           wire 编解码 + fixture 测试
│   ├── il-agent/           常驻 Agent（控制/QUIC/剪贴板/输入/托盘）
│   └── accept-client/      QUIC 接收端调试工具
├── ui/                     C++ iwmeiUI 前端
├── clipboard-filehost/     虚拟文件剪贴板宿主 + probe
└── tools/                  wire-oracle 与 IPC/测试脚本
third_party/iwmeiUI         git submodule（windows 分支，嵌套 reference/core-ui）
toolchain/                  .cargo + .rustup（gitignore）
target/                     cargo 产物（gitignore）
build/                      CMake 产物 + 两个构建脚本（gitignore，仅跟踪 .ps1）
fixtures/                   跨语言 wire fixture（与 macOS 仓库共享契约）
```

- Windows 仓库内**不得跟踪任何 C# 源码**；旧 C# 已整体移入 `reference/csharp/`（gitignore）。
- 移动 `src/` 下目录时必须同步：`Cargo.toml` 的 workspace `members`、`CMakeLists.txt` 的源文件路径、
  脚本里 `$root` 的 `Split-Path` 层数、`wire_fixture.rs` 的 `include_str!` 层级。
- Windows 侧已删除：旧的 C# `src/`/`tests/`/sln/props、`inputleapultimate/`、`publish/`、`backup/`、
  `*.wixpdb`、根目录旧计划文档、`.planning/windows-inputleap`、
  `.planning/2026-07-27-windows-core-parity-convergence`、`.planning/.active_plan`。
- `assets/ui/` 与 `reference/UIrefrence/` 曾是字节相同的副本；现只保留 `reference/ui-screenshots/`。
- codegraph 索引：结构变动后用 `codegraph init` 重建（先设好 Rust 环境变量）。

## 8. 官方文档（动手前必查）

做 macOS 窗口 / 液态玻璃 / SwiftUI 外观改动前，先查 Apple 官方文档与 HIG，不要凭印象手写
NSWindow 层级 hack。下列页面为 HTML，取内容时可在 URL 后直接加 `.md` 获取 Markdown 源。

- Adopting Liquid Glass：https://developer.apple.com/documentation/technologyoverviews/adopting-liquid-glass
- Applying Liquid Glass to custom views：https://developer.apple.com/documentation/swiftui/applying-liquid-glass-to-custom-views
- Customizing window styles and state-restoration behavior in macOS：https://developer.apple.com/documentation/swiftui/customizing-window-styles-and-state-restoration-behavior-in-macos
- containerBackground(_:for:)：https://developer.apple.com/documentation/swiftui/view/containerbackground(_:for:)
- toolbarBackgroundVisibility(_:for:)：https://developer.apple.com/documentation/swiftui/view/toolbarbackgroundvisibility(_:for:)
- WindowStyle.hiddenTitleBar：https://developer.apple.com/documentation/swiftui/windowstyle/hiddentitlebar
- WindowBackgroundShapeStyle：https://developer.apple.com/documentation/swiftui/windowbackgroundshapestyle
- HIG Materials：https://developer.apple.com/design/human-interface-guidelines/materials
- HIG Windows：https://developer.apple.com/design/human-interface-guidelines/windows
- NSGlassEffectView：https://developer.apple.com/documentation/appkit/nsglasseffectview
- NSVisualEffectView：https://developer.apple.com/documentation/appkit/nsvisualeffectview
- backgroundExtensionEffect()：https://developer.apple.com/documentation/swiftui/view/backgroundextensioneffect()

macOS 26 要点：窗口底色属于内容层，用标准材质（`.containerBackground(_:for: .window)`），
不要把液态玻璃铺到整窗背景或窗口框架层级；Liquid Glass 用于控件/导航（`.buttonStyle(.glass)` /
`.glassProminent`、`.glassEffect(_:in:)` 克制使用）；窗口用默认样式（不使用显式
`.windowStyle(.titleBar)`，它仍是旧版居中标题栏样式；macOS 26 默认样式才会给统一标题栏/红绿灯）。
标题与红绿灯保持系统绘制，不要自己写 NSWindow 标题栏层级 hack。
