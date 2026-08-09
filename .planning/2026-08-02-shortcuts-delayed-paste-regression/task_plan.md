# Task Plan: Shortcut Modifiers and Delayed Paste Regression

## Goal
Restore Mac-to-Windows modifier shortcuts such as Ctrl+C/Ctrl+V and make delayed file paste complete through the existing clipboard, DFCB, and QUIC path.

## Current Phase
Complete

## Phases

### Phase 1: Live State and Root Cause
- [x] Inspect the effective Mac and Windows builds, commits, processes, listeners, and logs
- [x] Trace modifier capture, wire encoding, decode, and Windows injection
- [x] Trace delayed file offer, clipboard publication, on-demand request, and QUIC completion
- [x] Identify the first failing boundary for the shortcut defect and the shortcut-gated file-paste report
- **Status:** completed

### Phase 2: Minimal Regressions and Fixes
- [x] Add the smallest failing check for the confirmed modifier defect
- [x] Fix the shared modifier root cause without changing the wire contract
- [x] Add the smallest failing check for the confirmed delayed-paste defect
- [x] Fix the existing delayed path without adding a second transfer mechanism
- **Status:** completed

### Phase 3: Verification and Deployment
- [x] Run focused and full tests on every modified platform
- [x] Build Release artifacts with zero new warnings/errors
- [x] Commit the independent modifier defect
- [x] Deploy the verified builds to the actual Mac and Windows runtime
- [x] Perform physical Ctrl+C/Ctrl+V acceptance through the Mac capture and Windows injection path
- [x] Perform Explorer delayed file paste acceptance without using the Ctrl+V shortcut
- **Status:** completed

## Success Criteria
- Ctrl+C and Ctrl+V arrive on Windows with Ctrl held; plain C/V remain unchanged.
- Explorer requests a copied Mac file only at paste time and receives the exact file through QUIC without freezing.
- No new compatibility layer, dependency, or parallel clipboard/file-transfer path.

## Assumptions
- The active direction is macOS as InputLeap server and Windows 11 as client.
- “文件延迟粘贴” means Finder copy on macOS followed by paste into Windows Explorer.
- Existing DCLP/DFCB/QUIC/OLE architecture remains the required implementation.

## Errors Encountered
| Error | Resolution |
|---|---|
| Remote SSH commands start `/usr/bin/bash` before `pwsh.exe` | Stopped remote command execution; used shell-free SFTP for read-only source/runtime inspection and backups. User must change the Windows OpenSSH default shell to PowerShell 7 before remote edit/build/test/deploy. |
| Initial SFTP backup path used `/f/` | Inspected SFTP roots and used `/F:/Backup/...`; all planning files were then backed up successfully. |
| Retried `ssh windows` after the connection repair, but it still started `/usr/bin/bash` | Stopped SSH again with no fallback. Switched to the user's connected Codex Windows host, where explicit `pwsh.exe` 7.6.1 validation succeeded. |
| First red test used `CollectionAssert.AreEquivalent` with a `HashSet<ushort>` and failed to compile | Stopped before the product fix, added only `.ToArray()`, then reran the red test and confirmed the intended old-VK mismatch. |
| Shortcut backup parent directory did not yet exist | Created only the required session backup path, then copied and verified the `.lnk` by length and SHA256 before modification. |
| WScript changed `WorkingDirectory` while saving the new shortcut target | Restored every non-target property from the verified backup and confirmed only `TargetPath` changed. |
| `Get-NetTCPConnection` exceeded the bounded read-only timeout | Used `netstat.exe -ano -p tcp` from the verified PowerShell 7 process; no network state was modified. |
| The first post-Start TCP verification script had a PowerShell pipeline parse error | Did not invoke Start again; corrected only the read-only polling expression and confirmed the original connection result. |
| Windows Codex host disconnected while returning post-TLS diagnostics; SFTP also hung | Stopped the bounded SFTP attempt with Ctrl-C and made no SSH Shell fallback. Continue remote runtime work only when the Codex host is online again. |
| After reboot, `ssh windows` still dispatches commands through `/usr/bin/bash`; `sshd_config` only defines the SFTP subsystem | Stopped before PowerShell or Codex launch. No compliant PowerShell subsystem exists; the user must open Codex manually or fix the OpenSSH `DefaultShell`. |
| The pre-shutdown Windows projectless `Test task` no longer resolves by its global task ID | Confirmed the Codex host link exists, but no Windows task is currently exposed. A new or reopened projectless Windows task is required as the PowerShell execution bridge; no Windows project registration is needed. |
| Tried to hand off a Mac projectless task and then the Mac InputLeap project task to Windows | The projectless task is not handoff-eligible, and the project task correctly failed because Windows has no matching saved project. Stopped without copying source or creating a Windows project. |
| The first renewed SFTP config probe included an automatic temporary-directory cleanup | Local command safety rejected it before SFTP ran. Retried without deletion and completed the read-only probe. |
| User supplied the older `ssh windows` plus explicit `pwsh.exe` workflow | Rechecked the active server configuration: only the SFTP subsystem exists, so SSH remote commands still require the prohibited `/usr/bin/bash` dispatcher before `pwsh.exe`. Do not reuse that wrapper under the current Shell rules. |
| The new SSH link initially needed process verification | Confirmed the remote command process and its parent are both the same PowerShell Core 7.6.1 `pwsh.exe`; resumed Windows work with no Bash or legacy-shell hop. |
| A WMI process query used an invalid filter expression | Replaced it with native `Get-Process` inspection; no runtime state was changed. |
| macOS `log` resolved to the Zsh arithmetic builtin | Used the explicit native executable `/usr/bin/log`. |
| The first Session 1 clipboard write briefly hit the clipboard lock | Retried through the same STA PowerShell 7 process; later Ctrl+C/Ctrl+V acceptance completed normally. |
| A second scheduled UIA task could not find the already-closed InputLeap menu popup | Keep menu open and invoke `Show Log` inside one Session 1 task instead of splitting the action across tasks. |
| Initial publish verification expected `resources.pri` | Verified the actual unpackaged WinUI artifact is `InputLeap.WinUI.pri`; publish output was complete. |
| The first delayed-paste acceptance treated empty WinForms formats as proof that no OLE object existed | Used native clipboard-sequence/format inspection; the object was stable but only exposed OLE private formats, isolating format enumeration. |
| Temporary patch files initially had invalid hand-written hunk counts | `git apply` rejected them before source changes; corrected the patch metadata, then reapplied and verified the exact diff. |
| First final-build UI restart looked up `MainWindowHandle` after launch and received zero | The old app had exited and `69adabf` had launched; selected `StartButton` directly from the Session 1 UI Automation tree by PID and connected it without relaunching. |
