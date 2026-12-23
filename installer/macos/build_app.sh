#!/usr/bin/env bash
# Menyusun CyberNalar.app dan DMG dari hasil `dotnet publish` dan bundel engine.
#
#   installer/macos/build_app.sh <publish-dir> <engine-dir> <version> <arch> <out-dir>
#
# Tanda tangan: ad-hoc (`codesign -s -`). Ini BUKAN Developer ID dan aplikasi TIDAK dinotarisasi;
# Gatekeeper akan memblokir pembukaan pertama sampai pengguna mengizinkannya lewat
# System Settings > Privacy & Security > Open Anyway (docs/release/install-macos.md).
# Tanda tangan ad-hoc tetap diperlukan agar biner arm64 dapat dijalankan dan isi bundle tersegel.
set -euo pipefail

publish=$1 engine=$2 version=$3 arch=$4 out=$5
root=$(cd "$(dirname "$0")/../.." && pwd)
app="$out/CyberNalar.app"
short=${version%%-*}
# CFBundleVersion harus angka bertitik: rc.N -> <short>.N, rilis final -> <short>.1000.
case "$version" in
  *-rc.*) bundle="$short.${version##*-rc.}" ;;
  *-*) echo "pra-rilis selain rc.N belum didukung: $version" >&2; exit 1 ;;
  *) bundle="$short.1000" ;;
esac

rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$publish"/. "$app/Contents/MacOS/"
cp -R "$engine" "$app/Contents/Resources/engine"
cp "$root/assets/brand/derived/cybernalar.icns" "$app/Contents/Resources/cybernalar.icns"
sed -e "s/@SHORT_VERSION@/$short/" -e "s/@BUNDLE_VERSION@/$bundle/" "$root/installer/macos/Info.plist.in" > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
chmod +x "$app/Contents/MacOS/CyberNalar"

# Tanda tangan ad-hoc dari dalam ke luar: setiap Mach-O, lalu bundle.
while IFS= read -r -d '' f; do
  if file -b "$f" | grep -q "Mach-O"; then
    codesign --force --sign - --timestamp=none "$f"
  fi
done < <(find "$app/Contents" -type f -print0)
codesign --force --sign - --timestamp=none "$app"
codesign --verify --deep --strict --verbose=2 "$app"

# DMG dengan pintasan ke /Applications (seret untuk memasang).
stage="$out/dmg-stage"
rm -rf "$stage" && mkdir -p "$stage"
cp -R "$app" "$stage/"
ln -s /Applications "$stage/Applications"
cp "$root/docs/release/install-macos.md" "$stage/BACA-DULU-install-macos.md"
dmg="$out/CyberNalar-$version-macos-$arch.dmg"
rm -f "$dmg"
hdiutil create -volname "CyberNalar $version" -srcfolder "$stage" -fs HFS+ -format UDZO -ov "$dmg"
rm -rf "$stage"
echo "dmg: $dmg"
