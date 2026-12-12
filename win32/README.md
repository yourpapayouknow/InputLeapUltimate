# Windows 原生重构

Rust 常驻 Agent + C++ iwmeiUI 按需 UI。布局保持现有 Windows 版原貌；旧 C# 已移到本地 `reference/csharp/`（gitignore），仓库只跟踪新代码。

```text
crates/il-proto/  wire 编解码 + fixture 测试
crates/il-agent/  常驻 Agent（控制/QUIC/剪贴板/输入/托盘）
ui/               C++ iwmeiUI 壳
third_party/iwmeiUI/  git submodule（windows 分支）
```

## 构建

```powershell
git submodule update --init --recursive
pwsh -File build.ps1
```

要求：Windows、MSVC、CMake 3.25+、Ninja、Rust stable-msvc。
本机 `.cargo\bin` shim 为 0 字节时，脚本会把 `RUSTC`/`RUSTDOC` 指向 stable toolchain 的真实路径。

产物：`build\InputLeapUI.exe` 与 `target\release\il-agent.exe`。Rust 测试：`cargo test`（或 `build.ps1`）。
安全桌面服务：`il-agent.exe --install-service`（管理员）安装 `InputLeapSecure`，在活动会话的 `WinSta0\Winlogon` 启动 SYSTEM worker；日志 `%ProgramData%\InputLeap\secure.log`。

Agent IPC：`\\.\pipe\InputLeapAgent`，按行 JSON；支持 `status`、`text_status`、`get_settings`、`save_settings`、`set_fields`、`restart`。管道 ACL 限制为当前用户 + SYSTEM/Administrators，允许普通权限 UI 连接。调试脚本见 `tools/ipc-*.ps1`。

## 约束

- UI 关闭不影响 Agent；高级功能不依赖窗口句柄或前台状态。
- mac→Windows 文件接收为后台预取，就绪后发布真实 `CF_HDROP`，不使用阻塞 Explorer 的 OLE `GetData`。
- 单实例 Agent；普通/提升模式只保留一个输入所有者。
