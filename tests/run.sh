#!/bin/bash
# Exercise the real pop and tie paths in a disposable, silent player.
set -eu
archive=
case "${1:-}" in
    ""|--with-mods|--installed|--layouts) ;;
    *-Linux-x64.zip) archive=$(realpath -- "$1") ;;
    *) echo "Use $0 [--with-mods|--installed|--layouts|path/to/PrintedShards-VERSION-Linux-x64.zip]" >&2; exit 2 ;;
esac
cd "$(dirname "$0")/../.."
root=$PWD
if [[ -n ${SHARD_IMAGES:-} ]]; then
    export SHARD_IMAGES=$(realpath -m -- "$SHARD_IMAGES")
fi
tmp=$(mktemp -d "${TMPDIR:-/tmp/opencode}/Printed Shards.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
if [[ ${1:-} == --layouts ]]; then
    ln -s "$root"/BalloonPumpSimulator_Data/Managed/UnityEngine.{CoreModule,SharedInternalsModule}.dll "$tmp/"
    mcs -langversion:7.2 -r:/usr/lib/mono/4.5/Facades/netstandard.dll -r:"$tmp/UnityEngine.CoreModule.dll" \
        -out:"$tmp/layouts.exe" PrintedShards/Tears.cs PrintedShards/tests/CheckLayouts.cs
    mono "$tmp/layouts.exe"
    exit 0
fi
cp -a --reflink=auto BalloonPumpSimulator.x86_64 UnityPlayer.so libdecor*.so* \
    BalloonPumpSimulator_Data "$tmp/"
cp CustomCharacters/Pip/artwork.png "$tmp/Pip.png"
if [[ -n $archive ]]; then
    # Use the launcher, config, loader and plugin exactly as shipped.
    unzip -q "$archive" -d "$tmp"
    play="Play Printed Shards.sh"
    loader="$tmp/PrintedShards-Linux/BepInEx"
    [[ -x "$tmp/$play" && ! -e "$tmp/BepInEx" && ! -e "$tmp/libdoorstop.so" ]]
    [[ $(ls -A "$loader/plugins") == PrintedShards.dll ]]
else
    play="Play Modded.sh"
    loader="$tmp/BepInEx"
    mkdir -p "$loader/plugins" "$loader/config"
    cp -a libdoorstop.so "$play" "$tmp/"
    cp -a BepInEx/core "$loader/"
    cp BepInEx/config/BepInEx.cfg "$loader/config/"
    if [[ ${1:-} == --installed || ${1:-} == --with-mods ]]; then
        cp BepInEx/plugins/*.dll "$loader/plugins/"
        cp -a --reflink=auto CustomCharacters "$tmp/"
    fi
    if [[ ${1:-} != --installed ]]; then
        PrintedShards/build.sh "$loader/plugins"
    fi
fi
refs=("-r:$loader/core/BepInEx.dll" "-r:$loader/core/0Harmony.dll")
for dll in mscorlib System System.Core netstandard Assembly-CSharp UnityEngine \
           UnityEngine.CoreModule UnityEngine.PhysicsModule UnityEngine.ImageConversionModule; do
    refs+=("-r:BalloonPumpSimulator_Data/Managed/$dll.dll")
done
mcs -noconfig -nostdlib -langversion:7.2 -target:library "${refs[@]}" \
    -out:"$loader/plugins/CheckShards.dll" PrintedShards/tests/CheckShards.cs
cd "$tmp"
log="$loader/LogOutput.log"
if ! timeout 100 bash "$root/CharacterTools/tests/quiet-game.sh" "./$play" -batchmode \
    -noaudio -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$tmp/player.log" \
    >console.log 2>&1 || ! grep -q '^PASS' result.txt ||
    ! grep -qF 'Loading [Printed Shards ' "$log" ||
    grep -qE '^(\[Error|\[Warning:Printed Shards|.*Exception:)' "$log" ||
    grep -qE 'Caught fatal signal|Invalid AABB' player.log; then
    tail -n 75 player.log | cut -c1-220
    tail -n 40 console.log "$log" result.txt
    exit 1
fi
grep -E 'Shards|Carousel:' "$log"
cat result.txt
