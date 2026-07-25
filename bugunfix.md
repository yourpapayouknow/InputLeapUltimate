# Windows InputLeap verification ledger

This file is the release gate for the Windows native peer. An item is not closed
until its listed evidence is recorded here.

| ID | Risk | Current status | Required closure evidence |
| --- | --- | --- | --- |
| WIN-01 | WinUI window, menus, tray and file picker | Pending interactive desktop | Windows 11 screen recording and keyboard-only pass |
| WIN-02 | High DPI, multi-monitor negative coordinates and UIPI | Pending hardware test | Two-monitor test including elevated target failure state |
| WIN-03 | Narrator, access keys and high contrast | Pending interactive desktop | Narrator and high-contrast acceptance record |
| WIN-04 | Mac server to Windows client, TLS trust and rejection | Partial: non-TLS Core Ready verified 2026-07-25 | Both TLS acceptance and rejection captured on LAN |
| WIN-05 | Windows server to Mac client, TLS trust and rejection | Partial: macOS raw InputLeap peer reached Ready 2026-07-25 | Both TLS acceptance and rejection captured on LAN |
| WIN-06 | Bidirectional input, reconnect and silent-session recovery | Pending matrix | Fault-injection matrix results |
| WIN-07 | Explorer delayed single/multiple file and directory paste | Pending Explorer test | Ctrl+V, context menu and command-bar each request once |
| WIN-08 | Finder delayed paste from Windows source | Pending matrix | Hash and request-timing evidence |
| WIN-09 | Eight-hour stability and cache cleanup | Pending soak | Eight-hour logs and bounded cache inspection |
| WIN-10 | Firewall behavior | Partial: profiles disabled; macOS reached temporary TCP listener 2026-07-25 | Firewall-enabled listener and prompt/rule verification |

Automated evidence currently available: protocol, core and Windows adapter test
suites; x64/ARM64 self-contained publish. It does not close any Pending item.
