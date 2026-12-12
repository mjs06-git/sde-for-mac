#!/bin/sh
# Builds SDE.app for Apple Silicon (osx-arm64) and Intel (osx-x64) Macs, ad-hoc signed, zipped in out/.
# Usage: [SDE_MANUAL_PDF=/path/to/SDE-User-Manual.pdf] tools/packaging/package_app.sh [osx-arm64|osx-x64 ...]
set -eu
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Sde.App/Sde.App.csproj)
RIDS="${*:-osx-arm64 osx-x64}"

# Icon: build the .icns iconset once with sips + iconutil, from the PNGs tools/icon/render.sh makes. The 16 and 32 px
# slots take the hand-simplified art (tools/icon/icon-16.png, icon-32.png); 64 px and up are scaled from the full icon.
ICNS="out/icon/SDE.icns"
if [ ! -f "$ICNS" ]; then
  SET=out/icon/SDE.iconset
  mkdir -p "$SET"
  SRC=src/Sde.App/Assets/icon-1024.png
  cp tools/icon/icon-16.png "$SET/icon_16x16.png"
  cp tools/icon/icon-32.png "$SET/icon_16x16@2x.png"
  cp tools/icon/icon-32.png "$SET/icon_32x32.png"
  sips -z 64 64 "$SRC" --out "$SET/icon_32x32@2x.png" >/dev/null
  for s in 128 256 512; do
    sips -z $s $s "$SRC" --out "$SET/icon_${s}x${s}.png" >/dev/null
    d=$((s * 2)); sips -z $d $d "$SRC" --out "$SET/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$SET" -o "$ICNS"
fi
# macOS 26 and later show tools/icon/AppIcon.icon (an Icon Composer document) instead, with its dark, clear and tinted
# looks: actool, which comes with Xcode, compiles it into Assets.car. Without Xcode the app has the .icns alone.
CAR="out/icon/Assets.car"
if [ ! -f "$CAR" ] && xcrun --find actool >/dev/null 2>&1; then
  xcrun actool tools/icon/AppIcon.icon --compile out/icon --platform macosx --minimum-deployment-target 12.0 \
    --app-icon AppIcon --output-partial-info-plist out/icon/actool.plist >/dev/null
fi
ICON_NAME=""
if [ -f "$CAR" ]; then ICON_NAME="<key>CFBundleIconName</key><string>AppIcon</string>"; else echo "   (actool not found: no Assets.car, so no dark icon)"; fi

for RID in $RIDS; do
  echo "== $RID"
  PUB="out/publish-$RID"
  rm -rf "$PUB"
  dotnet publish src/Sde.App -c Release -r "$RID" --self-contained -o "$PUB" -p:DebugType=None -p:DebugSymbols=false >/dev/null
  APP="out/$RID/SDE.app"
  rm -rf "$APP"
  mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
  cp -R "$PUB/." "$APP/Contents/MacOS/"
  # The `sde` command line, self-contained in Resources/bin (not MacOS: macOS file names are case-insensitive, so `sde`
  # would overwrite the app's own `SDE`). Help > Install Command Line Tool links /usr/local/bin/sde to it.
  CLI="$APP/Contents/Resources/bin"
  dotnet publish src/Sde.Cli -c Release -r "$RID" --self-contained -o "$CLI" -p:DebugType=None -p:DebugSymbols=false >/dev/null
  # Resources are sealed as plain files, so each program and library in there is signed on its own first.
  find "$CLI" -type f \( -name sde -o -name '*.dylib' \) -exec codesign --force --sign - {} + >/dev/null 2>&1
  cp "$ICNS" "$APP/Contents/Resources/SDE.icns"
  if [ -f "$CAR" ]; then cp "$CAR" "$APP/Contents/Resources/Assets.car"; fi
  # FEMA's SDE User Manual (FEMA P-784, a federal document): bundled when a copy of the PDF is supplied, so Help can open it
  # at a field's page. Without it, Help says the manual is missing and links to FEMA's page.
  if [ -n "${SDE_MANUAL_PDF:-}" ]; then
    [ -f "$SDE_MANUAL_PDF" ] || { echo "SDE_MANUAL_PDF is not a file: $SDE_MANUAL_PDF" >&2; exit 1; }
    cp "$SDE_MANUAL_PDF" "$APP/Contents/Resources/SDE-User-Manual.pdf"
  else
    echo "   (SDE_MANUAL_PDF not set: the manual is not bundled)"
  fi
  cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>SDE</string>
  <key>CFBundleDisplayName</key><string>Substantial Damage Estimator</string>
  <key>CFBundleIdentifier</key><string>io.github.actuallynotaperson.sde</string>
  <key>CFBundleExecutable</key><string>SDE</string>
  <key>CFBundleIconFile</key><string>SDE</string>
  $ICON_NAME
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.productivity</string>
  <key>CFBundleDocumentTypes</key>
  <array>
    <dict>
      <key>CFBundleTypeName</key><string>SDE database</string>
      <key>CFBundleTypeRole</key><string>Editor</string>
      <key>LSHandlerRank</key><string>Alternate</string>
      <key>LSItemContentTypes</key><array><string>io.github.actuallynotaperson.sde.database</string></array>
    </dict>
    <dict>
      <key>CFBundleTypeName</key><string>SDE community profile</string>
      <key>CFBundleTypeRole</key><string>Viewer</string>
      <key>LSHandlerRank</key><string>Owner</string>
      <key>LSItemContentTypes</key><array><string>io.github.actuallynotaperson.sde.profile</string></array>
    </dict>
  </array>
  <!-- .sqlite is a generic extension SDE does not own, so it is imported, not exported. -->
  <key>UTImportedTypeDeclarations</key>
  <array>
    <dict>
      <key>UTTypeIdentifier</key><string>io.github.actuallynotaperson.sde.database</string>
      <key>UTTypeDescription</key><string>SDE database</string>
      <key>UTTypeConformsTo</key><array><string>public.database</string></array>
      <key>UTTypeTagSpecification</key>
      <dict><key>public.filename-extension</key><array><string>sqlite</string></array></dict>
    </dict>
  </array>
  <key>UTExportedTypeDeclarations</key>
  <array>
    <dict>
      <key>UTTypeIdentifier</key><string>io.github.actuallynotaperson.sde.profile</string>
      <key>UTTypeDescription</key><string>SDE community profile</string>
      <key>UTTypeConformsTo</key><array><string>public.data</string></array>
      <key>UTTypeTagSpecification</key>
      <dict><key>public.filename-extension</key><array><string>sdeprofile</string></array></dict>
    </dict>
  </array>
  <key>CFBundleURLTypes</key>
  <array>
    <dict>
      <key>CFBundleURLName</key><string>io.github.actuallynotaperson.sde.link</string>
      <key>CFBundleURLSchemes</key><array><string>sde</string></array>
    </dict>
  </array>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSAppTransportSecurity</key>
  <dict>
    <key>NSAllowsLocalNetworking</key><true/>
  </dict>
  <key>NSLocalNetworkUsageDescription</key><string>SDE's phone form lets inspectors fill in assessments and add photos from a phone on the same Wi-Fi network. It runs only while you have started it in Settings.</string>
  <key>NSHumanReadableCopyright</key><string>Unofficial Mac port of FEMA's Substantial Damage Estimator 3.0. Not produced or endorsed by FEMA.</string>
</dict>
</plist>
PLIST
  codesign --force --deep --sign - "$APP" >/dev/null 2>&1
  codesign --verify --deep "$APP"
  (cd "out/$RID" && rm -f "../SDE-$VERSION-$RID.zip" && ditto -c -k --keepParent SDE.app "../SDE-$VERSION-$RID.zip")
  echo "   $APP  ($(du -sh "$APP" | cut -f1)), out/SDE-$VERSION-$RID.zip ($(du -sh "out/SDE-$VERSION-$RID.zip" | cut -f1))"
  file "$APP/Contents/MacOS/SDE" | sed 's/.*: /   /'
done
