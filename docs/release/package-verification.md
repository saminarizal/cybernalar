# Hasil verifikasi paket 0.1.0-rc.1

> Dari workflow `release` run [51375493340](https://github.com/saminarizal/cybernalar/actions/runs/51375493340) (dijalankan dengan `draft_release=true`, menghasilkan berkas rilis v0.1.0-rc.1), commit `a59af14`, 2026-12-23. Setiap baris berasal dari keluaran `=====INSTALL-TEST` skrip uji (`installer/windows/test_installer.ps1`, `installer/macos/test_dmg.sh`), tidak diisi manual.
> Lingkungan: runner GitHub Actions yang baru dibuat untuk setiap job, berbasis image GitHub dengan perangkat pengembang terpasang. **Bukan** instalasi OS bersih dan **bukan** perangkat pengguna.

## Berkas
| Berkas | Ukuran (byte) | SHA-256 |
|---|---|---|
| `CyberNalar-0.1.0-rc.1-win-x64-setup.exe` | 80.793.578 | `d0b37da8e826cc0ece2e964818dd0453e9b3044767c483d5cae7ea40b9149e34` |
| `CyberNalar-0.1.0-rc.1-macos-arm64.dmg` | 102.143.971 | `712d15c54d00b4f923bdcf34c64f7c69f1d07a5cb9ae1f1e6ce8149459acb390` |

Checksum di `release-manifest.json` sama dengan digest SHA-256 yang dicatat GitHub untuk setiap aset rilis (7 berkas dicocokkan, 2026-12-23). Atestasi provenance: 6 berkas, log transparansi Sigstore index 4568018188. Paket dari run lain memiliki checksum berbeda karena installer dan DMG belum reprodusibel byte demi byte; checksum yang berlaku adalah checksum dari run yang menghasilkan rilis.

## Windows (`windows-2025`, x64, Inno Setup 6.7.1)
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
| LULUS | `registri-uninstall-hkcu` | CyberNalar 0.1.0-rc.1 0.1.0-rc.1 |
| LULUS | `tanpa-registri-hklm` |  |
| LULUS | `metadata-versi-exe` | ProductVersion=0.1.0-rc.1+a59af146bf7e5b297bb7e6a993257d12c7173bc4 |
| LULUS | `smoke-test-terpasang` | exit=0 smoke-test: layar pertama = WelcomeViewModel |
| LULUS | `folder-data-dibuat` | C:\Users\runneradmin\AppData\Local\CyberNalar |
| LULUS | `engine-terpasang-sehat` | exit=0 engine-check: ok status=ok version=0.3.0 api=v1 port=49562 |
| LULUS | `folder-app-tidak-berubah-saat-jalan` | berubah: |
| LULUS | `uninstall-senyap` | exit=0 |
| LULUS | `folder-app-dihapus` | C:\Users\runneradmin\AppData\Local\Programs\CyberNalar |
| LULUS | `pintasan-dihapus` |  |
| LULUS | `registri-dihapus` |  |
| LULUS | `data-pengguna-dipertahankan` | C:\Users\runneradmin\AppData\Local\CyberNalar |
| LULUS | `pasang-ulang` | exit=0 |
| LULUS | `uninstall-hapus-data` | exit=0 |

## macOS (`macos-15`, Apple Silicon)
15 dari 15 langkah lulus. Tanda tangan: 44 berkas sudah memiliki tanda tangan valid (misalnya pustaka runtime .NET bertanda tangan Microsoft) dan dipertahankan, 235 berkas diberi tanda tangan ad-hoc baru, 0 gagal.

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
| LULUS | `smoke-test-terpasang` | smoke-test: layar pertama = WelcomeViewModel |
| LULUS | `folder-data-dibuat` | /Users/runner/Library/Application Support/CyberNalar |
| LULUS | `engine-terpasang-sehat` | engine-check: ok status=ok version=0.3.0 api=v1 port=49266 |
| LULUS | `bundle-tidak-berubah-setelah-dijalankan` |  |
| LULUS | `uninstall-hapus-bundle` |  |
| LULUS | `data-pengguna-dipertahankan` | /Users/runner/Library/Application Support/CyberNalar |
| LULUS | `hapus-data-manual` |  |

`gatekeeper-menolak-sesuai-harapan`: berkas ditandai karantina seperti hasil unduhan, lalu dinilai `spctl`. Penolakan adalah hasil yang benar untuk paket tanpa Developer ID dan notarisasi, dan menjadi dasar langkah "Open Anyway" di panduan instalasi.

## Belum diverifikasi
- Pemasangan di Windows 10, Windows 11 dengan Smart App Control aktif, dan Windows on Arm.
- Pemasangan lewat unduhan peramban sungguhan di macOS (alur Gatekeeper interaktif) dan di macOS 26.
- Mac Intel: tidak ada paket (ADR-0008).
- Pembaruan dari versi sebelumnya: tidak ada versi sebelumnya.
