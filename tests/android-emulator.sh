#!/usr/bin/env bash
# CI only. Local developers can run tests/android.cjs against a fresh AVD.
set -euo pipefail
[[ ${GITHUB_ACTIONS:-} = true && ${RUNNER_ENVIRONMENT:-} = github-hosted ]] ||
  { echo "Use a disposable GitHub-hosted runner for this setup."; exit 2; }
export PATH="$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$ANDROID_HOME/emulator:$PATH"
export ANDROID_AVD_HOME
ANDROID_AVD_HOME=$(mktemp -d "$RUNNER_TEMP/pact-avd.XXXXXXXX")
image="system-images;android-35;default;x86_64"
sdkmanager "emulator" "platform-tools" "$image" >"$RUNNER_TEMP/android-sdk.log"
echo no | avdmanager create avd --name PactTest --package "$image"
cat >> "$ANDROID_AVD_HOME/PactTest.avd/config.ini" <<'EOF'
hw.lcd.width=540
hw.lcd.height=1080
hw.lcd.density=240
hw.keyboard=yes
hw.mainKeys=no
disk.dataPartition.size=2G
EOF
adb start-server
export PACT_ANDROID_SERIAL=emulator-5582
[[ -e /dev/kvm ]]
launch=()
if [[ ! -w /dev/kvm ]]; then
  # Grant only the emulator process access to the runner's accelerator.
  # Never change global device permissions or user group membership.
  launch=(sudo -n /usr/bin/setpriv --reuid="$(id -u)" --regid="$(id -g)"
    --groups="$(stat -c %g /dev/kvm)" --no-new-privs --reset-env /usr/bin/env
    "ANDROID_HOME=$ANDROID_HOME" "ANDROID_AVD_HOME=$ANDROID_AVD_HOME" "HOME=$HOME")
fi
log="$RUNNER_TEMP/emulator.log"
"${launch[@]}" "$ANDROID_HOME/emulator/emulator" -avd PactTest -port 5582 -accel on -no-window \
  -no-boot-anim -no-snapshot -no-audio -gpu swiftshader -no-metrics -cores 2 -memory 2048 \
  -no-skin -camera-back emulated -camera-front none >"$log" 2>&1 &
pid=$!
device=(adb -s "$PACT_ANDROID_SERIAL")
cleanup() {
  "${device[@]}" emu kill >/dev/null 2>&1 || true
  kill "$pid" 2>/dev/null || true
  rm -rf -- "$ANDROID_AVD_HOME"
}
trap cleanup EXIT
for _ in {1..100}; do
  if ! kill -0 "$pid" 2>/dev/null; then tail -30 "$log"; exit 1; fi
  if [[ $("${device[@]}" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r' || true) = 1 ]]; then
    "${device[@]}" shell wm dismiss-keyguard
    "${device[@]}" install android/app/build/outputs/apk/debug/app-debug.apk
    "${device[@]}" shell pm grant org.pactlock android.permission.POST_NOTIFICATIONS
    python server/tests/with_service.py node tests/android.cjs
    exit 0
  fi
  sleep 3
done
tail -30 "$log"
exit 1
