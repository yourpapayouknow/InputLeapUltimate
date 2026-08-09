# Findings & Decisions

## Requirements
- User reports that the pointer now crosses into Windows, but only moves once or twice after several physical movements.
- Preserve original InputLeap behavior: continuous remote motion; macOS cursor hidden/confined only while remote; immediate restoration on return/stop/disconnect.
- Read and follow the original code; no independently invented cursor-control algorithm.

## Research Findings
- Prior change `4080ede` established hide/recenter/handled-event behavior, but the current symptom proves that lifecycle parity alone is insufficient.
- The exact oracle is installed InputLeap `3.0.2-release` and source tag `v3.0.2`, especially macOS `OSXScreen` event capture, warp suppression, and relative-motion code.
- CodeGraph locates the entire current capture boundary in `MacOSInputCapture`: it retains `cursorLocked`, `cursorLockPosition`, a synthetic `cursorPosition`, and fractional deltas, then emits `mouseMoved` with absolute and relative fields.
- The shared protocol does not need a new cursor message. The likely divergence is before encoding, inside the event-tap handling and warp suppression boundary.
- InputLeap `v3.0.2` installs its primary capture at `kCGHIDEventTap`, calls `onMouseMove` with `CGEventGetLocation`, recenters with `CGWarpMouseCursorPosition`, drops only edge-distance bogus motion, and returns the movement event because macOS otherwise ignores recentering.
- The rewrite copied the delta/recenter/drop/return algorithm but left the tap at `.cgSessionEventTap`. This is the first concrete semantic divergence from the original and can explain sparse post-warp movement because it observes a later event stage than the original HID tap.
- `v3.0.2..HEAD` contains no change to the `onMouseMove` algorithm; current reference HEAD is not needed for this fix.
- The current SDK confirms `.cghidEventTap` is the exact Swift spelling and raw location 0, but its header also says an active HID tap requires a root process. The installed original process privilege/runtime must be checked before changing the tap, otherwise an apparently faithful one-line port could make capture fail entirely.
- Current lifecycle calls are centralized in `ServerSession`: capture start, remote lock, local unlock, stop, and disconnect all route through `MacOSInputCapture`.
- The installed original currently has only its GUI process running as user `mac`; no `input-leaps` service is active, so its effective server privilege cannot be inferred from the current process list.
- `v3.0.2` `OSXScreen::leave()` hides the cursor and marks the primary off-screen but does **not** warp during the edge-triggering event. It recenters only from the next off-screen `onMouseMove`. The rewrite currently warps immediately inside `lockCursorForRemoteScreen`, while still handling the edge event; this is a second concrete divergence and makes callback/event ordering significant.
- InputLeap's elevation setting and watchdog elevation path are Windows-only; no macOS privileged helper or launch daemon is installed. The original macOS server is therefore designed to use its HID tap in the normal accessibility-authorized user session despite the current SDK header wording.
- A live Core Graphics probe from the current trusted session successfully created both active `.cghidEventTap` and `.cgSessionEventTap` ports as the non-root user. Using the original HID location is viable on this machine.
- `bugunfix.md` BUG-18 currently claims the rewrite matches the original, but it does not record the tap-location and remote-entry warp-order divergences now confirmed by source comparison.
- The checked-in `inputleapultimate/build-app.sh` is the existing native bundle path. The current debug app bundle predates this fix and must be rebuilt before interactive acceptance.
- The existing debug bundle is ad-hoc signed with no stable signing identity and no installed code-signing certificate. Rebuilding changes its CDHash, so Accessibility authorization must be rechecked after launch rather than assumed.
- PID 43299 was the still-running pre-fix project build and retained port 24800 after the new bundle was produced. It was terminated together with the accidental duplicate; original InputLeap PID 3637 remained untouched.
- The corrected project build now runs as the sole project PID 52166, but it has not started listening on 24800 yet; UI/TCC state must be checked before physical motion acceptance.
- System Events can identify the rebuilt app and its `InputLeap` window, but the SwiftUI accessibility tree returned no actionable child controls through AppleScript. Do not infer server/TCC state from that empty tree.
- Visual inspection of the rebuilt window shows Server selected, status `就绪`, no permission alert, and an enabled `启动` button. The server is stopped by normal UI state rather than a startup crash.
- A relative AppleScript screen-coordinate click did not start the listener and the next screenshot no longer showed the InputLeap window. Multi-display logical/pixel coordinate mapping makes blind coordinate clicks unsafe; do not repeat this method.
- Computer Use exposed the complete SwiftUI tree and correctly invoked `启动`. The rebuilt app then failed closed with its expected Accessibility prompt and returned to `InputLeap 未运行。`; the new ad-hoc build is not currently authorized.
- User reauthorized/restarted the app and physically retested; continuous Windows motion still fails. At the start of this correction, rebuilt PID 52166 is listening on 24800, so the new failure report is not explained by the previous TCC gate.
- CodeGraph confirms the custom model still exists after commit `89437fd`: `cursorLocked`, `cursorLockPosition`, `lockCursorForRemoteScreen`, and `unlockCursorForLocalScreen`. These are not the original `OSXScreen` state/lifecycle names or boundaries and will be deleted.
- `v3.0.2` emits two different upstream events from `onMouseMove`: absolute `PRIMARY_SCREEN_MOTION_ON_PRIMARY` while local and relative `PRIMARY_SCREEN_MOTION_ON_SECONDARY` while off-screen. The rewrite collapses both into one `.mouseMoved` payload and asks `ServerSession.activeScreenName` to reinterpret it. This duplicates upstream screen state and permits capture/session divergence.
- Exact lifecycle replacement therefore requires two captured movement cases, with `MacOSInputCapture.isOnScreen` choosing the case before the callback, exactly as `OSXScreen` does.
- `v3.0.2` routes those two events to separate server handlers and rejects a stale secondary-motion event while the primary screen is active. The rewrite's single `.mouseMoved` switch is therefore part of the root cause, not just a naming difference.
- Upstream rejects stale motion in both directions: absolute primary motion is ignored while a secondary is active, and relative secondary motion is ignored while the primary is active.
- Upstream screen geometry uses the union of all active displays for bogus-warp filtering, but uses the main display center for off-screen recentering. The rewrite incorrectly used the union's center.
- The existing integration test only exercises one collapsed `.mouseMoved` event to enter and one to leave. It cannot detect the broken capture-state handoff or prove that multiple consecutive remote deltas are delivered.
- The replacement diff contains no remaining custom cursor-lock symbols; `ServerSession` now consumes primary and secondary motion as separate upstream-style paths.
- `v3.0.2` also changes local-event suppression on every primary leave/enter (`0.0001` off-screen, `0` on-screen). The current rewrite omitted this transition entirely.
- The original global suppression API is unavailable in the macOS 15 SDK; the SDK explicitly directs callers to the source-scoped `CGEventSourceSetLocalEventsSuppressionInterval` equivalent.
- The supported property is attached to a particular `CGEventSource`; a newly-created source would not control `CGWarpMouseCursorPosition`, so substituting it would not reproduce the original global transition.
- The original `CGSetLocalEventsSuppressionInterval` symbol is still exported by CoreGraphics on this machine. A small `dlsym` compatibility call can invoke the exact upstream primitive while keeping the macOS 15 Swift compiler satisfied.
- BUG-18 currently stops at the rejected HID-tap/immediate-warp correction. It must record that the custom lock state and collapsed event model were the remaining divergence.
- The indexed workspace contains no Windows native implementation, so `plan_win.md` must be a handoff requirement rather than falsely claiming a Windows code change. The Windows thread must compare its own source against `v3.0.2` `MSWindowsScreen::{enter,leave,onMouseMove,warpCursor,warpCursorNoFlush}`.
- Windows must not copy the Mac timing literally: original `MSWindowsScreen::leave()` warps immediately, advances the message mark, and changes the low-level hook from jump-zone watch to relay mode. `onMouseMove()` uses `ignore()` marks plus PRE/POST_WARP messages before emitting separate primary/secondary motion events.
- Original Windows geometry mirrors the same conceptual split as Mac: virtual desktop bounds from `SM_*VIRTUALSCREEN`, but warp center from the primary screen `SM_CXSCREEN/SM_CYSCREEN`.

## Technical Decisions
| Decision | Rationale |
|----------|-----------|
| Compare event fields and suppression conditions before editing | Sporadic motion is most consistent with legitimate events being mistaken for synthetic warp events. |
| Keep existing DMMV/DMRM wire contract | The defect is at the macOS capture boundary, not evidence of a protocol gap. |
| Align the event-tap location before changing the motion algorithm | The motion algorithm already mirrors `v3.0.2`; the capture stage does not. |
| Verify the original process privilege before selecting HID tap | Platform API requirements override a source-only assumption. |
| Match `leave()` timing as well as `onMouseMove()` | Immediate recentering inside the edge event is not present in the original and can be overwritten when that event continues through the tap. |
| Fix BUG-18 in place rather than add another feature | This is a correction to the same cursor-lock defect and should remain one rollbackable behavior commit. |
| Port the complete lifecycle rather than patch another condition | A third incremental guard would continue the failed custom design instead of reusing upstream behavior. |
| Split absolute and relative capture events | This directly represents the two original event types and removes the server's second interpretation of capture state. |
| Route each capture event directly to its matching server path | This preserves upstream stale-event handling and prevents `ServerSession.activeScreenName` from reclassifying a capture event after it was produced. |
| Keep desktop union and main-display center as separate values | This is the exact `updateScreenShape()` geometry used by `v3.0.2`; merging them shifts the recenter point on multi-display Macs. |
| Extend the existing edge-routing test instead of adding a new test harness | One focused integration check can prove enter, several relative moves, stale-event rejection, and return without introducing test-only capture abstractions. |
| Preserve the upstream warp event pass-through | Core Graphics warp-generated motion must continue through the HID tap so macOS applies the recenter; only the resulting zero/bogus motion is ignored by `onMouseMove`. |
| Call the original exported suppression symbol through a minimal compatibility boundary if present | The user requested exact `v3.0.2` behavior; a source-scoped substitute would be a new and semantically different wheel. |

## Issues Encountered
| Issue | Resolution |
|-------|------------|
| CodeGraph did not resolve callers of the Swift `lockCursorForRemoteScreen` method | Use the already-located exact `ServerSession.swift` line references for this dynamic/member call. |
| AppleScript exposed the app window but no SwiftUI child controls | Use app logs/state storage or a purpose-built UI control path; do not repeat empty accessibility-tree queries. |
| AppleScript coordinate click missed the SwiftUI Start button on the multi-display desktop | Stop coordinate automation and use one visual UI action through the supported local-control skill. |
| Rebuilt app is not Accessibility-authorized | Code/build verification is complete; physical cross-screen acceptance requires re-enabling the rebuilt InputLeap entry in macOS Privacy & Security. |

## Resources
-
