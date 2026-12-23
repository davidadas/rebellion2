#!/bin/bash
set -eu
cd "$(dirname "$0")/../.."
output=Assets/Plugins/NativeFileDialog/osx/libRebellionDialogs.dylib
xcrun clang -arch arm64 -arch x86_64 -mmacosx-version-min=12.0 -fobjc-arc -O2 \
    -Wall -Wextra -Werror -dynamiclib -framework AppKit -framework UniformTypeIdentifiers \
    -install_name "@rpath/${output##*/}" Tools/MacFileDialog/Dialog.m -o "$output"
codesign --force --sign - "$output"
