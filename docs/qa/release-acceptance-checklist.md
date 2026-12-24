# Checklist Penerimaan Rilis

> 2026-12-23 · Kandidat: `feat/qa-evaluation` (berisi `feat/avalonia-desktop`, `feat/security-engine`, `feat/ai-engine`, `feat/reporting`; belum ada yang di-merge ke `main`).
> ✅ terpenuhi dengan bukti · ❌ tidak terpenuhi · ⏳ belum dapat dinilai. **Keputusan 2026-12-23: belum siap dirilis** (lihat §3).
> **Pembaruan 2026-12-24, 0.2.0 (`release/v0.2.0`):** butir 4, 6, 9, 10, 11, 17 kini ✅; butir 12, 13, 14 tetap ⏳ dan hanya dapat dipenuhi pemilik proyek (peserta, pakar, perangkat). Lihat §4.

## 1. Kriteria
| # | Kriteria | Status | Bukti |
|---|---|---|---|
| 1 | Build bersih di Linux, Windows, macOS | ✅ | Run `51348809216` |
| 2 | Seluruh uji otomatis non-cacat lulus di 3 OS | ✅ | [test-execution-report](test-execution-report.md) §1 |
| 3 | Tidak ada cacat Kritis terbuka | ✅ | [defect-register](defect-register.md) (0 Kritis) |
| 4 | Tidak ada cacat Mayor terbuka | ✅ (0.2.0) | Semua 6 Mayor diperbaiki; [defect-register](defect-register.md) §Status 0.2.0 |
| 5 | Aturan inti tidak dapat dilanggar: AI tidak mengubah validasi; Terselesaikan butuh bukti + persetujuan; impor butuh otorisasi | ✅ | TC-VAL-03, TC-AI-01, TC-REM-01, TC-DB-02, TC-IMP-04 |
| 6 | Bukti tidak sahih tidak dapat mendasari keputusan | ✅ (0.2.0) | DEF-QA-02 diperbaiki; `Evidence_with_failed_integrity_cannot_back_a_confirmation` lulus |
| 7 | Data tidak keluar perangkat secara bawaan; mode luring berfungsi | ✅ | TC-OFF-01…03; rekaman eksperimen `data_left_device` = 0 |
| 8 | Rahasia dan path lokal tidak masuk ekspor/audit | ✅ | TC-SEC-03…05, TC-RPT-01, PerformanceTests |
| 9 | Dependensi tanpa kerentanan diketahui di runtime | ✅ (0.2.0) | .NET bersih; audit runtime engine di CI dari `uv.lock` lulus (DEF-QA-12); DEF-QA-13 hanya dev |
| 10 | Aksesibilitas: kontras AA dan nama aksesibel | ✅ (0.2.0) | Kontras lulus; uji nama aksesibel semua layar lulus (DEF-QA-09) |
| 11 | Kinerja memadai pada volume besar | ✅ (0.2.0) | Sensitivitas hampir linear, ±1 s untuk 2.000 temuan pada pengukuran lokal (DEF-QA-07) |
| 12 | Usabilitas tervalidasi dengan pengguna (tugas T1–T9, SUS) | ⏳ | Belum ada peserta |
| 13 | Review pakar hasil AI | ⏳ | Belum dilakukan |
| 14 | Uji manual Windows (T470) dan macOS | ⏳ | Belum dilakukan |
| 15 | Hasil riset dapat direproduksi | ✅ | TC-RES-01 |
| 16 | Klaim riset sesuai hasil (termasuk hasil negatif) | ✅ | [experimental-evaluation-report](experimental-evaluation-report.md) §3, §6, §10 |
| 17 | Dokumentasi batasan dan fitur belum dibangun akurat | ✅ (0.2.0) | Teks basi diperbaiki (DEF-QA-05, DEF-QA-08, editor asesmen) |

## 2. Fitur yang belum didukung (diketahui, bukan cacat)
SARIF/HTML ekspor laporan; pengayaan KEV/EPSS; klasifikator XAI-VD (SHAP/LIME); verifikasi remediasi lewat impor ulang; kolaborasi multi-pengguna dan pemisahan tugas persetujuan; uji pembaca layar.

## 3. Syarat minimum sebelum rilis
1. Perbaiki DEF-QA-02, 04, 05, 06, 09, 12 dan jalankan ulang langkah "Known defects" sampai lulus.
2. Matikan sensitivitas bawaan atau batasi ukurannya sampai DEF-QA-07 diperbaiki.
3. Jalankan uji usabilitas (minimal 5 peserta) dan uji manual di T470 (Windows) sebelum klaim kompatibilitas.

## 4. Status 0.2.0
- Syarat 1 dan 2 di §3 terpenuhi: semua cacat yang disebut diperbaiki, langkah "Known defects" tidak lagi berisi uji, dan sensitivitas tidak perlu dimatikan karena tidak lagi kuadratik.
- Syarat 3 belum: belum ada uji usabilitas dengan peserta dan belum ada uji manual di T470 (Windows) dan macOS. Paket diuji otomatis di runner GitHub Actions.
- Rilis 0.2.0 sebagai rilis stabil adalah keputusan pemilik proyek dengan butir 12–14 masih terbuka; keputusan itu dicatat di docs/release/release-approval-checklist.md.

