# Hasil verifikasi paket 0.1.0-rc.2

> Dari workflow `release` run [51391679224](https://github.com/saminarizal/cybernalar/actions/runs/51391679224) (dijalankan dengan `draft_release=true`, menghasilkan draft rilis v0.1.0-rc.2), commit `297ab4c`, 2026-12-24. Setiap baris berasal dari keluaran `=====INSTALL-TEST` skrip uji (`installer/windows/test_installer.ps1`, `installer/macos/test_dmg.sh`), disusun oleh `tools/release/package_verification.py`, tidak diisi manual.
> Lingkungan: runner GitHub Actions yang baru dibuat untuk setiap job, berbasis image GitHub dengan perangkat pengembang terpasang. **Bukan** instalasi OS bersih dan **bukan** perangkat pengguna.

## Berkas
| Berkas | Ukuran (byte) | SHA-256 |
|---|---|---|
| `CyberNalar-0.1.0-rc.2-macos-arm64.dmg` | 102.145.810 | `fdd3d2e9e11ff4e0d25c70a2c53662bb63d181ccbfbd80c97bacb73ab23248a2` |
| `CyberNalar-0.1.0-rc.2-win-x64-setup.exe` | 80.796.671 | `125db18f68962d807a29bbb4292f3b48a04fe36e85ed9df5ffefabc5f48d452b` |

Checksum di `release-manifest.json` dan `SHA256SUMS.txt` sama dengan digest SHA-256 yang dicatat GitHub untuk setiap aset draft rilis (8 berkas dicocokkan, 2026-12-24). Atestasi provenance: 6 berkas, log transparansi Sigstore index 4572841339. Paket dari run lain memiliki checksum berbeda karena installer dan DMG belum reprodusibel byte demi byte; checksum yang berlaku adalah checksum dari run yang menghasilkan rilis.

## Windows (`windows-2025-vs2026`, x64, Inno Setup 6 (versi berkas ISCC.exe tidak terbaca di log))
21 dari 21 langkah lulus.

| Hasil | Langkah | Detail |
|---|---|---|
| LULUS | `data-awal-kosong` | C:\Users\runneradmin\AppData\Local\CyberNalar |
| LULUS | `pasang-senyap` | exit=0 |
| LULUS | `exe-terpasang` | C:\Users\runneradmin\AppData\Local\Programs\CyberNalar\CyberNalar.exe |
| LULUS | `engine-terpasang` |  |
| LULUS | `notices-terpasang` |  |
| LULUS | `pintasan-start-menu` | C:\Users\runneradmin\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\CyberNalar.lnk |
| LULUS | `pintasan-desktop` | C:\Users\runneradmin\Desktop\CyberNalar.lnk |
| LULUS | `registri-uninstall-hkcu` | CyberNalar 0.1.0-rc.2 0.1.0-rc.2 |
| LULUS | `tanpa-registri-hklm` |  |
| LULUS | `metadata-versi-exe` | ProductVersion=0.1.0-rc.2+297ab4c0a26003837dca76519ebb75a9ef7018eb |
| LULUS | `smoke-test-terpasang` | exit=0 smoke-test: first screen = WelcomeViewModel |
| LULUS | `folder-data-dibuat` | C:\Users\runneradmin\AppData\Local\CyberNalar |
| LULUS | `engine-terpasang-sehat` | exit=0 engine-check: ok status=ok version=0.3.0 api=v1 port=61102 |
| LULUS | `folder-app-tidak-berubah-saat-jalan` | berubah: |
| LULUS | `uninstall-senyap` | exit=0 |
| LULUS | `folder-app-dihapus` | C:\Users\runneradmin\AppData\Local\Programs\CyberNalar |
| LULUS | `pintasan-dihapus` |  |
| LULUS | `registri-dihapus` |  |
| LULUS | `data-pengguna-dipertahankan` | C:\Users\runneradmin\AppData\Local\CyberNalar |
| LULUS | `pasang-ulang` | exit=0 |
| LULUS | `uninstall-hapus-data` | exit=0 |

## macOS (`macos-15-arm64`, Apple Silicon)
15 dari 15 langkah lulus. Tanda tangan: 44 berkas sudah memiliki tanda tangan valid dan dipertahankan, 235 berkas diberi tanda tangan ad-hoc baru, 0 gagal.

| Hasil | Langkah | Detail |
|---|---|---|
| LULUS | `data-awal-kosong` | /Users/runner/Library/Application Support/CyberNalar |
| LULUS | `dmg-dipasang` |  |
| LULUS | `dmg-pintasan-applications` |  |
| LULUS | `salin-ke-applications` |  |
| LULUS | `arsitektur-aplikasi` | arm64 |
| INFO | `arsitektur-python` | arm64 |
| LULUS | `tanda-tangan-adhoc-utuh` |  |
| INFO | `codesign` | Signature=adhoc TeamIdentifier=not set |
| LULUS | `versi-info-plist` |  |
| INFO | `gatekeeper` | exit=3 /Applications/CyberNalar.app: rejected |
| LULUS | `gatekeeper-menolak-sesuai-harapan` |  |
| LULUS | `smoke-test-terpasang` | smoke-test: first screen = WelcomeViewModel |
| LULUS | `folder-data-dibuat` | /Users/runner/Library/Application Support/CyberNalar |
| LULUS | `engine-terpasang-sehat` | engine-check: ok status=ok version=0.3.0 api=v1 port=49255 |
| LULUS | `bundle-tidak-berubah-setelah-dijalankan` |  |
| LULUS | `uninstall-hapus-bundle` |  |
| LULUS | `data-pengguna-dipertahankan` | /Users/runner/Library/Application Support/CyberNalar |
| LULUS | `hapus-data-manual` |  |

`gatekeeper-menolak-sesuai-harapan`: berkas ditandai karantina seperti hasil unduhan, lalu dinilai `spctl`. Penolakan adalah hasil yang benar untuk paket tanpa Developer ID dan notarisasi, dan menjadi dasar langkah "Open Anyway" di panduan instalasi.

## Belum diverifikasi
- Pemasangan di Windows 10, Windows 11 dengan Smart App Control aktif, dan Windows on Arm.
- Pemasangan lewat unduhan peramban sungguhan di macOS (alur Gatekeeper interaktif) dan di macOS 26.
- Mac Intel: tidak ada paket (ADR-0008).
- Pembaruan dari 0.1.0-rc.1 ke versi ini di atas data pengguna yang sudah ada.

