#!/bin/bash
# Test the actual packaged binary from a logged-in macOS desktop.
set -eu
cd "$(dirname "$0")/../.."
plugins="$PWD/Assets/Plugins/NativeFileDialog/osx"
lib="$plugins/libRebellionDialogs.dylib"
lipo "$lib" -verify_arch arm64 x86_64
codesign --verify --strict --all-architectures "$lib"
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
# A foreground app gives AppKit a key window for the sheet, even from a shell.
app="$tmp/PickerTest.app"
mkdir -p "$app/Contents/MacOS" "$tmp/fixture"
xcrun clang -fobjc-arc -Wall -Werror -framework AppKit -framework UniformTypeIdentifiers \
    -L"$plugins" -lRebellionDialogs -Wl,-rpath,"$plugins" Tools/MacFileDialog/SmokeTest.m \
    -o "$app/Contents/MacOS/PickerTest"
cat > "$app/Contents/Info.plist" <<'PLIST'
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>PickerTest</string>
<key>CFBundleIdentifier</key><string>local.rebellion.dialogtest</string>
<key>CFBundlePackageType</key><string>APPL</string>
</dict></plist>
PLIST
codesign --force --sign - "$app"
# Only the acceptance test drives the sheet through macOS Accessibility.
if [[ ${1:-} != --accept ]]; then
    open -n -W --stdout "$tmp/result" --stderr "$tmp/log" "$app"
    cat "$tmp/log"
    grep -qx PASS "$tmp/result"
    exit
fi

# A solid blue 32 x 32 PNG, the only file in the starting folder.
base64 -D > "$tmp/fixture/icon.png" <<'PNG'
iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAIAAAD8GO2jAAAAKklEQVR4nGNQynxHU8QwasGoBaMWjFowasGoBaMWjFowasGoBaMWDBULADO75EzgCUFWAAAAAElFTkSuQmCC
PNG
open -n -W --stdout "$tmp/result" --stderr "$tmp/log" "$app" --args "$tmp/fixture" &
launcher=$!
for ((i=0; i<100; i++)); do
    [[ -s "$tmp/result" ]] && break
    sleep 0.1
done
driver=0
osascript - "$(head -1 "$tmp/result")" <<'APPLESCRIPT' || driver=$?
on run argv
    set testPid to item 1 of argv as integer
    tell application "System Events"
        set proc to first application process whose unix id is testPid
        if (bundle identifier of proc) is not "local.rebellion.dialogtest" then error "Wrong application"
        delay 1
        repeat 50 times
            if (frontmost of proc) and (exists sheet 1 of window 1 of proc) then exit repeat
            delay 0.1
        end repeat
        if not (frontmost of proc) or not (exists sheet 1 of window 1 of proc) then error "Test sheet lost focus"
        tell proc to keystroke "i"
        repeat 50 times
            if (enabled of button "Open" of sheet 1 of window 1 of proc) then exit repeat
            delay 0.1
        end repeat
        delay 1
        if not (frontmost of proc) then error "Test sheet lost focus"
        click button "Open" of sheet 1 of window 1 of proc
    end tell
end run
APPLESCRIPT
wait "$launcher"
cat "$tmp/log"
[[ $driver == 0 ]]
grep -qx PASS "$tmp/result"
