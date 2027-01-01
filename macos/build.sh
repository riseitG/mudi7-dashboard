#!/bin/zsh
# Builds build/Mudi.app in the repository root, for Apple silicon and Intel. Needs the Xcode command line tools.
set -e
cd "$(dirname "$0")"
build=../build
app=$build/Mudi.app
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
compile() { swiftc -O -swift-version 5 -target $1-apple-macos13.0 src/*.swift -o "$build/Mudi-$1" }
compile arm64 & arm=$!
compile x86_64 & intel=$!
wait $arm
wait $intel
lipo -create "$build"/Mudi-{arm64,x86_64} -output "$app/Contents/MacOS/Mudi"
rm "$build"/Mudi-{arm64,x86_64}
cp Info.plist "$app/Contents/"
cp app.icns "$app/Contents/Resources/"
# Ad hoc: enough to run on this Mac, but not notarized.
codesign --force --sign - "$app"
echo "Built ${app:A}"
