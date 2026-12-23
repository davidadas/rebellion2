#!/bin/bash
# Test the actual packaged binary from a logged-in macOS desktop.
set -eu
cd "$(dirname "$0")/../.."
plugins="$PWD/Assets/Plugins/NativeFileDialog/osx"
lib="$plugins/libRebellionDialogs.dylib"
lipo "$lib" -verify_arch arm64 x86_64
codesign --verify --strict --all-architectures "$lib"
tmp=$(mktemp -d)
trap 'rm -f "$tmp/smoke"; rmdir "$tmp"' EXIT
xcrun clang -fobjc-arc -Wall -Werror -framework AppKit -framework UniformTypeIdentifiers \
    -L"$plugins" -lRebellionDialogs -Wl,-rpath,"$plugins" Tools/MacFileDialog/SmokeTest.m \
    -o "$tmp/smoke"
"$tmp/smoke"
