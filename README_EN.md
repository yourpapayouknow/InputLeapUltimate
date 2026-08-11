# InputLeapUltimate

![Project badge](assets/readme-badge.png)

InputLeapUltimate is an ultra-high performance, low-latency cross-screen keyboard/mouse and seamless clipboard sharing solution for Windows and macOS.

---

## Acknowledgement & Upstream Context

This project is a refactored and deeply optimized downstream fork based on the open-source project **[Input-Leap](https://github.com/input-leap/input-leap)** (formerly Barrier / Synergy). We express our deepest gratitude to the **Input-Leap community developer team** for their exceptional work! Without their solid protocol and architectural foundation, this project would not have been possible.

---

## Recommended Deployment Topology

> [!TIP]
> **Recommended Topology**: **macOS as the Server (physically connected keyboard/mouse), Windows as the Client (the remote controlled desktop)**.
> 
> Although the codebase fully supports symmetric bidirectional setup (Windows as Server, macOS as Client), macOS's native CoreGraphics APIs and network input capture frameworks match logical coordinate units (points) natively. Hence, using macOS as the Server delivers the absolute smoothest and most fluid cross-screen control experience.

---

## New Features & Resolved Issues (Compared to Upstream)

Addressing the performance bottlenecks of upstream under modern High-DPI screens and multi-format drag-and-drop conditions, InputLeapUltimate introduces these critical improvements:

* **🚀 Sub-Millisecond Latency (TCP No-Delay Optimization)**
  Disabled Nagle's algorithm on the TCP sockets (`NoDelay = true`), routing mouse movements and keyboard events instantly. This achieves sub-millisecond network transit over local networks, eliminating sluggishness.

* **🖥️ DPI-Aware Dynamic Coordinate Normalization**
  Resolves coordinate distortion or edge-stuck issues caused by scaling mismatches between macOS Retina displays (using logical points) and Windows 4K ultra-wide monitors (using physical pixels). Dynamic coordinate math mapped via `GetDpiForSystem()` guarantees screen boundary alignment.

* **📋 Transcoded PNG & Rich Text Clipboard Sync**
  A redesigned clipboard translation layer that synchronizes raw unicode text, emojis, and dynamically transcodes raw PNG format clipboards from macOS into native Windows `CF_DIB` bitmap formats in the background.

* **📂 Resilient Multi-Threaded Drag-and-Drop File Transfers**
  Upstream file replication frequently causes main UI thread blocking. This project introduces isolated QUIC streams and caching, supporting automatic directory archiving to `.zip` on-the-fly. Enforced with a `256MiB` limit protection to guarantee file drops do not freeze mouse capture.

* **✨ WinUI 3 Transparent Acrylic Visual Polish**
  Replaces the legacy user interface of the Windows app with Microsoft's latest Fluent Design acrylic styling, featuring responsive grids, and an active log viewer linking to Notepad in real time.

---

## UI Showcase

### macOS Server / Client UI
![macOS UI](assets/ui/mac_main.png)

### Windows Client / Server UI
![Windows UI](assets/ui/设置页.png)

---

## System Permissions & Prerequisites

### macOS Permissions
To allow input capture and injection, macOS requires system authorization:
1. **Accessibility**: *System Settings -> Privacy & Security -> Accessibility*, enable `InputLeap`.
2. **Input Monitoring**: *System Settings -> Privacy & Security -> Input Monitoring*, enable `InputLeap`.
> [!IMPORTANT]
> **Debugging Notice**: If you re-compile the app, macOS TCC subsystem might silently ignore the existing toggles due to `cdhash` identity changes.
> **Fix**: Remove `InputLeap` from the lists using the **Minus (-)** button, restart the app, and re-enable permissions.

### Windows Network Settings
Ensure the Windows Defender Firewall allows traffic through:
* **Port `24800` (TCP)**: Control channel for keyboard, mouse and clipboard sync.
* **Port `24801` (UDP)**: QUIC transport channel for high-speed file transfer.
