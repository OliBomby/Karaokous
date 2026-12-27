#!/usr/bin/env bash
# The host supplies FFmpeg and the graphics libraries for both packages.
set -euo pipefail
cd "$(dirname "$0")/.."
rid=${1:-linux-x64}
out=${2:-"$PWD/artifacts"}
mkdir -p "$out"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

publish() {
    local runtime=$1
    local name=$2
    local folder="$work/$name"
    dotnet publish src -c Release -r "$rid" --self-contained "$runtime" \
      -p:NuGetLockFilePath="$work/publish.lock.json" -o "$folder/Karaoke"
    cp -r Authors.txt LICENSE.md NOTICE.md README.md COMPARISON.md docs license "$folder/Karaoke/"
    tar -C "$folder" -czf "$out/$name.tar.gz" Karaoke
}

publish true "Karaoke-$rid"
publish false "Karaoke-$rid-slim"
