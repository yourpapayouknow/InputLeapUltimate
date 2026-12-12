# Windows 原生重构

Rust 常驻 Agent + C++ iwmeiUI 按需 UI。布局保持现有 Windows 版原貌；旧 C# 已移到本地 `reference/csharp/`（gitignore），仓库只跟踪新代码。

```text
src/
├── crates/                 Rust workspace
│   ├── il-proto/           wire 编解码 + fixture 测试
│   ├── il-agent/           常驻 Agent（控制/QUIC/剪贴板/输入/托盘）
│   └── accept-client/      QUIC 接收端调试工具
├── ui/                     C++ iwmeiUI 壳
├── clipboard-filehost/     虚拟文件剪贴板宿主（COM IDataObject）
└── tools/                  wire-oracle 与 IPC/测试脚本
third_party/iwmeiUI/        git submodule（windows 分支）
toolchain/                  Rust 工具链（.cargo + .rustup，gitignore）
build/                      CMake 输出与构建脚本（gitignore，仅跟踪两个 .ps1）
fixtures/                   跨语言 wire fixture
```

## 构建

```powershell
git submodule update --init --recursive
pwsh -File build.ps1
```

要求：Windows、MSVC、CMake 3.25+、Ninja、Rust stable-msvc。

工具链固定在仓库根 `toolchain\`：所有脚本显式设置 `CARGO_HOME`、`RUSTUP_HOME`，不写 C 盘用户目录。

产物：`build\InputLeapUI.exe`、`build\InputLeapFileHost.exe` 与 `target\release\il-agent.exe`。Rust 测试：`cargo test`（或 `build.ps1`）。

安全桌面服务：`il-agent.exe --install-service`（管理员）安装 `InputLeapSecure`，在活动会话的 `WinSta0\Winlogon` 启动 SYSTEM worker；日志 `%ProgramData%\InputLeap\secure.log`。

Agent IPC：`\\.\pipe\InputLeapAgent`，按行 JSON；支持 `status`、`text_status`、`get_settings`、`save_settings`、`set_fields`、`restart`。管道 ACL 限制为当前用户 + SYSTEM/Administrators，允许普通权限 UI 连接。调试脚本见 `src\tools\ipc-*.ps1`。

## 约束

- UI 关闭不影响 Agent；高级功能不依赖窗口句柄或前台状态。
- mac→Windows 文件接收为延迟虚拟文件剪贴板：收到 offer 立即发布 `FileGroupDescriptorW`，Explorer 粘贴时按需经 QUIC 拉取；`HKCU\Software\InputLeap\EagerFileClipboard=1` 可回退为全量预取 + `CF_HDROP`。
- 单实例 Agent；普通/提升模式只保留一个输入所有者。
