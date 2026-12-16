#!/bin/sh
# Smoke test for a packaged SDE.app: the signature holds, the bundled `sde` calculates a known case, the bundled
# mdbtools read an .mdb, and the app starts on a scratch database and stays up without an unhandled exception.
# Usage: tools/packaging/smoke_app.sh [osx-arm64|osx-x64 ...]   (after package_app.sh; build_mdbtools.sh is optional)
# An Intel build runs only where Rosetta is installed; otherwise it is skipped with a note.
# SDE_EXPECT_NOTARIZED=1 (release.yml sets it only when the notary secrets are present) also requires a stapled ticket
# and a Gatekeeper assessment of "Notarized Developer ID", so a notarization that silently failed fails the smoke test.
set -eu
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
RIDS="${*:-osx-arm64 osx-x64}"
fail() { echo "SMOKE FAIL ($RID): $*" >&2; exit 1; }

for RID in $RIDS; do
  APP="out/$RID/SDE.app"
  [ -d "$APP" ] || fail "$APP not found; run package_app.sh first"
  if [ "$RID" = osx-x64 ] && [ "$(uname -m)" = arm64 ] && ! arch -x86_64 /usr/bin/true 2>/dev/null; then
    echo "== $RID skipped: Rosetta is not installed"; continue
  fi
  echo "== $RID"
  codesign --verify --deep --strict "$APP" || fail "signature does not verify"
  if [ "${SDE_EXPECT_NOTARIZED:-}" = 1 ]; then
    xcrun stapler validate "$APP" || fail "no valid notarization ticket is stapled to the app"
    ASSESS="$(spctl --assess --type execute --verbose "$APP" 2>&1)" || fail "Gatekeeper rejects the app: $ASSESS"
    echo "$ASSESS" | grep -q "source=Notarized Developer ID" || fail "Gatekeeper source is not Notarized Developer ID: $ASSESS"
    echo "   notarization: ticket stapled, Gatekeeper accepts (Notarized Developer ID)"
  fi

  plutil -lint "$APP/Contents/Info.plist" >/dev/null || fail "Info.plist is not valid"
  plutil -extract CFBundleURLTypes.0.CFBundleURLSchemes.0 raw "$APP/Contents/Info.plist" | grep -qx sde || fail "the sde:// link scheme is not registered"
  plutil -extract CFBundleDocumentTypes.1.LSItemContentTypes.0 raw "$APP/Contents/Info.plist" >/dev/null || fail "the document types are not registered"

  TMP="$(mktemp -d)"
  DB="$TMP/smoke.sqlite"
  SDE="$APP/Contents/Resources/bin/sde"
  "$SDE" --db "$DB" init >/dev/null || fail "sde init"
  # RanchFlood is the answer-key case at 75.0 %, Substantially Damaged (docs/TEST-REPORT.md).
  OUT="$("$SDE" --db "$DB" add tests/cases/ranch-flood.json)" || fail "sde add"
  echo "$OUT" | grep -Eq "PERCENT DAMAGED +75\.0%" || fail "RanchFlood did not come out at 75.0 %: $OUT"
  echo "   sde: RanchFlood 75.0 %"

  MDB="$APP/Contents/MacOS/mdbtools/mdb-tables"
  if [ -x "$MDB" ]; then
    "$MDB" tests/fixtures/sde-install/Database/SDEDatabase.mdb | grep -q . || fail "mdb-tables listed no tables"
    echo "   mdbtools: reads SDEDatabase.mdb"
  else
    echo "   mdbtools: not bundled, skipped"
  fi

  # SDE_DATABASE opens the scratch database and puts the log beside it, in $TMP/Logs.
  SDE_DATABASE="$DB" "$APP/Contents/MacOS/SDE" >"$TMP/stdout.txt" 2>&1 &
  PID=$!
  sleep "${SMOKE_SECONDS:-20}"
  if ! kill -0 "$PID" 2>/dev/null; then
    cat "$TMP/stdout.txt" "$TMP"/Logs/* 2>/dev/null | tail -40 >&2
    fail "the app quit within ${SMOKE_SECONDS:-20} s"
  fi
  kill "$PID"; wait "$PID" 2>/dev/null || true
  if ! sh tools/packaging/check_smoke_log.sh "$TMP"/Logs/*; then
    cat "$TMP/stdout.txt" "$TMP"/Logs/* 2>/dev/null >&2 || true
    fail "startup log missing or contains an exception"
  fi
  echo "   app: stayed up ${SMOKE_SECONDS:-20} s, no unhandled exception"
  rm -rf "$TMP"
done
echo "SMOKE OK"
