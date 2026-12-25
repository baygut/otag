#!/bin/sh
# Builds Otag.app here, or in the folder given as the first argument. setup.sh also installs it. A real signing identity keeps the macOS permissions across rebuilds.
set -e
cd "$(dirname "$0")"
app="${1:-.}/Otag.app"
mkdir -p "$app"/Contents/MacOS "$app"/Contents/Resources
cp Brand/*.ttf Brand/OFL-*.txt "$app"/Contents/Resources/
if [ ! -f Brand/Otag.icns ]; then
  set_dir=$(mktemp -d)/Otag.iconset; mkdir "$set_dir"
  for n in 16 32 128 256 512; do
    sips -z $n $n Brand/icon.png --out "$set_dir/icon_${n}x$n.png" >/dev/null
    sips -z $((n*2)) $((n*2)) Brand/icon.png --out "$set_dir/icon_${n}x$n@2x.png" >/dev/null
  done
  iconutil -c icns "$set_dir" -o Brand/Otag.icns
fi
cp Brand/Otag.icns "$app"/Contents/Resources/
cp Brand/MenuIcon.pdf "$app"/Contents/Resources/
cp Info.plist "$app"/Contents/Info.plist
# The newest SDK needs Xcode for SwiftUI; the one before builds with the command line tools alone.
sdk=/Library/Developer/CommandLineTools/SDKs/MacOSX26.sdk
[ -d "$sdk" ] || sdk=$(xcrun --show-sdk-path)
swiftc -O -suppress-warnings -sdk "$sdk" -target arm64-apple-macosx26.0 -o "$app"/Contents/MacOS/Otag \
  Settings.swift Provider.swift Screen.swift Actions.swift Brain.swift Codex.swift CodexBrain.swift CodexWorker.swift Agent.swift Listener.swift Whisper.swift Ink.swift Theme.swift Orb.swift Carry.swift Markdown.swift Approval.swift Camera.swift Hud.swift JobPanel.swift Cards.swift Store.swift Services.swift Home.swift Verdict.swift Workers.swift Windows.swift Skills.swift Glide.swift MenuIcon.swift main.swift
identity=$(security find-identity -v -p codesigning | awk 'NR==1 && /[0-9A-F]{40}/ {print $2}')
codesign --force --timestamp=none --sign "${identity:--}" "$app"
