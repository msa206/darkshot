#!/bin/bash
# Uses the real app with a simulated mouse and keyboard, and saves screenshots to look at. Only for GitHub's Mac
# machines: it gives Darkshot its permissions by editing macOS's own database, which a normal Mac doesn't allow.
set -uo pipefail
cd "$(dirname "$0")"
out=$PWD/out; rm -rf "$out"; mkdir -p "$out"
id=io.github.msa206.darkshot

rm -rf /Applications/Darkshot.app; cp -R ../Darkshot.app /Applications/
swiftc -O bot.swift -o /tmp/darkshot-bot || exit 1
clang -fobjc-arc -framework Foundation -framework CoreGraphics second-display.m -o /tmp/second-display || exit 1
/tmp/darkshot-bot "$out" "$PWD/page.html" before-permission
killall Darkshot; sleep 1; defaults delete $id 2>/dev/null

now=$(date +%s)
for service in ScreenCapture Accessibility PostEvent; do
    sudo sqlite3 "/Library/Application Support/com.apple.TCC/TCC.db" \
        "insert or replace into access values('kTCCService$service','$id',0,2,4,1,null,null,0,'UNUSED',null,0,$now,null,null,'UNUSED',$now)"
done
approvals="$HOME/Library/Group Containers/group.com.apple.replayd/ScreenCaptureApprovals.plist"
for key in /Applications/Darkshot.app/Contents/MacOS/Darkshot $id; do
    /usr/libexec/PlistBuddy -c "Add ':$key' date 'Fri Jan 1 00:00:00 UTC 3024'" "$approvals" 2>/dev/null
done
sudo killall tccd replayd 2>/dev/null; killall tccd replayd 2>/dev/null; sleep 1

sudo xattr -dr com.apple.quarantine "/Applications/Google Chrome.app" # or macOS asks whether to open it

/tmp/darkshot-bot "$out" "$PWD/page.html"
code=$?
cp ~/Library/Logs/Darkshot.log "$out/" 2>/dev/null
ls ~/Library/Logs/DiagnosticReports/ 2>/dev/null | grep -i darkshot && cp ~/Library/Logs/DiagnosticReports/*arkshot* "$out/"
exit $code
