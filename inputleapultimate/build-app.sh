#!/bin/zsh
set -eu

cd "$(dirname "$0")"
configuration="${CONFIGURATION:-release}"
install_path="/Applications/InputLeap.app"
lsregister="/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister"
scratch="$(mktemp -d "${TMPDIR:-/tmp}/inputleap-build.XXXXXX")"
staged_app=""

cleanup() {
    [ -n "$staged_app" ] && rm -rf "$staged_app"
    rm -rf "$scratch"
}
trap cleanup EXIT

# Build outside the repository so no app bundle or build product is left behind.
swift build -c "$configuration" --scratch-path "$scratch"
bin_dir="$(swift build -c "$configuration" --scratch-path "$scratch" --show-bin-path)"
app="$scratch/InputLeap.app"
resource_bundle="$(find "$bin_dir" -maxdepth 1 -name '*_InputLeapApp.bundle' -print -quit)"
test -n "$resource_bundle"

rm -rf -- "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
install -m 755 "$bin_dir/InputLeapApp" "$app/Contents/MacOS/InputLeapApp"
install -m 644 App/Info.plist "$app/Contents/Info.plist"
install -m 644 App/InputLeap.icns "$app/Contents/Resources/InputLeap.icns"
ditto "$resource_bundle" "$app/Contents/Resources/$(basename "$resource_bundle")"
if [ -d "$resource_bundle/Contents/Resources/en.lproj" ]; then
    ditto "$resource_bundle/Contents/Resources/en.lproj" "$app/Contents/Resources/en.lproj"
elif [ -d "$resource_bundle/en.lproj" ]; then
    ditto "$resource_bundle/en.lproj" "$app/Contents/Resources/en.lproj"
fi
if [ -d "$resource_bundle/Contents/Resources/zh-Hans.lproj" ]; then
    ditto "$resource_bundle/Contents/Resources/zh-Hans.lproj" "$app/Contents/Resources/zh-hans.lproj"
elif [ -d "$resource_bundle/Contents/Resources/zh-hans.lproj" ]; then
    ditto "$resource_bundle/Contents/Resources/zh-hans.lproj" "$app/Contents/Resources/zh-hans.lproj"
elif [ -d "$resource_bundle/zh-hans.lproj" ]; then
    ditto "$resource_bundle/zh-hans.lproj" "$app/Contents/Resources/zh-hans.lproj"
fi
plutil -lint "$app/Contents/Info.plist" >/dev/null

# Keep the same local signing identity so TCC accessibility approval survives updates.
signing_identity="${INPUTLEAP_CODESIGN_IDENTITY:-InputLeap Stable Local Signing}"
signing_keychain="${INPUTLEAP_CODESIGN_KEYCHAIN:-$HOME/Library/Keychains/InputLeapSigning.keychain-db}"
signing_password="${INPUTLEAP_CODESIGN_KEYCHAIN_PASSWORD:-}"
test -f "$signing_keychain"
security unlock-keychain -p "$signing_password" "$signing_keychain"
signing_hash="$(security find-certificate -c "$signing_identity" -Z "$signing_keychain" | awk '/SHA-1 hash:/{print $3; exit}')"
test -n "$signing_hash"
bundle_id="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$app/Contents/Info.plist")"
codesign --remove-signature "$app/Contents/MacOS/InputLeapApp"
codesign --force --keychain "$signing_keychain" --sign "$signing_hash" --identifier "$bundle_id" --timestamp=none "$app"
codesign --verify --deep --strict --verbose=2 "$app"

# Stop every running copy before replacing the installed bundle.
if pgrep -x InputLeapApp >/dev/null 2>&1; then
    osascript -e 'tell application id "org.input-leap.InputLeapUltimate" to quit' >/dev/null 2>&1 || true
    for _ in {1..25}; do
        pgrep -x InputLeapApp >/dev/null 2>&1 || break
        sleep 0.2
    done
    if pgrep -x InputLeapApp >/dev/null 2>&1; then
        pkill -TERM -x InputLeapApp || true
        sleep 0.5
    fi
    if pgrep -x InputLeapApp >/dev/null 2>&1; then
        pkill -KILL -x InputLeapApp || true
    fi
fi

# Remove and unregister in-repo builds so Launchpad/Spotlight only sees /Applications.
if [ -d .build ]; then
    if [ -x "$lsregister" ]; then
        while IFS= read -r -d '' stale; do
            "$lsregister" -u "$stale" >/dev/null 2>&1 || true
        done < <(find .build -type d -name 'InputLeap.app' -prune -print0)
    fi
    rm -rf .build
fi

test -w /Applications || { echo "No write access to /Applications." >&2; exit 1; }
staged_app="/Applications/.InputLeap.app.$$"
rm -rf "$staged_app"
ditto "$app" "$staged_app"
rm -rf "$install_path"
mv "$staged_app" "$install_path"
staged_app=""
codesign --verify --deep --strict "$install_path"
"$lsregister" -f "$install_path" >/dev/null 2>&1 || true

# Drop stale registrations of copies outside /Applications.
if command -v mdfind >/dev/null 2>&1 && [ -x "$lsregister" ]; then
    mdfind "kMDItemCFBundleIdentifier == 'org.input-leap.InputLeapUltimate'" 2>/dev/null | while IFS= read -r copy; do
        [ "$copy" = "$install_path" ] && continue
        [ -d "$copy" ] || continue
        "$lsregister" -u "$copy" >/dev/null 2>&1 || true
    done
fi

printf '%s\n' "$install_path"
