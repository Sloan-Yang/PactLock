#!/bin/bash
# Local builds require Apple's command line tools, no Python packages.
set -euo pipefail
cd "$(dirname "$0")/.."
[[ $(uname -s) == Darwin ]] || { echo "请在 Mac 上运行。"; exit 1; }
if ! xcrun --find swiftc >/dev/null 2>&1; then
    echo "请先安装 Apple 命令行工具。安装完成后再次运行此文件。"
    xcode-select --install || true
    exit 1
fi
bash macos/build.sh --app-only
work="$(mktemp -d "$PWD/dist/.pact-image.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT
mkdir "$work/volume"
ditto dist/PactLock.app "$work/volume/PactLock.app"
ln -s /Applications "$work/volume/Applications"
codesign --verify --deep --strict --all-architectures "$work/volume/PactLock.app"
hdiutil create -volname PactLock -fs HFS+ -format UDZO -srcfolder "$work/volume" "$work/PactLock.dmg"
hdiutil verify "$work/PactLock.dmg"
target="dist/PactLock-macOS-local.dmg"
if [[ -e "$target" || -L "$target" ]]; then
    target="dist/PactLock-macOS-local-$(date +%Y%m%d-%H%M%S).dmg"
fi
mv -n "$work/PactLock.dmg" "$target"
[[ ! -e "$work/PactLock.dmg" ]] || exit 1
echo "本机构建已完成。映像采用临时签名，未经过 Apple 公证。"
open -R "$target"
