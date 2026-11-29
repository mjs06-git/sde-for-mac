#!/bin/sh
# Renders the app icon from its SVG sources. Run after editing an SVG here, then commit the PNGs.
#   AppIcon.icon/       the source: an Icon Composer document whose layers (Assets/*.svg) every PNG below is drawn from.
#                       package_app.sh compiles it with actool into Assets.car, the icon macOS 26 and later show (with
#                       its dark, clear and tinted looks). Open it in Icon Composer (in Xcode) to preview those looks.
#   sde-icon.svg        -> src/Sde.App/Assets/icon-1024.png (the .icns sizes from 64 px up for older macOS, the README)
#   sde-icon-small.svg  -> tools/icon/icon-16.png, icon-32.png (hand-simplified for the .icns's 16 and 32 px slots);
#                          the phone form and exported web maps also use this SVG as their favicon
#   touch-icon.svg      -> src/Sde.Field/wwwroot/apple-touch-icon.png (the phone form on a home screen, 180 px)
#   social-preview.svg  -> docs/social-preview.png (GitHub's Settings › Social preview, 1280 x 640)
# package_app.sh builds out/icon/ from these; delete out/icon after rendering so it rebuilds (this script does).
set -eu
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet build tools/icon/IconRender -c Release -o out/iconrender >/dev/null
R="dotnet out/iconrender/IconRender.dll"
$R tools/icon/sde-icon.svg src/Sde.App/Assets/icon-1024.png 1024
$R tools/icon/sde-icon-small.svg tools/icon/icon-32.png 32
$R tools/icon/sde-icon-small.svg tools/icon/icon-16.png 16
$R tools/icon/touch-icon.svg src/Sde.Field/wwwroot/apple-touch-icon.png 180
$R tools/icon/social-preview.svg docs/social-preview.png 1280
rm -rf out/icon
