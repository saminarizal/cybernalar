# Checklist persetujuan rilis: 0.2.0

> Diisi 2026-12-24 dari CI run [51547560791](https://github.com/saminarizal/cybernalar/actions/runs/51547560791) (draft v0.2.0, commit `3641bd0`). ✅ terpenuhi dengan bukti · ❌ tidak terpenuhi · ⏳ menunggu.
> Menerbitkan rilis adalah keputusan pemilik proyek di halaman GitHub Releases; workflow hanya membuat **draft**.

## Keputusan
✅ **Diterbitkan pemilik proyek sebagai rilis stabil, 2026-12-24T11:01:01Z** (tag `v0.2.0` di `3641bd0`, ditandai *latest*). Draft dibuat sebagai rilis stabil (bukan pra-rilis) karena versinya tanpa sufiks. Semua cacat Mayor diperbaiki dan seluruh uji otomatis lulus di Linux, Windows, dan macOS. Butir 8 dan 9 tidak terpenuhi, dan uji dengan pengguna di gerbang QA (butir 1) belum dilakukan; keduanya disebut di catatan rilis.

| # | Kriteria | Status | Bukti |
|---|---|---|---|
| 1 | Gerbang QA (docs/qa/release-acceptance-checklist.md) | ⏳ | 0 cacat Mayor terbuka; 11 dari 12 cacat diperbaiki, DEF-QA-13 (dev saja) diterima sementara. Uji usabilitas dengan peserta, review pakar AI, dan uji manual di perangkat (butir QA 12–14) belum dilakukan |
| 2 | Versi konsisten di props, metadata exe, Info.plist, nama berkas | ✅ | `metadata-versi-exe` ProductVersion=0.2.0+3641bd0, `versi-info-plist` lulus; engine 0.4.0 di `engine-terpasang-sehat` |
| 3 | Build .NET dan bundel engine dapat direproduksi | ✅ | Job `reproducibility`: .NET publish win-x64 254 berkas dan engine linux-x64 3802 berkas, 0 berbeda |
| 4 | Installer dan DMG dapat direproduksi byte demi byte | ❌ | Belum diupayakan; keduanya memuat stempel waktu pembuatan |
| 5 | Dependensi terkunci dan diverifikasi hash | ✅ | NuGet locked mode; Python `--require-hashes` |
| 6 | Pemindaian kerentanan dependensi | ✅ | .NET bersih (build-desktop); audit engine runtime dan dev di CI lulus (test-ai-engine run 51547448879); DEF-QA-13 hanya di grup dev, tidak ikut paket |
| 7 | Paket dipasang, dijalankan, engine sehat, dan dihapus di runner | ✅ | Windows 21/21, macOS 15/15 langkah ([package-verification.md](package-verification.md)) |
| 8 | Uji di instalasi OS bersih dan perangkat pengguna | ❌ | Belum dilakukan; runner GitHub bukan OS bersih |
| 9 | Tanda tangan kode dan notarisasi | ❌ | Tidak ada sertifikat; diumumkan di catatan rilis, website, dan panduan instalasi |
| 10 | `SHA256SUMS.txt` dan manifest rilis dari CI | ✅ | Job `release` |
| 11 | Atestasi provenance build | ✅ | 6 berkas, Sigstore Rekor log index 4576357182 |
| 12 | SBOM dan pemberitahuan pihak ketiga di setiap paket | ✅ | `*.cdx.json` 81 komponen per platform; `THIRD-PARTY-NOTICES.txt` terpasang (`notices-terpasang`) |
| 13 | Teks lisensi lengkap untuk setiap komponen | ✅ | Log paket win-x64 dan osx-arm64: "81 komponen; tanpa lisensi: 0; tanpa teks lisensi: 0" (teks standar SPDX untuk 26 paket NuGet yang hanya menyatakan ID, tools/release/licenses) |
| 14 | Catatan rilis, changelog, panduan instalasi dan verifikasi | ✅ | docs/release/notes/v0.2.0.md (ID/EN), CHANGELOG.md, panduan instalasi diperbarui ke 0.2.0 |
| 15 | Website hanya menampilkan berkas dan checksum terverifikasi | ✅ | `website/build.py` membaca `release-manifest.json`; tautan unduhan hanya bila rilis terbit dan digest cocok |
| 16 | Persetujuan manusia untuk menerbitkan | ✅ | Diterbitkan pemilik proyek 2026-12-24T11:01:01Z dengan kalimat pembuka dikoreksi (11 dari 12 cacat); setelah terbit, 8 aset dicocokkan lagi dengan `release-manifest.json` |

Uji otomatis pada commit `3641bd0`: build-desktop run [51547448740](https://github.com/saminarizal/cybernalar/actions/runs/51547448740) (Ubuntu, Windows, macOS: masing-masing 157/157 unit dan integrasi, 28/28 UI) dan test-ai-engine run [51547448879](https://github.com/saminarizal/cybernalar/actions/runs/51547448879) (3 OS lulus).
