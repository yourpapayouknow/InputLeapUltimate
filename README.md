# InputLeapUltimate：基于Windows与macOS的跨屏键鼠与剪贴板文件共享工具

![Project badge](assets/readme-badge.png)

1. 本项目用于实现Windows与macOS端的超高性能、低延迟跨屏幕鼠标键盘共享与剪贴板/文件无缝流式传输。
2. 项目低延迟、运行稳定，双端均配备GUI界面，支持高分屏自适应。
3. 英文说明请看[README_EN.md](README_EN.md)。

> 本项目基于[input-leap/input-leap](https://github.com/input-leap/input-leap)继续维护和改进。

## 分支说明

| 分支 | 内容 |
|---|---|
| `main` | 项目介绍与设计说明（本分支不含源码） |
| `macos` | macOS 端源码（SwiftUI + Swift Package） |
| `windows` | Windows 端源码（Rust 代理 + C++ iwmeiUI） |

下载安装包请看 [Releases](https://github.com/yourpapayouknow/InputLeapUltimate/releases)。

![macOS UI](assets/ui/mac_main.png)

## 快速安装

1. 前往 [Releases](https://github.com/yourpapayouknow/InputLeapUltimate/releases/latest) 下载对应平台的安装包：
   - macOS：`InputLeap-1.1.0-macos.dmg`
   - Windows：`InputLeap-1.0.2-x64.msi`
2. macOS 双击打开 `.dmg`，把 `InputLeap.app` 拖进「应用程序」；首次打开需右键选择「打开」。
3. Windows 双击 `.msi` 按向导完成安装。
4. 两端启动后在设置里填入对方 IP，确认证书指纹即可连接。

也支持从分支源码自行编译：`macos` 分支用 `build-app.sh`，`windows` 分支用仓库根目录的 `build.ps1`。

## 古法安装

1. 前往[Release页面](https://github.com/yourpapayouknow/InputLeapUltimate/releases/latest)下载最新版的安装包：
   - macOS端下载 `InputLeap-1.1.0-macos.dmg` 磁盘映像。
   - Windows端下载 `InputLeap-1.0.2-x64.msi` 安装包。
2. 在macOS上双击运行并打开 `.dmg`，将 `InputLeap.app` 拖入 `Applications` 文件夹。
3. 在Windows上双击运行 `.msi` 引导完成安装。

## 系统要求

- macOS 13或更高版本。
- Windows 10或Windows 11，64位系统。
- 两端设备需要处在同一个局域网内，且本端与远端互联互通。

## 主要特性

- **极致零延迟传输（TCP No-Delay 优化）**：移除了 TCP 传输层默认的 Nagle 算法（NoDelay 设为 true），使鼠标轨迹数据与键盘按键即时发送，在千兆局域网下达到亚毫秒级延迟，彻底告别鼠标移动的拖尾与阻涩感。
- **高分屏动态 DPI 坐标映射**：完美解决 macOS Retina 高分屏（逻辑坐标单位点）与 Windows 4K/超宽屏（物理像素单位）分辨率不一致导致的鼠标跨屏速度畸变或卡在屏幕边界的问题。通过 GetDpiForSystem 实时比例折算，实现跨平台无感的平滑过渡。
- **原生 PNG 与富文本剪贴板同步**：重构了双端剪贴板数据转换层。支持文本、富文本的双向秒级同步，并且能够在后台自动将 macOS 系统的 PNG 图像数据转码为 Windows 原生的 CF_DIB 位图格式，实现图像数据的直接复制粘贴。
- **稳健的多线程拖拽文件/文件夹传输**：设计了独立的 QUIC 传输线程与本地缓存机制，支持将整个文件夹自动打包为 .zip 进行流式传输。加入了 256MiB 大小安全阈值与防挂死保护，确保大文件传输不影响鼠标运行。
- **原生 C++ iwmeiUI 亚克力界面**：Windows 端使用 Rust 常驻 Agent + C++ iwmeiUI；Acrylic 透明、紧凑卡片与 MingCute 图标，UI 关闭不影响跨屏/剪贴板/文件功能。
- **UAC 安全桌面支持**：`InputLeapSecure` 服务在 Winlogon 桌面运行 SYSTEM worker，远端键鼠在 UAC 弹窗期间继续可用。

## 使用方法

1. 推荐部署角色：推荐使用macOS作为服务端，Windows作为客户端。
2. 启动服务端（macOS）：
   - 运行 `InputLeap.app`，并在界面中选择 "Server (Share this computer's mouse and keyboard)"。
   - 点击 "Start" 开启服务。
3. 启动客户端（Windows）：
   - 运行安装好的 Windows 客户端程序，选择 "Client (Control this computer)"。
   - 输入服务端的局域网 IP 地址或计算机名。
   - 点击 "Start" 建立连接。
4. 剪贴板与文件传输：
   - 连接成功后，您可以在两端直接进行文字和图片的 Ctrl+C/Ctrl+V 同步。
   - 拖拽本地文件或文件夹跨屏至另一端，即可在后台自动通过高速 QUIC 完成流式传输并写入接收目录。

## 系统权限与网络配置

### macOS 端权限就绪设置
要让 macOS 正常运行捕获与注入功能，必须启用以下系统授权：
1. 打开 **系统设置 -> 隐私与安全 -> 辅助功能**，勾选启用 `InputLeap`。
2. 打开 **系统设置 -> 隐私与安全 -> 输入监听**，勾选启用 `InputLeap`。

> [!WARNING]
> **开发调试注意**：如果重新编译或覆盖了 macOS 端的 app，导致数字签名（cdhash）发生变更，macOS 可能会 silently 忽略已有的勾选。
> **解决方法**：在系统设置上述两个列表中定位 `InputLeap`，点击 **减号 (-)** 将其彻底删除，然后重启 App 重新触发授权弹窗并勾选。

### Windows 端网络防火墙配置
Windows 端需要确保防火墙放行以下两个通信端口：
- **`24800` (TCP)**：控制信道端口，用于键盘鼠标与剪贴板同步。
- **`24801` (UDP)**：QUIC 高速数据信道，专门用于文件/文件夹拖拽的高性能流式传输。

安装或仅作为客户端运行时不会自动创建防火墙规则；如系统询问，仅对专用网络放行上述端口，不要将端口暴露到公用网络。

## 从源码构建

### 编译 macOS 端
- 需要安装 Xcode 命令行工具：
```bash
xcode-select --install
```
- 进入 `inputleapultimate` 目录并运行构建脚本：
```bash
cd inputleapultimate
CONFIGURATION=release ./build-app.sh
```
- 脚本在临时目录完成 Release 构建与固定身份签名，安装到 `/Applications/InputLeap.app`，并清理仓库内旧构建与 LaunchServices 旧注册；运行中的旧实例会先退出。签名身份缺失时直接失败。

### 编译 Windows 端
- 需要 Windows、MSVC、CMake 3.25+、Ninja 与 Rust stable-msvc。
- 在仓库根目录构建：
```powershell
git submodule update --init --recursive
pwsh -File build.ps1
```
- 产物：`build/InputLeapUI.exe`、`build/InputLeapFileHost.exe` 与 `target/release/il-agent.exe`。

## 项目结构

本分支只包含介绍与设计说明，源码在两个平台分支：

```text
main（本分支）
├── README.md          # 中文说明
├── README_EN.md       # 英文说明
├── DESIGN.md          # Windows UI 设计系统
├── CLAUDE.md          # 仓库操作与环境规则
└── assets/            # 徽章与界面截图

macos 分支
├── Package.swift      # Swift Package 配置
├── Sources/           # InputLeapProtocol / Platform / Core / App
├── Tests/             # XCTest
├── App/               # Info.plist 与图标
└── build-app.sh       # 构建、签名并安装到 /Applications

windows 分支
├── src/crates/        # Rust workspace：il-proto / il-agent / accept-client
├── src/ui/            # C++ iwmeiUI 前端
├── src/clipboard-filehost/  # 虚拟文件剪贴板宿主
├── third_party/iwmeiUI/     # UI 框架
├── packaging/         # WiX 安装包定义
└── build.ps1          # Rust 测试 + CMake 构建 + 产物复制
```

## 开发文档

- 强制编码与协议规则：[docs/codingrule.md](docs/codingrule.md)
- 双端架构与功能全景：[docs/architecture.md](docs/architecture.md)
- 线协议、当前状态与测试验收：[docs/README.md](docs/README.md)
- Windows 端构建说明：[README-Windows.md](README-Windows.md)
- 历史计划归档位于 `.planning/`，会话记录位于 `history/`。

## 致谢

感谢[input-leap/input-leap](https://github.com/input-leap/input-leap)开源社区以及 Synergy/Barrier 逆向工程团队的长期贡献。

## 说明

这是一个非官方实现项目。Apple、macOS、Windows 以及相关商标归其各自版权所有者所有。
