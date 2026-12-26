#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
work="$(mktemp -d)"
work="$(cd "$work" && pwd -P)"
trap 'rm -rf "$work"' EXIT
export PACT_FIXTURE="$work"
app="$work/Sample.app/Contents"
mkdir -p "$app/MacOS"
cat >"$app/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleExecutable</key><string>Sample</string>
<key>CFBundleIdentifier</key><string>org.example.pact-sample</string>
</dict></plist>
EOF
extra=(-DPACT_TEST)
if [[ "${1:-}" == --network ]]; then extra+=(-DPACT_NETWORK_TEST); fi
if [[ $(uname -s) == Darwin ]]; then
    printf 'int main(){return 0;}\n' | xcrun clang -x c - -o "$app/MacOS/Sample"
    chmod 755 "$app/MacOS/Sample"
    if [[ "${1:-}" == --peer ]]; then
        xcrun swiftc -parse-as-library -DPACT_TEST -swift-version 5 macos/native/*.swift tests/SwiftPeer.swift -o "$work/peer"
        "$work/peer"
        "$app/MacOS/Sample"
        exit 0
    fi
    if [[ -f tests/mac-legacy.cjs ]] && command -v node >/dev/null; then
        cp -R "$work/Sample.app" "$work/旧版播放器.app"
        HOME="$work" node tests/mac-legacy.cjs prepare
        export PACT_LEGACY_FIXTURE=1
    fi
    xcrun swiftc -parse-as-library -swift-version 5 "${extra[@]}" macos/native/*.swift tests/NativeMac*.swift -o "$work/check"
    "$work/check"
    if [[ "${PACT_LEGACY_FIXTURE:-}" == 1 ]]; then
        HOME="$work" node tests/mac-legacy.cjs verify
        "$work/旧版播放器.app/Contents/MacOS/Sample"
    fi
    "$app/MacOS/Sample"
else
    # A platform-neutral protocol/storage check for development on Linux.
    # No Linux binary is passed to the real application.
    printf '\317\372\355\376%064d' 0 >"$app/MacOS/Sample"
    chmod 755 "$app/MacOS/Sample"
    "${PACT_SWIFT_TEST:?Supply a compiled test target}"
fi
