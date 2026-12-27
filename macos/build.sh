#!/bin/zsh
# Builds MudiBar.app into build/ in the repository root and (optionally) installs to /Applications with --install
set -e
cd "$(dirname "$0")"
swift build -c release
APP=../build/MudiBar.app
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp .build/release/MudiBar "$APP/Contents/MacOS/MudiBar"
cp Resources/Info.plist "$APP/Contents/Info.plist"
codesign --force --sign - "$APP" >/dev/null
echo "Built $APP"
if [[ "$1" == "--install" ]]; then
  pkill -x MudiBar 2>/dev/null || true
  ditto "$APP" /Applications/MudiBar.app
  open /Applications/MudiBar.app
  echo "Installed to /Applications"
fi
