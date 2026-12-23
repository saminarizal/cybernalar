# Checklist persetujuan rilis: 0.1.0-rc.1

> Diisi 2026-12-23 dari hasil CI yang tercatat. ✅ terpenuhi dengan bukti · ❌ tidak terpenuhi · ⏳ menunggu.
> Menerbitkan rilis adalah keputusan pemilik proyek di halaman GitHub Releases; workflow hanya membuat **draft**.

## Keputusan
**Boleh diterbitkan sebagai pra-rilis (kandidat rilis) untuk pengujian, tidak untuk produksi.** Gerbang QA produksi tidak terpenuhi (butir 1). Pemilik proyek memilih menerbitkan kandidat rilis dengan cacat yang tercantum (2026-12-23). Butir ❌ di bawah wajib diselesaikan sebelum rilis 0.1.0 final.

| # | Kriteria | Status | Bukti |
|---|---|---|---|
| 1 | Gerbang QA (docs/qa/release-acceptance-checklist.md) | ❌ | 6 cacat Mayor terbuka; dicantumkan di catatan rilis |
| 2 | Versi konsisten di props, metadata exe, Info.plist, nama berkas | ✅ | `tools/release/version.py`; uji `metadata-versi-exe` (Windows) dan `versi-info-plist` (macOS), lihat package-verification.md |
| 3 | Build .NET dan bundel engine dapat direproduksi | ✅ | Job `reproducibility`: 0 berkas berbeda (README §3) |
| 4 | Installer dan DMG dapat direproduksi byte demi byte | ❌ | Belum diupayakan; keduanya memuat stempel waktu pembuatan |
| 5 | Dependensi terkunci dan diverifikasi hash | ✅ | NuGet locked mode; Python `--require-hashes` |
| 6 | Pemindaian kerentanan dependensi | ❌ | .NET bersih (build-desktop); audit Python di CI rusak (DEF-QA-12); audit lokal: Pillow di grup dev (DEF-QA-13), tidak ikut paket |
| 7 | Paket dipasang, dijalankan, engine sehat, dan dihapus di runner | ✅ | Windows 21/21, macOS 15/15 langkah (package-verification.md) |
| 8 | Uji di instalasi OS bersih dan perangkat pengguna | ❌ | Belum dilakukan; runner GitHub bukan OS bersih |
| 9 | Tanda tangan kode dan notarisasi | ❌ | Tidak ada sertifikat; diumumkan di catatan rilis, website, dan panduan instalasi |
| 10 | `SHA256SUMS.txt` dan manifest rilis dari CI | ✅ | Job `release` |
| 11 | Atestasi provenance build | ✅ | Run 51375493340: 6 berkas, Sigstore Rekor log index 4568018188 |
| 12 | SBOM dan pemberitahuan pihak ketiga di setiap paket | ✅ | `*.cdx.json`, `THIRD-PARTY-NOTICES.txt`; 81 komponen, semua lisensi teridentifikasi |
| 13 | Teks lisensi lengkap untuk setiap komponen | ❌ | 26 paket NuGet (antara lain Avalonia, DocumentFormat.OpenXml, Microsoft.Data.Sqlite.Core) hanya memuat ID SPDX dan URL proyek karena paketnya tidak menyertakan berkas lisensi; teks lengkap perlu ditambahkan sebelum rilis final |
| 14 | Catatan rilis, changelog, panduan instalasi dan verifikasi | ✅ | docs/release, CHANGELOG.md |
| 15 | Website hanya menampilkan berkas dan checksum terverifikasi | ✅ | `website/build.py` membaca `release-manifest.json`; tautan unduhan hanya bila rilis terbit |
| 16 | Persetujuan manusia untuk menerbitkan | ✅ / ⏳ | Pemilik menyetujui penerbitan pra-rilis dan website publik (2026-12-23). Draft v0.1.0-rc.1 sudah dibuat dan aset dicocokkan dengan manifest; tombol terbit ditekan pemilik di GitHub Releases |
