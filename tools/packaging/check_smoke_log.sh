#!/bin/sh
# Read every log to EOF. A missing or unreadable file invalidates the smoke run.
set -eu
[ "$#" -gt 0 ] || { echo 'no app logs' >&2; exit 1; }
for log in "$@"; do
  [ -f "$log" ] && [ -r "$log" ] || { echo "cannot read app log: $log" >&2; exit 1; }
done
LC_ALL=C awk '
  /^[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9] [0-9][0-9]:[0-9][0-9]:[0-9][0-9]  Startup: window shown [0-9]+ ms after launch/ { started = 1 }
  /Unhandled|Unobserved task exception|Something went wrong/ { failed = 1 }
  END {
    if (!started) print "startup marker missing from app log"
    if (failed) print "exception in app log"
    if (failed || !started) exit 1
  }
' "$@" >&2
