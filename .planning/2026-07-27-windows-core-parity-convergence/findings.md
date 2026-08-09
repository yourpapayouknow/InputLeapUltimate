# Findings & Decisions

## Requirements
- `plan_win.md` now requires WIN-10: reuse one Windows `ControlTlsConfiguration` across TLS disconnect/reconnect and a QUIC mTLS transfer, then verify lock-screen and real sleep recovery before changing production code.
- Windows parity is behavioral. Do not port macOS temporary-keychain unlock APIs, switch to `EphemeralKeySet`, or add UI/session timers without a reproduced Windows failure.
- `plan_win.md` now also requires WIN-11: audit the Windows capture/session motion boundary against InputLeap v3.0.2 `MSWindowsScreen`, keep absolute primary-screen and relative secondary-screen motion distinct, and reproduce the native PRE/POST warp message lifecycle.
- WIN-11 explicitly excludes `ClipCursor`, transparent overlays, macOS Core Graphics/HID behavior and mixed motion payloads.
- Windows `ControlClient.ConnectAsync` always disconnects first, then authenticates with the constructor-captured `ControlTlsConfiguration`; `ReconnectAsync` reuses the same configuration and identity. No production certificate reload is currently needed.
- Existing tests separately prove pinned TLS control Ready and QUIC mTLS transfer, but none prove two control connection lifecycles followed by QUIC using the same configuration objects. WIN-10 needs one combined regression, not a new abstraction.
- WIN-11 current gap: `CapturedInputMessageMapper.Mouse` always turns `WM_MOUSEMOVE` into relative `DMMV`, while `ServerInputCaptureSession` reinterprets that delta based on the current active screen. This is the mixed-payload behavior the new plan forbids.
- `WindowsInputCapture.WarpCursor` has only one `_warpPending` exact-coordinate suppression bit; it lacks PRE/POST marks, stale-message flushing and half-virtual-screen synthetic-delta filtering.
- `ServerInputCaptureSession.CenterCursor` currently uses the virtual desktop center. WIN-11 requires the physical primary-screen center for warp, while virtual bounds remain the synthetic-delta filter geometry.
- InputLeap v3.0.2 confirms the Windows oracle: `leave()` warps to the primary-screen center, advances the mark and switches the hook to relay; `enter()` switches back to jump-zone watch and advances the mark.
- Upstream `warpCursorNoFlush()` queues PRE_WARP, calls `SetCursorPos`, yields, then queues POST_WARP. Its pre-dispatch drains motion through the matching POST marker; `warpCursor()` also clears queued input and saves the new delta baseline.
- Upstream `onMouseMove()` rejects stale marks and zero deltas, sends absolute position only while on the primary screen, and while remote re-centers then drops deltas within 10 pixels of a half-virtual-screen displacement before sending relative motion.
- Upstream geometry uses `SM_X/Y/CX/CYVIRTUALSCREEN` for suspicious-delta bounds and `SM_CX/CYSCREEN / 2` for the warp center.
- Align Windows core logic with the verified macOS implementation as completely as practical.
- Record the macOS sleep/keychain recovery behavior as a Windows parity acceptance task in `plan_win.md`; do not copy macOS Security.framework APIs into Windows.
- Core scope: protocol negotiation, connection state, TLS, screen routing/input, clipboard, delayed file transfer, QUIC, security and cleanup.
- Do not spend this pass replacing Windows-only non-core substitutes such as tray/window integrations.
- Follow codingrule.md and Ponytail: preserve security validation, avoid new dependencies and speculative abstraction.
- Restore original InputLeap-equivalent smooth vertical/horizontal scrolling for mouse wheels and macOS trackpads in both platform directions; keep system-only gestures outside the ordinary wheel protocol unless the original implementation proves otherwise.

## Research Findings
- macOS commit `34245be` fixed post-sleep TLS/QUIC signing by unlocking only the app-owned temporary keychain immediately before each handshake. Windows parity is behavioral: lock/sleep/resume and reconnect must complete without a credential prompt or blocked input/UI.
- Windows currently routes `DFCB` in both client and server without retaining or checking the negotiated peer minor version.
- CodeGraph confirms macOS stores the negotiated minor per client connection (`ServerSession.ClientConnection.protocolMinor`) and per outbound client (`ClientSession.negotiatedProtocolMinor`).
- macOS `ClientSession.supportsFileClipboard()` requires negotiated minor >= 7, and `sendFileClipboard` silently declines to send when that capability is absent.
- macOS resets the negotiated minor to nil before every new connection and on disconnect, preventing stale capabilities from surviving reconnect.
- macOS client treats `CIAK` as acknowledgement only; it becomes ready after a valid `DSOP`. The Windows test `ClientIsReadyWhenAnOriginalServerStopsAfterInfoAck` codifies a deliberate divergence and must be replaced for macOS parity.
- macOS client ignores inbound DFCB when the negotiated minor is below 7; macOS server applies the same per-peer gate and only exposes file-transfer peers that negotiated 1.7+.
- macOS applies `clipboardSharingEnabled` and `maximumClipboardSize` before accepting inbound DCLP; Windows previously validated the frame but delivered it unconditionally.
- macOS removes only the malformed/disconnected server peer and keeps the listener usable; Windows currently marks the whole server `Failed` when one peer faults.
- macOS returns input routing to the local screen when the active remote peer disconnects; Windows currently leaves the router on the missing peer.
- macOS clamps reported client width and height to at least 1; Windows currently stores zero dimensions unchanged.
- macOS notifies delayed file-transfer logic when a protocol 1.7 file peer disconnects; Windows removes offer-source mappings but exposes no equivalent notification.
- Windows client clears its negotiated minor on exception but not immediately on clean EOF, leaving a stale capability window until reconnect succeeds.
- Windows WinUI directly encodes/decodes clipboard and DFCB messages; codingrule.md requires wire parsing to remain below the UI boundary.
- File data port 24801 is duplicated in WinUI and the outgoing transfer service; QUIC idle timeout 30 seconds is duplicated in sender and receiver.
- macOS QUIC core has one `quicIdleTimeoutMilliseconds = 30_000` constant consumed by both sides, while the default file data port remains 24801 at sender/receiver API boundaries.
- macOS writes explicit file transfers directly to the configured destination and writes only transfer-ID payloads to a UUID-scoped delayed cache; Windows previously put both under the configured directory's `incoming/direct` hierarchy.
- macOS treats an in-stream QUIC `cancel` as a normal transfer termination; Windows previously classified the same cross-platform message as an invalid completion.
- macOS normalizes ZIP separators and rejects colon-bearing components before extraction; Windows previously allowed backslash traversal to reach the directory branch and allowed NTFS alternate-stream names.
- macOS delayed resolvers capture a session route and never inspect AppKit controls at paste time; Windows previously read `RoleSelection` from Explorer's OLE STA callback thread.
- macOS serializes connections and active-screen state on one queue; Windows previously mutated the screen router concurrently from the low-level hook, socket disconnect, and UI stop paths.
- macOS ignores protocol-valid keys that lack a platform mapping; Windows previously failed the UI session, and several input paths injected before verifying that the message had no trailing bytes.
- macOS isolates requested file failures, sends DFCB cancel for each failed item, and continues later items; Windows previously aborted the whole request and left the remote delayed paste pending.
- The Windows plan explicitly requires `IDataObjectAsyncCapability` so Explorer can move long CF_HDROP rendering off its foreground thread; the delayed data object previously exposed only `IDataObject`.
- DFCB tests previously round-tripped only within C#; Swift emits sorted keys, uppercase UUIDs, omitted nulls, and unescaped UTF-8, so a real cross-language byte fixture was added.
- macOS atomically rewrites the fingerprint file and inserts a missing separator; Windows previously appended directly, corrupting a valid final line when the file lacked a trailing newline.
- macOS requires peer authentication for every client session and for server sessions only when the setting or file transfer requires it; Windows previously forced client certificates for every TLS server.
- macOS strips inbound QUIC names to a last path component and rejects empty/dot names; Windows now does the same and additionally rejects Windows-invalid characters so a remote name cannot create an NTFS alternate data stream.
- The x64 publish output previously omitted `Assets\InputLeap.ico`, causing the XAML-referenced title-bar asset to be unavailable at startup.
- macOS isolates failed QUIC connections at the listener callback; Windows previously allowed a QUIC authentication/connection exception from `AcceptConnectionAsync` to terminate its sole accept loop.
- Isolated LAN validation now proves bidirectional control Ready, exact TLS pin acceptance/rejection, DFCB decoding, QUIC mTLS payload integrity, and Windows client reconnect without disturbing the active original 24800 link.
- Microsoft’s official unpackaged WinUI 3 deployment guidance requires `<WindowsPackageType>None</WindowsPackageType>`; the current project declares self-contained Windows App SDK deployment but omits that unpackaged auto-initialization property, matching the observed `MainWindow.InitializeComponent` startup failure.
- The XAML compiler emits `InputLeap.WinUI.pri` plus intermediate XBF files into the Release build output, but the original `dotnet publish` omitted the application PRI while retaining only Windows App SDK framework PRI files; the process then failed at `Application.LoadComponent(ms-appx:///MainWindow.xaml)`. A publish with the application PRI launches successfully without loose XBF files, isolating the startup failure to publish-item copying rather than window markup.
- `EnableMsixTooling=true` activates the existing Windows App SDK target that makes CLI publish copy the application PRI; this native target fixed startup without a custom copy target.
- Windows already uses per-connection packet filters/peer state on the server, fixed-time certificate fingerprint comparison, System.Net.Quic, OLE delayed CF_HDROP, safe ZIP checks, and modifier release logic; these are real core/platform behaviors and must not be removed for brevity.
- The isolated 24961 soak was externally interrupted when the Windows direct-LAN host became unreachable at 2026-07-28 01:04 CST; a stale macOS TCP `ESTABLISHED` entry is not proof of a live client. Continuous-soak acceptance must use endpoint logs/process state, not socket state alone.
- macOS delayed paste marks each item requested before sending DFCB, so repeated resolver calls send at most one request and wait on the same completion/cancel state. Windows cross-process OLE acceptance should prove this exact single-request behavior without adding a second implementation.
- Windows Schannel client authentication cannot use the tested `EphemeralKeySet` PEM identity (`0x8009030D` at `AcquireCredentialsHandle`), even though .NET can load the private key. Retain the existing persistent user-key import; headless SSH after reboot is not a valid substitute for the logged-in WinUI user context.
- The first 24961 soak was ended by an explicit Windows shutdown, not by a product exception. A stale TCP `ESTABLISHED` record and a macOS-side completion do not close WIN-09 unless the Windows client also records completion.
- Windows explicit and delayed file sends previously computed the complete SHA-256 before their first asynchronous yield; delayed directory requests also built ZIP archives synchronously. A 7–8 GiB payload could therefore monopolize the WinUI caller before independent QUIC transfer began.
- Windows sender and receiver now use the same cancellable asynchronous SHA-256 helper, and delayed archive preparation runs on the thread pool. QUIC framing, manifests, checksums, ports, chunk size, TLS, and destinations are unchanged.
- macOS `AppModel` is `@MainActor`, but Swift 6 executes the non-actor-isolated `QUICFileTransferSender.sendFile` on the generic executor. It therefore avoids the Windows direct-MainActor bug, while synchronous `FileHandle` hashing, chunk reads/writes, and receiver verification still consume cooperative executor, disk, CPU, and network capacity during very large transfers.
- ZIP remains the correct delayed-directory interchange format. macOS `ditto(1)` explicitly identifies PKZip as the Windows-compatible archive format; both platforms already reject links/reparse points and extract only regular files/directories under one offered root. Replacing it with tar.gz would change the DFCB `archiveFormat` wire contract and add tar link/device-entry validation without a measured compression or latency benefit.
- The unpaced Windows-to-macOS 7 GiB transfer sustained about 70.6 MiB/s but raised control-link p95 RTT from the 2.595 ms idle baseline to 34.634 ms, confirming sender-side bufferbloat rather than protocol or UI-thread blocking.
- Symmetric sender pacing at 60 MiB/s with 256 KiB correction windows reduced Windows-to-macOS p95 RTT to 6.964 ms (4.369 ms over idle); the paced macOS-to-Windows run measured 2.651 ms p95. Both directions retained exact size and SHA-256 identity.
- Swift `FileHandle` reads used for the full-file SHA-256 scan accumulated autoreleased `Data` during the 7 GiB run. Draining each read with `autoreleasepool` reduced measured macOS sender peak RSS from about 1.36 GiB to 22.4 MiB without changing the hash or wire path.
- The Windows role initializer and role click handler set the entire inactive Server/Client section to `IsHitTestVisible=false`. Because each role checkbox is a child of that section, the disabled role cannot receive touch, pen, or mouse input to become active.
- `MainWindow` passes the whole `AppTitleBar` container to `SetTitleBar`, while the InputLeap and Help buttons are children of that container. Microsoft documents that custom-title-bar interactive content needs explicit passthrough regions or separation from the drag element; otherwise non-client handling can consume pointer input, especially touch.
- The active `ScreenGridEditor` already handles unified WinUI pointer pressed/moved/released events and captures the pointer, so it should not receive separate per-device touch handlers. Its tap-versus-drag behavior still needs real touch verification after the shared hit-test fixes.
- The macOS capture path currently reads only Core Graphics integer wheel fields (`scrollWheelEventDeltaAxis1/2`) into `Int16`. Precision trackpad events expose sub-line motion separately, so ordinary two-finger deltas can quantize to zero before `DMWM` is encoded.
- The macOS receive path already creates a native pixel-unit two-axis `CGEvent`, so the first confirmed loss is at capture rather than the existing 16-bit two-axis wire shape. The original InputLeap conversion still needs to determine the protocol scale and receiver symmetry.
- Upstream InputLeap captures macOS wheel motion from `kCGScrollWheelEventFixedPtDeltaAxis1/2`, divides the 16.16 fixed-point values by 65536, then applies its scroll mapping before emitting the existing two-axis wheel event. This directly confirms that the native rewrite's integer `DeltaAxis` fields discarded the precision path used by the original.
- Upstream InputLeap injects macOS remote scrolling with line-unit Core Graphics events and reverses the horizontal axis at the macOS boundary. The native rewrite currently uses pixel units with raw wire values, so capture and injection scales are not symmetric with the original even though `DMWM` itself is still correct.
- Upstream's macOS capture scale is `120 * (1 + scrollSpeed) / 10^scrollSpeed` applied to each fixed-point axis; its macOS injection scale is `3 * wireDelta / 120` line units. Windows natively captures and injects `WHEEL_DELTA` units (normally 120), so the wire contract is wheel units, not raw macOS pixels or lines.
- Upstream Windows preserves vertical and horizontal `WM_MOUSEWHEEL`/`WM_MOUSEHWHEEL` deltas separately and injects the corresponding native wheel event. A valid symmetric repair should retain this existing two-axis `DMWM` contract and correct only each platform boundary.
- The local Mac server forwards captured wheel deltas unchanged into `DMWM`, and the Mac client forwards decoded deltas unchanged into `MacOSInputInjector`; there is no hidden conversion later in the pipeline.
- The Windows native port already matches upstream at its platform boundaries: `CapturedInputMessageMapper` extracts signed high-word wheel deltas for vertical and horizontal messages, while `WindowsInputInjector` uses `MOUSEEVENTF_WHEEL` and `MOUSEEVENTF_HWHEEL`. Windows needs stronger symmetric regression coverage, not a speculative production rewrite.
- Apple documents that `getDoubleValueField` converts Core Graphics 16.16 fixed-point wheel fields directly to a `Double`, so the faithful native implementation does not need manual bit arithmetic.
- This Mac's global `com.apple.scrollwheel.scaling` is `0.5`. Under InputLeap's original formula, a fixed-point delta of 1 maps to about 56 wire units; the rewrite currently sends only 1, in addition to turning sub-unit trackpad deltas into zero. The observed loss therefore has a concrete scale/quantization cause.
- Trackpad momentum remains represented as the same sequence of Core Graphics scroll-wheel events, so restoring fixed-point capture also restores two-finger inertial scrolling without defining a separate gesture wire message. Pinch/zoom and multi-finger desktop-switch gestures remain local OS gestures, matching the existing InputLeap protocol boundary.
- The native macOS app's TLS identity loader creates a private temporary keychain named `inputleap-<UUID>.keychain-db` with a second random UUID as its password, imports the PEM private key with default access controls, and never exposes that generated password to the user.
- The visible SecurityAgent password prompt is separate from the native app window. It cannot be satisfied with the macOS lock-screen/login password because the prompted temporary keychain uses the app-generated UUID password.
- The temporary directory contains many orphaned `inputleap-*.keychain-db` files, including one created during the current run. This shows that `deinit`-only deletion is not reliable across terminated/crashed test and app processes.
- Apple documents that `SecItemImportExportKeyParameters.accessRef` controls imported private-key access; passing `nil` selects default access control. That default is the confirmed prompt trigger candidate when Network.framework later uses the imported identity.
- A disposable Security-framework probe confirmed that a private keychain created with an app-supplied password and `promptUser=false` is already unlocked (`kSecUnlockStateStatus`) immediately after `SecKeychainCreate`; adding an unlock call would not fix the prompt.
- The existing TLS loopback also succeeds while `SecKeychainSetUserInteractionAllowed(false)`, including real Network.framework client/server readiness. Therefore the current default imported-key ACL does not inherently require a prompt in the same process, and removing the ACL would be an unjustified security regression.
- A live sample of the blocked native app shows its Network.framework connection queue stopped in `boringssl_private_key_sign_callback → SecKeyCreateSignature → securityd`, matching the screenshot's request to unlock the exact current `inputleap-<UUID>` keychain.
- The minimal security-preserving repair is an explicit `SecAccess` trusted-app list containing the current InputLeap executable, supplied through `SecItemImportExportKeyParameters.accessRef`. This avoids confirmation without removing the private key's ACL.
- macOS Accessibility settings contain two enabled entries both displayed as `InputLeap.app`, while the rebuilt native rewrite still fails `AXIsProcessTrusted`. One entry is therefore stale for the rebuilt signature; the duplicate paths must be distinguished before toggling so the active original InputLeap permission is not disturbed.
- The original app is ad-hoc identity `input-leap` at `/Applications/InputLeap.app`; the native rewrite is a distinct ad-hoc identity with bundle identifier `org.input-leap.InputLeapUltimate` under `.build/.../InputLeap.app`. Rebuilding changes the rewrite's CDHash, leaving older enabled rows stale.
- The new file-paste acceptance exposed two independent faults: Windows Explorer becomes unresponsive while rendering delayed CF_HDROP, and macOS lacks the original remote-screen cursor lock lifecycle.
- macOS `ServerSession.processCapturedInput` returns `true` for remote mouse moves, causing the session event tap to drop those events, but entering a remote screen only updates `activeScreenName` and sends `CINN`. It never explicitly hides/confines the local cursor, and return/disconnect/stop paths do not restore a paired cursor state.
- The Windows repository currently has no `.codegraph/` index; its production tree remains user-dirty only at `bugunfix.md` and `UIrefrence/`, and the current WinUI process is responsive in session 1 before reproduction.
- Windows `DelayedFileDropDataObject.GetData` synchronously waits for `resolvePaths()`, while `_asyncMode` defaults to `false`; `DelayedFileDropClipboard` never enables it before `OleSetClipboard`.
- Microsoft documents that `IDataObjectAsyncCapability` defaults to synchronous mode and that an async-capable source must advertise `TRUE` so the target can move lengthy extraction off its UI thread. The existing unit test manually enables the mode and therefore misses the production default.
- The minimum Windows fix is to advertise async extraction by default and add one regression that queries a freshly constructed production data object before any test-only `SetAsyncMode` call.

## Technical Decisions
| Decision | Rationale |
|----------|-----------|
| Trace macOS before editing Windows | Observable behavior and symmetric tests outrank structural guesses. |
| Prefer constants in existing core protocol/file types | Avoid adding a configuration class or service locator. |
| Keep platform-native implementations | codingrule.md requires native Win32/OLE/System.IO.Compression equivalents. |
| Track negotiated minor on each Windows peer and client | Matches macOS isolation and prevents DFCB on protocol 1.6 peers. |
| Keep the transfer cache independent from the user destination | Matches macOS explicit-send semantics and prevents delayed clipboard artifacts from polluting the received-files folder. |

## Issues Encountered
| Issue | Resolution |
|-------|------------|
| Windows sources live on the connected Win11 host rather than the local macOS tree | Inspect macOS locally and Windows through pwsh 7/SSH; stage only exact files for patching. |

## Resources
- `codingrule.md`
- `inputleapultimate/Sources/InputLeapCore`
- Windows repo: `F:\College\Activ_CodeProjects\CSharpProjects\InputLeapUltimate`
