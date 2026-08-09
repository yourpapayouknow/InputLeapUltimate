# Progress Log

## 2026-07-30 Windows original motion lifecycle
- Compared the managed capture/session flow with InputLeap v3.0.2 `MSWindowsScreen::{canLeave,leave,enter,onMouseMove,warpCursor,warpCursorNoFlush}`.
- Removed the shared `WM_MOUSEMOVE` relative mapper and emitted distinct primary absolute and secondary relative motion at the capture boundary.
- Added mark filtering, PRE/POST warp state, primary-screen recentering, virtual-desktop bogus-delta rejection, direction/mark rejection and local pre-leave key release.
- Targeted motion checks passed 6/6; full Windows tests passed 99/99; x64 and ARM64 Release builds completed with zero warnings/errors.
- Backed up `bugunfix.md` before adding only the WIN-11 evidence row; preserved the user's existing unstaged WIN-09 update.
- Committed the isolated behavior as `0e61c77 fix(windows): restore original cross-screen motion lifecycle`.
- Published the self-contained x64 build to the versioned `0e61c77` directory, backed up and updated the desktop shortcut, and launched PID 18192 in interactive Session 1.
- The interactive UI Automation probe found an enabled, on-screen `InputLeap` `WinUIDesktopWin32WindowClass`; the one-shot launch/probe tasks were removed.
- Two-direction physical cross-screen, multi-monitor negative-coordinate, drag and Explorer/taskbar acceptance remain external gates.

## 2026-07-30 Windows TLS/QUIC recovery regression
- Initialized CodeGraph in the Windows repository after explicit user approval: 77 files, 1,222 nodes and 3,366 edges.
- Traced the single persisted/exportable `ControlTlsConfiguration` through control TLS reconnect and QUIC sender/receiver authentication.
- Added one lifecycle regression using the same client/server identity objects for Ready, disconnect, reconnect to Ready, and QUIC mTLS transfer.
- Targeted regression passed 1/1; the full solution passed 98/98; Release build completed with 0 warnings and 0 errors.
- Left production TLS code unchanged; real lock-screen and Modern Standby acceptance remain physical-device gates.
- Committed the isolated lifecycle regression as `37fca45 test(windows): verify TLS identity reuse after reconnect`.

## 2026-07-30 Windows sleep/TLS parity handoff
- Audited `ControlTlsConfiguration.FromPem`, `TlsStream`, `ControlClient` reconnect, and QUIC authentication on the Windows host.
- Confirmed Windows already uses a retained `PersistKeySet` identity; the macOS temporary-keychain unlock fix is not portable or necessary by API shape.
- Backed up `plan_win.md` to `F:\Backup\2026-07-30_1456_InputLeap_plan_win_tls_resume\plan_win-before.md`.
- Added WIN-10 with regression-first, physical Windows 11 lock/sleep, 10.1.1.x, input/UI, and TLS/QUIC acceptance gates.
- Committed only `plan_win.md` as `5f2fc90 docs(windows): plan sleep TLS parity`.

## Session: 2026-07-27

### Current Status
- **Phase:** 1 - Requirements & Discovery
- **Started:** 2026-07-27

### Actions Taken
- Read the planning-with-files skill and restored existing project planning context.
- Created scoped plan `2026-07-27-windows-core-parity-convergence`.
- Recorded user scope, codingrule.md constraints, and initial Windows parity findings.
- Used CodeGraph context/explore to trace macOS negotiated protocol minor, DFCB capability gating, reconnect reset, and delayed paste behavior.
- Confirmed exact macOS client/server DFCB gates and found Windows' CIAK-ready test is intentionally divergent from current macOS behavior.
- Implemented per-client/per-peer negotiated minor tracking and DFCB capability gating in Windows Core.
- Added symmetric client/server protocol 1.6 regressions; both targeted tests pass.
- Verified the DFCB change with all 63 tests, a clean x64 Release build, and `git diff --check`.
- Committed the verified DFCB capability gate as `085f11d`.
- Changed client readiness to ignore `CIAK` and wait for valid `DSOP`, matching macOS.
- Updated the affected handshake, keepalive, and input regressions; all targeted and full tests pass.
- Committed the CIAK/DSOP state fix as `d33baa6`.
- Enforced the macOS text-clipboard option gates in the Windows Core receive path.
- Committed the clipboard option fix as `062de47`.
- Cleared negotiated file capability immediately on clean connection loss, matching macOS reconnect reset behavior.
- Committed the clean-disconnect capability reset as `4a2d6af`.
- Changed server peer failures to remove only the bad connection while the listener remains usable, matching macOS.
- Updated the malformed clipboard regression to verify sender disconnect/reconnect instead of a global server failure.
- Committed server peer isolation as `00355ae`.
- Returned the server input router to the local screen when its active remote peer disconnects.
- Committed active-peer routing reset as `e7ec353`.
- Clamped server-stored client dimensions to at least 1, matching macOS.
- Committed client dimension clamping as `27a75e1`.
- Added the macOS-equivalent file-peer disconnect notification and cancel-all hook for pending delayed paste work.
- Committed delayed-paste disconnect cancellation as `7123998`.
- Replaced the client's hard-coded 1920x1080 QINF response with the current Windows virtual desktop size.
- Committed dynamic client desktop reporting as `f423749`.
- Matched macOS file-offer routing: active capable peer, or the sole capable peer while local; legacy peers are filtered at broadcast.
- Committed active file-offer routing as `d7d07ea`.
- Centralized QUIC port, ALPN, and idle timeout in the existing file message type; no new abstraction or dependency.
- Committed file-transfer constant consolidation as `4a1e607`.
- Enforced the macOS/codingrule 10 GiB default QUIC file-size limit before accepting an offer.
- Committed QUIC file-size enforcement as `4347dff`.
- Made new offers and cancellation resolve all displaced delayed-paste waiters instead of leaving Explorer blocked.
- Committed delayed-paste replacement/cancel handling as `05f5f5b`.
- Wired server/client disconnected, connecting, and failed states to cancel pending delayed paste, matching macOS.
- Committed session-loss delayed-paste cancellation as `9ee3cb3`.
- Added per-item delayed-paste failure so one bad directory does not cancel unrelated files in the same offer.
- Committed per-item delayed-paste failure as `c6f5c7f`.
- Ported macOS pointer coordinate/edge transition logic into the existing Core screen router.
- Committed Core pointer routing as `d9aa6a9`.
- Wired Windows low-level mouse capture to absolute remote motion, cross-remote transitions, local return, and native cursor recentering.
- Committed Windows pointer integration as `5a0af59`.
- Removed the now-obsolete Windows-only entry-point mapper and its duplicate test.
- Committed obsolete entry-mapper removal as `5b5b3c5`.
- Added DKRP generation for repeated Windows key-down events, matching macOS.
- Committed Windows key-repeat forwarding as `d178ef8`.
- Added horizontal wheel capture and injection so both DMWM axes match macOS.
- Matched macOS clipboard ownership handling: every unsuppressed clipboard change now clears the previous outgoing file offer and cancels delayed paste work, including text/empty clipboard changes.
- Committed clipboard ownership convergence as `cf0f690`.
- Replaced the shared `.partial` QUIC receive path with the macOS-style per-transfer UUID temporary file.
- Committed concurrent QUIC receive isolation as `6ee05c0`.
- Matched macOS connection-loss handling by clearing the exact failed stream before announcing reconnect and entering `Connecting` immediately.
- Committed stale-stream/reconnect convergence as `0f16dc6`.
- Corrected Windows protocol button IDs to the macOS contract: right is 2 and middle is 3 in both capture and injection.
- Committed bidirectional button mapping parity as `de5e94e`.
- Made key-up frames carry the post-release modifier mask, preserved Caps Lock in the mask, synchronized remote Caps Lock, and tracked left/right modifier keys for disconnect release.
- Committed modifier-state convergence as `2dd6c79`.
- Matched macOS ZIP entry-type validation by rejecting symlinks, reparse points, and non-file/non-directory Unix entry types before extraction.
- Committed safe archive entry validation as `7fa3016`.
- Ensured failed directory extraction removes its transfer-ID cache directory instead of leaving partial output.
- Committed extraction failure cleanup as `40479f3`.
- Ensured failed on-demand directory ZIP creation removes its transfer-ID staging directory.
- Committed archive creation cleanup as `c6fe22d`.
- Made the delayed OLE clipboard provider clear itself only while it still owns the clipboard, preserving newer user clipboard content and always balancing OLE initialization.
- Committed clipboard ownership-safe disposal as `77becd6`.
- Restored the codingrule modifier-release guarantee for the macOS-style immediate `Connecting` state after link loss.
- Committed reconnect modifier release as `6e299f1`.
- Removed WinUI's duplicate incoming-file dictionary and made the thread-safe delayed-paste coordinator the single source for transfer metadata, matching macOS.
- Unified cleanup of outgoing offers and OLE providers on clipboard ownership/session loss, with UI-thread dispatch enforced for state updates.
- Committed file clipboard lifecycle convergence as `a4e0b37`.
- Split text clipboard peer selection from the protocol-1.7 file capability gate so legacy 1.6 peers continue receiving text.
- Committed text clipboard compatibility as `fb597ec`.
- Matched macOS DFCB routing: a local offer targets the active/sole capable peer, and an inbound client offer is consumed by the server instead of being relayed to unrelated clients.
- Committed single-peer file offer routing as `7ffdfc8`.
- Isolated established-peer write failures so a dead recipient cannot tear down a healthy source session or permanently stop the Windows input sender.
- Committed peer send isolation as `dea1996`.
- Matched macOS startup recovery: an unavailable server leaves the client in `Connecting` and retries every second; TLS authentication rejection remains terminal `Failed`.
- Committed initial-connect recovery as `9d2209b`.
- Made a new Connect/Reload wait for the cancelled reconnect loop to exit before starting its own retry, preventing a lost replacement attempt.
- Committed reconnect replacement as `8a79441`.
- Matched macOS invalid-DSOP handling: odd option pairs close the stream and remain terminal `Failed` instead of reconnecting forever.
- Committed invalid option fail-closed behavior as `5f01314`.
- Added a pinned-TLS rejection regression proving an untrusted server remains terminal `Failed` beyond the reconnect interval.
- Committed TLS rejection coverage as `8d97103`.

### Test Results
| Test | Expected | Actual | Status |
|------|----------|--------|--------|
| Windows DFCB protocol 1.6 client/server regressions | Unsupported DFCB ignored without disconnect or delivery | 2/2 passed | passed |
| Full Windows solution tests | All protocol, core, and Windows tests pass | 63/63 passed | passed |
| Windows x64 Release build | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Diff check | No whitespace errors | clean | passed |
| Windows CIAK/DSOP state regressions | Client remains handshaking after CIAK and reaches Ready after DSOP | 3/3 passed | passed |
| Full tests after CIAK/DSOP change | All protocol, core, and Windows tests pass | 63/63 passed | passed |
| Release build after CIAK/DSOP change | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Windows client clipboard option regression | Disabled and oversized payloads ignored; allowed payload delivered | 1/1 passed | passed |
| Full tests after clipboard option change | All protocol, core, and Windows tests pass | 64/64 passed | passed |
| Release build after clipboard option change | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Reconnect capability reset | DFCB support is false immediately after server loss and reconnect still succeeds | 1/1 passed | passed |
| Full tests after capability reset | All protocol, core, and Windows tests pass | 64/64 passed | passed |
| Release build after capability reset | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Server peer isolation regressions | Malformed DINF/DCLP drop only the sender; valid clients can reconnect/connect | 2/2 passed | passed |
| Full tests after peer isolation | All protocol, core, and Windows tests pass | 65/65 passed | passed |
| Release build after peer isolation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Active-peer disconnect routing | Active remote routing returns local after the peer disconnects | 1/1 passed | passed |
| Full tests after routing reset | All protocol, core, and Windows tests pass | 66/66 passed | passed |
| Release build after routing reset | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Client dimension clamp | Zero-width/height DINF is stored as 1x1 | 1/1 passed | passed |
| Full tests after dimension clamp | All protocol, core, and Windows tests pass | 67/67 passed | passed |
| Release build after dimension clamp | Zero warnings and errors | 0 warnings, 0 errors | passed |
| File-peer disconnect notification | Protocol 1.7 peer disconnect is reported and wired to cancel pending paste work | 1/1 passed | passed |
| Full tests after file-peer cancellation | All protocol, core, and Windows tests pass | 68/68 passed | passed |
| Release build after file-peer cancellation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Dynamic client desktop size | QINF reports the supplied current desktop dimensions | 1/1 passed | passed |
| Full tests after desktop-size fix | All protocol, core, and Windows tests pass | 69/69 passed | passed |
| Release build after desktop-size fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| File-offer peer selection/capability | Active peer selected; legacy 1.6 peer receives no broadcast DFCB | 2/2 passed | passed |
| Full tests after file-offer routing | All protocol, core, and Windows tests pass | 70/70 passed | passed |
| Release build after file-offer routing | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after constant consolidation | All protocol, core, and Windows tests pass | 70/70 passed | passed |
| Release build after constant consolidation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| QUIC file-size rejection | Receiver rejects an offer over its configured maximum before transfer | 1/1 passed | passed |
| Full tests after QUIC size limit | All protocol, core, and Windows tests pass | 71/71 passed | passed |
| Release build after QUIC size limit | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Delayed-paste replacement/cancel | Replaced and cancelled items resolve null and do not re-request | 2/2 passed | passed |
| Full tests after delayed-paste lifecycle fix | All protocol, core, and Windows tests pass | 72/72 passed | passed |
| Release build after delayed-paste lifecycle fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Session-loss delayed-paste cancellation | Connection loss resolves pending paste with null | 1/1 passed | passed |
| Full tests after session-loss cancellation | All protocol, core, and Windows tests pass | 73/73 passed | passed |
| Release build after session-loss cancellation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Per-item delayed-paste failure | Failed item resolves null while a sibling completes normally | 1/1 passed | passed |
| Full tests after per-item failure | All protocol, core, and Windows tests pass | 74/74 passed | passed |
| Release build after per-item failure | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Core pointer routing | Local/remote/remote/local transitions map and offline neighbors clamp | 2/2 passed | passed |
| Full tests after pointer-router port | All protocol, core, and Windows tests pass | 76/76 passed | passed |
| Release build after pointer-router port | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Windows pointer delta/reset mapping | Recentered baseline produces exact subsequent deltas | 1/1 passed | passed |
| Full tests after Windows pointer integration | All protocol, core, and Windows tests pass | 76/76 passed | passed |
| Release build after Windows pointer integration | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after duplicate mapper removal | All remaining protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after duplicate mapper removal | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Windows key repeat mapping | Repeated key-down produces DKRP with key, mask, count, and button fields | 1/1 passed | passed |
| Full tests after key-repeat fix | All protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after key-repeat fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Horizontal mouse wheel mapping | WM_MOUSEHWHEEL maps to DMWM x delta and injector handles both axes | 1/1 passed | passed |
| Full tests after wheel-axis fix | All protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after wheel-axis fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after clipboard ownership fix | All protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after clipboard ownership fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after QUIC temporary-file isolation | All protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after QUIC temporary-file isolation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Reconnect and heartbeat-loss regressions | Old stream is unavailable and state moves directly to Connecting | 2/2 passed | passed |
| Full tests after stale-stream fix | All protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after stale-stream fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Windows right/middle protocol mapping | Captured right is 2 and middle is 3 | 2/2 mapper tests passed | passed |
| Full tests after button mapping fix | All protocol, core, and Windows tests pass | 75/75 passed | passed |
| Release build after button mapping fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Modifier transition regression | Key-up clears Shift; Caps Lock toggles once and repeats do not retoggle | 1/1 passed | passed |
| Full tests after modifier-state fix | All protocol, core, and Windows tests pass | 76/76 passed | passed |
| Release build after modifier-state fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Unsafe ZIP entry type regression | Symbolic-link entry is rejected before extraction | 1/1 passed | passed |
| Full tests after ZIP entry validation | All protocol, core, and Windows tests pass | 77/77 passed | passed |
| Release build after ZIP entry validation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Failed directory extraction cleanup | Duplicate-entry failure leaves no partial transfer directory | 1/1 passed | passed |
| Full tests after extraction cleanup | All protocol, core, and Windows tests pass | 78/78 passed | passed |
| Release build after extraction cleanup | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Failed archive creation cleanup | ZIP creation failure leaves no partial transfer directory | 1/1 passed | passed |
| Full tests after archive cleanup | All protocol, core, and Windows tests pass | 79/79 passed | passed |
| Release build after archive cleanup | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after OLE ownership fix | All protocol, core, and Windows tests pass | 79/79 passed | passed |
| Release build after OLE ownership fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after reconnect modifier release | All protocol, core, and Windows tests pass | 79/79 passed | passed |
| Release build after reconnect modifier release | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Delayed-paste metadata lookup/cancel | Coordinator exposes active item metadata and removes it on cancel | 5/5 passed | passed |
| Full tests after file lifecycle unification | All protocol, core, and Windows tests pass | 79/79 passed | passed |
| Release build after file lifecycle unification | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Legacy clipboard peer selection | Protocol 1.6 peer is eligible for text but not DFCB | 1/1 passed | passed |
| Full tests after text clipboard compatibility | All protocol, core, and Windows tests pass | 79/79 passed | passed |
| Release build after text clipboard compatibility | Zero warnings and errors | 0 warnings, 0 errors | passed |
| File offer peer isolation | Server consumes source offer without relaying it to another client | 4/4 file relay tests passed | passed |
| Full tests after file offer routing | All protocol, core, and Windows tests pass | 80/80 passed | passed |
| Release build after file offer routing | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Full tests after peer send isolation | All protocol, core, and Windows tests pass | 80/80 passed | passed |
| Release build after peer send isolation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Initial connection retry | Client reaches Ready after server starts later on the selected port | 2/2 reconnect tests passed | passed |
| Full tests after initial retry | All protocol, core, and Windows tests pass | 81/81 passed | passed |
| Release build after initial retry | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Pending reconnect replacement | Second endpoint becomes Ready after replacing an active retry | 3/3 reconnect tests passed | passed |
| Full tests after reconnect replacement | All protocol, core, and Windows tests pass | 82/82 passed | passed |
| Release build after reconnect replacement | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Invalid option fail-closed | Client remains Failed beyond the reconnect delay | 1/1 passed | passed |
| Full tests after invalid options handling | All protocol, core, and Windows tests pass | 83/83 passed | passed |
| Release build after invalid options handling | Zero warnings and errors | 0 warnings, 0 errors | passed |
| TLS rejection fail-closed | Untrusted certificate throws authentication failure and does not reconnect | 1/1 passed | passed |
| Full tests after TLS rejection coverage | All protocol, core, and Windows tests pass | 84/84 passed | passed |
| Release build after TLS rejection coverage | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Direct versus delayed QUIC destinations | Explicit transfer lands in the selected destination; transfer-ID data lands in the isolated cache | 3/3 QUIC tests passed | passed |
| Full tests after destination parity fix | All protocol, core, and Windows tests pass | 85/85 passed | passed |
| Release build after destination parity fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| QUIC cancel compatibility | Swift cancel JSON decodes and the receiver exits without treating it as invalid completion | 2/2 wire tests passed | passed |
| Full tests after QUIC cancel fix | All protocol, core, and Windows tests pass | 85/85 passed | passed |
| Release build after QUIC cancel fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Typed file-clipboard session boundary | Core validates DFCB and WinUI receives and sends business messages only | 4/4 relay tests passed | passed |
| Full tests after DFCB boundary refactor | All protocol, core, and Windows tests pass | 85/85 passed | passed |
| Release build after DFCB boundary refactor | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Typed text-clipboard session boundary | Core validates DCLP and WinUI handles clipboard payload bytes only | 7/7 clipboard/session tests passed | passed |
| Full tests after DCLP boundary refactor | All protocol, core, and Windows tests pass | 85/85 passed | passed |
| Release build after DCLP boundary refactor | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Windows ZIP path security | Backslash traversal and NTFS alternate-stream entries are rejected before any directory creation | 5/5 archive tests passed | passed |
| Full tests after ZIP path hardening | All protocol, core, and Windows tests pass | 87/87 passed | passed |
| Release build after ZIP path hardening | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Delayed-paste thread ownership | Explorer's OLE resolver calls Core sessions without reading WinUI controls off thread | Existing 5 coordinator and 1 delayed-data tests passed | passed |
| Full tests after resolver thread fix | All protocol, core, and Windows tests pass | 87/87 passed | passed |
| Release build after resolver thread fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Serialized server routing | Socket disconnects, hooks, active-peer selection, and stop share one state lock | 10/10 routing and named-peer tests passed | passed |
| Full tests after routing serialization | All protocol, core, and Windows tests pass | 88/88 passed | passed |
| Release build after routing serialization | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Input validation before injection | Valid unknown keys are ignored; malformed trailing data is rejected before any SendInput call | 2/2 reverse-map tests passed | passed |
| Full tests after input validation fix | All protocol, core, and Windows tests pass | 89/89 passed | passed |
| Release build after input validation fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Per-item delayed-send cancellation | A failed source item returns DFCB cancel while later requested items still transfer | 2/2 outgoing-service tests passed | passed |
| Full tests after delayed-send failure isolation | All protocol, core, and Windows tests pass | 90/90 passed | passed |
| Release build after delayed-send failure isolation | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Explicit file peer selection | Server mode targets the active client or the sole connected client | Existing sole/active peer tests passed | passed |
| Full tests after explicit peer fix | All protocol, core, and Windows tests pass | 90/90 passed | passed |
| Release build after explicit peer fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Explorer asynchronous data capability | CF_HDROP object exposes native IDataObjectAsyncCapability state | 2/2 delayed-data tests passed | passed |
| Full tests after Shell async capability | All protocol, core, and Windows tests pass | 91/91 passed | passed |
| Release build after Shell async capability | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Swift DFCB byte fixtures | Offer/request/cancel JSON matches Swift sorted keys, uppercase UUIDs, null omission, and UTF-8 bytes | 2/2 file-clipboard protocol tests passed | passed |
| Full tests after DFCB fixtures | All protocol, core, and Windows tests pass | 91/91 passed | passed |
| Release build after DFCB fixtures | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Atomic fingerprint trust persistence | Missing final newline is repaired and concurrent in-process writes are serialized through atomic replacement | 1/1 TLS persistence test passed | passed |
| Full tests after fingerprint persistence fix | All protocol, core, and Windows tests pass | 91/91 passed | passed |
| Release build after fingerprint persistence fix | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Role-based TLS peer authentication | Client always pins; server pins only when required by its setting or mTLS file transfer | TLS configuration regression passed | passed |
| Full tests after TLS role parity | All protocol, core, and Windows tests pass | 91/91 passed | passed |
| Release build after TLS role parity | Zero warnings and errors | 0 warnings, 0 errors | passed |
| ARM64 Release build | Final WinUI project and referenced Protocol/Core/Windows assemblies build for win-arm64 | 0 warnings, 0 errors | passed |
| Self-contained publish | win-x64 and win-arm64 publish outputs contain InputLeap.WinUI.exe and coreclr.dll | x64 344 files; ARM64 340 files | passed |
| Published icon asset | XAML-referenced title-bar icon is present in the x64 publish output | `Assets\InputLeap.ico` present | passed |
| Windows QUIC file-name security | Receiver rejects NTFS alternate-stream file names before creating the destination | 1/1 targeted test passed | passed |
| Full tests after QUIC file-name hardening | All protocol, core, and Windows tests pass | 92/92 passed | passed |
| Release build after QUIC file-name hardening | Zero warnings and errors | 0 warnings, 0 errors | passed |
| Bidirectional LAN control handshake | Native macOS and Windows Core each reached Ready on isolated ports without touching the active 24800 session | both directions Ready; protocol 1.7 file capability true | passed |
| Bidirectional LAN TLS pinning | Correct peer fingerprints reach Ready and wrong fingerprints fail closed in both directions | accepted and rejected in both directions | passed |
| Bidirectional LAN DFCB | Native Swift and C# each decoded the other's `lan-fixture.txt` offer | both directions received | passed |
| LAN text clipboard payload | Native Swift DCLP payload decodes to the expected text in Windows | `mac-to-windows` | passed |
| Bidirectional LAN QUIC mTLS | Small files transfer and verify in both directions on isolated UDP ports | both contents and hashes verified | passed |
| Windows LAN reconnect | Windows client recovered Ready after the macOS server was stopped and restarted | Ready → Connecting → Ready | passed |

## Session 2026-07-28
- Isolated the published WinUI startup crash: build output contained application XBF/PRI resources, but CLI publish omitted them.
- Added the native WinUI publish switches `EnableMsixTooling=true` and `WindowsPackageType=None`; both the minimal diagnostic window and the fully restored application stayed alive in the real interactive Windows session.
- Restored all temporary MainWindow diagnostic edits before verification.
- Committed the unpackaged publish fix as `f93a42d`; only the preserved untracked `UIrefrence/` directory remains.

### Errors Encountered
| Error | Attempt | Resolution |
|-------|---------|------------|
| ARM64 publish with `--no-restore` failed with NETSDK1047 because the current assets file only contained win-x64 | 1 | Restore the explicit win-arm64 RID before the no-restore publish; no product workaround required. |
| Final artifact check expected loose XBF files although the working publish stores compiled XAML in `InputLeap.WinUI.pri` | 1 | Gate on the application PRI, executable, runtime, and icon; loose XBF files are build intermediates, not runtime requirements. |
| Temporary soak launcher used PowerShell parameter `$host`, which conflicts with the read-only `$Host` automatic variable | 1 | Renamed the temporary parameter to `$endpoint`; product code was unaffected. |
| Rebuilding the temporary Windows soak harness while its client process held the output DLL failed with MSB3021/MSB3027 | 1 | Stop both temporary harness processes, rebuild once, and restart both isolated directions; do not retry against the locked output. |
| A temporary acceptance tar was extracted from the wrong base directory, creating a nested second `Program.cs` and CS8802 | 1 | Remove only the nested temporary directory and transfer each temporary file relative to its intended destination. |

### Verification
| Check | Result |
|-------|--------|
| Full Windows Release tests | 93/93 passed |
| Windows Release build | 0 warnings, 0 errors |
| Full restored WinUI launch in interactive session | stayed alive |
| x64 self-contained publish | 520 files; EXE, coreclr, application PRI, and icon present |
| ARM64 self-contained publish | 516 files; EXE, coreclr, application PRI, and icon present |
| Diff check | clean |

### Long-run verification
- Started an isolated 8-hour native control soak on port 24961: Windows `ControlClient` connects to the macOS `ServerSession`, sends a control clipboard frame every minute, and records state plus working-set size.
- The Windows client reached `Ready`, then recovered `Connecting → Handshaking → Ready` after the temporary macOS server was deliberately restarted.
- The macOS server is scheduled to outlive the Windows client; neither test process touches the active original 24800 session.
- Added thread heartbeat `inputleap-windows` to inspect the soak and continue safe acceptance work until completion.
- At 2026-07-28 01:04 CST the macOS server was still running/listening with an empty error log, but the Windows host disappeared from the direct LAN (`Host is down`, SSH port 22 unreachable) while macOS retained a stale 24961 TCP `ESTABLISHED` entry. No adapter, firewall, or 24800 action was taken. The interrupted interval cannot count as a continuous 8-hour pass; reconnection and the Windows log/cache boundary must be inspected when the host returns.
- At 01:33 CST the Windows host remained unreachable and the 24961 TCP byte counters were unchanged, confirming that the soak was not carrying traffic. The macOS oracle's four delayed-paste tests still passed, including demand-triggered request/wait, cancellation unblock, real QUIC materialization, and on-demand directory ZIP extraction.
- At 02:03 CST the host and SSH remained unreachable; the same unchanged 24961 counters and empty server error log show no reconnection yet.
- At 02:34 CST the same condition persisted. The local macOS repository does not contain the Windows commit objects, so no offline Windows edit or duplicated OLE harness was attempted.
- Final inspection showed the first Windows client log ended at 01:00:07 without `SOAK COMPLETE`; System event 1074 records a user-initiated `shutdown.exe` at 01:00:01, followed by a normal shutdown. A later unexpected shutdown was also recorded at 10:06 before the 11:41 boot.
- The first run's Ready working set stayed between 38.4 MB and 41.0 MB over the recorded 30-minute interval, and its error log remained empty. This is useful stability evidence but not an eight-hour pass.
- Removed the temporary macOS launchctl service after its completed process was automatically relaunched by inferred keepalive; port 24961 was left with no listener or test process.
- A second-run attempt exposed that Windows currently has no interactive user session (`quser`: no user). The existing persistent Schannel identity cannot be imported from the SSH service token after reboot.
- Tested an in-memory `EphemeralKeySet` identity as a one-line alternative: PEM import passed, but real macOS-to-Windows TLS failed in Schannel with `0x8009030D` while acquiring client credentials. The production and test edits were fully reverted; Windows git status returned to only `UIrefrence/`.
- WIN-09 now requires a logged-in Windows desktop session before restarting the uninterrupted eight-hour soak.
- Windows console session 1 became available at 15:25. After archiving the interrupted/preflight logs, the final rerun started at 2026-07-28 15:42:45 CST: Windows PID 3556 in SessionId 1 reached Ready at 15:42:46 with an empty error log.
- macOS launchd label `com.codex.inputleap-soak-run3` (PID 13275) uses explicit `KeepAlive=false`, reached Ready on 24961, and is scheduled to outlive the Windows client's 23:42:46 completion. The one-shot Windows launch task was removed after the client remained alive.

### Interactive core acceptance
- A TLS-connected macOS server delivered real `DMRM`, `DMDN`, `DMUP`, `DMWM`, `DKDN`, and `DKUP` frames to a Windows interactive-session harness; every message passed `RemoteInputApplier`.
- Real Windows mouse injection was observable in the focused target: mouse down/up/wheel events fired and pointer movement occurred.
- Keyboard acceptance is not closable in the connected WinDisc environment: both product `SendInput` and the independent native `keybd_event` control were suppressed even with the target focused and foreground, while a direct `WM_CHAR` control succeeded. This is an environment/input-desktop boundary, not evidence for a product-specific keyboard fault.
- Three isolated Shell `InvokeVerb("paste")` attempts blocked before the delayed resolver was ever called. No product DFCB/QUIC request occurred; Ctrl+V/context-menu/command-bar Explorer acceptance remains an interactive desktop gate.
| QUIC rejected-peer isolation | Receiver remains usable after an untrusted/cancelled peer and accepts the next trusted sender | 1/1 targeted test passed | passed |
| Full tests after QUIC listener isolation | All protocol, core, and Windows tests pass | 93/93 passed | passed |
| Release build after QUIC listener isolation | Zero warnings and errors | 0 warnings, 0 errors | passed |

### Errors
| Error | Resolution |
|-------|------------|
| Planning helper was not executable | Invoked it with `sh`; no project code was affected. |
| Inline pwsh command split commit/filter arguments | Re-ran both commands with PowerShell `-EncodedCommand`; no code was lost. |
| First peer-isolation full run failed an old test expecting global `Failed` | Updated that regression to the macOS per-peer fail-closed contract; full suite then passed. |
| Initial per-item failure fixture omitted the required directory ZIP marker | Corrected the test item to use `FileClipboardArchiveFormat.Zip`; implementation was unchanged. |
| Solution-level ARM64 build returned NETSDK1134 | Built the final WinUI project with `-r win-arm64`, the SDK-supported project-level RID path; all referenced projects built successfully. |
| Direct SSH WinUI launch produced a native input fail-fast | The publish asset bug was fixed separately; SSH is not the logged-on desktop session, so interactive launch remains an acceptance boundary rather than prompting a custom launcher. |
| First immediate Mac-to-Windows QUIC attempt timed out in the short-lived harness | A subsequent connection on the same listener transferred successfully; production fix was limited to keeping the listener alive after rejected handshakes, while cold-start soak remains open. |
| A temporary remote launcher used PowerShell's automatic `$args` variable | Renamed it to `$arguments`; no product code was affected. |
| The Windows control client could not authenticate from SSH session 0 | Launched the same temporary client once in the logged-in session 1 and immediately removed the scheduled task. |
| A detached macOS fixture was reaped before the transfer began | Held the temporary receiver in a managed execution session for the acceptance run. |
| The first Windows pacing test attempted to call an internal helper directly | Kept the product API internal and used test-only reflection instead of widening the public surface. |
| Solution discovery with `Get-ChildItem -Include` returned no result | Enumerated the explicit solution extension and built `InputLeap.Windows.sln`. |

### Large-file input responsiveness
- Replaced the Windows sender's pre-transfer and receiver's post-transfer synchronous SHA-256 scans with cancellable background asynchronous file hashing.
- Prevented the sender continuation and JSON/Base64 chunk loop from returning to the WinUI synchronization context.
- Moved delayed directory ZIP preparation off the WinUI caller without changing DFCB or QUIC bytes.
- Added `HashingLargeFileYieldsAndCanBeCancelled`; targeted hashing, QUIC, and delayed-send tests passed.
- Full Windows Release tests passed 94/94 and the Release solution build completed with 0 warnings and 0 errors.
- The final WinUI project also built for win-arm64 with 0 warnings and 0 errors.
- Committed the isolated change as `f7a303e`; `bugunfix.md` and `UIrefrence/` remained outside the commit.
- The active 24961 soak remained established on PID 3556 after verification; 24800 and firewall/network state were not touched.
- Added root `plan_mac.md` as the follow-up macOS implementation plan: async/cancellable hashing, isolated chunk IO, cancellation/cleanup, automated tests, and an isolated 7–8 GiB bidirectional acceptance matrix. No macOS product source was changed.
- Stopped the authorized run-3 soak before large-file acceptance: Windows PID 3556 and macOS PID 13275 exited, and TCP 24961 was released.
- Fixed WinUI touch hit testing in commit `40f2a14`: inactive role selectors remain interactive, dependent inputs use native disabled states, and title-bar buttons are outside the drag region.
- Verified the published x64 build in the logged-in Windows session with real `InjectTouchInput`: Client switched Off → On, Server restored the original state, and touching InputLeap opened the menu containing `Show Log`.
- The exact source passed 95/95 tests and the Release build with 0 warnings and 0 errors; `bugunfix.md` and `UIrefrence/` remained outside the commit.
- 2026-07-30: resumed from the new WIN-10 direction in `plan_win.md`; macOS `/bin/zsh` 5.9 and Windows PowerShell 7.6.1 Core were explicitly verified before commands.
- Windows repository baseline is `c56e810`; preserved the existing modified `bugunfix.md` and untracked `UIrefrence/`.
- 2026-07-30: initialized Windows CodeGraph with user approval; it indexed 77 files, 1,222 nodes and 3,366 edges.
- Detected new `plan_win.md` WIN-11 direction for original Windows cross-screen motion lifecycle; split it into a separate phase and commit boundary from WIN-10.
- CodeGraph traced WIN-10 to existing `ControlClient`, `TlsStream`, `ControlTlsConfiguration` and QUIC sender/receiver paths; selected one combined identity-reuse regression with no production change unless it fails.
- CodeGraph traced WIN-11 through `WindowsInputCapture` → `CapturedInputMessageMapper` → `ServerInputCaptureSession`; confirmed mixed relative motion and a single pending-warp bit are the shared root causes to replace.
- Read the exact InputLeap v3.0.2 `MSWindowsScreen.cpp` oracle and recorded enter/leave, PRE/POST warp, mark filtering, primary-center and bogus-delta behavior before designing the C# change.
- Confirmed the acceptance LAN is direct `10.1.1.1/24` (macOS en8) to `10.1.1.2/24` (Windows); no route, adapter, firewall, or original 24800 setting was changed.
- Evaluated tar.gz against the current ZIP folder-transfer contract and kept ZIP: the existing cross-platform safe-extraction boundary is narrower, macOS identifies PKZip as Windows-compatible, and no measured benefit justifies a wire-format migration.
- The unpaced Windows-to-macOS 7 GiB transfer completed with exact SHA-256 but raised control p95 RTT from 2.595 ms idle to 34.634 ms, exceeding the 10 ms acceptance delta.
- Added matching 60 MiB/s sender pacing with 256 KiB correction windows: macOS commit `3ebea99`, Windows commit `5f01545`.
- Repeated Windows-to-macOS 7 GiB transfer: p95 RTT 6.964 ms, 4.369 ms over idle; maximum 30.204 ms; size and SHA-256 matched and no partial file remained.
- Repeated macOS-to-Windows 7 GiB transfer: p95 RTT 2.651 ms, maximum 22.148 ms; size and SHA-256 matched and the control TCP session stayed established.
- Fixed Swift hash-scan autorelease accumulation in macOS commit `dc166f2`; a second 7 GiB run reduced peak sender RSS from about 1.36 GiB to 22.4 MiB.
- macOS targeted QUIC tests passed 15/15; the full suite passed 57/57; Debug and Release builds passed.
- Windows targeted QUIC tests passed 7/7; the full suite passed 95/95; the Release solution build completed with 0 warnings and 0 errors.

## Session 2026-07-29
- Republished the latest Windows x64 Release build, launched it in logged-in desktop session 1, and verified from a session-local screenshot that the InputLeap window was visible and foreground.
- Interactive testing then exposed a severe scroll regression: macOS mouse-wheel and trackpad control no longer preserve the original InputLeap smooth-scroll behavior.
- Started Phase 7 to trace both capture/injection directions, add symmetric regressions, and repair the existing wheel protocol path without inventing a gesture protocol.
- CodeGraph traced macOS `scrollWheel` capture to integer-only Core Graphics delta fields and confirmed `DMWM` already carries signed 16-bit horizontal and vertical axes.
- Confirmed macOS remote injection already posts a two-axis pixel-unit `CGEvent`; precise trackpad data is therefore being discarded before wire encoding.
- Cloned the official upstream InputLeap source read-only and confirmed the original macOS implementation uses fixed-point scroll deltas, maps them into 120-based wire units, and converts incoming wire units back to native line events.
- Added the macOS red regression for full-step, fractional, negative, configured-speed, and horizontal injection-sign behavior; it fails to compile because the conversion helpers do not yet exist, proving the test precedes the fix.
- Restored the upstream fixed-point/macOS preference mapping at capture and corrected the macOS horizontal injection sign while retaining pixel-unit injection for high-resolution wire deltas.
- The focused macOS scroll regression now passes 1/1.
- Preserved the user-owned Windows `bugunfix.md` and `UIrefrence/` changes, then prepared an isolated Windows regression for signed partial vertical deltas and independent horizontal deltas.
- The Windows wheel regression passed 1/1 against the existing production mapper, confirming no Windows production rewrite is needed.
- Committed the Windows parity guard as `004907b test(windows): preserve smooth wheel deltas`; `bugunfix.md` and `UIrefrence/` remain untouched.
- The full macOS suite passed 58/58 after the scroll repair.
- Committed the isolated macOS repair as `2e97779 fix(mac): restore smooth wheel deltas`; only `.planning/` and the user's `plan_mac.md` remain untracked locally.
- macOS Release build passed and the control-wire fixture/protocol sources remained unchanged.
- Windows full Release tests passed 96/96 (8 protocol, 58 core, 30 Windows); the Release solution build completed with 0 warnings and 0 errors.
- Pre-launch inspection found the native macOS bundle still running its July 24 debug artifact and Windows running an older `touch-validation` publish; the original `/Applications/InputLeap.app` process remains separate and must not be stopped.
- The existing `inputleapultimate/build-app.sh` is the project-native packaging path for refreshing the Swift app bundle, so no new launcher or packaging code is needed.
- Rebuilt and launched the current macOS app as PID 40466 and the current Windows x64 publish in desktop session 1 as PID 22708. Both remain responsive; neither auto-started a 24800 session, so the final physical-scroll check awaits the user's chosen live role/configuration.
- The macOS launch exposed a SecurityAgent keychain-password prompt. Read-only UI inspection confirmed it is a separate system dialog rather than the native app window.
- CodeGraph traced the prompt path to `ControlTLSIdentity`: each TLS start creates a private temporary keychain protected by an unreported random UUID, then imports the PEM private key with default access controls.
- The lock-screen password cannot unlock this keychain. The safe immediate action is Cancel; no login-keychain reset or password change is required.
- Read-only filesystem inspection found many orphaned temporary InputLeap keychains, so the same root-cause repair must also make lifecycle cleanup resilient rather than merely suppressing the current prompt.
- Rejected the first two speculative fixes after isolated checks: the temporary keychain is already unlocked, and the existing TLS loopback reaches Ready with all keychain UI disabled. The investigation is now focused on the running app's actual block/lifecycle path rather than weakening the private-key ACL.
- The user's screenshot identifies the exact random temporary keychain, while a live app stack sample proves the TLS signer is blocked in `SecKeyCreateSignature`.
- Added an explicit current-InputLeap trusted application ACL to the imported TLS private key. The focused TLS loopback passes; actual bundled-app relaunch remains the decisive no-prompt acceptance check.
- Stopped only the blocked native rewrite PID 40466, preserved original InputLeap PID 3637, rebuilt with the repository's `build-app.sh`, and launched the patched bundle as PID 90244.
- After five seconds the patched app remained responsive, no new SecurityAgent authorization event appeared, and its sampled stacks contained no blocked BoringSSL/Security private-key signing callback. A real role/start action is still required to prove the TLS path was exercised.
- Computer Use attempted the real Server start and reached only the expected macOS Accessibility warning; the rebuilt binary no longer has the previous TCC grant, so TLS was not reached and no keychain prompt occurred.
- The full macOS suite passes 58/58 and the Release build completes without warnings or errors after the explicit TLS-key ACL repair.
- Simplified the ACL creation to the documented `SecAccessCreate(..., trustedlist: nil)` form, which trusts only the creating InputLeap executable without maintaining a redundant trusted-application object.
- The isolated responsiveness rerun passed, the following full suite passed 58/58, and the final Release build completed without warnings or errors.
- Recorded the issue as `BUG-17` and committed the isolated repair as `f8ce90b fix(mac): stop TLS keychain password prompts`.
- Rebuilt and relaunched the exact committed source; the final native window is responsive and ready for the one remaining Accessibility re-authorization gate.
- Opened the existing Accessibility settings page and found two enabled, visually identical InputLeap entries. Deferred toggling until their paths/signatures can be distinguished, preserving the original app's active permission.
- Direct TCC database inspection was denied by macOS as expected. Read-only bundle/signature inspection distinguished the original and rewrite without changing either permission.
- Used the Accessibility pane's Add flow with an exact absolute path to register the final committed `.build/.../InputLeap.app`; the original `/Applications/InputLeap.app` row was not toggled or removed.
- The first Add was deduplicated against the stale rewrite record and did not refresh its code requirement; the restarted app still showed the Accessibility warning.
- Ran `tccutil reset Accessibility org.input-leap.InputLeapUltimate`, which removed exactly the rewrite row. The settings list now contains only the still-enabled original InputLeap entry, confirming the original permission was preserved.
- Re-added the exact final `.build/.../debug/InputLeap.app` after the targeted reset. The Accessibility list again shows two enabled InputLeap rows: the preserved original and the newly registered final rewrite.
- Restarted the final rewrite as PID 93507 and started Server successfully. The native window shows the TLS lock and `InputLeap 正在运行。`; original InputLeap PID 3637 remains untouched.
- Connected the existing native CLI to `127.0.0.1:24800`, producing a real established TLS socket and exercising the app's private-key signature path. No SecurityAgent event appeared and a live stack sample reported no blocked BoringSSL/Security signer.
- Stopped only the temporary local probe; the final native Server remains running for user acceptance.
- User acceptance found delayed file paste fails on Windows and blocks desktop/taskbar pointer interaction; keyboard shortcuts can still open Start/Explorer. It also found the original macOS remote-screen cursor freeze behavior missing.
- Started separate root-cause tracks so the Windows OLE/Explorer fix and macOS cursor-lock fix remain independently testable and revertible.
- CodeGraph traced the macOS path through `MacOSInputCapture.handle → ServerSession.processCapturedInput → moveOnRemoteScreen`; no source edit has been made yet.
- Upstream macOS behavior confirms the required lifecycle: hide and center the local cursor on leave, keep returning off-screen motion events so Core Graphics honors recentering, then show the cursor on enter.
- Added a focused red regression for that Core Graphics event-pass-through rule, implemented the minimal lock/unlock lifecycle, and the focused test now passes 1/1.
- The focused grid-edge regression, full macOS suite (59/59), and Release build all pass; recorded `BUG-18` and committed the isolated repair as `4080ede fix(mac): lock local cursor on remote screens`.
- Rebuilt and launched the exact committed native bundle while preserving original InputLeap PID 3637. Starting Server reached the expected Accessibility authorization warning because the rebuilt ad-hoc signature needs re-authorization before physical cross-screen acceptance.
- Official Microsoft `IDataObjectAsyncCapability` documentation and the exact Windows implementation confirm the desktop freeze cause: production advertised the default synchronous mode while `GetData` waited for remote resolution.
- Added a Windows red regression that queries the freshly constructed delayed data object; it failed with `asyncMode == false`. The one-line production default repair makes all three focused delayed-data-object tests pass.
- Windows full Release tests pass 97/97 and the Release solution build completes with 0 warnings and 0 errors after the repair.
- Updated only the WIN-07 ledger entry, preserved the user's unstaged WIN-09 change and `UIrefrence/`, and committed the isolated Windows repair as `c56e810 fix(windows): keep delayed paste off Explorer UI thread`.
- Published commit `c56e810` to the isolated `paste-fix-validation` x64 directory, stopped only the older WinUI validation process, and launched the new build in logged-in desktop session 1 as responsive PID 17412.

## Session 2026-07-30
- User acceptance rejected macOS commit `4080ede`: the local cursor was hidden/recentered, but the Windows pointer could no longer move after crossing the edge.
- Re-read upstream `OSXScreen` movement lifecycle. The original computes off-screen deltas from the last absolute cursor position, and every warp updates that stored position before Core Graphics emits the synthetic center event. The rewrite instead forwarded `mouseEventDeltaX/Y`, so a warp-generated event could feed a large synthetic delta back into remote routing and undo/clamp the transition.
- The correction will replace the custom pass-through policy with the upstream state machine: track absolute cursor position, update that tracker on every warp, ignore zero/center feedback, return mouse-motion events so Core Graphics honors recentering, and keep non-motion remote events swallowed.
- Added the exact regression before implementation; it failed to compile while the original-compatible absolute-delta helper was absent, then passed after the upstream motion state was ported.
- The first full run reached all 59 tests but the pre-existing main-actor responsiveness threshold missed once (361 ms vs 200 ms); its isolated rerun passed in 2 ms without an unrelated source change.
- Stopped only the stuck `swiftpm-testing-helper`, reran the unchanged suite, and all 59 tests passed; the Release build then completed successfully.
- Recorded the rejected first implementation and upstream correction under BUG-18, then committed the isolated repair as `2861ce7 fix(mac): match upstream off-screen cursor motion`.
- Rebuilt and launched exact commit `2861ce7` as Mac PID 27775 while preserving original InputLeap PID 3637. Replaced the accidentally relaunched old Windows `touch-validation` binary with the committed `paste-fix-validation` build in desktop session 1 as PID 2696.
- Starting the final Mac Server reaches only the expected Accessibility authorization warning because the new ad-hoc build signature is not yet trusted; physical cross-screen acceptance awaits the user's security-setting confirmation.
- With the user's explicit authorization, reset only `org.input-leap.InputLeapUltimate` Accessibility state, removed one accidentally selected `inputleap-cli` row, and added the exact final `.build/.../debug/InputLeap.app`. System Settings now shows exactly two enabled `InputLeap.app` rows: the preserved original and the native rewrite.
- Restarted the native rewrite as PID 31185 and started Server successfully; it shows the TLS lock and listens on TCP 24800 while original Mac InputLeap PID 3637 remains untouched.
- Windows native validation build PID 2696 is responsive but not yet connected. The installed original client PID 6880 still advertises a stale-looking non-TLS connection to `10.1.1.1:24800`; clean native acceptance requires temporarily stopping that original client and starting the WinUI client.
- Under the user's project-wide authorization, temporarily stopped only the installed Windows InputLeap client/daemon processes. The current WinUI validation PID 2696 is now the only InputLeap-family Windows process; no installed files or settings were changed.
- A temporary interactive scheduled task reached the WinUI desktop session, but the WinUI 3 root exposed no child controls through the standard UI Automation provider. The first task also confirmed that `pwsh.exe` is unavailable on the scheduled-task PATH; using the absolute Windows PowerShell path runs the task normally.
- Captured the target window twice without clicking; both captures used DPI-virtualized coordinates and landed on the wrong desktop region. The next diagnostic must opt the helper into DPI awareness before deriving a physical click point.
- The DPI-aware capture resolved the physical WinUI window rect and visible `Start` button. A same-integrity interactive task was required because PID 2696 was launched elevated; the high-integrity click successfully started the native client.
- Windows PID 2696 reached `10.1.1.1:24800`, but the connection repeatedly fell back to `SynSent`. Mac unified logs captured the decisive failure: its native TLS server accepts the connection and advances to TLS 1.3 `send_server_certificate_verify`, then stalls at `SecKeyCreateSignature` with `CSSMERR_CSP_INVALID_KEYATTR_MASK`.
- Computer Use confirmed there is no visible keychain password dialog in the native Mac window. The defect is now a non-interactive private-key signing failure, not a hidden role/start issue.
- CodeGraph localized the path to `ControlTLSIdentity`: a private temporary keychain, `SecAccessCreate(..., trustedList: nil)`, `SecItemImport` with that access, then `SecIdentityCreateWithCertificate`. The existing isolated TLS check did not reproduce the real Windows-client signature failure, so the repair requires a direct signing regression against the imported identity.
- A live sample proved the Mac TLS thread was blocked inside `SecKeyCreateSignature → SecurityServer::generateSignature`; a `SecurityAgent` process was active even though Computer Use could not inspect that protected system dialog.
- The first settings regression failed because a freshly created temporary keychain defaults to `lockOnSleep == true`. The local `security` tool also reports a new keychain as `lock-on-sleep timeout=300s`, explaining why immediate loopback passed while the later physical client prompted for the unknown random password.
- Direct `SecKeychainSetSettings` is not viable for the ad-hoc third-party app: both with and without explicit lock/unlock, it requested authorization and blocked in `SecKeychainSetSettings`. Apple source shows the `security` CLI makes the same call, while the installed Apple-signed binary carries private keybag entitlement; the native rewrite must not depend on that privilege.
- Replaced the settings regression with the product behavior that matters: deliberately lock the temporary keychain, ask `ControlTLSIdentity` to prepare for TLS, then perform a real RSA private-key signature. It failed to compile before the new method existed.
- Implemented the public-API path: retain the random temporary-keychain password only in memory, call `SecKeychainUnlock` before control-channel parameter creation, before each accepted server connection, and before QUIC configuration/accepted connections. No sleep observer, timer, login-keychain change, or private entitlement was added.
- The focused relock/signature regression now passes in 69 ms without a `SecurityAgent` prompt.
- Backed up the pre-edit Mac bug ledger to `F:\Backup\2026-07-30_1442_InputLeap_keychain_sleep_fix\mac-bugunfix-before.md`, then corrected BUG-17 to distinguish the insufficient immediate-ACL fix from the final relock-safe handshake behavior.
- The original TLS loopback passes. The first full 60-test run had only the known responsiveness timing miss (324 ms vs 200 ms); its isolated rerun passed in 2 ms, and the unchanged full suite then passed 60/60.
- The macOS Release build completes successfully after the relock-safe TLS repair.
- Committed the isolated Mac repair as `34245be fix(mac): unlock TLS keychain before handshakes`; only `.planning/` and the user's `plan_mac.md` remain untracked locally.
- Rebuilt the exact commit. The new ad-hoc signature required another targeted `tccutil reset Accessibility org.input-leap.InputLeapUltimate`; re-added the exact `.build/.../InputLeap.app`, verified two enabled InputLeap rows, and preserved original Mac InputLeap PID 3637.
- Started native Mac Server PID 43299 and native Windows WinUI Client PID 25760. The first physical TLS 1.3 handshake completed through `SecKeyCreateSignature` to `TLS server done/ready`, with both sides reporting an established `10.1.1.1:24800 ↔ 10.1.1.2` socket.
- For the decisive post-sleep equivalent, manually locked both current project temporary keychains, toggled the same Windows native client Stop→Start, and verified a new TLS connection completed to ready while `SecurityAgent=none`. The final socket remains established for physical cursor/file-paste acceptance.

### Errors
| Error | Resolution |
|-------|------------|
| The first upstream source search ran from `/tmp` after cloning into a child directory, so `src` was not found | Re-run the read-only search with the cloned repository as the working directory. |
| The assumed Windows test file `RemoteInputApplierTests.cs` does not exist | Locate the existing test by symbol before reading; no source or test file was changed. |
| A macOS targeted test command ran from the repository root, one level above `Package.swift` | Re-run Swift tests from `inputleapultimate`; keep Git diff checks at the repository root. |
| `swift test --filter PlatformTests` built successfully but its testing helper produced no test output for over 40 seconds | Terminated only that filtered helper; retain the already-passing exact scroll regression and use the normal full-suite command for final verification. |
| zsh expanded remote `$LASTEXITCODE` guards before PowerShell received them, leaving `-ne` as a command | The actual Windows test and build commands still completed successfully; use an encoded PowerShell command for later guarded publish/launch steps. |
| A combined planning update missed its expected insertion context | Re-read the small session tail and applied the same record with narrower context; no product file was affected. |
| A planning patch targeted a progress-only launch note in `findings.md` | Split the update by file and applied each record to its correct section; no product file was affected. |
| A post-simplification full run missed the pre-existing main-actor responsiveness timing threshold once (267 ms vs 200 ms) | The TLS tests and other 57 tests passed; rerun the isolated timing check and then the full suite without changing unrelated QUIC code. |
| A planning update supplied progress and error contexts in reverse file order | Re-read the session tail and applied both notes in file order; no product file was affected. |
| Read-only SQLite access to the user's TCC database returned authorization denied | Used public bundle metadata and code-signature inspection instead; no Full Disk Access or permission reset was attempted. |
| Computer Use rejected `CMD+SHIFT+G` as an unknown key name | Used its documented xdotool syntax `super+shift+g`; the correct final app path was then selected. |
| The new cursor-lock regression initially failed to compile because the policy helper did not exist | Added the minimum helper and production lifecycle calls; the exact regression now passes. |
| A follow-up full Swift run built but its `swiftpm-testing-helper` emitted no test output and remained alive | Stop only that test helper and rerun the unchanged full suite; do not touch product code. |
| The first remote Windows process check let the remote login shell expand PowerShell variables | Re-ran the same read-only query with the PowerShell program single-quoted at the remote shell boundary; no state was changed. |
| The first WinUI interactive task principal used `WORKGROUP\...` from the SSH environment and could not register | Resolve the active console identity from `Win32_ComputerSystem.UserName`; later temporary tasks register in desktop session 1 and are removed after each run. |
| A temporary zsh validation used `status`, a read-only special variable, and stopped before cleanup | Re-read the setting result, deleted that single temporary keychain successfully, and use `rc` for shell exit codes. |
| A loop variable named `path` temporarily cleared zsh's command search path inside one disposable shell | Rename it to `file_path`; no persistent environment or repository state changed. |
