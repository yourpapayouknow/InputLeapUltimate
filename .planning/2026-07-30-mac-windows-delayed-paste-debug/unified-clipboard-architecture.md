# Unified Clipboard Architecture

## Decision

Use one clipboard snapshot pipeline per process.

Text, files, and folders are representations of one native clipboard
generation. They are not independent features and must never have independent
native listeners, send callbacks, remote writers, or cleanup paths.

The existing control connection, DCLP framing, DFCB request/cancel messages,
QUIC transfer, macOS lazy provider, and Windows OLE data object remain. The
change is ownership and lifecycle, not a second transport.

## Canonical model

```text
ClipboardSnapshot
  id: UUID                         // internal generation identity
  ownershipEpoch: UInt32           // original InputLeap screen epoch
  content:
    text(UTF-8)
    files(FileClipboardOffer, fallbackText)

CurrentClipboard
  empty
  local(ClipboardSnapshot)
  remote(ClipboardSnapshot, NativeProvider)

PasteTransaction
  pending
  requested
  transferring
  ready(path)
  failed
  cancelled
```

`CurrentClipboard` and `PasteTransaction` have separate lifetimes:

- Replacing the clipboard retires unresolved content immediately.
- A transaction already requested by Finder or Explorer continues until
  completion, explicit cancellation, or session loss.
- No network bytes or folder archive are produced before `requested`.

## Wire contract

### Atomic publication

DCLP remains the only clipboard-publication message for upgraded peers.

Its existing marshalled payload contains all representations of one snapshot:

- Format `0`: original InputLeap UTF-8 plain text.
- Format `0x494C4643` (`ILFC`): encoded `FileClipboardOffer` metadata.

For a file/folder copy, DCLP contains both:

1. The native filename text fallback.
2. The `ILFC` lazy-file offer.

An upgraded receiver parses the complete payload first and gives `ILFC`
precedence. An original receiver ignores the unknown `ILFC` format and keeps
the original text fallback. No receiver applies text and files separately.

DFCB remains for:

- lazy file request;
- lazy file cancel/failure;
- native protocol-minor 1.7 rolling-upgrade compatibility.

QUIC remains the byte-transfer path after a DFCB request.

### Capability matrix

| Peer protocol minor | Text publication | File/folder publication |
|---|---|---|
| `>= 1.8` | DCLP format `0` | one DCLP snapshot with format `0` + `ILFC` |
| `1.7` | legacy-native DCLP format `3` | legacy DFCB offer |
| `<= 1.6` | original DCLP format `0` | original filename-text fallback only |

Protocol minor 1.8 means “atomic lazy-file clipboard snapshot”.

### Ordering

- The original DCLP `seqNum` remains the active-screen ownership epoch.
- It is not reused as a per-copy revision.
- A single coordinator serializes local snapshots before calling the existing
  ordered session send path.
- A receiver processes DCLP/DFCB events through the same coordinator in stream
  order.
- The internal UUID identifies a snapshot and the existing offer UUID identifies
  its lazy file transaction.

No new clock, distributed counter, transport, or dependency is added.

## State transitions

### Local native clipboard change

1. Consume the native echo token; return if InputLeap caused the change.
2. Read all native formats once.
3. Classify file URLs/`CF_HDROP` first; otherwise classify text.
4. Build one `ClipboardSnapshot`.
5. Retire the previous current snapshot:
   - cancel unresolved pending entries;
   - retain requested transactions.
6. Publish exactly one negotiated wire representation.

### Remote snapshot

1. Decode and validate the complete snapshot before touching the OS clipboard.
2. Retire the previous current snapshot with the same pending/requested rule.
3. Arm native echo suppression.
4. Apply exactly one native representation:
   - text, or
   - lazy file provider/data object.
5. Record the remote snapshot as current.

### Paste request

1. Atomically transition the item from `pending` to `requested`.
2. Send one DFCB request.
3. Prepare a folder archive only now.
4. Transfer through QUIC.
5. Materialize/extract into cache.
6. Complete the native lazy provider.
7. Release transaction resources after the native consumer finishes.

Repeated resolve calls share the same transaction and never start a second
request or transfer.

### Replacement and disconnect

- Clipboard replacement cancels only pending entries.
- Native async completion releases requested entries after success/failure.
- Session disconnect cancels everything and unblocks all native resolvers.
- UI shutdown requests asynchronous retirement; it never synchronously joins a
  provider thread that is performing a transfer.

## macOS mapping

Create one concrete `ClipboardCoordinator` outside `AppModel`.

It owns:

- the single `MacOSPasteboardManager`;
- polling/change count and echo suppression;
- current local/remote snapshot;
- offer registry and paste transactions;
- all text/file DCLP/DFCB publication and application.

Change `MacOSPasteboardManager` into a native adapter:

- `readSnapshot()` reads file URLs and text in one call;
- `writeText(...)`;
- `writeLazyFiles(...)`;
- provider completion callback.

`ClientSession` and `ServerSession` stop writing `NSPasteboard` directly. They
surface decoded clipboard messages to the coordinator. `AppModel` only starts,
stops, configures, and logs the coordinator.

Implement `pasteboardFinishedWithDataProvider` and retain providers by
transaction rather than by the latest pasteboard contents.

## Windows mapping

Create one concrete `ClipboardCoordinator` and one native clipboard host.

The host owns:

- `WM_CLIPBOARDUPDATE`;
- one-shot echo suppression;
- text read/write;
- OLE delayed `CF_HDROP` publication;
- data-object retirement/completion.

It emits one `SnapshotChanged` event, not independent `TextChanged` and
`FilesChanged` events.

`MainPage` stops owning `_clipboardSequence`, `_outgoingFiles`, `_filePaste`,
and `_fileDropClipboard`. It only starts/stops/configures the coordinator and
reports status.

Keep the tested `LazyFilePasteCoordinator` and OLE data-object mechanics, but
add explicit transaction state:

- `StartOperation`/first `GetData` marks requested;
- `EndOperation` signals cleanup;
- replacing the clipboard retires the old host without blocking the UI thread;
- an active operation keeps its STA/data object alive until completion.

Remove `async void` clipboard send handlers. One serialized coordinator drain
awaits each publication in order.

## Migration commits

Each commit must build and test independently.

### macOS repository

1. `fix(protocol): align DCLP formats with InputLeap 3.0.2`
   - byte-exact format-0 tests;
   - temporary minor-1.7 compatibility codec.
2. `feat(protocol): carry lazy file offers in atomic DCLP snapshots`
   - `ILFC` codec, unknown-format tests, capability matrix.
3. `refactor(mac): centralize clipboard snapshot ownership`
   - one reader, one sender, one remote writer; remove direct session writes.
4. `fix(mac): preserve requested lazy pastes across clipboard changes`
   - pending/requested transaction state and AppKit provider completion.
5. `docs(windows): require symmetric unified clipboard architecture`
   - exact wire constants, lifecycle, and acceptance cases in `docs/windows-implementation-plan.md`.

### Windows repository

1. `fix(protocol): align DCLP formats with InputLeap 3.0.2`
2. `feat(protocol): decode atomic lazy file clipboard snapshots`
3. `refactor(windows): centralize native clipboard ownership`
4. `fix(windows): retire OLE clipboard without cancelling active paste`
5. `refactor(windows): remove independent text and file clipboard paths`

Do not combine unrelated UI, input, TLS, or transfer-cache changes with these
commits.

## Required automated checks

1. Original v3.0.2 text payload decodes on both native implementations.
2. Native format-0 text encodes byte-for-byte like original.
3. Unknown formats are skipped without rejecting known text.
4. DCLP `text + ILFC` decodes as files on upgraded peers.
5. One Finder dual-format change emits one publication.
6. One Explorer change emits one publication.
7. Rapid `text → file → text` finishes as text in exact order.
8. Remote native writes produce no echo publication.
9. Replacing an unrequested file offer starts no transfer.
10. Paste requested before clipboard replacement still completes.
11. Repeated resolve starts one request and one QUIC transfer.
12. Disconnect unblocks and cancels all unresolved operations.
13. Windows clipboard replacement never blocks the UI/STA caller.

## Physical acceptance

On the `10.1.1.x` network, verify both directions:

- text copy/paste;
- file copy/paste;
- folder copy/paste;
- copy without paste sends no bytes and creates no archive;
- paste, then immediately copy different text while transfer is active;
- rapid alternating text/file copies;
- Finder/Explorer desktop and taskbar remain responsive;
- original InputLeap 3.0.2 text interoperability;
- rolling native 1.7 compatibility.

The feature is complete only after these physical checks, not only unit tests.
