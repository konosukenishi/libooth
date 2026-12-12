#!/bin/bash
set -euo pipefail

cd "$(dirname "$0")/macos"

build_options=(-c release --arch arm64 --arch x86_64)

xcrun swift build "${build_options[@]}"

build_directory="$(xcrun swift build "${build_options[@]}" --show-bin-path)"

mkdir -p ../../Plugins/macOS
cp "$build_directory/libLiboothNative.dylib" ../../Plugins/macOS/
