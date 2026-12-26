#!/usr/bin/env bash
# Dependency-free Android companion. Signing material stays outside the tree.
set -euo pipefail
umask 077
cd "$(dirname "$0")/.."
root="$PWD"
src="$root/android/app/src/main"
sdk="${ANDROID_HOME:?Set ANDROID_HOME to an Android SDK with platform 35 and build tools 35.0.1}"
tools="$sdk/build-tools/35.0.1"
platform="$sdk/platforms/android-35/android.jar"
signing="${PACT_SIGNING_DIR:-$HOME/.local/share/pactlock/signing}"
if [[ ! -s "$signing/PactLock.p12" || ! -s "$signing/store.pass" ]]; then
  echo 'Supply the existing release keystore and password file in PACT_SIGNING_DIR.' >&2
  exit 1
fi
version=$(awk -F"'" '/versionName /{print $2}' android/app/build.gradle)
code=$(awk '/versionCode /{print $2}' android/app/build.gradle)
out="$root/dist/PactLock-Android.apk"
mkdir -p "$root/dist"
node build.js
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
cd "$work"
mkdir classes dex
sed 's/<manifest /<manifest package="org.pactlock" /' "$src/AndroidManifest.xml" > AndroidManifest.xml
"$tools/aapt2" compile --dir "$src/res" -o resources.zip
"$tools/aapt2" link -I "$platform" --min-sdk-version 28 --target-sdk-version 35 \
  --version-code "$code" --version-name "$version" --manifest AndroidManifest.xml -A "$src/assets" -o app.apk resources.zip
java -m jdk.compiler/com.sun.tools.javac.Main -source 8 -target 8 -encoding UTF-8 -bootclasspath "$tools/core-lambda-stubs.jar:$platform" \
  -d classes "$src/java/org/pactlock/"*.java
"$tools/d8" --lib "$platform" --min-api 28 --release --output dex classes/org/pactlock/*.class
zip -q -j app.apk dex/classes.dex
"$tools/zipalign" -p 4 app.apk aligned.apk
"$tools/apksigner" sign --ks "$signing/PactLock.p12" --ks-key-alias pactlock-release \
  --ks-pass "file:$signing/store.pass" --v4-signing-enabled false --out signed.apk aligned.apk
"$tools/apksigner" verify --verbose --print-certs signed.apk
"$tools/zipalign" -c -p 4 signed.apk
"$tools/aapt" dump badging signed.apk > manifest.txt
if grep -q '^application-debuggable' manifest.txt; then echo 'Refusing a debuggable APK' >&2; exit 1; fi
grep -E '^(package:|sdkVersion:|targetSdkVersion:|uses-permission:|application:)' manifest.txt
unzip -p signed.apk assets/keeper.html | cmp - "$src/assets/keeper.html"
[[ "$(unzip -Z1 signed.apk | grep -E '^assets/.*\.html$')" == "assets/keeper.html" ]] || {
  echo 'Unexpected HTML file packaged in the APK' >&2; exit 1;
}
cp signed.apk "$out"
