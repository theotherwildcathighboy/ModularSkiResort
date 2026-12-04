#!/bin/sh
# Git Bash wrapper for tools/run-belownormal.ps1: runs one program at BelowNormal and returns its real exit code.
#   tools/run-belownormal.sh [--log FILE] <program> [args...]
#   tools/run-belownormal.sh --self-test
# Arguments cross to PowerShell through a temp file, one per line, so no quoting layer rewrites them.
# Pass Windows paths (MSYS2 rewrites POSIX-looking arguments only before this script sees them).
here=$(cd "$(dirname "$0")" && pwd -W 2>/dev/null || pwd)
ps1="$here/run-belownormal.ps1"
if [ "$1" = "--self-test" ]; then
  exec powershell -NoProfile -ExecutionPolicy Bypass -File "$ps1" -SelfTest
fi
log=""
if [ "$1" = "--log" ]; then log="$2"; shift 2; fi
prog="$1"
[ -n "$prog" ] || { echo "usage: run-belownormal.sh [--log FILE] <program> [args...]" >&2; exit 2; }
shift
af=$(mktemp)
for a in "$@"; do printf '%s\n' "$a"; done > "$af"
afw=$(cygpath -w "$af" 2>/dev/null || echo "$af")
if [ -n "$log" ]; then
  powershell -NoProfile -ExecutionPolicy Bypass -File "$ps1" -FilePath "$prog" -ArgFile "$afw" -Log "$log"
else
  powershell -NoProfile -ExecutionPolicy Bypass -File "$ps1" -FilePath "$prog" -ArgFile "$afw"
fi
rc=$?
rm -f "$af"
exit $rc
