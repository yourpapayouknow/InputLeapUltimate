#!/bin/zsh
set -eu

cd "$(dirname "$0")"
configuration="${CONFIGURATION:-debug}"
swift build -c "$configuration"
bin_dir="$(swift build -c "$configuration" --show-bin-path)"
app="$bin_dir/InputLeap.app"
resource_bundle="$(find "$bin_dir" -maxdepth 1 -name '*_InputLeapApp.bundle' -print -quit)"

test -n "$resource_bundle"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
install -m 755 "$bin_dir/InputLeapApp" "$app/Contents/MacOS/InputLeapApp"
install -m 644 App/Info.plist "$app/Contents/Info.plist"
install -m 644 App/InputLeap.icns "$app/Contents/Resources/InputLeap.icns"
ditto "$resource_bundle" "$app/$(basename "$resource_bundle")"
ditto "$resource_bundle/en.lproj" "$app/Contents/Resources/en.lproj"
ditto "$resource_bundle/zh-hans.lproj" "$app/Contents/Resources/zh-hans.lproj"
plutil -lint "$app/Contents/Info.plist" >/dev/null

printf '%s\n' "$app"
