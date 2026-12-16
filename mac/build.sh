#!/bin/bash
# Builds Darkshot.app for both Apple silicon and Intel. Needs Xcode.
#
#   ./build.sh             build mac/Darkshot.app
#   ./build.sh --install   build, copy to /Applications and start it
#
# SIGN_AS can name a certificate in the keychain. With one, macOS remembers the screen recording permission after an
# update. Without one, it asks again after every build.
set -euo pipefail
cd "$(dirname "$0")"

swift build -c release --arch arm64 --arch x86_64
app=Darkshot.app
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)/Darkshot" "$app/Contents/MacOS/"
cp Resources/Info.plist "$app/Contents/"
cp Resources/Darkshot.icns "$app/Contents/Resources/"
codesign --force --sign "${SIGN_AS:--}" "$app"
echo "Built $PWD/$app"

if [[ "${1:-}" == "--install" ]]; then
    osascript -e 'quit app "Darkshot"' 2>/dev/null || true
    rm -rf "/Applications/$app"
    cp -R "$app" /Applications/
    open "/Applications/$app"
    echo "Installed in /Applications"
fi
