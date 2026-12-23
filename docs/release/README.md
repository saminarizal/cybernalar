# Rilis dan distribusi CyberNalar

| Dokumen | Isi |
|---|---|
| [Catatan rilis](notes/) | Isi tiap versi dan cacat yang diketahui |
| [Memasang di Windows](install-windows.md) · [di macOS](install-macos.md) | Panduan pengguna, juga ikut di dalam DMG |
| [Memverifikasi berkas](verify.md) | SHA-256, atestasi provenance, SBOM |
| [Checklist persetujuan rilis](release-approval-checklist.md) | Gerbang sebelum menerbitkan |
| [Hasil verifikasi paket](package-verification.md) | Hasil uji instal/jalan/uninstal per platform dari CI |

## 1. Versi
- **SemVer 2.0.** Versi produk hanya ditulis di `Directory.Build.props` (`VersionPrefix` + `VersionSuffix`). `tools/release/version.py` membacanya untuk CI dan menolak tag yang tidak sama dengan `v<versi>`. Pra-rilis yang didukung hanya `-rc.N`.
- Versi 4 bagian untuk metadata OS: `a.b.c.N` (`rc.N` → `N`, rilis final → `1000`), dipakai `VersionInfoVersion` Windows dan `CFBundleVersion` macOS.
- Komponen punya versi sendiri dan dicatat di manifest: engine `engines/security/pyproject.toml` (0.3.0), kontrak IPC, skema basis data.
- Alur: naikkan versi → perbarui `CHANGELOG.md` dan `docs/release/notes/v<versi>.md` → push ke `release/**` (atau `feat/release`) → CI membangun dan menguji paket → isi checklist → jalankan workflow `release` dengan `draft_release=true` → tinjau draft → manusia menerbitkan di GitHub Releases.

## 2. Build produksi (`.github/workflows/release.yml`)
| Target | Runner | Paket |
|---|---|---|
| `win-x64` | `windows-2025` | Installer Inno Setup per pengguna |
| `osx-arm64` | `macos-15` (Apple Silicon, versi minimum yang didukung) | `.app` dalam DMG |

Setiap target: `dotnet publish -c Release -r <rid> --self-contained` (runtime .NET 10 ikut), engine dibundel oleh `tools/release/bundle_engine.py` (CPython 3.12.13 dari python-build-standalone lewat uv; dependensi dari `uv.lock` dengan `--require-hashes`; bytecode `unchecked-hash`), `THIRD-PARTY-NOTICES.txt` dan SBOM CycloneDX oleh `tools/release/third_party_notices.py`. Job `release` menggabungkan berkas, menulis `SHA256SUMS.txt` dan `release-manifest.json`, lalu, hanya pada `draft_release`, membuat atestasi provenance dan draft pre-release.

### macOS Intel
**Tidak dikirim di 0.1.0-rc.1 dan 0.1.0-rc.2.** ADR-0008 menetapkan macOS hanya Apple Silicon, dan `[tool.uv] environments` di `engines/security/pyproject.toml` tidak memuat `darwin x86_64`. Akibatnya, percobaan paket Intel di CI (run `51357042987`, `51358908063`) gagal: tidak ada dependensi engine yang terpasang karena semua requirement bermarker di luar platform itu.

Evaluasi kelayakan (2026-12-23): dependensi engine yang berisi kode native tersedia sebagai wheel macOS x86_64 untuk Python 3.12 di PyPI (`numpy-2.5.5-cp312-cp312-macosx_10_13_x86_64.whl`, `pydantic_core-2.50.5-cp312-cp312-macosx_10_12_x86_64.whl`, `psutil-7.2.2-cp36-abi3-macosx_10_9_x86_64.whl`). .NET 10 mendukung macOS x64. Runner GitHub `macos-15-intel` adalah image x64 terakhir dan didukung sampai Agustus 2027; sesudahnya paket Intel tidak dapat lagi diuji di perangkat keras Intel pada GitHub Actions. Mendukung Intel memerlukan revisi ADR-0008, penambahan marker Intel ke `uv.lock`, dan entri matriks `osx-x64` di workflow rilis.

## 3. Reprodusibilitas
- .NET: `ContinuousIntegrationBuild` dan `Deterministic` di CI, paket NuGet dikunci `packages.lock.json` (locked mode).
- Engine: `SOURCE_DATE_EPOCH` = waktu commit, metadata yang bergantung mesin build dibuang, bytecode tanpa stempel waktu dan tanpa path build.
- Job `reproducibility` membangun dua kali secara independen dan membandingkan setiap berkas. Hasil run `51354168379` (commit `d1b9ca4`): publish .NET win-x64 254 berkas, **0 berbeda**; bundel engine linux-x64 3.767 berkas, **0 berbeda**.
- Belum direproduksi: installer Inno Setup dan DMG (keduanya memuat stempel waktu pembuatan), serta build di mesin selain runner GitHub.

## 4. Penandatanganan kode
**Status 0.1.0-rc.1 dan 0.1.0-rc.2: tidak ditandatangani.** Tidak ada sertifikat Authenticode maupun Apple Developer ID. Bundle macOS hanya bertanda tangan ad-hoc, yang diperlukan agar biner arm64 dapat berjalan dan isi bundle tersegel.

Bila sertifikat tersedia (belum diterapkan dan belum diuji di repo ini):
- **Windows:** Microsoft merekomendasikan Azure Artifact Signing (dahulu Trusted Signing) untuk distribusi di luar Store; kelayakan akun individu terbatas pada negara tertentu, sehingga alternatifnya adalah sertifikat OV dari CA. Tandatangani `CyberNalar.exe`, DLL aplikasi, dan installer (ISCC `SignTool`). Reputasi SmartScreen tetap dibangun bertahap.
- **macOS:** keanggotaan Apple Developer Program, sertifikat Developer ID Application, hardened runtime dengan entitlement yang dibutuhkan .NET (JIT), tanda tangan setiap Mach-O lalu bundle, `notarytool submit` untuk DMG, lalu `stapler staple`.
- Rahasia penandatanganan disimpan sebagai secret GitHub Actions yang hanya terbuka untuk environment rilis yang memerlukan persetujuan.

## 5. Integritas dependensi
- NuGet: `packages.lock.json` per proyek; CI memakai locked mode dan `dotnet list package --vulnerable`.
- Python: `uv.lock` → requirements dengan hash → `--require-hashes`; engine yang dibundel berjalan dengan `python -I` sehingga variabel `PYTHON*` dan site-packages pengguna diabaikan.
- Runtime Python: diunduh uv dari python-build-standalone; versi dipin (`PYTHON_RUNTIME`).
- GitHub Actions dipin ke commit SHA.
- Masalah terbuka: audit pip-audit di CI tidak berjalan (DEF-QA-12).

## 6. Pembaruan
CyberNalar **tidak memeriksa pembaruan secara otomatis** dan tidak melakukan koneksi jaringan untuk itu, sesuai prinsip lokal secara bawaan. Pembaruan dilakukan manual: unduh versi baru dari GitHub Releases, verifikasi checksum (dan atestasi), lalu pasang di atas versi lama. Installer Windows memakai `AppId` tetap sehingga mengganti instalasi lama; di macOS, ganti `CyberNalar.app`. Migrasi basis data workspace berjalan saat workspace dibuka; buat cadangan sebelum memperbarui.

Rencana bila pembaruan otomatis ditambahkan: aplikasi hanya membaca manifest rilis yang ditandatangani (bukan sekadar HTTPS), memverifikasi tanda tangan dan SHA-256 sebelum memasang, tidak pernah turun versi, dapat dimatikan, dan tidak mengirim data apa pun selain permintaan manifest. Ini belum dibangun.

## 7. Laporan crash
Laporan crash hanya lokal (`<data>/logs/crash/crash-*.txt`, maksimum 20 berkas): versi, OS, runtime, jenis exception, dan stack trace, tanpa pesan exception, dengan folder profil diganti `~` dan folder data diganti `<data>`. Tidak ada pengiriman otomatis. Uji: `ReleaseHostingTests`.

## 8. Cadangan, pemulihan, dan data lokal
- Cadangan dibuat dari Pengaturan → Cadangan dan pemulihan: SQLite online backup ke folder `backups` workspace, enkripsi opsional AES-256-GCM (kunci PBKDF2-SHA256 dari frasa sandi).
- Data aplikasi per pengguna: Windows `%LOCALAPPDATA%\CyberNalar`, macOS `~/Library/Application Support/CyberNalar`.
- Uninstall Windows menghapus folder aplikasi, pintasan, dan entri registri HKCU; data dihapus hanya bila pengguna memilihnya (atau `/DELETEUSERDATA` pada mode senyap). Di macOS, menghapus bundle tidak menghapus data; langkah manual ada di panduan.

## 9. Website
Situs statis di `website/` dibangun oleh `website/build.py` (cek tautan internal ikut dijalankan) dan di-deploy oleh `.github/workflows/deploy-website.yml` ke Cloudflare Pages, proyek `cybernalar` (https://cybernalar.pages.dev), dengan proses yang sama seperti website CiteNalar: `wrangler pages deploy` memakai secret `CLOUDFLARE_API_TOKEN`; tanpa secret, deploy dilewati.

Situs dwibahasa: halaman bahasa Indonesia di akar (`website/src/pages/id/`) dan bahasa Inggris di `/en/` (`website/src/pages/en/`), dengan pengalih bahasa dan `hreflang`. Panduan instalasi dan catatan rilis bahasa Inggris ada di `docs/release/en/` dan `docs/release/notes/en/`; catatan rilis GitHub memuat keduanya (Inggris lalu Indonesia).

Data unduhan berasal dari `website/data/release.json` (manifest CI). Saat build, `tools/release/check_published.py` menanyakan GitHub apakah rilis untuk versi itu sudah terbit. Tautan unduhan hanya dibuat bila rilis terbit dan setiap berkas manifest ada sebagai aset dengan digest SHA-256 yang sama; bila ada yang berbeda, deploy gagal.

## 10. Lisensi pihak ketiga
`THIRD-PARTY-NOTICES.txt` di setiap paket disusun dari data build (target RID di `project.assets.json`, nuspec dan berkas lisensi paket NuGet, runtime pack .NET, metadata distribusi Python, lisensi CPython, font OFL). Skrip gagal bila ada komponen tanpa lisensi yang terbaca. SBOM CycloneDX memuat komponen yang sama.
