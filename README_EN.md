# InputLeapUltimate: Cross-Screen Keyboard, Mouse, and Clipboard File Sharing Utility for Windows and macOS

![Project badge](assets/readme-badge.png)

1. This project provides an ultra-high performance, low-latency cross-screen keyboard/mouse and seamless clipboard/file streaming solution for Windows and macOS.
2. It features low-latency, stable replication, custom GUIs on both platforms, and DPI-aware coordinate mapping.
3. For Chinese instructions, please read [README.md](README.md).

> This project is a refactored and deeply optimized downstream fork based on the open-source project [input-leap/input-leap](https://github.com/input-leap/input-leap).

![macOS UI](assets/ui/mac_main.png)

## Quick Installation

1. Copy the repository address.
2. Open your local AI Agent, paste the address, and prompt: "Please install and compile this software, and configure the dual-platform connectivity environment."
3. Launch the application and begin using it.

## Classic Installation

1. Head to the [Releases page](https://github.com/yourpapayouknow/InputLeapUltimate/releases/latest) and download the latest packages:
   - For macOS: Download the `InputLeap_macOS.dmg` disk image.
   - For Windows: Download the `InputLeapUltimate.msi` installer.
2. On macOS, double-click to open `.dmg` and drag `InputLeap.app` into the `Applications` folder.
3. On Windows, double-click `.msi` to guide through installation.

## System Requirements

- macOS 13 or higher.
- Windows 10 or Windows 11, 64-bit systems.
- Devices must be connected to the same local area network (LAN) with mutual connectivity.

## Major Features

- **Sub-Millisecond Latency (TCP No-Delay)**: Disables Nagle's algorithm on the TCP sockets (NoDelay = true), routing mouse movements and keyboard events instantly. This achieves sub-millisecond network transit over local networks, eliminating mouse trailing lag.
- **DPI-Aware Coordinate Normalization**: Resolves coordinate distortion or edge-stuck issues caused by scaling mismatches between macOS Retina displays (using logical points) and Windows 4K ultra-wide monitors (using physical pixels). Dynamic coordinate math mapped via GetDpiForSystem() guarantees smooth transit.
- **Transcoded PNG & Rich Text Clipboard Sync**: A redesigned clipboard translation layer that synchronizes raw unicode text, emojis, and dynamically transcodes raw PNG format clipboards from macOS into native Windows CF_DIB bitmap formats.
- **Resilient Multi-Threaded Drag-and-Drop File Transfers**: Introduces isolated QUIC streams and caching, supporting automatic directory archiving to .zip on-the-fly. Enforced with a 256MiB limit protection to guarantee file drops do not freeze mouse capture.
- **Native C++ iwmeiUI acrylic UI**: Windows uses a resident Rust Agent plus a lightweight C++ iwmeiUI front end; closing the UI does not affect screen sharing, clipboard, or file transfer.

## Usage Guide

1. Recommended Topology: macOS as the Server, Windows as the Client.
2. Setup Server (macOS):
   - Run `InputLeap.app`, and select "Server (Share this computer's mouse and keyboard)".
   - Click "Start" to launch the service.
3. Setup Client (Windows):
   - Run the installed Windows client, and select "Client (Control this computer)".
   - Input the Server's LAN IP address or host name.
   - Click "Start" to establish the connection.
4. Clipboard & File Transfer:
   - Once connected, copy and paste text or images directly using standard shortcuts (Ctrl+C/Ctrl+V).
   - Drag and drop files/folders across screen boundaries; they will be streamed asynchronously in the background.

## System Permissions & Network Configuration

### macOS Permissions
To allow input capture and injection, macOS requires system authorization:
1. Open **System Settings -> Privacy & Security -> Accessibility**, enable `InputLeap`.
2. Open **System Settings -> Privacy & Security -> Input Monitoring**, enable `InputLeap`.

> [!WARNING]
> **Debugging Notice**: If you re-compile the app, macOS TCC subsystem might silently ignore the existing toggles due to `cdhash` identity changes.
> **Fix**: Remove `InputLeap` from the lists using the **Minus (-)** button, restart the app, and re-enable permissions.

### Windows Firewall Configuration
Ensure the Windows Defender Firewall allows traffic through:
- **`24800` (TCP)**: Control channel for keyboard, mouse and clipboard sync.
- **`24801` (UDP)**: QUIC transport channel for high-speed file transfer.

Installation and client-only operation create no firewall rules. If Windows prompts, allow these ports for Private networks only; never expose them on Public networks.

## Build From Source

### Build macOS Client/Server
- Install Xcode Command Line Tools:
```bash
xcode-select --install
```
- Navigate into the `inputleapultimate` folder and build:
```bash
cd inputleapultimate
CONFIGURATION=release ./build-app.sh
```
- The script builds and signs in a temporary directory, installs to `/Applications/InputLeap.app`, then removes in-repo build output and stale LaunchServices registrations. A running old instance is quit first. The script fails explicitly when the signing identity is missing.

### Build Windows Client/Server
- Requires Windows, MSVC, CMake 3.25+, Ninja, and Rust stable-msvc.
- Build from the repository root:
```powershell
git submodule update --init --recursive
pwsh -File build.ps1
```
- Outputs: `build/InputLeapUI.exe`, `build/InputLeapFileHost.exe`, and `target/release/il-agent.exe`.

## Project Structure

```text
InputLeapUltimate/
├── README.md               # Chinese Instructions
├── README_EN.md            # English Instructions
├── README-Windows.md       # Windows build and constraints
├── DESIGN.md               # Windows UI design system
├── CLAUDE.md               # Repository operation and environment rules
├── assets/                 # Documentation assets
├── docs/                   # Architecture, wire protocol, coding rules, status, and testing
├── inputleapultimate/      # macOS Swift native project
│   ├── Package.swift       # Swift package file
│   ├── Sources/            # macOS Swift sources
│   ├── Tests/              # macOS unit tests
│   └── build-app.sh        # build, sign, and install to /Applications
├── crates/                 # Windows Rust workspace: il-proto / il-agent
├── ui/                     # Windows C++ iwmeiUI front end
├── clipboard-filehost/     # Virtual file clipboard host
├── third_party/iwmeiUI/    # git submodule
├── accept-client/          # Standalone QUIC receiver debug tool
├── reference/              # Legacy C# and UI screenshots (gitignored)
├── fixtures/               # Cross-language wire fixtures
├── tools/                  # wire-oracle and other verification tools
├── history/                # Session history records
└── .planning/              # Archived plans
```

## Development Docs

- Mandatory coding and protocol rules: [docs/codingrule.md](docs/codingrule.md)
- Dual-platform architecture and feature overview: [docs/architecture.md](docs/architecture.md)
- Wire protocol, current status, and testing: [docs/README.md](docs/README.md)
- Historical plans are archived under `.planning/`; session records live in `history/`.

## Acknowledgements

Thanks to [input-leap/input-leap](https://github.com/input-leap/input-leap) open-source community and the Synergy/Barrier reverse engineering team.

## Disclaimers

This is an unofficial implementation. Apple, macOS, Windows, and related trademarks belong to their respective owners.
