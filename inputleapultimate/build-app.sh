#!/bin/zsh
set -eu

cd "$(dirname "$0")"
configuration="${CONFIGURATION:-debug}"

# 构建可执行文件并定位 SwiftPM 资源包。
swift build -c "$configuration"
bin_dir="$(swift build -c "$configuration" --show-bin-path)"
app="$bin_dir/InputLeap.app"
resource_bundle="$(find "$bin_dir" -maxdepth 1 -name '*_InputLeapApp.bundle' -print -quit)"

test -n "$resource_bundle"
test "$app" = "$bin_dir/InputLeap.app"
rm -rf -- "$app"

# 按标准 macOS Bundle 布局组装应用与资源。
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

# 使用固定本地身份签名完整 Bundle，防止辅助功能授权随重建失效。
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

printf '%s\n' "$app"
