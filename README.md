# InputLeapUltimate

InputLeapUltimate is a premium, high-performance, and low-latency cross-screen keyboard/mouse sharing and clipboard sync utility for Windows and macOS. 

This repository is organized as a monorepo containing both native peers:
- `mac/`: The macOS native peer implemented in Swift.
- `win/`: The Windows native peer implemented in C# using .NET 10 and WinUI 3.

---

## Key Features

1. **Ultra-Low Latency Mouse & Keyboard Replication**: TCP No-Delay (Nagle's Algorithm disabled) ensures sub-millisecond network latency on local lossless LANs.
2. **DPI-Aware Coordinate Normalization**: Dynamic display scaling mapping handles mismatched display resolutions (e.g. Retina displays and 4K ultra-wide monitors) perfectly without speed or acceleration distortion.
3. **Parity Clipboard Sync**: Seamlessly syncs text (UTF-8, emojis) and images (transcodes PNG to Windows-native `CF_DIB` format automatically).
4. **Resilient File & Folder Transfers**: Supports dragging and dropping files/folders with automatic ZIP archiving, size limit enforcement (256MiB limit), and multi-threaded isolation to prevent explorer deadlock hangs.

---

## macOS Permission Setup Guide (Accessibility & Input Monitoring)

To allow InputLeapUltimate to capture mouse movement, keystrokes, and inject inputs when acting as client/server, macOS requires active permissions:

### Step-by-Step Walkthrough

1. **Launch the Application**: Open the `InputLeap.app` bundle.
2. **Accessibility Permission (辅助功能)**:
   - When you click **"Start"**, macOS will prompt you with a dialog saying *“InputLeap would like to control this computer using accessibility features”*.
   - Click **"Open System Settings"** (打开系统设置).
   - In *System Settings -> Privacy & Security -> Accessibility* (辅助功能), locate `InputLeap` in the list and toggle the switch to **ON** (Enabled).
3. **Input Monitoring Permission (输入监听)**:
   - Go to *System Settings -> Privacy & Security -> Input Monitoring* (输入监听).
   - Ensure the switch for `InputLeap` is toggled to **ON** (Enabled).

### Troubleshooting Permission Denials (cdhash Identity Changes)
> [!IMPORTANT]
> If you compile a new version of the app or replace the binary, macOS TCC (Transparency, Consent, and Control) security subsystem may silently ignore the existing toggles because the binary's `cdhash` signature changed.
> 
> **How to fix**:
> 1. Open *System Settings -> Privacy & Security -> Accessibility* (and *Input Monitoring*).
> 2. Locate the existing `InputLeap` entry.
> 3. Click the **Minus (-)** button to completely delete the entry from the list.
> 4. Restart the application and click **"Start"** again. When prompted, toggle the newly created entries to **ON**.

---

## Windows Setup Guide

### 1. Firewall Access
For the control channel and high-speed file transfer to function, Windows Firewall must allow inbound traffic on:
- **Port `24800` (TCP)**: InputLeap Control Channel
- **Port `24801` (UDP)**: QUIC High-Speed File Transfer

### 2. TLS Certificate Trust
On initial connection, both peers will present a TLS certificate fingerprint. Verify the fingerprint on screen and click **"Trust"** to establish a secure link.
