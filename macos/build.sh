#!/bin/bash
# Universal SwiftUI client. Only the DMG packaging step requires Python.
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -gt 1 || ( -n "${1:-}" && "${1:-}" != --app-only ) ]]; then
    echo 'Usage: bash macos/build.sh [--app-only]' >&2
    exit 2
fi
if [[ $(uname -s) != Darwin ]]; then
    echo 'Build PactLock on macOS with the Xcode command line tools.' >&2
    exit 1
fi
mkdir -p dist
work="$(mktemp -d "$PWD/dist/.native.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT
bundle="$work/PactLock.app"
app="$bundle/Contents"
mkdir -p "$app/MacOS" "$app/Resources"
cp macos/PactLock.icns macos/使用说明.txt "$app/Resources/"
cat > "$app/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>PactLock</string>
<key>CFBundleIdentifier</key><string>org.pactlock.client</string>
<key>CFBundleName</key><string>PactLock</string>
<key>CFBundleDisplayName</key><string>PactLock</string>
<key>CFBundleIconFile</key><string>PactLock.icns</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.7.0</string>
<key>CFBundleVersion</key><string>23</string>
<key>CFBundleDevelopmentRegion</key><string>zh_CN</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
<key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST
plutil -lint "$app/Info.plist"
for arch in arm64 x86_64; do
    echo "Compiling native $arch"
    xcrun swiftc -swift-version 5 -parse-as-library -Osize -whole-module-optimization \
        -target "$arch-apple-macos13.0" macos/main.swift macos/native/*.swift macos/ui/*.swift \
        -o "$work/$arch"
done
xcrun lipo -create "$work/arm64" "$work/x86_64" -output "$app/MacOS/PactLock"
xcrun lipo "$app/MacOS/PactLock" -verify_arch arm64 x86_64
codesign -s - --force --timestamp=none "$bundle"
codesign --verify --strict --all-architectures "$bundle"
if [[ "${1:-}" != --app-only ]]; then
    python3 macos/dmg.py "$bundle" dist/PactLock-macOS.dmg
fi
if [[ -e dist/PactLock.app ]]; then
    [[ ! -L dist/PactLock.app && -d dist/PactLock.app ]] || exit 1
    mv dist/PactLock.app "$work/previous.app"
fi
if ! mv "$bundle" dist/PactLock.app; then
    if [[ -d "$work/previous.app" ]]; then mv "$work/previous.app" dist/PactLock.app; fi
    exit 1
fi
echo "Built dist/PactLock.app"
