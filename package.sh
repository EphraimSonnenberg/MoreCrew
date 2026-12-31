#!/usr/bin/env bash
# Builds the two release zips into dist/.
# Usage: ./package.sh <game folder> <BepInEx IL2CPP win-x64 zip>
set -euo pipefail
cd "$(dirname "$0")"
game=$1 bepinex=$(realpath "$2")

dotnet build -c Release --nologo -v q -p:GameDir="$game"
rm -rf dist && mkdir -p dist/mod/BepInEx/plugins/MoreCrew dist/full
cp bin/Release/net6.0/MoreCrew.dll README.md LICENSE dist/mod/BepInEx/plugins/MoreCrew/
unzip -q "$bepinex" -d dist/full && rm -f dist/full/changelog.txt
cp -r dist/mod/BepInEx dist/full/
cp -r THIRD-PARTY.txt licenses dist/full/BepInEx/
archive() { python3 -c 'import shutil, sys; shutil.make_archive(sys.argv[1], "zip", sys.argv[2])' "$1" "$2"; }
archive dist/MoreCrew dist/mod
archive dist/MoreCrew-with-BepInEx dist/full
rm -rf dist/mod dist/full
ls -l dist
