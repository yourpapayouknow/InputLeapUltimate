# CLAUDE.md — 本仓库强制操作规则

适用于 Windows 侧仓库 `F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate`
与 macOS 侧仓库 `/Users/mac/codexproj/InputleapUltimate`。
编码契约见 [docs/codingrule.md](docs/codingrule.md)；本文只写**环境与操作约束**。

## 1. 双仓库与访问方式

- macOS 与 Windows 各有独立 git 仓库，互不同步；改动各自提交。
- Windows 侧源码**只在本机直接编辑**，禁止经 SMB 挂载点（Mac 的 `/Volumes/College/...`）
  做“读-改-写”，会覆盖已提交补丁，历史已多次踩坑。
- 从 Mac 远程操作 Windows 时：`ssh windows`（`10.1.1.2`，用户 `C:\Users\yourp`），
  统一经 `~/.local/lib/macwinpwrmgr/winctl.zsh`。传文件用 `scp` 或 base64，
  **写完必须回读哈希核对**。
- 改源码前备份为 `<file>.before-fix`，改后核对内容。

## 2. Shell

- Windows 只用 PowerShell 7（`pwsh`）；禁止 `powershell.exe`（5.1）与 `cmd`。
- 脚本默认 `.ps1` + `#requires -Version 7.0`。
- **任何预计超过 10 秒的命令必须放后台运行**，前台只跑短命令。

## 3. 禁止污染 C 盘

C 盘空间紧张（本次清理前仅剩 18 GB），以下位置**不得写入**：

| 路径 | 现状 |
|---|---|
| `C:\Users\yourp\.cargo` | 已迁至 `toolchain\.cargo`（2026-12-12 完成，C 盘已清空） |
| `C:\Users\yourp\.rustup` | 已迁至 `toolchain\.rustup`（2026-12-12 完成，C 盘已清空） |
| `C:\Users\Public`、用户主目录 | 禁止放临时脚本/数据 |

- 构建产物、缓存、临时文件一律固定在 F 盘工作目录内。
- 用户环境变量已固定：`CARGO_HOME` / `RUSTUP_HOME` 指向 `toolchain\`，
  用户 PATH 首项为 `toolchain\.cargo\bin`。
- `toolchain\` 已加入 `.gitignore`，不入库。
- 临时文件用 `%TEMP%`（当前 `D:\Temp`），测试结束自行清理。
- 构建脚本（`build\build-agent.ps1`、`src\tools\test-filehost.ps1`）
  已显式设置上述变量，不得依赖用户环境。

### 3.1 迁移踩坑（务必记住）

`robocopy /MOVE` 迁移 `.cargo` 时，**会把 `bin` 下 rustup 生成的 shim（符号链接）
复制成 0 字节普通文件**，导致 `cargo.exe` 报 “not a valid application for this OS platform”。
`rustup self update` / `rustup default stable` 都不会自动重建它们。

修复方式（已验证）：

```powershell
# 删除 0 字节 shim，重建为指向 rustup.exe 的符号链接
$b = "$env:CARGO_HOME\bin"
'cargo','cargo-clippy','cargo-fmt','cargo-miri','clippy-driver','rls',
'rust-analyzer','rust-gdb','rust-gdbgui','rust-lldb','rustc','rustdoc','rustfmt' |
  ForEach-Object {
    $p = Join-Path $b "$_.exe"
    if (Test-Path $p) { Remove-Item $p -Force }
    New-Item -ItemType SymbolicLink -Path $p -Target 'rustup.exe' | Out-Null
  }
```

下次迁移改用 `robocopy /COPYALL` 或在移动前先记录 reparse point，避免再踩。

## 4. 构建

| 目标 | 命令 |
|---|---|
| 代理（Rust） | `build\build-agent.ps1`（cargo test + release → `build\il-agent.exe`） |
| UI | `cmake --build build --target InputLeapUI` |
| 虚拟文件剪贴板宿主 | `cmake --build build --target InputLeapFileHost` |
| 剪贴板隔离测试 | `src\tools\test-filehost.ps1`（**必须在 Session 0**） |

- `third_party\iwmeiUI` 是 submodule，框架补丁必须写进
  `cmake/core-ui-native.patch`，改 worktree 不生效。

## 5. 剪贴板 / 文件传输（当前主战场）

### 5.1 目标语义（上游 InputLeap）

Mac 复制 N 个文件（<256 MB）后：

1. Windows 剪贴板在 **≤300 ms** 内出现 N 个虚拟文件条目，**不等传输完成**。
2. 用户立即 Ctrl+V，Explorer 显示自己的复制进度，逐项按需拉流。
3. 取消/单项失败不影响其余；offer 未过期前可重复粘贴。
4. 不得出现“一股脑下载完才上剪贴板”的静默回退。

### 5.2 实现边界

- 宿主：`src/clipboard-filehost/main.cpp`（STA + COM `IDataObject`，
  `FileGroupDescriptorW` + `FileContents`）。
- 代理：`src/crates/il-agent/src/filehost.rs`（管道协议、清单编码、进程生命周期）。
- 会话衔接：`session.rs`（`handle_remote_offer` / `next_pull` / `remote_cancel` /
  `handle_received_file` / `maybe_publish` / `expire_incoming`）。
- 回退开关：`HKCU\Software\InputLeap\EagerFileClipboard=1` 时强制走全量预下载 + HDROP。

### 5.3 已修复的行为缺陷

| 缺陷 | 根因 | 修复 |
|---|---|---|
| 粘贴中途剪贴板凭空清空 | filehost 每 10 ms 判所有权，瞬时失败即 `PostQuitMessage` 自杀 | `stillOwner()` 加 500 ms 宽限，持续丢失才退出 |
| 并发取流打断整场粘贴 | 第二个索引请求返回 `E_PENDING` | 改为 `DV_E_LINDEX`（OLE 约定的“稍后重试”） |
| 两处所有权判定不一致 | 定时器与取流各写一份 | 统一调用 `stillOwner()` |

### 5.4 已知未解决

- 远端复制文本/图片时，Windows 不主动向对端取消未拉取的文件条目。
- `next_pull` 每次拉取都重置 `created_at`，长粘贴期间不会到期。
- 目录条目不支持虚拟文件，回退为预解压 + HDROP。

### 5.5 验证纪律

- 真机验收优于合成：`mouse_event` / 计划任务受会话隔离影响。
- 读日志前先记下时间点，只取该时间点之后的条目；旧日志会误导。
- 日志：`%LOCALAPPDATA%\InputLeap\agent.log`；服务与 worker：`C:\ProgramData\InputLeap\secure.log`。
- 关键行：`filehost: offered/published/request/retired`、`client: file offer/published`。

## 6. 改动纪律

- 动手前先读证据（日志、代码、交接文档），不凭印象改。
- 外科手术式修改：只改必须改的，不顺手重构邻近代码。
- 每次改动后至少留下一个可运行的检查（编译通过 / 单测 / 隔离会话测试）。
- 交接文档：`docs/handoff-deferred-file-clipboard.md`，接手前必读，完成后必须更新。

## 7. 仓库布局约定（2026-12-12 收敛到 `src/` 后）

C# 时代的 `win32/` 已解体，所有源码集中到 `src/`，构建入口留在仓库根：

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
toolchain/                  .cargo + .rustup（gitignore，不入库）
target/                     cargo 产物（gitignore）
build/                      CMake 产物 + 两个构建脚本（gitignore，仅跟踪 .ps1）
fixtures/                   跨语言 wire fixture（与 macOS 仓库共享契约）
Cargo.toml  Cargo.lock  CMakeLists.txt  build.ps1  README-Windows.md
```

- **仓库内不得跟踪任何 C# 源码**。旧 C# 已整体移入 `reference/csharp/`（`/reference/` 已 gitignore）。
- 移动 `src/` 下目录时必须同步：`Cargo.toml` 的 workspace `members`、`CMakeLists.txt` 的源文件路径、
  脚本里 `$root` 的 `Split-Path` 层数、`wire_fixture.rs` 的 `include_str!` 层级。
- `.gitmodules` 的 path 与段名均为 `third_party/iwmeiUI`。
- 已删除：`.planning/windows-inputleap`（WinUI 3 旧计划）、
  `.planning/2026-07-27-windows-core-parity-convergence`（C# 验收计划）、`.planning/.active_plan`。
- `assets/ui/` 与 `reference/UIrefrence/` 曾是字节相同的副本；现只保留 `reference/ui-screenshots/`，
  `assets/` 仅留 `mac_main.png` 与 `readme-badge.png`。
- codegraph 索引重建：`codegraph init`（先设好上述 Rust 环境变量）。
