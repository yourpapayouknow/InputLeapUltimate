# Windows InputLeap verification ledger

This file is the release gate for the Windows native peer. An item is not closed
until its listed evidence is recorded here.

| ID | Risk | Current status | Required closure evidence |
| --- | --- | --- | --- |
| WIN-01 | WinUI window, menus, tray and file picker | Pending interactive desktop | Windows 11 screen recording and keyboard-only pass |
| WIN-02 | High DPI, multi-monitor negative coordinates and UIPI | Pending hardware test | Two-monitor test including elevated target failure state |
| WIN-03 | Narrator, access keys and high contrast | Pending interactive desktop | Narrator and high-contrast acceptance record |
| WIN-04 | Mac server to Windows client, TLS trust and rejection | Passed 2026-07-27: correct pin reached Ready; wrong pin failed closed on LAN | Both TLS acceptance and rejection captured on LAN |
| WIN-05 | Windows server to Mac client, TLS trust and rejection | Passed 2026-07-27: correct pin reached Ready; wrong pin left zero accepted clients on LAN | Both TLS acceptance and rejection captured on LAN |
| WIN-06 | Bidirectional input, reconnect and silent-session recovery | Partial: Windows client recovered Ready after a live Mac server stop/restart | Fault-injection matrix results |
| WIN-07 | Explorer delayed single/multiple file and directory paste | Root cause fixed: a remote clipboard notification no longer materializes delayed CF_HDROP before user paste; focused 1/1 and full 100/100 tests pass; pending Explorer re-test | Ctrl+V, context menu and command-bar each request once without blocking Explorer |
| WIN-08 | Finder delayed paste from Windows source | Partial: Windows-to-Mac QUIC mTLS payload and hash verified on LAN | Hash and request-timing evidence |
| WIN-09 | Eight-hour stability and cache cleanup | Blocked by external shutdown: client was Ready with 38.4-41.0 MB working set until `shutdown.exe` stopped Windows at 01:00; no `SOAK COMPLETE` was written. A logged-in Windows desktop session is required before rerunning. | Eight uninterrupted hours, both completion records, memory trend and bounded cache inspection |
| WIN-10 | Firewall behavior | Partial: profiles disabled; bidirectional control and UDP/QUIC reached isolated LAN listeners 2026-07-27 | Firewall-enabled listener and prompt/rule verification |
| WIN-11 | Original Windows cross-screen motion lifecycle | Automated state regression and 99/99 full tests passed; x64/ARM64 Release builds have zero warnings and errors | Two-direction physical cross-screen, negative-coordinate multi-monitor, drag and Explorer/taskbar restoration |

Automated evidence currently available: 100 protocol, core and Windows adapter
tests; zero-warning Release build; x64/ARM64 self-contained publish; bidirectional
native LAN control Ready, exact TLS pin acceptance/rejection, DFCB decoding and
QUIC mTLS payload verification. Interactive input, Explorer/Finder paste, enabled
firewall and eight-hour soak remain release gates.
