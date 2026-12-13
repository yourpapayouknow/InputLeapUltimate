#!/bin/zsh
# 打包已安装的 InputLeap.app 为可分发的 DMG。
set -eu

cd "$(dirname "$0")/.."
version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' /Applications/InputLeap.app/Contents/Info.plist)"
out_dir="${1:-dist}"
dmg="$out_dir/InputLeap-$version-macos.dmg"
stage="$(mktemp -d "${TMPDIR:-/tmp}/inputleap-dmg.XXXXXX")"

cleanup() { rm -rf "$stage"; }
trap cleanup EXIT

mkdir -p "$out_dir"
rm -f "$dmg"

# 应用本体 + 拖拽到 Applications 的快捷方式
ditto /Applications/InputLeap.app "$stage/InputLeap.app"
ln -s /Applications "$stage/Applications"

hdiutil create \
    -volname "InputLeap $version" \
    -srcfolder "$stage" \
    -ov -format UDZO \
    "$dmg" >/dev/null

echo "built: $dmg"
shasum -a 256 "$dmg"
