[Home](../README.en.md) · [简体中文](development.md) · **English**

# Build and test PactLock

Run these commands from the repository root. To use PactLock, [download the release](https://sloan-yang.com/application/PactLock-EN#download). The packaged clients do not need a separate Node.js installation.

## Android UI and client protocol

Use Node.js 20 or later. CI uses Node.js 22.

```sh
npm ci --ignore-scripts
npm test
```

`node build.js` packages `android/ui/` into the APK asset `android/app/src/main/assets/keeper.html`. The UI starts only in the app’s WebView, under the original local origin. Device keys and pairings survive an in-place upgrade. The build checks the QR bundle hash and includes qrcode-generator 2.0.4 and jsQR 1.4.0. [Third-party licenses](https://github.com/Sloan-Yang/PactLock/blob/main/android/ui/vendor/LICENSES.txt)

`tests/local-client.cjs` builds a separate Playwright fixture under `build/test-clients/`. Never distribute it. `tests/android-asset.cjs` checks the actual APK input, host requirements, offline use and upgrade continuity. Windows and SwiftUI releases do not include HTML.

## Windows desktop

Use an x64 PC with .NET Framework 4.8 and a 64-bit Windows PowerShell 5.1 STA session where local development scripts are permitted.

```powershell
./windows/build.ps1
./tests/Desktop.ps1
./tests/Windows.ps1 -OfflineOnly
```

The build writes `dist/PactLock.exe` and both guides. `BuildQr.ps1` pins ZXing.Net 0.16.11 and checks the SHA-256 of the NuGet package and assembly. The EXE embeds that assembly and its license alongside WPF resources, the policy signer and a verification sample. The build does not enroll certificates or deploy policies.

`DeviceInbox` handles HTTPS and WebSocket delivery. `NativeMail` reuses the original DPAPI profile for device bindings, inbound requests, replies and sealed outgoing messages. `DeviceVault` keeps target paths separate from the custodian vault. The old browser bridge lives in `tests/PairBridge.cs` for interoperability tests only.

`SignedProtection.Lock` records `.wdac-live` after policy readback, the block probe and checks on six originals succeed. `StartupCheck` registers a temporary per-user logon entry for that delegation. On the next full kernel boot it checks the activation event, probe and originals and writes `.wdac-boot`. It removes the matching entry after success, failure, release or a delegation change. Opening the app also catches up on missed checks. Observation cannot deploy policies or edit ACLs. Privileged recovery checks are unchanged.

The Windows client selects protection before inviting a keeper. In the standard League flow, `windows/GameSetup.cs` chooses an independent Pact1 label and installation ID. `tests/GameSetup.ps1` exercises the picker, the six file permissions and online and offline approvals. `tests/PolicyTransport.cs` covers the handoff between separate device stores. Existing signed records never switch modes on an error.

`windows/LeagueSigner.cs` builds both fixed policies from the embedded `windows/Policies` resources. It checks each template and uses Windows CNG and .NET SignedCms to sign and verify the recovery policy before signing the lock policy. The signing PC needs neither ConfigCI nor SignTool. After building, run `./tests/BundledSigner.ps1` in a fresh PowerShell session to test the packaged EXE with a disposable key.

The [Windows custody workflow](https://github.com/Sloan-Yang/PactLock/actions/workflows/windows-custody.yml) uses disposable GitHub-hosted Windows runners. It exercises the certificate dialog, cancellation, creation and retry. With the same test certificate and policy ID, it compares the XML, compiled policies and signed bytes against ConfigCI and SignTool via the test-only `tests/ReferenceSigner.ps1`, then removes the temporary keys. Deployment, reboot and recovery use simulated system state. Review the [policy testing requirements](windows-wdac.en.md) before considering an isolated test PC.

`windows/PolicyFiles.cs` checks the exact policy ID under Windows and the system EFI partition using read-only handles. If both copies exist, they must match. `tests/PersistenceTest.cs` covers either location, both copies, mismatches and absence. `tests/PolicyTransport.cs` uses separate device identities and DPAPI stores to simulate interrupted deployment with an Android approval, an older file approval, a direct transfer or an offline file pair.

Windows rebuilds pending approvals from active records and verified local signatures. Receiving a grant, restarting, switching tabs or refreshing cannot restore access. Only the local confirmation button on the matching app starts restoration. `tests/Release.ps1` exercises the packaged WPF window and launches two disposable test programs in an isolated directory.

Android holders can send an encrypted `unlock-watch` after the original approval. Windows verifies the pinned device, binding and delegation, then returns `unlock-ready` once the authorization is saved and verified. Both messages reference the original approval envelope. Neither can authorize a release. Older clients still process the original `grant` or `response`. The holder displays completion only after the matching `released` message.

A `wdac-recovery-request` carries the existing `Pact1-release`, the signed pair’s SHA-256 digest and a serial inside the encrypted v2 envelope. The holder verifies the peer, link, approval and original archive before returning encrypted fragments with the same approval. Only an explicit decision can issue a new approval. The owner verifies and stores the complete pair before the user confirms the Windows operation.

`windows/AuthorizedRelease.cs` separates access from policy retirement. The elevated process verifies the approval, signed recovery pair, installed bytes, current boot's event 3099 and built-in probe. It restores execution rights and writes `.wdac-access`. The desktop checks the event and all six originals under the current user account. Direct deployments then close the delegation and notify the holder. `RetireClosed` only accepts a closed delegation after a full boot later than both the recovery checkpoint and the installed policy file. It validates the signed policy, checks activation and verifies removal without editing any game permissions.

`tests/SignedFlow.cs` and `tests/PolicyTransport.cs` exercise same-boot access, upgrades, interrupted releases, delayed events, duplicate acknowledgements, and cleanup with a second lock in place. They use real temporary file permissions and signatures with simulated policy and boot state.

## macOS desktop

The native client uses Swift, SwiftUI and CryptoKit. With Xcode command line tools installed, run `bash macos/build.sh --app-only` followed by `open dist/PactLock.app`. To package the DMG, use a Python 3.12 virtual environment.

```sh
python3 -m pip install --only-binary=:all: --require-hashes -r macos/requirements.txt
bash macos/build.sh
```

The build checks both Apple silicon and Intel slices and verifies the ad hoc signature. The installer is `dist/PactLock-macOS.dmg`. Run `bash tests/native-mac.sh` to test local locks and offline recovery. With Node.js 22 installed this also checks legacy records. Run `bash tests/macos-views.sh` to test SwiftUI rendering and QR decoding.

## Android client

Install JDK 17, Android SDK 35 and Gradle 8.9.

```sh
node build.js
gradle -p android assembleDebug
```

The debug APK is under `android/app/build/outputs/apk/debug/`. For a release build on Linux, set `ANDROID_HOME`, install Build Tools 35.0.1 and run `bash android/package-release.sh`. Set `PACT_SIGNING_DIR` to a directory outside this repository with your own `PactLock.p12` (alias `pactlock-release`) and `store.pass`. Keep a secure backup and keep them out of Git.

## Integration tests

Run `tests/ProgramIdentity.ps1` on Windows, `python server/tests/with_service.py node tests/android-owner.cjs` for Android approval and `bash tests/mac-portable.sh` for portable Swift tests. See the [copy and reinstall test plan in Chinese](testing-copy-protection.md) for emulator and desktop instructions.

Follow the [service setup guide in Chinese](https://github.com/Sloan-Yang/PactLock/blob/main/server/README.md) to prepare Python, PostgreSQL and Playwright. The service wrapper runs the API with a temporary database. Keep personal profiles and production databases separate.

```sh
npx playwright install --only-shell chromium
node tests/offline.cjs
node tests/device.cjs
node tests/android-asset.cjs
python server/tests/with_service.py python -m pytest server/tests -q
python server/tests/with_service.py node tests/pairing.cjs
python server/tests/with_service.py node tests/direct.cjs
python server/tests/with_service.py node tests/fallback.cjs
```

| Platform | Additional checks |
| --- | --- |
| Windows | Install Chrome. Run `python server/tests/with_service.py powershell -NoProfile -File tests/Windows.ps1`. `NativeInterop.cs` checks two native processes, denial, receipts, offline resumption and unlinking. `native-client.cjs` checks both directions with the protocol used by the mobile and Mac clients. |
| macOS | Point `RUNNER_TEMP` at a new temporary directory. Run `python server/tests/with_service.py bash tests/macos-desktop.sh` to mount and install the DMG and test locking, custody, cancellation, restart and approval. |
| Android | Install the APK on a disposable Android 15 AOSP emulator with the UI in English, ideally at 540 × 1080 and 240 dpi. Run `PACT_ANDROID_SERIAL=emulator-5582 python server/tests/with_service.py node tests/android.cjs` with your emulator's serial. The test uses the system file picker, verifies authorization, and checks notifications when enabled. Discard the emulator afterwards. |

## Optional release and network checks

- **DMG download.** Run `node tests/mac-download.cjs v0.7.0 --download` to check both download links, the disk image format and the release SHA-256. Substitute the current release tag. Omit `--download` to check links only.
- **Local packet loss.** Run `python3 tests/tunnel-loss.py` as an unprivileged Linux user with user namespaces, `unshare`, `ip` and `tc netem` available. The isolated network test drops traffic on one, four and eight loopback connections to exercise reconnection and shutdown. It needs no tunnel credentials.
- **Public service.** Only run this with permission to send synthetic messages to production. With Node.js 22 and Playwright, run `node build.js` followed by `node tests/public-session.cjs --public 120`. The final argument is the delay before requesting approval, from 60 to 7200 seconds. Set `PACT_BROWSER` to override the browser path. Two temporary profiles exercise QR pairing, receipt verification, denial, approval and unpairing. The test reports connections and syncs. The service's retention rules apply to the test registrations.
