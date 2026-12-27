#!/usr/bin/env bash
# Make a silent, redistributable chart for comparing stage captures.
set -euo pipefail
dir=${1:?Pass a new directory for the fixture}
mkdir "$dir"
cd "$dir"
ffmpeg -v error -f lavfi -i anullsrc=r=48000:cl=stereo -t 18 silence.ogg
ffmpeg -v error -f lavfi -i color=c=0x516680:s=1366x768 -frames:v 1 back.png
cat >song.txt <<'CHART'
#TITLE:Acceptance Test
#ARTIST:Studio
#BPM:120
#AUDIO:silence.ogg
#BACKGROUND:back.png
: 8 4 2 Light
: 12 4 4  up
: 16 32 6  the
: 48 6 8  sky
- 54
: 56 6 2 Sing
: 62 3 2  with
: 65 6 8  me!
- 72
: 86 8 5 Night
: 94 4 5  falls
E
CHART
