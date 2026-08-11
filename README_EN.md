# :zap: InputLeapUltimate

![Project badge](assets/readme-badge.png)

> **InputLeapUltimate** is an ultra-high performance, low-latency cross-screen keyboard/mouse and seamless clipboard/file sharing solution for Windows and macOS.

This project is a refactored and deeply optimized downstream fork based on the open-source project **[Input-Leap](https://github.com/input-leap/input-leap)** (formerly Barrier / Synergy). We express our deepest gratitude to the **Input-Leap community developer team** for their exceptional work!

---

## 🚀 Key Improvements (Over Upstream)

Addressing the major bottlenecks of upstream under modern multi-screen High-DPI displays and complex drag-and-drop conditions, this project introduces the following core improvements:

* **Sub-Millisecond Latency (TCP No-Delay Optimization)**
  Disabled Nagle's algorithm on the TCP sockets (`NoDelay = true`), routing mouse movements and keyboard events instantly. This achieves sub-millisecond network transit over local networks, eliminating mouse trailing lag.

* **DPI-Aware Dynamic Coordinate Normalization**
  Resolves coordinate distortion or edge-stuck issues caused by scaling mismatches between macOS Retina displays (using logical points) and Windows 4K ultra-wide monitors (using physical pixels). Dynamic coordinate math mapped via `GetDpiForSystem()` guarantees smooth transit across screen boundaries.

* **Transcoded PNG & Rich Text Clipboard Sync**
  A redesigned clipboard translation layer that synchronizes raw unicode text, emojis, and dynamically transcodes raw PNG format clipboards from macOS into native Windows `CF_DIB` bitmap formats in the background.

* **Resilient Multi-Threaded Drag-and-Drop File Transfers**
  Upstream file replication frequently causes main UI thread blocking. This project introduces isolated QUIC streams and caching, supporting automatic directory archiving to `.zip` on-the-fly. Enforced with a `256MiB` limit protection to guarantee file drops do not freeze mouse capture.

* **WinUI 3 Transparent Acrylic Visual Polish**
  Replaces the legacy user interface of the Windows app with Microsoft's latest Fluent Design acrylic styling, featuring responsive grids, and an active log viewer linking to Notepad in real time.

---

## 🖥️ UI Showcase

### macOS Server / Client UI
![macOS UI](assets/ui/mac_main.png)

### Windows Client / Server UI
![Windows UI](assets/ui/设置页.png)

---

## 🛠️ Build and Installation

### Build macOS Client/Server

1. Install Xcode Command Line Tools:
   ```bash
   xcode-select --install
   ```
2. Clone the repository and navigate into the `mac` folder:
   ```bash
   git clone https://github.com/yourpapayouknow/InputLeapUltimate.git
   cd InputLeapUltimate/mac
   ```
3. Run the compile script:
   ```bash
   ./build-app.sh
   ```
   The compiled `.app` bundle will be created at `.build/release/`.

### Build Windows Client/Server

1. Ensure you have **.NET 10 SDK** installed.
2. Navigate into the `win` folder and publish in Release mode:
   ```bash
   cd InputLeapUltimate/win
   dotnet publish src/InputLeap.WinUI/InputLeap.WinUI.csproj -c Release -o ./publish
   ```
3. Run `InputLeap.WinUI.exe` inside the `publish` directory.

---

## 📖 Recommended Configuration Guide

### 1. Recommended Topology
> [!IMPORTANT]
> **Recommended Topology**: **macOS as the Server (physically connected keyboard/mouse), Windows as the Client (the remote controlled desktop)**.
> Although the codebase fully supports symmetric bidirectional setup (Windows as Server, macOS as Client), macOS's native CoreGraphics APIs and network input capture frameworks match logical coordinate units (points) natively. Hence, using macOS as the Server delivers the absolute smoothest and most fluid cross-screen control experience.

### 2. macOS Permissions Setup
To allow input capture and injection, macOS requires system authorization:
1. Open **System Settings -> Privacy & Security -> Accessibility**, enable `InputLeap`.
2. Open **System Settings -> Privacy & Security -> Input Monitoring**, enable `InputLeap`.
> [!WARNING]
> **Debugging Notice**: If you re-compile the app, macOS TCC subsystem might silently ignore the existing toggles due to `cdhash` identity changes.
> **Fix**: Remove `InputLeap` from the lists using the **Minus (-)** button, restart the app, and re-enable permissions.

### 3. Windows Network Settings
Ensure the Windows Defender Firewall allows traffic through:
* **Port `24800` (TCP)**: Control channel for keyboard, mouse and clipboard sync.
* **Port `24801` (UDP)**: QUIC transport channel for high-speed file transfer.
