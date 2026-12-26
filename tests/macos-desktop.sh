#!/bin/bash
set -euo pipefail
dest="${RUNNER_TEMP:?}/pact-macos/Applications"
bash tests/macos-dmg.sh dist/PactLock-macOS.dmg "$dest"
# Production binaries always connect to the public service. Only separately
# compiled test targets use the disposable loopback API and test storage.
bash tests/native-mac.sh --network
bash tests/macos-views.sh
