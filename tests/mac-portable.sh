#!/usr/bin/env bash
# Exercise the portable Swift protocol, storage, executable identity and
# permission logic without a Mac. AppKit and Security still need macOS.
set -euo pipefail
cd "$(dirname "$0")/.."
[[ $(uname -s) == Linux ]] || { echo "On macOS use bash tests/native-mac.sh"; exit 2; }
if [[ $# -gt 1 || ( $# == 1 && $1 != --network ) ]];then
    echo "Usage: bash tests/mac-portable.sh [--network]"; exit 2
fi
workspace=$(mktemp -d)
trap 'rm -rf "$workspace"' EXIT
mkdir -p "$workspace/Sources/Check"
cp macos/native/*.swift tests/NativeMac*.swift "$workspace/Sources/Check/"
cat > "$workspace/Package.swift" <<'SWIFT'
// swift-tools-version: 5.9
import Foundation
import PackageDescription

let env = ProcessInfo.processInfo.environment
let crypto: Package.Dependency
if let path = env["PACT_SWIFT_CRYPTO"] {
    crypto = .package(name:"swift-crypto",path:path)
} else {
    crypto = .package(url:"https://github.com/apple/swift-crypto.git",exact:"3.12.3")
}
var flags: [SwiftSetting] = [.define("PACT_TEST")]
if env["PACT_NETWORK_CHECK"] == "1" { flags.append(.define("PACT_NETWORK_TEST")) }
let package = Package(name:"Check",dependencies:[crypto],targets:[
    .executableTarget(name:"Check",dependencies:[.product(name:"Crypto",package:"swift-crypto")],
                      swiftSettings:flags)
])
SWIFT
export PACT_NETWORK_CHECK=0
if [[ $# == 1 ]];then
    [[ -n "${PACT_TEST_DSN:-}" ]] || { echo "Run this through server/tests/with_service.py"; exit 2; }
    export PACT_NETWORK_CHECK=1
fi
swiftc -frontend -parse -target arm64-apple-macosx13.0 macos/main.swift macos/ui/*.swift macos/native/*.swift
swift build --package-path "$workspace" -j 5
PACT_SWIFT_TEST="$workspace/.build/debug/Check" bash tests/native-mac.sh "$@"
