# InputLeapUltimate

![Project badge](assets/readme-badge.png)

InputLeapUltimate 是一个面向 Windows 和 macOS 端的超高性能、低延迟跨屏幕键盘/鼠标与剪贴板无缝共享解决方案。

---

## 致谢与原版说明

本项目基于开源项目 **[Input-Leap](https://github.com/input-leap/input-leap)**（前身为 Barrier / Synergy）的通信协议与底层核心进行重构与深度优化。在此对 **Input-Leap 社区开发团队** 的杰出工作表示由衷的感谢！没有原版协议与架构的坚实基础，本项目不可能诞生。

---

## 推荐运行架构

> [!TIP]
> **推荐架构**：**macOS 作为服务端（Server / 鼠标键盘物理连接的机型），Windows 作为客户端（Client / 被控端）**。
> 
> 虽然本项目在代码层面上完全支持双向对称运行（即 Windows 作 Server，macOS 作 Client），但由于 macOS 端底层核心的 CoreGraphics API 与网络输入捕获机制能够天然契合高精度逻辑坐标点，因此将 macOS 作为服务端能提供最为极致、丝滑的跨屏操作体验。

---

## 相比于原版新增的功能与解决的问题

针对原版在现代多屏高分系统、大文件传输场景下的各种痛点，InputLeapUltimate 重点改进并实现了以下核心特性：

* **🚀 极致零延迟传输（TCP No-Delay 优化）**
  移除了 TCP 传输层默认的 Nagle 算法（`NoDelay` 设为 `true`），使鼠标轨迹数据与键盘按键即时发送，在千兆局域网下达到亚毫秒级延迟，彻底告别鼠标移动的拖尾与阻涩感。

* **🖥️ 高分屏动态 DPI 坐标映射**
  完美解决 macOS Retina 高分屏（逻辑坐标单位点）与 Windows 4K/超宽屏（物理像素单位）分辨率不一致导致的鼠标跨屏速度畸变或卡在屏幕边界的问题。通过 `GetDpiForSystem` 实时比例折算，实现跨平台无感的平滑过渡。

* **📋 原生 PNG 与富文本剪贴板同步**
  重构了双端剪贴板数据转换层。支持文本、富文本（含 Emoji）的双向秒级同步，并且能够在后台自动将 macOS 系统的 PNG 图像数据转码为 Windows 原生的 `CF_DIB` 位图格式，实现图像数据的直接复制粘贴。

* **📂 稳健的多线程拖拽文件/文件夹传输**
  原版传输文件容易导致界面死锁。本项目设计了独立的 QUIC 传输线程与本地缓存机制，支持将整个文件夹自动打包为 `.zip` 进行流式传输。加入了 `256MiB` 大小安全阈值与防挂死保护，确保大文件传输不影响鼠标运行。

* **✨ WinUI 3 现代亚克力毛玻璃界面**
  彻底重写了 Windows 端的 UI。统一采用了最新的非常透明亚克力（Acrylic）样式，加入响应式网格布局，并支持一键调用 Notepad 实时滚动显示系统 debug 日志，达成发布级应用的高级视觉与交互体验。

---

## UI 截图展示

### macOS 服务端 / 客户端界面
![macOS UI](assets/ui/mac_main.png)

### Windows 客户端 / 服务端界面
![Windows UI](assets/ui/设置页.png)

---

## 系统权限与就绪流程

### macOS 权限设置
要让 macOS 正常运行捕获与注入功能，必须启用以下系统授权：
1. **辅助功能 (Accessibility)**：系统设置 -> 隐私与安全 -> 辅助功能，勾选启用 `InputLeap`。
2. **输入监听 (Input Monitoring)**：系统设置 -> 隐私与安全 -> 输入监听，勾选启用 `InputLeap`。
> [!IMPORTANT]
> **开发调试注意**：如果重新编译或覆盖了 macOS 端的 app，导致数字签名（cdhash）发生变更，macOS 可能会 silently 忽略已有的勾选。
> **解决方法**：在系统设置 of 两个列表中定位 `InputLeap`，点击 **减号 (-)** 将其彻底删除，然后重启 App 重新触发授权弹窗并勾选。

### Windows 网络设置
Windows 端需要确保防火墙放行以下两个通信端口：
* **`24800` (TCP)**：控制信道端口，用于键盘鼠标与剪贴板同步。
* **`24801` (UDP)**：QUIC 高速数据信道，专门用于文件/文件夹拖拽的高性能流式传输。
