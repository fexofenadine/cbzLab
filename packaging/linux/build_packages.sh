#!/bin/bash
#makes cbzLab's linux packages, a .deb and an AppImage, from a finished linux-x64 publish:
#  packaging/linux/build_packages.sh publish/linux-x64 3.5.0 dist
#needs dpkg-deb and mksquashfs (package squashfs-tools), and downloads the AppImage runtime
set -euo pipefail

publish=$1 version=$2 out=$3
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
#mktemp's folder is private to this user, which the packages' own folders mustn't be
umask 022
mkdir -p "$out"

#what both packages hold, laid out as it is once installed
lay_out() {
  install -Dm755 "$publish/cbzLab" "$1/usr/lib/cbzlab/cbzLab"
  mkdir -p "$1/usr/bin"
  ln -s ../lib/cbzlab/cbzLab "$1/usr/bin/cbzlab"
  install -Dm644 "$here/io.github.fexofenadine.cbzlab.desktop" -t "$1/usr/share/applications"
  install -Dm644 "$here/io.github.fexofenadine.cbzlab.metainfo.xml" -t "$1/usr/share/metainfo"
  install -Dm644 "$here/cbzlab.png" -t "$1/usr/share/icons/hicolor/256x256/apps"
  install -Dm644 "$root/LICENSE" "$1/usr/share/doc/cbzlab/copyright"
}

#---- .deb
deb="$work/deb"
lay_out "$deb"
#tells the app that apt updates it, so it doesn't offer to update itself (see UpdateService)
touch "$deb/usr/lib/cbzlab/package-managed"
mkdir "$deb/DEBIAN"
#.net needs icu and openssl but takes any version of them, and their package names carry the version
cat > "$deb/DEBIAN/control" <<CONTROL
Package: cbzlab
Version: $version
Architecture: amd64
Maintainer: fexofenadine <fexofenadine@users.noreply.github.com>
Installed-Size: $(du -sk "$deb/usr" | cut -f1)
Depends: libc6 (>= 2.27), libgcc-s1, libstdc++6, libssl3t64 | libssl3 | libssl1.1, libicu78 | libicu77 | libicu76 | libicu75 | libicu74 | libicu73 | libicu72 | libicu71 | libicu70 | libicu67 | libicu66, libfontconfig1, libx11-6, libice6, libsm6, libxext6, libxrandr2, libxi6, libxcursor1
Suggests: rar
Section: graphics
Priority: optional
Homepage: https://fexofenadine.github.io/cbzLab/
Description: metadata editor for comic book archives
 cbzLab views and edits the ComicInfo.xml metadata inside CBZ and CBR comic
 archives, one at a time or in batches, without altering the page images.
CONTROL
dpkg-deb --root-owner-group -Zxz --build "$deb" "$out/cbzlab_${version}_amd64.deb"

#---- AppImage: a runtime that mounts and starts the compressed folder stuck on its end
runtime_url=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
runtime_sha256=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d
curl -fsSL --retry 3 -o "$work/runtime" "$runtime_url"
echo "$runtime_sha256  $work/runtime" | sha256sum --check --quiet

app="$work/app"
lay_out "$app"
ln -s usr/bin/cbzlab "$app/AppRun"
cp "$here/io.github.fexofenadine.cbzlab.desktop" "$here/cbzlab.png" "$app/"
ln -s cbzlab.png "$app/.DirIcon"
mksquashfs "$app" "$work/app.squashfs" -root-owned -noappend -comp zstd -quiet -no-progress
appimage="$out/cbzLab-$version-x86_64.AppImage"
cat "$work/runtime" "$work/app.squashfs" > "$appimage"
chmod +x "$appimage"
ls -l "$out"
