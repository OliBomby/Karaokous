#!/bin/sh
# Finder starts commands with a reduced PATH.
cd "$(dirname "$0")" || exit 1
export PATH="/opt/homebrew/bin:/usr/local/bin:$PATH"
exec ./Karaoke "$@"
