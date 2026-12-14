#!/usr/bin/env bash
# Installs the Godot .NET editor ($GODOT_VERSION) for this runner and, given a runtime, the one export
# template that runtime needs. Writes GODOT=<editor binary> to $GITHUB_ENV.
#   usage: install-godot.sh [win-x64 | linux-x64 | osx-x64 | osx-arm64]
set -euo pipefail

v="$GODOT_VERSION"
base="https://github.com/godotengine/godot/releases/download/$v-stable"
dir="$RUNNER_TEMP/godot"
mkdir -p "$dir"

if [[ "$RUNNER_OS" == "macOS" ]]; then
  curl -fsSL -o "$dir/editor.zip" "$base/Godot_v$v-stable_mono_macos.arm64.zip"
  ditto -x -k "$dir/editor.zip" "$dir"
  godot="$(find "$dir" -path '*.app/Contents/MacOS/Godot' | head -1)"
  templates="$HOME/Library/Application Support/Godot/export_templates/$v.stable.mono"
else
  curl -fsSL -o "$dir/editor.zip" "$base/Godot_v$v-stable_mono_linux_x86_64.zip"
  unzip -q "$dir/editor.zip" -d "$dir"
  godot="$(find "$dir" -name "Godot_v$v-stable_mono_linux.x86_64" | head -1)"
  templates="$HOME/.local/share/godot/export_templates/$v.stable.mono"
fi
[ -x "$godot" ] || { echo "no Godot editor found in the download" >&2; exit 1; }
echo "GODOT=$godot" >> "$GITHUB_ENV"

if [ -n "${1:-}" ]; then
  case "$1" in
    linux-x64) file=linux_release.x86_64 ;;
    win-x64)   file=windows_release_x86_64.exe ;;
    osx-*)     file=macos.zip ;;
    *) echo "unknown runtime: $1" >&2; exit 1 ;;
  esac
  # The templates archive holds every platform (over 1 GB); only this runtime's template is unpacked.
  curl -fsSL -o "$dir/templates.tpz" "$base/Godot_v$v-stable_mono_export_templates.tpz"
  mkdir -p "$templates"
  unzip -o -j -q "$dir/templates.tpz" "templates/$file" "templates/version.txt" -d "$templates"
  rm "$dir/templates.tpz"
fi
