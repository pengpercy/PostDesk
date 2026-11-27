#!/usr/bin/env bash

set -e
set -o
set -u
set pipefail

cd build

case "$RUNTIME" in
    osx-arm64) arch=arm64;;
    osx-x64) arch=x86_64;;
    *) echo "Unknown runtime $RUNTIME"; exit 1;;
esac

rm -rf PostDesk.app
mkdir -p PostDesk.app/Contents/MacOS
mkdir -p PostDesk.app/Contents/Resources
cp -R PostDesk/ PostDesk.app/Contents/MacOS/
rm -rf PostDesk

if [[ -d PostDesk.app/Contents/MacOS/resources ]]; then
    cp -R PostDesk.app/Contents/MacOS/resources/ PostDesk.app/Contents/Resources/
    rm -rf PostDesk.app/Contents/MacOS/resources
fi
rm -rf PostDesk.app/Contents/MacOS/*.dSYM PostDesk.app/Contents/MacOS/*.dsym PostDesk.app/Contents/MacOS/*.pdb PostDesk.app/Contents/MacOS/*.dbg

for lib in PostDesk.app/Contents/MacOS/*.dylib; do
    if [[ -f "$lib" ]] && [[ "$(lipo -archs "$lib")" == *" "* ]]; then
        lipo -thin "$arch" "$lib" -output "$lib.thin" && mv "$lib.thin" "$lib"
    fi
done

ICON_SOURCE="../src/PostDesk/Assets/Branding/app_icon_macos.png"
if [[ -f "$ICON_SOURCE" ]]; then
    ICONSET_DIR="App.iconset"
    rm -rf "$ICONSET_DIR"
    mkdir -p "$ICONSET_DIR"
    sips -z 16 16     "$ICON_SOURCE" --out "$ICONSET_DIR/icon_16x16.png" >/dev/null
    sips -z 32 32     "$ICON_SOURCE" --out "$ICONSET_DIR/icon_16x16@2x.png" >/dev/null
    sips -z 32 32     "$ICON_SOURCE" --out "$ICONSET_DIR/icon_32x32.png" >/dev/null
    sips -z 64 64     "$ICON_SOURCE" --out "$ICONSET_DIR/icon_32x32@2x.png" >/dev/null
    sips -z 128 128   "$ICON_SOURCE" --out "$ICONSET_DIR/icon_128x128.png" >/dev/null
    sips -z 256 256   "$ICON_SOURCE" --out "$ICONSET_DIR/icon_128x128@2x.png" >/dev/null
    sips -z 256 256   "$ICON_SOURCE" --out "$ICONSET_DIR/icon_256x256.png" >/dev/null
    sips -z 512 512   "$ICON_SOURCE" --out "$ICONSET_DIR/icon_256x256@2x.png" >/dev/null
    sips -z 512 512   "$ICON_SOURCE" --out "$ICONSET_DIR/icon_512x512.png" >/dev/null
    sips -z 1024 1024 "$ICON_SOURCE" --out "$ICONSET_DIR/icon_512x512@2x.png" >/dev/null
    iconutil -c icns "$ICONSET_DIR" -o PostDesk.app/Contents/Resources/App.icns
    rm -rf "$ICONSET_DIR"
fi

sed "s/PostDesk_VERSION/$VERSION/g" resources/app/App.plist > PostDesk.app/Contents/Info.plist
find resources/app -maxdepth 1 -type d -name "*.lproj" -exec cp -R {} PostDesk.app/Contents/Resources/ \;

sign_args=(--force --sign "${CODESIGN_IDENTITY:--}")
if [[ -n "${CODESIGN_IDENTITY:-}" ]]; then
    sign_args+=(--options runtime --timestamp)
fi
while IFS= read -r file; do
    if [[ "$file" != "PostDesk.app/Contents/MacOS/PostDesk" ]] && file -b "$file" | grep -q '^Mach-O'; then
        codesign "${sign_args[@]}" "$file"
    fi
done < <(find PostDesk.app/Contents -type f | awk '{ print gsub("/", "/"), $0 }' | sort -rn | cut -d' ' -f2-)
codesign "${sign_args[@]}" PostDesk.app
codesign --verify --deep --strict PostDesk.app

ditto -c -k --sequesterRsrc --keepParent PostDesk.app "PostDesk_$VERSION.$RUNTIME.zip"

DMG_NAME="PostDesk_$VERSION.$RUNTIME.dmg"
rm -f "$DMG_NAME"
DMG_SOURCE="$(mktemp -d "${TMPDIR:-/tmp}/postdesk-dmg-source.XXXXXX")"
cleanup() { rm -rf "$DMG_SOURCE"; }
trap cleanup EXIT

cp -R "PostDesk.app" "$DMG_SOURCE/"
ln -s /Applications "$DMG_SOURCE/Applications"

create_dmg() {
    hdiutil create -volname "PostDesk" -srcfolder "$DMG_SOURCE" -ov -format ULMO "$DMG_NAME"
}

attempt=1
max_attempts=3
until create_dmg; do
    if [ "$attempt" -ge "$max_attempts" ]; then
        echo "Failed to create DMG after $attempt attempts."
        exit 1
    fi
    sleep 5
    attempt=$((attempt + 1))
done

if [[ -n "${CODESIGN_IDENTITY:-}" ]]; then
    codesign --force --timestamp --sign "$CODESIGN_IDENTITY" "$DMG_NAME"
fi

echo "Done packaging for $RUNTIME. Zip and DMG created."
