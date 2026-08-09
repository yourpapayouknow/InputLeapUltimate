# Text/File Clipboard Conflict Audit

## Conclusion

The conflict is real.

- Finder file copies expose both file URLs and a plain-text filename.
- The current Mac rewrite has independent text and file receive paths that both clear the general pasteboard, so the later message wins.
- The current Mac rewrite does not yet publish local text clipboard changes; this only hides the source-side collision rather than solving it.
- Explorer file copies expose `CF_HDROP` without `CF_UNICODETEXT`, so ordinary Windows-originated file copies do not currently emit both channels.
- The Windows receive paths still overwrite one another because both text and delayed-file setters replace the native clipboard.

## Original v3.0.2 behavior

InputLeap v3.0.2 treats the clipboard as one atomic snapshot of supported
text/HTML/bitmap formats. Its clipboard abstraction does not transport file
URLs or `CF_HDROP` as files.

## Required compatibility rule

Classify each native clipboard generation once:

1. If file URLs or `CF_HDROP` exist, publish only the delayed-file offer.
2. Otherwise publish the original text clipboard snapshot.
3. Applying text explicitly invalidates the previous delayed-file state.
4. Applying a file offer explicitly invalidates the previous text state.
5. Rapid sequential clipboard generations must remain ordered so stale text
   cannot overwrite a newer file offer.

This preserves original text copy/paste while making file/folder delayed paste
an exclusive extension of the same clipboard snapshot.
