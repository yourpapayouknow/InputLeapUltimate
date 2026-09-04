# Task Plan: Bidirectional File and Image Clipboard Repair

## Goal
Make file paste work in both directions and make image clipboard data paste across macOS and Windows, using the existing atomic clipboard/DFCB/QUIC architecture without regressing text or the working Mac → Windows path.

## Current Phase
Phase 15

## Phases

### Phase 1: Requirements & Discovery
- [x] Understand user intent
- [x] Identify constraints
- [x] Document in findings.md
- **Status:** complete

### Phase 2: Planning & Structure
- [x] Trace Mac pasteboard → DFCB offer → Windows OLE clipboard → DFCB request → QUIC
- [x] Identify the first live failing boundary
- **Status:** complete

### Phase 3: Implementation
- [x] Add a regression that fails at the confirmed boundary
- [x] Apply the smallest root-cause fix
- [x] Record the defect
- **Status:** complete

### Phase 4: Testing & Verification
- [x] Run focused and full tests on the modified platform
- [x] Build Release
- [x] Verify Mac file copy sends an offer and Windows paste triggers request + QUIC on `10.1.1.x`
- **Status:** complete

### Phase 5: Delivery
- [x] Commit the defect independently
- [x] Preserve unrelated user work and report the physical acceptance boundary
- **Status:** complete

### Phase 6: Text and File Clipboard Conflict Audit
- [x] Trace Mac and Windows local clipboard classification and send ordering
- [x] Trace remote text/file application and state clearing
- [x] Verify whether a single file copy can publish both text and file messages
- [x] Report the conflict boundary and minimal correction, without editing unless requested
- **Status:** complete

### Phase 7: Unified Clipboard Architecture
- [x] Inventory reusable protocol sequencing, clipboard ownership, and cancellation primitives
- [x] Define one cross-platform clipboard snapshot state machine
- [x] Map the design onto current Mac and Windows code without compatibility regressions
- [x] Define migration commits and executable acceptance tests
- **Status:** complete

### Phase 8: macOS Unified Clipboard Implementation
- [x] Commit 1: align DCLP codec with original v3.0.2 and retain explicit 1.7 compatibility
- [x] Commit 2: carry lazy file metadata in one atomic DCLP snapshot
- [x] Commit 3: centralize macOS clipboard ownership and remove independent writers
- [x] Commit 4: preserve requested lazy paste transactions across clipboard replacement
- [x] Run full Swift tests and Release build after every commit
- [x] Record symmetric Windows requirements in `plan_win.md`
- **Status:** complete

### Phase 9: Runtime Deployment and Physical Acceptance
- [x] Verify the committed Mac build and current InputLeap process/listener state
- [x] Launch exactly one latest native Mac instance without replacing the installed original oracle
- [x] Verify the local clipboard monitor and control/QUIC listeners are healthy
- [x] Verify physical files in both directions on `10.1.1.x`
- [x] Isolate and repair the native PNG receive boundary
- [x] Verify physical images in both directions and restore both original clipboards
- **Status:** complete

### Phase 10: Current-State Structural Trace
- [x] Trace Windows file copy → protocol snapshot → macOS lazy paste provider
- [x] Trace native image clipboard formats on both platforms through DCLP encode/decode/apply
- [x] Identify one confirmed root boundary per bug before editing
- **Status:** complete

### Phase 11: Root-Cause Fixes
- [x] Add focused regressions that fail at each confirmed boundary
- [x] Apply the smallest shared/native fixes
- [x] Commit each independently rollbackable defect
- **Status:** complete

### Phase 12: Verification
- [x] Run focused and full macOS tests/build
- [x] Run focused and full Windows tests/build through PowerShell 7
- [x] Preserve Mac → Windows file and text clipboard behavior in automated regressions
- [x] Record remaining physical two-machine acceptance gates
- **Status:** complete

### Phase 13: Folder-to-Image Hang Reproduction
- [x] Capture the macOS service state, logs, and thread stacks for Windows folder copy/paste followed immediately by image copy
- [x] Distinguish process crash, event-loop deadlock, control-channel stall, and stale lazy-transfer wait
- [x] Identify the first shared blocking boundary before editing
- **Status:** complete

### Phase 14: Root-Cause Fix
- [x] Add the smallest regression reproducing the confirmed sequence
- [x] Fix the shared lifecycle/queue boundary without adding a second clipboard path
- [x] Commit the independently rollbackable change
- **Status:** complete

### Phase 15: Verification
- [x] Run focused and full macOS tests plus Release build
- [ ] Run the exact Windows folder-to-image sequence against the rebuilt Mac app
- [ ] Verify text, file, folder, and image clipboard paths still work in both directions
- **Status:** pending

### Phase 16: W6 Large-Folder Control-Plane Responsiveness
- [x] Correlate the physical stall with lazy transfer timing
- [x] Prove the macOS event tap and pasteboard provider share the main RunLoop
- [x] Add a red regression and apply the smallest shared wait-loop fix
- [x] Pass focused tests, full 70/70 verification, Release build, and strict signing
- [x] Physically repeat W6 and verify the Windows pointer keeps moving throughout paste
- **Status:** complete

### Phase 17: W7 Multi-GiB Folder Failure
- [x] Capture Mac/Finder stacks and both Windows runtime transports without repeating the test
- [x] Validate the exact 4.901 GiB source tree and reproduce archive preparation in isolation
- [x] Fix failed Service-mode transfer cancellation through the existing bridge
- [x] Pass all Windows suites/build and replace the one fixed publish directory with rollback backup
- [ ] Start both rebuilt runtime endpoints and physically repeat W7 while monitoring archive growth, QUIC, and completion/cancel
- **Status:** pending

## Decisions Made
| Decision | Rationale |
|----------|-----------|
| Diagnose the live boundary before editing | The same visible symptom can come from Mac pasteboard detection, DFCB routing, Windows OLE async clipboard, or QUIC. |
| Reuse existing DFCB/QUIC/OLE implementation | This feature already exists; a second transfer path would duplicate protocol and reintroduce Explorer blocking. |
| Replace `ditto` ZIP creation with native `zip -r -X` and allow only internal regular-file symlinks | The real package requires dereferencing one safe internal file link; archives still contain files/directories only and external/directory links remain rejected. |
| Publish upgraded files inside one atomic DCLP snapshot | Reuses original clipboard semantics, lets original peers ignore the private format safely, and removes independent text/file publication races. |
| Separate current snapshot from requested paste transactions | Clipboard replacement must not cancel a paste that Finder or Explorer already initiated. |

## Errors Encountered
| Error | Resolution |
|-------|------------|
| `init-session.sh` was not executable | Invoked the same bundled script through `sh`; scoped planning files were created successfully. |
| First remote PowerShell validation lost `$cmd` through nested SSH quoting and emitted `= is not recognized` | Do not repeat the quoting form; encode the PowerShell script as UTF-16LE and invoke `pwsh -EncodedCommand`. No fallback shell was used. |
| V8 orchestration has no `btoa` helper while preparing `-EncodedCommand` | No remote command ran; use a small in-memory base64 encoder for the same UTF-16LE script. |
| First resumed SSH status command had unmatched nested quotes | No command reached Windows and no file changed; switched back to the verified UTF-16LE `pwsh -EncodedCommand` path. |
| Encoded Windows patch exceeded the SSH exec request limit | No source changed; transferred a Git-generated patch with `scp` and kept all application commands in `pwsh.exe`. |
| First hand-written control patch had an invalid hunk count | `git apply --check` blocked it; generated the patch from an isolated temporary Git repository instead. |
| Atomic routing regression compared two collection implementations by record equality | The socket route succeeded; changed the assertion to compare offer ID and item ID values. |
| Native image helper mixed `uint` formats with an `int` default branch | Changed the default literal to `0u`; focused Windows tests then passed 4/4. |
| Initial Git diff omitted the untracked native image helper | Applied no build yet; generated the new-file patch separately from `/dev/null` and verified it before compiling. |
| First local lookup used the wrong `AppModel.swift` path | Located the existing file with `rg --files` and read only the relevant snapshot routing range. |
| CodeGraph could not statically trace `QUICFileTransferReceiver` to coordinator `complete` | Expected callback/dynamic-dispatch break; inspect the exact receiver method and AppModel callback thread instead of reconstructing callers with grep. |
| Assumed remote CodeGraph `node` accepted MCP-style `--code`; CLI rejected the option | Read `codegraph node --help` before the next invocation; do not retry the guessed flag. |
| Remote CodeGraph file mode returned metadata without requested source lines | Used the exact indexed files/line ranges with PowerShell `Get-Content`; no broad grep loop or index re-verification. |
| Installed `autocli google search` rejected the skill example's `--query` flag | No search ran; inspect the installed command's `--help` and use its positional keyword syntax. |
| `autocli` Apple-doc search waited for Chrome and then reported its extension disconnected | Do not install or alter Chrome; fall back to official web docs/local SDK declarations for this read-only API check. |
| PowerShell treated outputless `git diff --quiet` as false inside `if`, falsely reporting the clean test file as modified | No patch was applied; use `$LASTEXITCODE` after the native command before retrying. |
| Red-test patch had an incorrect added-line hunk count and `git apply --check` reported `corrupt patch at line 22` | No source changed; correct `+17` to `+16` and reuse the verified clean-file guard. |
| First Swift image-codec build linked stale callers against the old two-argument `ClipboardSnapshot` initializer | Preserve the existing initializer signature and add a separate image initializer; avoid relying on a clean build to hide source compatibility. |
| After preserving the initializer, focused codec tests built but image round-trips and the existing atomic-offer count failed | Temporary byte diagnostics proved stale SwiftPM objects used the old struct layout (`image` appeared as empty bitmap); remove diagnostics, run scoped `swift package clean`, and rebuild from source. |
| First full Swift run missed the pre-existing main-actor SHA timing threshold (285 ms vs 200 ms) | Image-focused tests passed; rerun the unchanged full suite once before treating the known timing-sensitive check as product-related. Release build did not run because the chained test failed. |
| Existing packager copied `inputleapultimate_InputLeapApp.bundle` into the `.app` root and strict codesign reported `unsealed contents present in the bundle root` | Keep the exact generated bundle recoverable, restore its required resources under the conventional sealed bundle layout, then re-sign and verify; do not alter source or system permissions. |
| First post-sign launch checker used `set -e`; the initial empty `pgrep` during polling terminated only the checker with no output | Read-only follow-up proved the app had launched as PID 53081; do not repeat `set -e` around expected empty polling commands. |
