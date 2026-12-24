# 14 — Maintenance Guide

> Untuk pengelola kode CyberNalar · Proses rilis rinci: [docs/release/README.md](../release/README.md)

## 1. Siklus dukungan komponen inti
| Komponen | Versi 0.2.0 | Dukungan upstream | Tindakan |
|---|---|---|---|
| .NET | 10 (LTS), SDK 10.0.100+ | LTS sampai November 2028 | Ikuti rilis patch; pindah ke LTS berikutnya sebelum berakhir |
| Avalonia | 12.2.x | Rilis berkala | Perbarui minor lewat Dependabot; uji UI headless dan tangkapan layar |
| Python (engine) | CPython 3.12.13 dibundel (`PYTHON_RUNTIME`) | 3.12 hanya perbaikan keamanan sampai Oktober 2028 | Rencanakan pindah ke 3.13 atau 3.14; perbarui ADR runtime (ADR-0017 tidak sesuai, AUD-08) |
| SQLite (e_sqlite3) | 2.1.14 | Rilis berkala | Perbarui lewat Microsoft.Data.Sqlite dan SQLitePCLRaw |
| Runner macOS Intel | `macos-15-intel` | Tersedia sampai Agustus 2027 | Relevan bila Mac Intel didukung (ADR-0008) |

## 2. Dependensi
- **Dependabot** setiap minggu untuk GitHub Actions (pin commit SHA beserta komentar versi), NuGet, dan uv (`engines/security`).
- **.NET:** versi terpusat di `Directory.Packages.props`, dengan rentang mengambang yang dikunci `packages.lock.json` per proyek. CI memakai locked mode. Setelah memperbarui paket, jalankan restore lokal dan commit lock file.
- **Python:** `uv.lock`. Paket rilis memasang dengan `--require-hashes`.
- **Audit:** `dotnet list package --vulnerable --include-transitive` dan pip-audit (runtime gagal bila ada kerentanan; dev mengabaikan CVE-2026-137940 saja sampai Pillow punya perbaikan, DEF-QA-13).
- **Lisensi:** setiap rilis menjalankan `tools/release/third_party_notices.py`, yang gagal bila ada komponen tanpa lisensi atau tanpa teks lisensi. Teks standar SPDX disimpan di `tools/release/licenses/` (commit sumber dicatat di README-nya).

## 3. Basis data
1. Tambahkan migrasi baru `db/migrations/000N_<nama>.sql`. Jangan pernah mengubah migrasi yang sudah dirilis, karena checksum-nya diverifikasi saat workspace dibuka.
2. Untuk perubahan kolom, pakai pola rebuild SQLite (tabel `_new`, salin data, ganti nama) dan bangun ulang pemicu serta view yang terdampak.
3. Perbarui `tools/db/test_schema.py` untuk pemindahan data dan pemicu baru.
4. Bangkitkan ulang kamus data dan ERD: `python3 tools/db/gen_data_dictionary.py`.
5. Uji migrasi dari workspace versi sebelumnya. Aplikasi membuat cadangan sebelum migrasi.

## 4. Menambah atau memperbarui importer
1. Buat adaptor di `engines/security/app/importers/<alat>.py` di atas `base.py`. Untuk JSON Lines dan XML, gunakan pemuat aman.
2. Tambahkan fixture dari laporan yang **dihasilkan alat itu sendiri**. Dengan contoh publik, tingkat dukungan maksimal L2. Gunakan `tests/sample-apps/vulnlab-portal` dan workflow `generate-fixtures*`.
3. Daftarkan format di registri engine, skema IPC (versi kontrak naik secara aditif), migrasi `detected_format`, `ImportFormats.cs`, dan katalog alat (`app/tools/catalog.py`, termasuk lisensi dan cara ekspor). Jalankan `scripts/sync_formats.py --check`.
4. Tentukan tingkat dukungan L1–L3 sesuai docs/04 §2.
5. Perbarui docs/14, docs/18, CHANGELOG, situs (halaman fitur), dan manual pengguna.

Katalog alat mencatat fakta lisensi, format, dan platform yang diverifikasi pada tanggal tertentu (20 dan 24 Des 2026). Periksa ulang ketika versi alat berubah format ekspornya.

## 5. Rilis
1. Ubah `VersionPrefix` dan `VersionSuffix` di `Directory.Build.props`. Versi ini satu-satunya sumber versi, dan tag harus `v$(Version)`.
2. Tulis catatan rilis di `docs/release/notes/vX.Y.Z.md` dan versi bahasa Inggrisnya, lalu perbarui CHANGELOG.
3. Pastikan CI hijau di tiga OS untuk commit rilis.
4. Jalankan workflow `release` dengan `draft_release=true`. Workflow membuat paket, uji pasang, SBOM, notices, checksum, manifest, atestasi, dan draft rilis. Pra-rilis ditandai bila versi mengandung `-`.
5. Bangkitkan `docs/release/package-verification.md` dengan `tools/release/package_verification.py` dari log, lalu isi `docs/release/release-approval-checklist.md`.
6. **Penerbitan adalah keputusan pemilik proyek**, yang menerbitkan sendiri draft-nya di GitHub.
7. Setelah terbit, gabungkan ke branch situs. Workflow `deploy-website` menjalankan `tools/release/check_published.py`, yang memeriksa digest aset, menandai rilis terbit, dan mengambil jumlah unduhan.

Disarankan (AUD-11): rilis dari `main` yang diproteksi, dengan status check wajib.

## 6. Model AI dan basis pengetahuan
- Mengubah model bawaan (`AiProviderSettings.Default`) atau prompt (`PROMPT_VERSION`) mengubah perilaku analisis. Naikkan versi prompt, jalankan ulang kerangka A–D (workflow `ai-experiment`), lalu perbarui [09](09-model-ai.md) dan [10](10-eksperimen-riset.md).
- Sumber basis pengetahuan dimuat sebagai snapshot berversi. Pembaruan sumber membuat snapshot baru, dan analisis lama tetap merujuk snapshot lamanya.
- Snapshot CISA KEV dan FIRST EPSS belum diimplementasikan. Bila ditambahkan, catat lisensi dan tanggal snapshot, lalu jalankan ulang eksperimen D.

## 7. Situs resmi
Sumber ada di `website/` (`python website/build.py`; 18 halaman, Indonesia di akar dan Inggris di `/en/`). Data rilis di `website/data/release.json` dan pembaruan di `website/data/updates.json`. Deploy ke Cloudflare Pages dilakukan workflow `deploy-website`, dengan token di GitHub Secrets (`CLOUDFLARE_API_TOKEN`). Jumlah unduhan hanya diperbarui saat situs di-deploy ulang.

## 8. Rahasia repositori
Secret yang dipakai workflow disimpan di GitHub Secrets, misalnya `CLOUDFLARE_API_TOKEN` dan `NVD_API_KEY`. Jangan menulis rahasia di berkas repositori, log, atau artefak.

## 9. Pemeriksaan berkala
| Frekuensi | Pemeriksaan |
|---|---|
| Mingguan | PR Dependabot; status CI |
| Setiap rilis | Checklist persetujuan rilis; audit lisensi; catatan rilis jujur tentang keterbatasan |
| Bulanan | Status DEF-QA-13 (Pillow); versi format alat di katalog |
| Per semester | Siklus dukungan .NET, Python, dan runner; tinjau ulang ADR yang masih Proposed |
