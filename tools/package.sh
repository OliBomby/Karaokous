#!/usr/bin/env bash
# Both distributions use the system's FFmpeg and graphics libraries.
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
    local app="$folder/Karaoke"
    local worker=()
    if [[ -n ${WORKER_PATH:-} ]]; then worker=("-p:WorkerPath=$WORKER_PATH"); fi
    dotnet publish src -c Release -r "$rid" --self-contained "$runtime" \
      -p:NuGetLockFilePath="$work/publish.lock.json" \
      "${worker[@]}" -o "$app"
    cp -r Authors.txt LICENSE.md NOTICE.md README.md COMPARISON.md docs license "$app/"
    case "$rid" in
      win-*)
        cp tools/Karaoke.cmd "$app/"
        python3 -c 'import shutil,sys; shutil.make_archive(sys.argv[1], "zip", sys.argv[2], "Karaoke")' "$out/$name" "$folder"
        ;;
      *)
        if [[ $rid == osx-* ]]; then cp tools/Karaoke.command "$app/"; fi
        tar -C "$folder" -czf "$out/$name.tar.gz" Karaoke
        ;;
    esac
}

if [[ ${3:-both} != slim ]]; then publish true "Karaoke-$rid"; fi
publish false "Karaoke-$rid-slim"
