#!/bin/bash
set -euo pipefail
source_dir="$(cd "$(dirname "$0")" && pwd)"
destination="${1:-$source_dir/dist}"
bundle="$destination/Teste PokéIdle WebKit.app"
mkdir -p "$bundle/Contents/MacOS"
cp "$source_dir/Info.plist" "$bundle/Contents/Info.plist"
xcrun swiftc -O -target arm64-apple-macos14.0 -framework AppKit -framework WebKit \
  "$source_dir/main.swift" -o "$bundle/Contents/MacOS/TesteLogin"
codesign --force --sign - "$bundle"
codesign --verify --strict "$bundle"
