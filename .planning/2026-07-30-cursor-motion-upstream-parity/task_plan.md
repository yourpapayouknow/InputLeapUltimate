# Task Plan: macOS Cursor Motion Upstream Parity

## Goal
Make continuous macOS-to-Windows pointer motion match InputLeap 3.0.2 exactly: immediate remote movement on every physical input event, with local cursor confinement only while the remote screen is active.

## Current Phase
Phase 6

## Phases

### Phase 1: Requirements & Discovery
- [x] Confirm the failure symptom and acceptance boundary
- [x] Read the exact InputLeap 3.0.2 `OSXScreen` implementation
- [x] Trace the native rewrite capture-to-wire flow with CodeGraph
- [x] Identify the first semantic divergence
- **Status:** complete

### Phase 2: Planning & Structure
- [x] Select the smallest upstream-equivalent root-cause fix
- [x] Define one focused regression that fails before the fix
- **Status:** complete

### Phase 3: Implementation
- [x] Add the regression
- [x] Apply only the required cursor-capture change
- **Status:** complete

### Phase 4: Testing & Verification
- [x] Run focused and full Swift tests
- [x] Build Release
- [x] Relaunch the native macOS app without touching original InputLeap
- [ ] Verify continuous movement across the active Mac/Windows session
- **Status:** in_progress

### Phase 5: Delivery
- [x] Commit this defect independently
- [x] Record evidence and remaining physical acceptance boundary
- **Status:** complete

### Phase 6: Delete Custom Lock State and Port OSXScreen Lifecycle
- [x] Replace `cursorLocked` with upstream `isOnScreen`
- [x] Replace lock/unlock methods with upstream-equivalent `leave`/`enter`
- [x] Port the complete `onMouseMove` branch order
- [x] Add state-transition regressions for local, leave, off-screen motion, and enter
- [x] Run full tests, Release build, and relaunch
- [ ] Complete physical acceptance after Accessibility authorization
- [x] Commit this correction independently
- **Status:** in_progress

## Decisions Made
| Decision | Rationale |
|----------|-----------|
| Use installed version `3.0.2-release` / tag `v3.0.2` as oracle | Reference HEAD can differ from the user's original app. |
| Do not add another cursor-lock state machine | The original `OSXScreen` event/warp semantics must be reused. |
| Use `.cghidEventTap` and do not warp during remote entry | These are the two primitives used by `v3.0.2`; existing delta, bogus-motion, recenter, and returned-event logic already matches. |
| Add one tap-location regression; verify warp ordering physically | Injecting cursor APIs into the class solely for unit testing would add more machinery than the two-line production correction. |
| Delete the custom cursor-lock model completely | User retest proves partial primitive alignment is insufficient; the state machine itself must mirror `OSXScreen`. |

## Errors Encountered
| Error | Resolution |
|-------|------------|
| Focused regression failed to compile because `MacOSInputCapture.eventTapLocation` did not exist | Expected red state; add the upstream HID tap constant and use it in production. |
| Post-build verification used `InputLeap.app` relative to the package root | Use the absolute app path printed by `build-app.sh`: `.build/arm64-apple-macosx/debug/InputLeap.app`. |
| Rebuilt bundle failed strict verification because the copied Swift executable signature did not seal app resources | Re-sign the completed bundle ad hoc with its stable bundle identifier, then verify again. |
| Deep bundle signing still rejected the SwiftPM resource bundle placed at the app root | Do not expand this cursor fix into packaging refactoring; sign and verify the executable as the existing development workflow does, then launch the local debug bundle. |
| Signing the executable in place was also interpreted as signing the enclosing malformed development bundle | Stop retrying signature mutations; the same local bundle layout ran before. Launch it and verify actual process/TCC/runtime behavior, leaving packaging debt out of this cursor commit. |
| Rebuilt app failed the Accessibility gate | Requires explicit macOS Privacy & Security authorization before the physical Mac/Windows movement check. |
