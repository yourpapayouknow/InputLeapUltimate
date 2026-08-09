# Progress Log

## Session: 2026-07-30

### Current Status
- **Phase:** 1 - Requirements & Discovery
- **Started:** 2026-07-30

### Actions Taken
- Restored prior cursor-parity context from repository memory.
- Created a dedicated scoped plan for this regression.
- Defined continuous per-event remote motion as the acceptance criterion.
- Used CodeGraph to identify `MacOSInputCapture` as the single shared capture boundary; no protocol change is indicated.
- Read the exact `v3.0.2` `OSXScreen.mm` source and isolated `.cgSessionEventTap` versus `kCGHIDEventTap` as the first unmatched primitive.
- Verified the SDK enum and discovered the HID tap root-user requirement; deferred code edits until the installed original process model is checked.
- Confirmed the original service is not currently running and preserved the original GUI process; no process was stopped or launched.
- Read `v3.0.2` `leave()` and confirmed that the rewrite's immediate warp is not upstream behavior.
- Proved the original HID event tap can be created under the current non-root trusted session.
- Confirmed the worktree contains only pre-existing untracked `.planning/` and `plan_mac.md`; tracked product files are clean before this fix.
- Backed up `bugunfix.md` to `F:\Backup\2026-07-30_1516_InputLeap_cursor_upstream_parity\bugunfix-before.md` and verified the SHA-256 matches.
- Changed the capture tap to the original HID location and removed the non-upstream immediate warp from remote entry.
- Corrected BUG-18's acceptance record without adding a new feature entry.
- Located the existing app bundler; the prior debug bundle is stale and has not yet been relaunched.
- Inspected the existing ad-hoc signature and confirmed no persistent developer signing identity is available.
- Rebuilt the debug bundle and verified the packaged executable byte-for-byte matches the newly compiled executable.
- Removed only stale/duplicate project processes and launched corrected PID 52166; original InputLeap PID 3637 is still running.
- Verified the app window exists; AppleScript could not expose its SwiftUI controls, so no click was attempted.
- Captured and inspected the actual window; it is responsive and waiting for the normal Start action.
- Attempted one relative coordinate click; it did not start port 24800. No further blind coordinate clicks will be used.
- Used Computer Use for the single Start action; the app correctly surfaced the Accessibility gate and remained stopped.
- Committed the isolated upstream cursor fix as `89437fd fix(mac): match upstream cursor capture timing`.
- User physically rejected `89437fd`: the pointer still cannot move normally on Windows.
- Reopened implementation as Phase 6 and confirmed the server is currently active on port 24800.
- Compared the complete current capture and server routing with `v3.0.2`; found the rewrite incorrectly collapsed upstream primary/secondary motion events into one custom payload.
- Confirmed upstream server routing is also split: absolute primary motion and relative secondary motion have separate handlers, including rejection of stale secondary events on the primary screen.
- Confirmed `v3.0.2` uses the desktop union only as screen bounds and the main display's center as the warp point; the current custom lock center differs on multi-display setups.
- Located the single existing server edge-routing regression and scoped it to the two upstream motion event types plus consecutive remote movement.
- Added the split-motion regression, observed the expected compile failure against the old event model, then replaced the custom lock state with `isOnScreen`, `leave()`, `enter()`, and separate primary/secondary motion events.
- Focused edge-routing regression now passes, including two consecutive remote `DMMV` packets and stale secondary-event rejection after returning local.
- Added the upstream suppression-interval transitions and matched its default run-loop mode; compilation correctly rejected the obsolete global API, so the SDK-supported source-scoped replacement is being used next.
- Verified the SDK replacement is source-scoped and therefore does not govern the upstream `CGWarpMouseCursorPosition` path; checking the original exported symbol before selecting the minimal compatibility call.
- Verified CoreGraphics still exports the original global suppression symbol, added the minimal compatibility call with upstream `0.0001`/`0` values, and reran the focused integration regression successfully.
- Full 61-test suite and Release build pass; preparing the required pre-edit backup and BUG-18 correction record.
- No mounted Windows `F:` volume exists on this Mac; the required literal `F:\Backup` backup namespace will be materialized under the current user's home before editing the document.
- Backed up the pre-edit BUG-18 document under `/Users/mac/F:\Backup/2026-07-30_1542_InputLeap_cursor_state_port/` and verified identical SHA-256.
- Updated BUG-18 with the rejected custom-state root cause, exact upstream lifecycle replacement, automated evidence, and explicit pending physical acceptance.
- Final pre-commit audit reports no old cursor-lock symbols and no whitespace errors; only the four defect files are tracked changes.
- Committed the isolated Mac correction as `53ba5ec fix(mac): port upstream off-screen cursor lifecycle`.
- Rebuilt and launched corrected project PID 58639 while preserving installed-original PID 3637.
- The first Start action failed closed at the expected macOS Accessibility gate because the rebuilt ad-hoc executable has a new code identity; the notice was dismissed without changing system security settings. Physical cross-screen acceptance is waiting only for the user to re-enable this build.
- Scoped the Windows handoff: this workspace has no indexed WinUI implementation, so the plan will require the Windows thread to audit its actual code against original `MSWindowsScreen` lifecycle instead of assuming Mac APIs or state names apply.
- Read the exact `v3.0.2` Windows lifecycle and identified its platform-specific contract: immediate leave warp, PRE/POST_WARP and mark filtering, hook mode transition, virtual-desktop bounds, primary-screen center, and split primary/secondary motion events.
- Backed up `plan_win.md`, added WIN-11 with the exact Windows-specific upstream lifecycle and 10.1.1.x physical acceptance matrix, and committed it independently as `03f2686`.

### Test Results
| Test | Expected | Actual | Status |
|------|----------|--------|--------|
| HID event-tap regression before production fix | Fail | Compile error: `MacOSInputCapture` has no `eventTapLocation` | expected failure |
| HID event-tap regression after fix | Pass | 1/1 passed | passed |
| Full Swift suite | Pass | 61/61 passed | passed |
| Release build | Pass | Build complete | passed |
| Split-motion regression before production fix | Fail | Compile errors: `MacOSCapturedInputEvent` has no `mouseMovedOnPrimary` / `mouseMovedOnSecondary` cases | expected failure |
| Split-motion regression after production fix | Pass | 1/1 passed; consecutive remote positions 10 then 22, followed by leave | passed |
| Obsolete suppression API compile check | Fail | macOS 15 SDK marks `CGSetLocalEventsSuppressionInterval` unavailable and names its supported replacement | expected API correction |
| Full Swift suite after lifecycle port | Pass | 61/61 passed | passed |
| Release build after lifecycle port | Pass | Build complete | passed |

### Errors
| Error | Resolution |
|-------|------------|
| `codesign`/`stat` could not find package-root `InputLeap.app` | Bundle build succeeded under the Swift bin directory; verify that exact path next. |
| Strict signature verification reported unsealed bundle resources | Apply the existing development ad-hoc bundle signing step after packaging. |
| Deep ad-hoc signing rejected the root-level SwiftPM resource bundle | Keep the established local-development bundle layout; verify the executable and runtime instead of changing packaging in this defect. |
| Executable-only signing was still redirected to enclosing-bundle validation | Stopped signing attempts after the third packaging-path failure; proceed with runtime acceptance of the existing debug bundle. |
