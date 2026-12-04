#!/usr/bin/env bash
# Runs the app on the booted emulator and collects logs. Exits non-zero when the app never reported DONE.
set -u -o pipefail

api="${1:?usage: run-app.sh <api-level>}"
package="com.example.softinputrepro"
out="artifacts/api-$api"
mkdir -p "$out"

apk=$(find bin/Release -name "*-Signed.apk" | head -1)
[ -n "$apk" ] || { echo "No signed APK found."; exit 1; }

adb logcat -G 16M
timeout 300 adb install -r "$apk" > "$out/install.txt" 2>&1 || { sleep 10; timeout 300 adb install -r "$apk" > "$out/install.txt" 2>&1; } || { cat "$out/install.txt"; exit 1; }

# The emulator may have a hardware keyboard, which hides the soft keyboard unless this is set.
adb shell settings put secure show_ime_with_hard_keyboard 1
echo "adb read-back: show_ime_with_hard_keyboard=$(adb shell settings get secure show_ime_with_hard_keyboard | tr -d '\r')" | tee "$out/ime-setting.txt"
adb shell getprop ro.build.version.sdk | tr -d '\r' > "$out/sdk.txt"
{
    echo "dotnet: $(dotnet --version)"
    echo "workloads:"
    dotnet workload list
    echo "maui-controls: $(python3 -I -c "import json; print(next((k.split('/')[1] for k in json.load(open('obj/project.assets.json'))['libraries'] if k.lower().startswith('microsoft.maui.controls/')), '?'))")"
    echo "fingerprint: $(adb shell getprop ro.build.fingerprint | tr -d '\r')"
} > "$out/versions.txt" 2>&1
adb shell input keyevent KEYCODE_WAKEUP
adb shell wm dismiss-keyguard

adb logcat -c
timeout 60 adb shell monkey -p "$package" -c android.intent.category.LAUNCHER 1 > "$out/am-start.txt" 2>&1

waited=0
done_seen=0
while [ "$waited" -lt 180 ]; do
    if adb logcat -d -s SoftInputRepro:I | grep -q ' DONE'; then done_seen=1; break; fi
    sleep 3
    waited=$((waited + 3))
done
echo "done_seen=$done_seen after ${waited}s"

adb logcat -d > "$out/logcat.txt"
adb logcat -d -s SoftInputRepro:I > "$out/repro.txt"
adb logcat -d -b crash > "$out/crash.txt"
adb logcat -d -s ImeTracker:I InputMethodManager:W InsetsController:D > "$out/ime-trace.txt"
adb shell dumpsys input_method > "$out/ime-dumpsys.txt" 2>&1
{
    if grep -q libcoreclr "$out/logcat.txt"; then echo "runtime: CoreCLR (libcoreclr in logcat)"; fi
    if grep -q libmonosgen "$out/logcat.txt"; then echo "runtime: Mono (libmonosgen in logcat)"; fi
    echo "runtime-host: $(grep -o 'libmonodroid.so\|libcoreclr.so\|libmonosgen-2.0.so' "$out/logcat.txt" | sort -u | tr '\n' ' ')"
} >> "$out/versions.txt"
adb shell am force-stop "$package"
[ "$done_seen" -eq 1 ]
