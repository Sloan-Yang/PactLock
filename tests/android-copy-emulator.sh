#!/usr/bin/env bash
# Dedicated PactTest AVD only. No public server or production signing key.
set -euo pipefail
cd "$(dirname "$0")/.."
W="$PWD"
device=(adb -s "$PACT_ANDROID_SERIAL")
[[ "$PACT_ANDROID_SERIAL" =~ ^emulator-[0-9]+$ &&
    "$("${device[@]}" shell getprop ro.kernel.qemu | tr -d '\r')" = 1 &&
    "$("${device[@]}" emu avd name | head -n 1 | tr -d '\r')" = PactTest ]] ||
  { echo 'Expected the disposable PactTest emulator'; exit 1; }
packages=(org.pactlock.copytest org.pactfixture.target org.pactfixture.other)
for pkg in "${packages[@]}";do
    list="$("${device[@]}" shell pm list packages "$pkg")"
    [[ -z "$list" ]] || { echo "Fixture package already installed. Start with a clean AVD."; exit 1; }
done
T="$(mktemp -d)"
export T
cleanup() {
    for pkg in "${packages[@]}";do "${device[@]}" uninstall "$pkg" >/dev/null 2>&1 || true;done
    rm -rf -- "$T"
}
trap cleanup EXIT
export keys="$T/keys"
mkdir -p "$keys"
tools="$ANDROID_HOME/build-tools/35.0.1"
api="$ANDROID_HOME/platforms/android-35/android.jar"
for k in demo mirror;do
 if [[ ! -e $keys/$k.p12 ]]; then
  keytool -genkeypair -noprompt -keystore "$keys/$k.p12" -storepass onlytest -alias local -dname CN=Disposable -keyalg RSA -validity 3 >/dev/null 2>&1
 fi
done
package_test_apk(){
 "$tools/aapt2" link -I "$api" --min-sdk-version 28 --target-sdk-version 35 --version-code "$3" --version-name 1 --manifest AndroidManifest.xml -o app.apk -A assets reasons.zip
 java -m jdk.compiler/com.sun.tools.javac.Main -source 8 -target 8 -encoding UTF-8 -bootclasspath "$tools/core-lambda-stubs.jar:$api" -d classes ./*.java
 "$tools/d8" --lib "$api" --min-api 28 --release --output dex $(find classes -name '*.class')
 zip -q -j app.apk dex/classes.dex
 "$tools/zipalign" -f -p 4 app.apk aligned.apk
 "$tools/apksigner" sign --ks "$keys/$2.p12" --ks-pass pass:onlytest --v4-signing-enabled false --out "$T/$1.apk" aligned.apk
}
directory="$(mktemp -d "$T/phone-source.XXXXXXXX")"
mkdir -p "$directory"/{assets,dex,classes}
cd "$directory"
src="$W/android/app/src"
cp -r "$src/main/res" .
"$tools/aapt2" compile --dir res -o reasons.zip
sed 's/<manifest /<manifest package="org.pactlock.copytest" /;s/<application /<application android:debuggable="true" /;s/android:name="\.LocalGuard/android:name="org.pactlock.LocalGuard/g;s/android:name="\.MainActivity"/android:name="org.pactlock.MainActivity"/;s|</application>|<activity android:name="org.pactlock.CopyProbe" android:exported="true"/></application>|' "$src/main/AndroidManifest.xml" >AndroidManifest.xml
cp "$src/main/java/org/pactlock/"*.java .
cp "$W/tests/android/CopyProbe.java" .
package_test_apk probe demo 21
for name in target other;do
 mkdir -p "$directory/$name"/{classes,assets,dex,res/values}
 cd "$directory/$name"
 echo '<resources><string name="target">Focus Sample</string></resources>' > res/values/strings.xml
 "$tools/aapt2" compile --dir res -o reasons.zip
 cat >AndroidManifest.xml <<EOF
<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="org.pactfixture.$name"><application android:label="@string/target" android:theme="@android:style/Theme.Material.Light.NoActionBar"><activity android:name=".Demo" android:exported="true"><intent-filter><action android:name="android.intent.action.MAIN"/><category android:name="android.intent.category.LAUNCHER"/></intent-filter></activity></application></manifest>
EOF
 cat >Demo.java <<EOF
package org.pactfixture.$name;
public class Demo extends android.app.Activity{
 protected void onCreate(android.os.Bundle b){super.onCreate(b);android.widget.TextView v=new android.widget.TextView(this);v.setText("Harmless $name"); v.setTextSize(24);v.setGravity(17);setContentView(v);}
}
EOF
 package_test_apk "$name" demo 1
 if [[ $name = target ]];then
   "$tools/apksigner" sign --ks "$keys/mirror.p12" --ks-pass pass:onlytest --v4-signing-enabled false --out "$T/mirror.apk" aligned.apk
   sed -i 's/Harmless target/Updated harmless target/' Demo.java
   package_test_apk upgrade demo 2
 fi
done
cd "$W"
for file in target other probe; do
    "${device[@]}" install "$T/$file.apk"
done
"${device[@]}" shell appops set org.pactlock.copytest GET_USAGE_STATS allow
"${device[@]}" shell appops set org.pactlock.copytest SYSTEM_ALERT_WINDOW allow
"${device[@]}" shell pm grant org.pactlock.copytest android.permission.POST_NOTIFICATIONS
python3 tests/android/check-copies.py
