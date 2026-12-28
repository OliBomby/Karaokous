#!/usr/bin/env bash
# Package the self-contained linux-x64 publish from the repository root.
set -euo pipefail

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
base="$PWD/artifacts/$PACKAGE"
version=${APP_VERSION/-rc/~rc}
root="$work/AppDir"
desktop=usr/share/applications/karaokous.desktop
icon=usr/share/icons/hicolor/scalable/apps/karaokous.svg
mkdir -p "$root/usr/bin" "$root/usr/lib"
cp -a artifacts/Karaokous "$root/usr/lib/karaokous"
ln -s ../lib/karaokous/Karaokous "$root/usr/bin/karaokous"
install -Dm644 packaging/karaokous.desktop "$root/$desktop"
install -Dm644 data/themes/default/icon.svg "$root/$icon"
desktop-file-validate "$root/$desktop"

mkdir "$root/DEBIAN"
cat > "$root/DEBIAN/control" <<CONTROL
Package: karaokous
Version: $version
Architecture: amd64
Section: sound
Priority: optional
Maintainer: OliBomby <OliBomby@users.noreply.github.com>
Homepage: https://github.com/OliBomby/Karaokous
Depends: libc6, libstdc++6, libicu74 | libicu76 | libicu78, libssl3t64, zlib1g, libfontconfig1, libx11-6, libxext6, libice6, libsm6, libxrandr2, libxi6, libasound2t64
Description: Karaoke player with timed lyrics and guest requests
 Sing solo or in groups and let guests queue songs from their phones.
CONTROL
dpkg-deb --root-owner-group -Zzstd -z6 --build "$root" "$base.deb"
dpkg-deb -x "$base.deb" "$work/deb"
"$work/deb/usr/bin/karaokous" --help
rm -r "$root/DEBIAN"

rpmbuild -bb --define "_dbpath $work/rpmdb" --define "_topdir $work/rpm" --define "app_root $root" \
  --define "app_version $version" packaging/karaokous.spec
cp "$work"/rpm/RPMS/x86_64/*.rpm "$base.rpm"
mkdir "$work/unpacked"
rpm2cpio "$base.rpm" | (cd "$work/unpacked" && cpio -idm --quiet)
"$work/unpacked/usr/bin/karaokous" --help

# Prefix the compressed filesystem with a pinned type 2 AppImage runtime.
ln -s usr/lib/karaokous/Karaokous "$root/AppRun"
ln -s "$desktop" "$root/karaokous.desktop"
ln -s "$icon" "$root/karaokous.svg"
ln -s "$icon" "$root/.DirIcon"
curl -fLsS --retry 3 https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64 -o "$work/runtime"
echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  $work/runtime" | sha256sum -c -
mksquashfs "$root" "$work/app.squashfs" -noappend -all-root -no-progress -comp zstd
cat "$work/runtime" "$work/app.squashfs" > "$base.AppImage"
chmod +x "$base.AppImage"
"$base.AppImage" --appimage-extract-and-run --help
