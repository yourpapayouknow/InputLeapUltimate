# Task Plan: Windows Core Parity Convergence

## Goal
Make Windows protocol, connection state, TLS, screen routing, clipboard, and delayed file-transfer behavior match the verified macOS implementation and codingrule.md, while leaving Windows-only non-core substitutes unchanged.

## Current Phase
Phase 9

## Phases

### Phase 1: Requirements & Discovery
- [x] Limit scope to Windows core behavior; exclude tray and other non-core substitutes
- [x] Read codingrule.md and prior Ponytail review findings
- [x] Trace macOS protocol/session/file-transfer behavior against Windows implementations
- [x] Record exact parity gaps in findings.md
- **Status:** complete

### Phase 2: Planning & Structure
- [x] Rank parity gaps by contract priority: fixtures, codingrule constants, symmetric tests, implementation
- [x] Select the smallest concrete changes without new interfaces, factories, or dependencies
- [x] Define one rollback-safe commit per behavior
- **Status:** complete

### Phase 3: Implementation
- [x] Enforce negotiated protocol capability before DFCB routing
- [x] Centralize duplicated file-transfer constants
- [x] Move wire parsing out of WinUI only where required for core parity
- [x] Apply additional verified macOS parity fixes discovered in Phase 1
- **Status:** complete

### Phase 4: Testing & Verification
- [x] Add or update symmetric Windows tests for each non-trivial branch
- [x] Run targeted tests and full Windows test suite
- [x] Run Release build with zero warnings/errors
- [x] Review wire/state/security impact against codingrule.md
- [x] Make sender/receiver hashing asynchronous and cancellable without changing wire bytes
- [x] Move delayed directory archive preparation off the WinUI caller
- [x] Add and run a regression proving hashing yields instead of monopolizing the caller
- [x] Add symmetric sender pacing after the real 1 Gbps matrix exceeded the control-latency gate
- [x] Re-run the failing Windows-to-macOS 7 GiB direction and confirm p95 latency delta is at most 10 ms
- [ ] Complete the non-disruptive two-machine interoperability matrix
- **Status:** in_progress

### Phase 5: Delivery
- [x] Commit each verified behavior separately
- [ ] Report verified parity and remaining two-machine acceptance boundaries
- **Status:** pending

### Phase 6: WinUI Touch Interaction
- [x] Read the approved Windows `DESIGN.md`
- [x] Inspect shared hit-testing, title-bar and custom pointer paths
- [x] Keep inactive role selectors touchable while disabling only their dependent fields
- [x] Restrict the custom title-bar drag region so InputLeap/Help receive touch input
- [x] Verify representative native controls and title-bar menus with injected touch
- [ ] Verify the custom screen grid's drag and double-tap gestures on the physical touchscreen
- [x] Run full tests, Release build, publish and interactive launch
- [x] Commit the isolated touch fix without `bugunfix.md` or `UIrefrence/`
- **Status:** in_progress

### Phase 7: Symmetric Smooth Scrolling
- [x] Trace macOS and Windows scroll capture, wire encoding, and native injection
- [x] Compare the native ports with original InputLeap wheel semantics
- [x] Add symmetric regressions for vertical, horizontal, sign, and high-resolution deltas
- [x] Fix the shared root cause on macOS and Windows without adding a new protocol
- [x] Commit each platform's isolated behavior change separately
- [x] Run targeted and full tests and Release builds
- [ ] Complete physical mouse-wheel and trackpad acceptance across the active Mac/Windows session
- **Status:** in_progress

### Phase 8: Windows Sleep/TLS Parity Handoff
- [x] Audit Windows control TLS and QUIC certificate lifetime
- [x] Distinguish behavioral parity from macOS keychain API parity
- [x] Add one executable Windows handoff task to `plan_win.md`
- [x] Preserve one-change-one-commit and real-device acceptance gates
- **Status:** complete

### Phase 9: Windows Lock/Sleep TLS and QUIC Recovery
- [x] Audit current Windows TLS identity reuse, reconnect and QUIC sender/receiver callers
- [x] Add the smallest regression covering TLS reconnect with one identity followed by QUIC mTLS transfer
- [ ] Run the Windows 11 lock-screen recovery acceptance without changing certificate storage
- [ ] Run the Windows 11 sleep/Modern Standby recovery acceptance
- [x] Keep production unchanged because the automated same-identity lifecycle passes
- [x] Run targeted/full tests, Release build and an isolated commit
- **Status:** in_progress

### Phase 10: Original Windows Cross-Screen Motion Lifecycle
- [x] Trace current capture/session motion flow and compare it with InputLeap v3.0.2 `MSWindowsScreen`
- [x] Add regressions for absolute/relative direction, warp marks and synthetic half-screen deltas
- [x] Replace only verified mixed-motion behavior with the native Windows warp lifecycle
- [x] Verify negative virtual-desktop coordinates, primary-screen centering and modifier restoration in automated checks/builds
- [x] Run targeted/full tests and Release x64/ARM64 builds
- [x] Commit WIN-11 separately from TLS, UI and file-transfer changes
- [ ] Complete two-direction physical cross-screen acceptance
- **Status:** in_progress

## Decisions Made
| Decision | Rationale |
|----------|-----------|
| Keep Windows-only non-core substitutes out of scope | The user explicitly prioritized core parity over tray/window substitute behavior. |
| Use macOS implementation and codingrule.md as oracle | codingrule.md defines contract priority and observable parity. |
| No speculative abstraction | Ponytail and codingrule.md both prohibit interfaces/factories without a second real implementation. |
| Keep large-file mitigation protocol-compatible | Use asynchronous file work and sender-side pacing; do not change QUIC framing. |
| Pace at 60 MiB/s in 256 KiB windows | The real passing direction sustained about 59.7 MiB/s, while the unpaced 70.6 MiB/s reverse direction exceeded the p95 latency gate. |
| Fix shared WinUI hit testing, not per-control touch handlers | Native WinUI controls already unify mouse, pen, touch and keyboard; duplicate touch events would diverge behavior. |
| Keep `DMWM`; repair native scroll boundaries | The existing signed two-axis 16-bit wire shape already matches InputLeap. macOS must restore fixed-point capture scaling and horizontal injection sign; Windows production behavior is already correct and needs regression coverage only. |
| Do not port `SecKeychainUnlock` to Windows | Windows retains a `PersistKeySet` identity for Schannel and QUIC; parity is lock/sleep recovery without credential UI, verified before adding lifecycle hooks. |
| Verify recovery before adding lifecycle hooks | WIN-10 explicitly forbids speculative session/power timers or PEM reloads; existing reconnect and persisted key behavior may already satisfy Windows parity. |
| Use InputLeap v3.0.2 Windows motion lifecycle as the platform oracle | WIN-11 forbids copying macOS cursor APIs or inventing ClipCursor/overlay behavior; parity is the original Windows enter/leave/warp state machine. |

## Errors Encountered
| Error | Resolution |
|-------|------------|
| `init-session.sh` lacked executable permission | Ran the same installed helper with `sh`; scoped plan created successfully. |
| pwsh 7 rejected ScheduledTask `LogonType InteractiveToken` | Use the enumerated pwsh value `Interactive`; the failed task was never registered and no product process started. |
| ARM64 `--no-restore` followed an x64-only restore | Explicitly restored `win-arm64`, then rebuilt successfully with zero warnings/errors. |
