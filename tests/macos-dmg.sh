#!/bin/bash
# Install into an empty staging directory. Never write to the real /Applications.
set -euo pipefail
image="${1:?Pass the DMG to test}"
dest="${2:?Pass an unused staging directory}"
mkdir -p "$(dirname "$dest")"
mkdir "$dest"
volume="$(mktemp -d)"
trap 'hdiutil detach "$volume" || true; rmdir "$volume" 2>/dev/null || true' EXIT
hdiutil attach -readonly -nobrowse -mountpoint "$volume" "$image"
[[ "$(readlink "$volume/Applications")" = /Applications ]]
[[ -s "$volume/.DS_Store" && -s "$volume/.background.tiff" && -s "$volume/.VolumeIcon.icns" ]]
[[ -s "$volume/.dmgbuild-license.txt" ]]
app="$dest/PactLock.app"
ditto "$volume/PactLock.app" "$app"
hdiutil detach "$volume"
trap - EXIT
rmdir "$volume" 2>/dev/null || true

codesign --verify --deep --strict --all-architectures "$app"
binary="$app/Contents/MacOS/PactLock"
[[ -x "$binary" ]]
lipo -archs "$binary"
lipo "$binary" -verify_arch arm64 x86_64
[[ ! -e "$app/Contents/Resources/app.asar" && ! -e "$app/Contents/Resources/Connect.html" ]]
[[ ! -e "$app/Contents/Frameworks/Electron Framework.framework" ]]
[[ -s "$app/Contents/Resources/PactLock.icns" && -s "$app/Contents/Resources/使用说明.txt" ]]
deps="$(otool -L "$binary")"
grep -q 'SwiftUI.framework' <<< "$deps"
if grep -Eq 'Electron Framework|/WebKit.framework/' <<< "$deps"; then
    echo 'An unexpected web runtime was linked.' >&2
    exit 1
fi
echo 'PASS native universal SwiftUI bundle, no web runtime'
shasum -a 256 "$image"
