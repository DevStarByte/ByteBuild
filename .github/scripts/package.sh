#!/usr/bin/env bash
# Exports ByteBuild with Godot for one runtime and builds its installer and update packages with Velopack.
#   usage: GODOT=<godot mono editor binary> package.sh <rid> <version> <out-dir>
#   rids:  win-x64 | linux-x64 | osx-x64 | osx-arm64
#   The Godot .NET export templates for the editor's version must be installed.
#
# Output per platform (in <out-dir>), named after the runtime so all platforms share one release:
#   Windows  ByteBuild-win-x64-Setup.exe            installer (per-user, Start menu + desktop shortcut)
#            ByteBuild-win-x64-Portable.zip         no-install copy
#   macOS    ByteBuild-osx-*-Setup.pkg              installer
#            ByteBuild-osx-*-Portable.zip           ByteBuild.app in a zip
#            ByteBuild-osx-*.dmg                    ByteBuild.app to drag onto Applications
#   Linux    ByteBuild-linux-x64.AppImage           single-file app (needs squashfs-tools to build)
#            ByteBuild-<version>-linux-x64.tar.gz   plain build for the [devstarbyte] pacman repo
#   all      ByteBuild-<version>-<rid>-full.nupkg, releases.<rid>.json, assets.<rid>.json
#
# Windows and Linux packages can be built on Linux; macOS packages must be built on macOS.
set -euo pipefail

rid="$1"
version="$2"
out="$(mkdir -p "$3" && cd "$3" && pwd)"
root="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
: "${GODOT:?set GODOT to the Godot .NET editor binary}"

case "$rid" in
  linux-x64) preset="Linux";       target="ByteBuild" ;;
  win-x64)   preset="Windows";     target="ByteBuild.exe" ;;
  osx-arm64) preset="macOS arm64"; target="ByteBuild.app" ;;
  osx-x64)   preset="macOS x64";   target="ByteBuild.app" ;;
  *) echo "unknown runtime: $rid" >&2; exit 1 ;;
esac

# Godot builds the C# code itself (self-contained: players don't need .NET installed).
mkdir -p "$work/app"
perl -i.bak -pe "s/^(config\/name=.*)\$/\$1\nconfig\/version=\"$version\"/" "$root/project.godot"
trap 'mv "$root/project.godot.bak" "$root/project.godot"; rm -rf "$work"' EXIT
"$GODOT" --headless --path "$root" --import
"$GODOT" --headless --path "$root" --export-release "$preset" "$work/app/$target"
# Godot reports a failed C# build as an error but still exits 0: check that the game's code made it in.
find "$work/app" -name ByteBuild.dll | grep -q . || { echo "Godot export produced no ByteBuild.dll" >&2; exit 1; }
if [[ "$rid" != osx-* ]]; then
  cp "$root/README.md" "$root/LICENSE.md" "$root/THIRD_PARTY_NOTICES.md" "$work/app/"
fi

# Linux also gets a plain tarball (the game plus its desktop entry and icons) for the pacman repo.
if [[ "$rid" == linux-* ]]; then
  name="ByteBuild-$version-$rid"
  mkdir -p "$work/tar/$name"
  cp -R "$work/app/." "$work/tar/$name/"
  mkdir -p "$work/tar/$name/linux"
  cp -R "$root/packaging/linux/." "$work/tar/$name/linux/"
  tar -C "$work/tar" -czf "$out/$name.tar.gz" "$name"
fi

common=(
  --packId ByteBuild
  --packVersion "$version"
  --packTitle ByteBuild
  --packAuthors DevStarByte
  --outputDir "$out"
  --runtime "$rid"
  --channel "$rid"
  --delta None
)

case "$rid" in
  win-*)
    vpk "[win]" pack "${common[@]}" --packDir "$work/app" \
      --mainExe ByteBuild.exe --icon "$root/assets/icons/bytebuild.ico"
    ;;
  linux-*)
    vpk pack "${common[@]}" --packDir "$work/app" \
      --mainExe ByteBuild --icon "$root/assets/icons/bytebuild.png" --categories Game
    ;;
  osx-*)
    # Godot exports a finished .app bundle; Velopack packs it as it is.
    vpk pack "${common[@]}" --packDir "$work/app/ByteBuild.app" \
      --mainExe ByteBuild --icon "$root/assets/icons/bytebuild.icns" --bundleId com.devstarbyte.bytebuild
    ditto -x -k "$out/ByteBuild-$rid-Portable.zip" "$work/dmg"
    python3 -m venv "$work/venv"
    "$work/venv/bin/pip" install --quiet "dmgbuild>=1.6,<2"
    "$work/venv/bin/dmgbuild" -s "$root/packaging/macos/dmg-settings.py" \
      -D app="$work/dmg/ByteBuild.app" -D icon="$root/assets/icons/bytebuild.icns" \
      ByteBuild "$out/ByteBuild-$rid.dmg"
    ;;
esac

echo "packed $rid $version"
