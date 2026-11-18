#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
destination="${1:-$root/dist}"
source_dir="$root/nativo"
version="$(plutil -extract CFBundleShortVersionString raw -o - "$source_dir/Info.plist")"
staging="$(mktemp -d)"
trap 'rm -rf "$staging"' EXIT
bundle="$staging/IdlePanel.app"
archive="IdlePanel-v$version-macOS-Apple-Silicon.zip"
cache="${SWIFT_MODULECACHE_PATH:-$staging/cache}"
mkdir -p "$bundle/Contents/MacOS" "$bundle/Contents/Resources" "$destination" "$cache"
cp "$source_dir/Info.plist" "$bundle/Contents/"
cp "$root/marca/simbolo.png" "$root/marca/faixa-clara.png" "$root/marca/faixa-escura.png" "$source_dir/EstadoDoJogo.js" "$bundle/Contents/Resources/"
xcrun swiftc -O -module-cache-path "$cache" -target arm64-apple-macos14.0 \
  "$source_dir"/*.swift \
  -o "$bundle/Contents/MacOS/IdlePanel"
xcrun swift -module-cache-path "$cache" "$root/scripts/icone.swift" "$bundle/Contents/Resources/Painel.icns"
codesign --force --sign - "$bundle"
codesign --verify --strict "$bundle"
ditto -c -k --keepParent "$bundle" "$staging/$archive"
mv -f "$staging/$archive" "$destination/"
echo "$destination/$archive"
