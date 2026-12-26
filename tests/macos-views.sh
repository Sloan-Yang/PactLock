#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
xcrun swiftc -parse-as-library -swift-version 5 -target "$(uname -m)-apple-macos13.0" \
  -DPACT_UI_PREVIEW -DPACT_TEST macos/native/*.swift macos/ui/*.swift tests/PreviewMac.swift -o "$work/preview"
(cd "$work" && ./preview)
# Only export synthetic UI examples. Never include the QR or invitation image.
if [[ -n "${PACT_PREVIEW_DIR:-}" ]]; then
    mkdir -p "$PACT_PREVIEW_DIR"
    for screen in main devices rehearsal inbox locked compact; do
        cp "$work/preview-$screen.png" "$PACT_PREVIEW_DIR/mac-$screen.png"
    done
fi
