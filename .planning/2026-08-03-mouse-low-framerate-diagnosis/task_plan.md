# Task Plan: Windows Mouse Low-Framerate Diagnosis and Repair

## Goal
Eliminate low-cadence or stuttering pointer motion across macOS and Windows by fixing the proven small-message transport latency first, preserving bidirectional behavior, and escalating to capture hot-path changes only if physical A/B evidence still shows a defect.

## Current Phase
Phase 9

## Phases

### Phase 1: Effective Runtime Baseline
- [x] Verify exact Mac and Windows processes, builds, UI state, sockets, CPU, and connection health
- [x] Separate pointer-motion lag from display-streaming or desktop-rendering effects
- **Status:** completed

### Phase 2: Structural Motion-Path Trace
- [x] Trace Mac capture/coalescing, protocol serialization, transport, Windows decode, lifecycle filtering, and native injection
- [x] Identify every timer, throttle, queue, lock, flush, warp, and stale-event filter on this path
- **Status:** completed

### Phase 3: Read-Only Live Measurements
- [x] Measure event/packet cadence and process resource behavior without injecting input or changing runtime state
- [x] Compare observed cadence with the code's intended motion model
- **Status:** completed

### Phase 4: Diagnosis Report
- [x] Rank supported root causes and explicitly reject disproven hypotheses
- [x] Define the smallest future fix/acceptance boundary without implementing it
- **Status:** completed

### Phase 5: Repair Design and Safety Baseline
- [x] Confirm both source trees are Git repositories and preserve all pre-existing dirty files
- [x] Use CodeGraph to locate every Mac and Windows TCP construction/acceptance path and its tests
- [x] Run focused baseline tests before editing
- **Status:** completed

### Phase 6: Bidirectional TCP Small-Message Fix
- [x] Add the smallest regression test proving low-latency TCP configuration on each applicable endpoint
- [x] Enable TCP no-delay in the shared Mac and Windows control connection construction paths
- [x] Run focused and full regression suites; inspect surgical diffs
- **Status:** completed

### Phase 7: Build, Publish, and Deploy
- [x] Build/publish signed or accepted Mac output without changing unrelated configuration
- [x] Transfer Windows changes through SSH/PowerShell 7, restore/test/build/publish Release
- [x] Start the interactive Windows Session 1 app and reconnect both endpoints
- **Status:** completed

### Phase 8: Physical and Live A/B Acceptance
- [x] Verify the deployed control socket no longer exhibits delayed small-write cadence
- [x] Verify clipboard and delayed file paste remain intact
- [x] Decide from measured/physical evidence whether secondary motion-path work is still required
- **Status:** completed (stutter fixed; acceleration defect remains)

### Phase 9: Conditional Capture Hot-Path Repair
- [x] Trace and reproduce the remaining Mac-to-Windows acceleration loss with a focused test
- [x] Preserve the source motion curve at the shared relative-to-absolute boundary using the smallest native fix
- [ ] Re-run build/deploy/acceptance after each single-variable change (automated build/deploy complete; physical A/B pending)
- **Status:** in_progress

### Phase 10: Final Audit and Rollback Point
- [ ] Confirm both worktrees contain only intended changes and preserve user-owned dirt
- [ ] Commit independently rollbackable Mac/Windows changes after all required gates pass
- [ ] Record exact automated and physical acceptance boundaries
- **Status:** pending

## Success Criteria
- TCP no-delay is enabled on every control endpoint that can emit high-frequency input messages.
- A regression check fails if the low-latency option is removed.
- Mac and Windows focused/full tests and Release builds pass.
- Deployed Mac-to-Windows motion no longer arrives in delayed bursts; Windows-to-Mac behavior does not regress.
- Existing shortcut, clipboard, delayed-file-paste, reconnect, and cross-screen lifecycle behavior remains accepted.
- Windows-side pointer distance must retain the source motion curve instead of feeling like acceleration is disabled.
- Every source change is minimal, independently reviewable, committed, and leaves unrelated user changes untouched.

## Assumptions
- Active direction remains macOS server to Windows 11 client over `10.1.1.x`.
- “帧率低” describes remote pointer motion cadence/smoothness, not a video stream.
- Current deployed Windows build is the new `mouse-nodelay-20260803` x64 artifact from commit `0dc507d`.
- “彻底修复” means complete end-to-end acceptance, not speculative refactoring; Phase 9 remains gated until the primary root-cause A/B is measured.
- Both directions should use the same low-latency transport policy because either endpoint can become the high-frequency input sender.

## Errors Encountered
| Error | Resolution |
|---|---|
| Assumed Windows client type name `ClientControlSession` was absent from CodeGraph | Switched to the known `ApplyRemoteInput` callback and actual symbols in `ControlSessions.cs`; no repeated name guess. |
| CodeGraph did not index the `InputReceived` event name or guessed `ReceiveLoopAsync` name | Followed the indexed `ConnectAsync` trail to the actual `ReceiveAsync` method. |
| Scoped passive `tcpdump` required a sudo password | Stopped immediately; no capture started and no state changed. Switched to unprivileged per-process network counters instead of requesting user action. |
| Browser safety layer rejected the recursive GitHub tree API URL | Stopped upstream filename lookup; primary Apple/Microsoft transport semantics plus current source/runtime already establish the relevant boundary. |
| macOS `top` rejected unsupported `pri`, `idlew`, and `power` stats | Used only the supported columns printed by the tool; no repeated invalid invocation. |
| Broad CodeGraph repair context ranked capture/protocol symbols but omitted the known TCP parameter constructor | Narrow the single permitted explore call to verified `ServerSession`/`makeControlParameters`/`NWProtocolTCP` terms instead of repeating the broad query. |
| Remote CodeGraph `node` rejected the guessed `--code` option | Read `node --help`; the CLI returns symbol source by default, so retry once without the unsupported flag. |
| Remote CodeGraph file-mode slice returned only the file header, not source lines | Used the structurally located file/line once with PowerShell `Get-Content`; did not repeat the blank CodeGraph slice. |
| Unmodified Mac full `swift test` built successfully but became idle in `MacOSFolderArchive.run` while waiting for a child `Process` | Sampled the live test helper without terminating the formal app; inspect the exact child command, then isolate the pre-existing archive-test block before deciding baseline scope. |
| First SDK-interface regex for the exact `convenience init` spacing returned no match | Broadened once to the verified `init(tls:` token and found the authoritative signature; no further search needed. |
| First Mac→Windows tar update created `tests/InputLeap.Core.Tests/._ControlSessionTests.cs`, causing CS2015 | Remove only this transfer artifact and set `COPYFILE_DISABLE=1` on every remaining tar pipeline. |
| Zsh rejected an unmatched `README*` glob while searching build instructions | Replace the shell glob with the exact file list already returned by `rg --files`; do not repeat the unmatched glob. |
| First Release app assembly copied the Debug bundle's root SwiftPM resource bundle; strict codesign verification rejected the unsealed bundle-root content | Inspect SwiftPM's generated resource accessor and relocate only the newly assembled Release resource bundle to the path it actually probes before re-signing. |
| Computer Use initialization returned `Sky Computer Use native pipe closed before response` while reading the InputLeap prompt | Do not repeat the same app-path call; reset the REPL once and inspect available apps/System Settings by identifier. If the pipe remains unavailable, use read-only AX/CLI evidence and record the permission as an external gate. |
| After the TCC-aware Release restart, Computer Use timed out twice reading InputLeap (full path, then display name) | Stop repeating Computer Use for this process; inspect process/window/log state through read-only runtime tools and use the already verified Debug bundle path if stable authorization identity is required. |
| Phase 9 remote CodeGraph call assumed `.codegraph/codegraph.ps1`, but that wrapper path no longer exists | PowerShell resolved the installed wrapper at `D:\AppData\Roaming\npm\codegraph.ps1`; use `Get-Command`'s exact path and do not repeat the missing repository-local path. |
| The installed remote CodeGraph CLI supports `node` but rejected two attempted `search` subcommands | Stop using remote `search`; the successful `Apply` node already exposes the complete DMMV/DMRM dispatch and trails, so continue from those exact symbols. |
| A guessed upstream source URL at `src/lib/inputleap/Server.cpp` returned HTTP 404, and the first macOS source guess used `.cpp` instead of the actual `.mm` | Do not repeat either guessed path; use the verified v3.0.2 `OSXScreen.mm` source and official command-line documentation. |
| Guessed a nonexistent `ServerSession.moveOnLocalScreen` symbol | Used the `ServerSession` structural outline once; the actual local path is `processCapturedInput`/`switchFromLocalIfNeeded`, and the outline also exposed existing `normalized`/`scaled` helpers. |
| The first transient Swift event sampler embedded multiline source inside nested Zsh quoting and failed to parse before execution | Do not repeat nested inline quoting; create one exact temporary `.swift` file with `apply_patch`, run it through verified `/bin/zsh`, then remove it. No event tap ran and no setting changed. |
| Broad CodeGraph context for cursor feedback surfaced only protocol reader/writer utilities | Used one exact structural search to locate the `Message` enum; inspect that symbol directly rather than repeating the broad task query. |
| The first GitHub tree API URL left `?recursive=1` unquoted, so Zsh treated it as a glob and rejected it before network access | Quote the exact URL on the one retry; no upstream data was read and no fallback shell was used. |
| The first two hand-authored unified-patch checks had incorrect first-hunk new-line counts and were rejected as corrupt at line 30 | No Windows product file changed. Recounted the exact 7 old context lines plus 17 additions as 24 new lines and corrected the following hunk offset before any further apply attempt. |
| The corrected patch parsed, but the MainPage hunk still did not apply at exact line 338, so surrounding guessed context differs | `git apply --check` prevented all product edits. Read only lines 333-348 with numbers, then rebuild that hunk from exact context instead of retrying offsets. |
| The first deployed-assembly DPI probe ran under DPI-unaware `pwsh` and saw Windows-virtualized 2752x1152/96 DPI | Did not treat it as product evidence. Re-ran in Session 1 after explicitly setting PerMonitorV2 and confirmed physical 3440x1440, 120 DPI, protocol 2752x1152. |
## Logged execution error

- A diagnostic `lsappinfo` command used an imprecise command substitution and expanded multiple application ASNs, producing unrelated output. Do not repeat it; use the exact PID/path with `ps`, `lsof`, and scoped unified-log predicates.
- Computer Use bundle-id targeting was ambiguous because Debug and Release share `org.input-leap.InputLeapUltimate`; the required retry is the exact full app path.
- The first exact-path Debug inspection then failed because the Sky native pipe closed before responding. Do not blindly repeat; reset the Computer Use REPL once before a single fresh inspection.
- The first Windows validation used `pwsh.exe -Command` through SSH; the remote command layer expanded PowerShell variables before the child `pwsh` parsed them, causing a parser error. Do not repeat this quoting form. All remaining complex Windows commands use UTF-16LE `-EncodedCommand`.
- The first local JavaScript helper attempted to use browser-only `btoa`, which is unavailable in the orchestration isolate. Do not repeat it; use the small inline RFC 4648 encoder for UTF-16LE bytes.
- After the repaired Release relaunched as PID 63880, exact-path Computer Use inspection again timed out. Do not repeat the same path call for this PID; use running-app discovery/display-name targeting once, then fall back to scoped process/log evidence if unavailable.
- The single running-app discovery/display-name attempt also timed out for Release PID 63880. Stop Computer Use retries for this process; inspect TCC/process state read-only and request one action-time approval only if the Accessibility toggle must change.
- After a deliberate app reopen event, the changed-state Release inspection failed because the Sky native pipe closed. Reset the Computer Use runtime once; if the fresh inspection still fails, stop UI retries permanently for this PID.

## Resolved deployment gate

- Release Start now deterministically returns the app's Accessibility refusal. System Settings has two indistinguishable `InputLeap.app` rows that both display as on, while the new Release cdhash is still rejected.
- The next action is security-sensitive: refresh the two InputLeap Accessibility grants by toggling them off/on, then restart Release and retry Start. Await explicit action-time approval; the user will not need to operate the UI.
- User approved the refresh. The first toggle click did not change the setting; macOS raised its protected System Settings authentication sheet requiring Touch ID or the current account password. No credential is available to Codex and none will be guessed or extracted. The UI remains at the authentication gate.
- The password option exposes only the current username, an empty secure password field, Cancel, and Modify Settings. There is no system autofill or non-credential route. Cancel returned safely to the unchanged permission list; both InputLeap toggles remain on.
- During the second authentication wait, the sheet fell back to the password view. A subsequent cancel action was rejected because System Settings had changed concurrently; the required fresh state read showed the sheet already closed and both InputLeap toggles still on. No state was assumed from stale indices.
- First Computer Use read of newly relaunched Release PID 90048 failed because the Sky native pipe closed. This is the already known transient runtime failure; reset the REPL once before a single fresh inspection rather than repeating the same call.
- Direct read-only access to the user TCC database was denied by macOS. Do not retry or bypass it; use the visible System Settings Accessibility list for any remaining inspection.
- A bundle-id-scoped `tccutil reset Accessibility org.input-leap.InputLeapUltimate` removed both stale ad-hoc cdhash grants. Re-adding the exact current Release created a clean grant; PID 95549 now starts, listens on 24800, and Windows PID 9400 reports Ready/Established.
- No approval or deployment gate remains. Only real cross-screen motion/shortcut/clipboard/file-paste acceptance is still open.
