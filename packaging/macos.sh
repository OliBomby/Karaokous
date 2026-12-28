#!/usr/bin/env bash
set -euo pipefail

work=$(mktemp -d)
image="$PWD/artifacts/$PACKAGE.dmg"
contents="$work/disk/Karaokous.app/Contents"
mkdir -p "$contents/Resources" "$work/Karaokous.iconset" "$work/volume"
ditto artifacts/Karaokous "$contents/MacOS"
rm "$contents/MacOS/Karaokous.command"
ln -s /Applications "$work/disk/Applications"

cat > "$contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>io.github.OliBomby.Karaokous</string>
  <key>CFBundleExecutable</key><string>Karaokous</string>
  <key>CFBundleName</key><string>Karaokous</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleIconFile</key><string>Karaokous.icns</string>
  <key>CFBundleShortVersionString</key><string>${APP_VERSION%%-*}</string>
  <key>CFBundleVersion</key><string>${APP_VERSION%%-*}</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
plutil -lint "$contents/Info.plist"

# Render the bundled vector icon at each Finder size using macOS frameworks.
swift - "$work/Karaokous.iconset" <<'SWIFT'
import AppKit
let image = NSImage(contentsOfFile: "data/themes/default/icon.svg")!
for size in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let pixels = size * scale
        let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels,
            bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
            colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
        image.draw(in: NSRect(x: 0, y: 0, width: CGFloat(pixels), height: CGFloat(pixels)))
        let suffix = scale == 2 ? "@2x" : ""
        let path = CommandLine.arguments[1] + "/icon_\(size)x\(size)\(suffix).png"
        try bitmap.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: path))
    }
}
SWIFT
iconutil -c icns "$work/Karaokous.iconset" -o "$contents/Resources/Karaokous.icns"
hdiutil create -ov -format UDZO -volname Karaokous -srcfolder "$work/disk" "$image"
hdiutil attach -nobrowse -readonly -mountpoint "$work/volume" "$image" </dev/null
trap 'hdiutil detach "$work/volume"' EXIT
test "$(readlink "$work/volume/Applications")" = /Applications
ditto "$work/volume/Karaokous.app" "$work/Karaokous.app"
"$work/Karaokous.app/Contents/MacOS/Karaokous" --help
