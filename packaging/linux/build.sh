#!/usr/bin/env bash
# Run from the repository root after publishing the app and sensor helper.
set -euo pipefail
umask 022

if [[ $# != 2 || ! $1 =~ ^[0-9]+\.[0-9]+\.[0-9]+$ || $2 != linux-x64 ]]; then
    echo "Usage: bash packaging/linux/build.sh VERSION linux-x64" >&2
    exit 2
fi
version=$1
rid=$2
package="Watt-Studio-$version-$rid.deb"
for binary in Watt-Studio sensors/watt-sensors; do
    [[ -s "artifacts/publish/$binary" ]] || { echo "Missing publish output: $binary" >&2; exit 1; }
done

temp=$(mktemp -d "${TMPDIR:-/tmp}/watt-studio-deb.XXXXXXXX")
trap 'rm -rf -- "$temp"' EXIT
root=$temp/root
app=$root/opt/watt-studio
doc=$root/usr/share/doc/watt-studio
icon=usr/share/icons/hicolor/256x256/apps/watt-studio.png
desktop=usr/share/applications/watt-studio.desktop
mkdir -p "$app" "$doc" "$root/DEBIAN" "$root/usr/bin"

# Keep the self-contained runtime and PyInstaller symlinks adjacent to the launchers.
cp -a artifacts/publish/. "$app/"
chmod 0755 "$app/Watt-Studio" "$app/sensors/watt-sensors"
ln -s /opt/watt-studio/Watt-Studio "$root/usr/bin/watt-studio"
install -m 0644 LICENSE "$doc/copyright"
cp -a Notices "$doc/"
install -Dm 0644 Brand.png "$root/$icon"
mkdir -p "$root/usr/share/applications"
cat > "$root/$desktop" <<'EOF'
[Desktop Entry]
Version=1.0
Type=Application
Name=Watt-Studio
Comment=Record and compare cycling sensor data
Exec=/opt/watt-studio/Watt-Studio
Icon=watt-studio
Terminal=false
Categories=Utility;
Keywords=Cycling;Power;Trainer;Bluetooth;Fitness;
EOF
if command -v desktop-file-validate >/dev/null; then
    desktop-file-validate "$root/$desktop"
fi

size=$(du -sk "$root" | cut -f1)
cat > "$root/DEBIAN/control" <<EOF
Package: watt-studio
Version: $version
Architecture: amd64
Section: utils
Priority: optional
Maintainer: Watt-Studio <doudar@users.noreply.github.com>
Homepage: https://github.com/doudar/Watt-Studio
Installed-Size: $size
Depends: bluez, libusb-1.0-0, libx11-6, libice6, libsm6, libfontconfig1, libxrandr2, libxi6, libxcursor1, libxext6, libgl1, libdbus-1-3, libc6, libgcc-s1, libstdc++6, libgssapi-krb5-2, libicu76 | libicu74 | libicu72 | libicu70 | libicu78, libssl3t64 | libssl3, ca-certificates, tzdata, zlib1g
Recommends: xdg-desktop-portal, xdg-utils, fonts-dejavu-core
Description: Record and compare cycling sensor data
 Log live measurements, inspect GPS tracks and compare fitness activities
 against a reference sensor. Includes the .NET runtime and sensor helper.
EOF

dpkg-deb --root-owner-group -Zxz -z3 --build "$root" "$temp/$package"
[[ $(dpkg-deb --field "$temp/$package" Package) == watt-studio ]]
[[ $(dpkg-deb --field "$temp/$package" Version) == "$version" ]]
[[ $(dpkg-deb --field "$temp/$package" Architecture) == amd64 ]]
dpkg-deb --extract "$temp/$package" "$temp/check"
for binary in Watt-Studio sensors/watt-sensors; do
    [[ -x "$temp/check/opt/watt-studio/$binary" ]]
    cmp "artifacts/publish/$binary" "$temp/check/opt/watt-studio/$binary"
done
cmp Brand.png "$temp/check/$icon"
cmp LICENSE "$temp/check/usr/share/doc/watt-studio/copyright"
[[ -s "$temp/check/$desktop" && -d "$temp/check/usr/share/doc/watt-studio/Notices" ]]
mkdir -p artifacts/release
mv "$temp/$package" "artifacts/release/$package"
