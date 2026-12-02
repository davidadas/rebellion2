#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
output="${1:-$script_dir/../../Assets/Plugins/LinuxCutscenes/librebellion-cutscene.so}"
read -r -a gstreamer_flags <<< "$(pkg-config --cflags --libs gstreamer-app-1.0 gstreamer-video-1.0)"

cc -std=c11 -O2 -Wall -Wextra -Werror -fPIC -fvisibility=hidden -shared \
    -Wl,--no-undefined -o "$output" "$script_dir/decoder.c" "${gstreamer_flags[@]}"
