#!/usr/bin/env bash
# Uji DMG di runner CI: pasang (salin dari DMG ke /Applications), cek arsitektur dan tanda tangan,
# penilaian Gatekeeper atas berkas yang ditandai karantina, jalankan aplikasi terpasang (smoke test +
# cek engine), lalu uninstall (hapus bundle). Setiap langkah mencetak =====INSTALL-TEST.
set -uo pipefail
dmg=$1 arch=$2
failed=0
step() { if [ "$2" = 0 ]; then s=LULUS; else s=GAGAL; failed=1; fi; echo "=====INSTALL-TEST $s $1 ${3:-}"; }
info() { echo "=====INSTALL-TEST INFO $1 ${2:-}"; }

data="$HOME/Library/Application Support/CyberNalar"
app=/Applications/CyberNalar.app
[ ! -e "$data" ]; step data-awal-kosong $? "$data"

mnt=$(mktemp -d)
hdiutil attach -nobrowse -readonly -mountpoint "$mnt" "$dmg" >/dev/null; step dmg-dipasang $?
[ -L "$mnt/Applications" ]; step dmg-pintasan-applications $?
rm -rf "$app"
cp -R "$mnt/CyberNalar.app" /Applications/; step salin-ke-applications $?
hdiutil detach "$mnt" >/dev/null

main_arch=$(lipo -archs "$app/Contents/MacOS/CyberNalar")
[ "$main_arch" = "$( [ "$arch" = x64 ] && echo x86_64 || echo arm64)" ]; step arsitektur-aplikasi $? "$main_arch"
py_arch=$(lipo -archs "$app/Contents/Resources/engine/python/bin/python3.12")
info arsitektur-python "$py_arch"
codesign --verify --deep --strict "$app"; step tanda-tangan-adhoc-utuh $?
info codesign "$(codesign -dv "$app" 2>&1 | grep -E 'Signature|TeamIdentifier' | tr '\n' ' ')"
/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$app/Contents/Info.plist" | grep -qx "${VERSION%%-*}"; step versi-info-plist $?

# Simulasikan unduhan dari internet: Gatekeeper diharapkan MENOLAK (tidak ada Developer ID / notarisasi).
xattr -w com.apple.quarantine "0081;$(printf %x "$(date +%s)");Safari;" "$app"
assess=$(spctl --assess --type execute -vv "$app" 2>&1); code=$?
info gatekeeper "exit=$code $(echo "$assess" | tr '\n' ' ')"
[ $code -ne 0 ]; step gatekeeper-menolak-sesuai-harapan $?
xattr -d com.apple.quarantine "$app"

out=$("$app/Contents/MacOS/CyberNalar" --smoke-test 2>&1); code=$?
step smoke-test-terpasang $code "$(echo "$out" | tail -1)"
[ -d "$data/config" ]; step folder-data-dibuat $? "$data"
out=$("$app/Contents/MacOS/CyberNalar" --check-engine 2>&1); code=$?
step engine-terpasang-sehat $code "$(echo "$out" | tail -1)"
codesign --verify --deep --strict "$app"; step bundle-tidak-berubah-setelah-dijalankan $?

rm -rf "$app"; [ ! -e "$app" ]; step uninstall-hapus-bundle $?
[ -d "$data" ]; step data-pengguna-dipertahankan $? "$data"
rm -rf "$data"; [ ! -e "$data" ]; step hapus-data-manual $?
exit $failed
