#!/usr/bin/env bash
# Run from the repository root on a macOS runner with Xcode command line tools.
set -euo pipefail
umask 022

if [[ $# != 2 || ! $1 =~ ^[0-9]+\.[0-9]+\.[0-9]+$ || ! $2 =~ ^osx-(arm64|x64)$ ]]; then
    echo "Usage: bash packaging/macos/build.sh VERSION osx-arm64|osx-x64" >&2
    exit 2
fi
version=$1
rid=$2
arch=arm64
if [[ $rid == osx-x64 ]]; then arch=x86_64; fi
package="Watt-Studio-$version-$rid.pkg"
for binary in Watt-Studio sensors/watt-sensors; do
    [[ -s "artifacts/publish/$binary" ]] || { echo "Missing publish output: $binary" >&2; exit 1; }
    lipo "artifacts/publish/$binary" -verify_arch "$arch"
done

temp=$(mktemp -d "${TMPDIR:-/tmp}/watt-studio-pkg.XXXXXXXX")
trap 'rm -rf -- "$temp"' EXIT
root=$temp/root
app=$root/Watt-Studio.app
macos=$app/Contents/MacOS
resources=$app/Contents/Resources
icons=$temp/Watt-Studio.iconset
mkdir -p "$macos" "$resources" "$icons"
ditto artifacts/publish "$macos"
# MacOS is a nested-code location. Keep only Mach-O files there. The .NET
# assemblies live in the app host and the helper needs its own data tree.
mv "$macos/sensors" "$resources/sensors"
chmod 0755 "$macos/Watt-Studio" "$resources/sensors/watt-sensors"
cp LICENSE "$resources/LICENSE"
ditto Notices "$resources/Notices"

for size in 16 32 128 256 512; do
    double=$((size * 2))
    sips -z "$size" "$size" Brand.png --out "$icons/icon_${size}x${size}.png" >/dev/null
    sips -z "$double" "$double" Brand.png --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$resources/Watt-Studio.icns"

cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>com.github.doudar.watt-studio</string>
    <key>CFBundleName</key><string>Watt-Studio</string>
    <key>CFBundleDisplayName</key><string>Watt-Studio</string>
    <key>CFBundleExecutable</key><string>Watt-Studio</string>
    <key>CFBundleIconFile</key><string>Watt-Studio.icns</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleVersion</key><string>$version</string>
    <key>CFBundleShortVersionString</key><string>$version</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSBluetoothAlwaysUsageDescription</key>
    <string>Discover and record readings from nearby Bluetooth fitness sensors.</string>
    <key>NSBluetoothPeripheralUsageDescription</key>
    <string>Connect to cycling power meters, heart rate monitors and other fitness sensors.</string>
    <key>NSLocalNetworkUsageDescription</key>
    <string>Find and connect to Direct Connect trainers on your local network.</string>
    <key>NSBonjourServices</key><array><string>_wahoo-fitness-tnp._tcp</string></array>
</dict>
</plist>
EOF
plutil -lint "$app/Contents/Info.plist"

# Sign native libraries and helpers inside out before sealing the app.
find "$macos" "$resources/sensors" -depth -type f -print0 > "$temp/native-candidates"
while IFS= read -r -d '' path; do
    [[ "$path" != "$macos/Watt-Studio" ]] || continue
    if [[ $(file -b "$path") == *Mach-O* ]]; then
        codesign --force --sign - --timestamp=none "$path"
    fi
done < "$temp/native-candidates"
find "$resources/sensors" -depth -type d -name '*.framework' -print0 > "$temp/frameworks"
while IFS= read -r -d '' framework; do
    codesign --force --sign - --timestamp=none "$framework"
done < "$temp/frameworks"
codesign --force --sign - --timestamp=none "$app"
codesign --verify --deep --strict "$app"

# Check both executables again after bundling and signing.
"$resources/sensors/watt-sensors" self-test
mkdir "$temp/check"
(cd "$temp/check" && "$macos/Watt-Studio" --self-test && grep -qx Passed test-result.txt)

# A fixed application path keeps upgrades from relocating to a development copy.
pkgbuild --analyze --root "$root" "$temp/components.plist"
plutil -replace 0.BundleIsRelocatable -bool NO "$temp/components.plist"
pkgbuild --root "$root" --install-location /Applications \
    --component-plist "$temp/components.plist" --version "$version" \
    --identifier com.github.doudar.watt-studio.pkg "$temp/$package"
pkgutil --payload-files "$temp/$package" > "$temp/manifest"
for file in MacOS/Watt-Studio Resources/sensors/watt-sensors Info.plist Resources/Watt-Studio.icns Resources/LICENSE; do
    grep -Fqx "Watt-Studio.app/Contents/$file" "$temp/manifest" ||
        grep -Fqx "./Watt-Studio.app/Contents/$file" "$temp/manifest"
done
grep -Fq 'Watt-Studio.app/Contents/Resources/Notices/' "$temp/manifest"
mkdir -p artifacts/release
mv "$temp/$package" "artifacts/release/$package"
