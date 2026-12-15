#!/bin/sh
set -eu
ROOT="$(cd "$(dirname "$0")/../../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
CHECK="$ROOT/tools/packaging/check_smoke_log.sh"
marker='2026-12-15 14:02:01  Startup: window shown 1210 ms after launch (framework ready at 800 ms)'
printf '%s\n' "$marker" > "$TMP/log"
sh "$CHECK" "$TMP/log" || { echo 'valid startup log rejected' >&2; exit 1; }
mkdir "$TMP/unreadable.log"
if sh "$CHECK" "$TMP/log" "$TMP/unreadable.log" >/dev/null 2>&1; then echo 'non-file log accepted' >&2; exit 1; fi
if sh "$CHECK" "$TMP/log" "$TMP/missing" >/dev/null 2>&1; then echo 'missing second log accepted' >&2; exit 1; fi
printf '2026-12-15 14:02:01  Opening a file whose name has Startup: in it\n' > "$TMP/other"
if sh "$CHECK" "$TMP/other" >/dev/null 2>&1; then echo 'incidental startup text accepted' >&2; exit 1; fi
for message in 'Unhandled UI exception' 'Unobserved task exception' 'Something went wrong'; do
  printf '%s\n%s\n' "$marker" "$message" > "$TMP/log"
  if sh "$CHECK" "$TMP/log" >/dev/null 2>&1; then echo "missed $message" >&2; exit 1; fi
done
printf 'no startup marker\n' > "$TMP/log"
if sh "$CHECK" "$TMP/log" >/dev/null 2>&1; then echo 'missing startup marker accepted' >&2; exit 1; fi
if sh "$CHECK" "$TMP/missing" >/dev/null 2>&1; then echo 'missing log accepted' >&2; exit 1; fi
echo 'smoke log tests passed'
